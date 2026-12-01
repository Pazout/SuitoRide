using System.Diagnostics;
using System.Windows;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace SuitoRide;

public partial class MainWindow
{
    static readonly Guid ErgPowerRangeUuid = new("00002ad8-0000-1000-8000-00805f9b34fb");
    static readonly TimeSpan ErgTelemetryTimeout = TimeSpan.FromSeconds(5);
    bool ergRunning;

    async void OpenErgWorkout(object sender, RoutedEventArgs e)
    {
        if (riding || starting || ticking || ergRunning || installingUpdate) return;
        if (pendingRide != null)
        {
            ShowRideStartIssue(UiText.Get("Nejprve ulož čekající jízdu."));
            return;
        }

        var setup = new ErgSetupWindow(ErgPreferences.Load()) { Owner = this };
        if (setup.ShowDialog() != true || setup.Selection is not { } choice) return;
        if (!TrainerIsConnected && trainerConnection == null) OpenTrainer(sender, e);
        if (!TrainerIsConnected && trainerConnection == null) return;

        using var cancellation = new CancellationTokenSource();
        countdown = cancellation;
        var sequence = new RideStartCountdown(speedThresholdKmh: 0);
        rideStartCountdown = sequence;
        starting = true;
        StartButton.IsEnabled = DemoButton.IsEnabled = SetupPanel.IsEnabled = false;
        StopButton.Visibility = Visibility.Visible;
        var overlay = new CountdownWindow(CancelRideStart) { Owner = this };
        ErgBlock[]? plan = null;
        string? failure = null;
        try
        {
            if (GetMonitorBounds(this) is Rect bounds) overlay.PlaceOnMonitor(bounds);
            overlay.Show();
            PlaceOnOwnerMonitor(overlay, this);
            while (trainerConnection != null)
            {
                overlay.ShowConnecting();
                await Task.Delay(100, cancellation.Token);
            }
            if (!TrainerIsConnected || service is not { } ftms)
                throw new InvalidOperationException(UiText.Get("Trenažér není připojen."));
            overlay.ShowPreparingErg();
            var range = await ReadErgPowerRange(ftms, cancellation.Token);
            plan = BuildErgPlan(choice.Workout, choice.Ftp, range);
            await WaitForRideCountdown(overlay, sequence, cancellation.Token, erg: true);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            plan = null;
        }
        catch (Exception ex)
        {
            plan = null;
            failure = UiText.Format($"Trénink ERG nelze spustit: {ex.Message}");
        }
        finally
        {
            overlay.Dismiss();
            countdown = null;
            rideStartCountdown = null;
            starting = false;
            StartButton.IsEnabled = DemoButton.IsEnabled = SetupPanel.IsEnabled = true;
            StopButton.Visibility = Visibility.Collapsed;
        }

        if (failure != null) ShowRideStartIssue(failure);
        if (plan == null || cancellation.IsCancellationRequested || !IsVisible || control is not { } trainerControl) return;

        string name = UiText.Get(choice.Workout.Name);
        var live = new ErgLiveWindow(name, plan) { Owner = this };
        ergRunning = true;
        RoutedEventHandler? loaded = null;
        loaded = async (_, _) =>
        {
            live.Loaded -= loaded;
            await RunErgWorkout(live, trainerControl, name, plan);
        };
        live.Loaded += loaded;
        try { live.ShowDialog(); }
        finally { ergRunning = false; }
    }

    static async Task<ErgPowerRange> ReadErgPowerRange(GattDeviceService ftms, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var chars = await ftms.GetCharacteristicsForUuidAsync(ErgPowerRangeUuid, BluetoothCacheMode.Cached).AsTask(timeout.Token);
        if (chars.Status == GattCommunicationStatus.Success && chars.Characteristics.FirstOrDefault() is { } powerRange)
        {
            var result = await powerRange.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(timeout.Token);
            if (result.Status == GattCommunicationStatus.Success)
            {
                using var reader = DataReader.FromBuffer(result.Value);
                var bytes = new byte[reader.UnconsumedBufferLength];
                reader.ReadBytes(bytes);
                if (ErgPowerRange.Read(bytes) is { } range) return range;
            }
        }
        throw new InvalidOperationException(UiText.Get("Trenažér neposkytl podporovaný rozsah výkonu pro ERG."));
    }

    internal static ErgBlock[] BuildErgPlan(ErgWorkout workout, int ftp, ErgPowerRange range)
    {
        var plan = new ErgBlock[workout.Intervals.Length];
        for (int i = 0; i < plan.Length; i++)
        {
            var interval = workout.Intervals[i];
            int watts = interval.WattsAt(ftp);
            if (!range.TrySetpoint(watts, out short setpoint))
                throw new InvalidOperationException(UiText.Format($"Interval {i + 1} požaduje {watts} W. Trenažér podporuje {Math.Max(1, (int)range.Minimum)} až {range.Maximum} W."));
            plan[i] = new(interval.Seconds, setpoint);
        }
        return plan;
    }

    async Task RunErgWorkout(ErgLiveWindow live, GattCharacteristic trainerControl, string name, ErgBlock[] plan)
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        live.StopRequested += cancellation.Cancel;
        RideSession? workout = null;
        var intervals = new List<RideInterval>(plan.Length);
        var total = Stopwatch.StartNew();
        double coveredMeters = 0;
        double lastSample = 0;
        double lastMoving = 0;
        double priorBlocks = 0;
        bool attemptedStart = false;
        string result = "Přerušeno";
        string text = "";
        try
        {
            EnsureConnection();
            live.SetStatus(UiText.Get("Zahajuji jízdu…"));
            attemptedStart = true;
            await SendErgCommand([7]);
            token.ThrowIfCancellationRequested();
            for (int index = 0; index < plan.Length; index++)
            {
                EnsureConnection();
                var block = plan[index];
                await SendErgCommand(ErgPowerRange.TargetCommand(block.Watts));
                token.ThrowIfCancellationRequested();
                if (workout == null)
                {
                    workout = new RideSession(name, 0, null);
                    total.Restart();
                    StartRidePeripheralSearch();
                    live.SetStatus(UiText.Get("Jízda zahájena."));
                }
                var interval = Stopwatch.StartNew();
                intervals.Add(new(block.Seconds, block.Watts, index == 0 ? 0 : workout.ElapsedSeconds, coveredMeters));
                PlayCountdownSound(true);
                int lastTickSecond = 0;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    EnsureConnection();
                    var now = DateTime.UtcNow;
                    double seconds = total.Elapsed.TotalSeconds;
                    double? actual = now - powerReceived <= ErgTelemetryTimeout ? currentPower : null;
                    double? speed = now - lastData <= ErgTelemetryTimeout ? trainerSpeed : null;
                    double? cadence = ReadCadence(now, ErgTelemetryTimeout).Rpm;
                    if ((actual > 0 || cadence > 0) && speed > 0)
                        lastMoving = Math.Max(lastMoving, seconds - Math.Max(0, (now - lastData).TotalSeconds));
                    if (seconds - lastMoving >= ErgTelemetryTimeout.TotalSeconds)
                        throw new InvalidOperationException(UiText.Get("Trénink zastaven po pěti sekundách bez šlapání nebo čerstvých údajů."));

                    double elapsed = interval.Elapsed.TotalSeconds;
                    double left = Math.Max(0, block.Seconds - elapsed);
                    int remainingSeconds = (int)Math.Ceiling(left);
                    // Leave room for the 460 ms start tone even in intervals of three seconds or less.
                    if (elapsed >= 0.5 && remainingSeconds is >= 1 and <= 3 && remainingSeconds != lastTickSecond)
                    {
                        PlayCountdownSound(false);
                        lastTickSecond = remainingSeconds;
                    }
                    double plannedElapsed = priorBlocks + block.Seconds - left;
                    bool sample = seconds - lastSample >= 1;
                    if (sample)
                    {
                        double dt = Math.Min(2, seconds - lastSample);
                        coveredMeters += (speed ?? 0) / 3.6 * dt;
                        if (actual is double measured) workout.AddPower(measured, dt);
                        workout.AddSample(coveredMeters, speed, cadence, actual, CurrentHeartRate, null);
                        lastSample = seconds;
                    }
                    live.ShowProgress(index, plan, left, plannedElapsed, actual, cadence, CurrentHeartRate,
                        sramFrontGear, sramRearGear, sample);
                    if (left <= 0) break;
                    await Task.Delay(100, token);
                }
                priorBlocks += block.Seconds;
            }
            result = "Dokončeno";
            text = UiText.Get("Trénink dokončen.");
            PlaySound(rideFinish);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            result = "Ukončeno";
            text = UiText.Get("Jízda zastavena.");
        }
        catch (Exception ex)
        {
            text = UiText.Get("Jízda zastavena: ") + ex.Message;
        }
        finally
        {
            var record = workout?.Finish(coveredMeters, result, null);
            if (attemptedStart && TrainerIsConnected && ReferenceEquals(control, trainerControl))
            {
                try { await SendErgCommand([8, 1]); }
                catch (Exception ex) { text += " " + UiText.Get("Jízda zastavena, trenažér nepotvrdil zastavení: ") + ex.Message; }
            }
            if (record is { DurationSeconds: >= 1 })
            {
                var indoor = record with { IndoorWorkout = true, Intervals = intervals.ToArray() };
                pendingRide = indoor;
                try { text += " " + SaveRideToHistory(indoor); }
                catch (Exception)
                {
                    RetrySaveButton.Visibility = Visibility.Visible;
                    text += UiText.Get(" Jízdu se nepodařilo uložit. Použij tlačítko Uložit čekající jízdu.");
                }
            }
            live.StopRequested -= cancellation.Cancel;
            Status.Text = text;
            live.Finish(text);
        }

        void EnsureConnection()
        {
            if (!TrainerIsConnected || !ReferenceEquals(control, trainerControl))
                throw new InvalidOperationException(UiText.Get("Trenažér není připojen."));
        }
    }

    async Task SendErgCommand(byte[] bytes)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await Command(bytes, timeout.Token);
    }
}
