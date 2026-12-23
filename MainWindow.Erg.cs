using System.Diagnostics;
using System.IO;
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

    void ShowConfiguredFtp(int? watts)
    {
        ConfiguredFtp.Text = watts is int value ? $"FTP {value} W" : "";
        ConfiguredFtp.Visibility = watts.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    async void OpenErgWorkout(object sender, RoutedEventArgs e)
    {
        if (riding || starting || ticking || ergRunning || installingUpdate) return;
        if (pendingRide != null)
        {
            ShowRideStartIssue(UiText.Get("Nejprve ulož čekající jízdu."));
            return;
        }

        var setup = new ErgSetupWindow(ErgPreferences.Load(), historyStore) { Owner = this };
        setup.FtpSaved += watts => ShowConfiguredFtp(watts);
        if (setup.ShowDialog() != true) return;
        bool rampTest = setup.RampTestRequested;
        if (!rampTest && setup.Selection == null) return;
        var choice = setup.Selection.GetValueOrDefault();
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
            plan = rampTest ? FtpRampTest.BuildPlan(range)
                : BuildErgPlan(choice.Workout, choice.Ftp, range);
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

        string name = rampTest ? UiText.Get("Test FTP") : choice.Workout.Name;
        var live = new ErgLiveWindow(name, plan) { Owner = this };
        ergRunning = true;
        RoutedEventHandler? loaded = null;
        loaded = async (_, _) =>
        {
            live.Loaded -= loaded;
            await RunErgWorkout(live, trainerControl, name, plan, rampTest ? new FtpRampTest() : null);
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

    async Task RunErgWorkout(ErgLiveWindow live, GattCharacteristic trainerControl, string name, ErgBlock[] plan, FtpRampTest? rampTest)
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        live.StopRequested += cancellation.Cancel;
        RideSession? workout = null;
        var intervals = new List<RideInterval>(plan.Length);
        double snapshotAt = plan.Sum(block => block.Seconds) * (2d / 3);
        Task<byte[]?>? workoutSnapshot = null;
        double coveredMeters = 0;
        double lastSample = 0;
        double lastMoving = 0;
        double priorBlocks = 0;
        bool attemptedStart = false;
        bool reachedLimit = false;
        bool finishedRamp = false;
        bool canRecordFtp = false;
        DateTime rampStarted = DateTime.MaxValue;
        string result = "Přerušeno";
        string text = "";
        try
        {
            EnsureConnection();
            live.SetStatus(UiText.Get("Zahajuji jízdu…"));
            attemptedStart = true;
            await SendErgCommand([7]);
            token.ThrowIfCancellationRequested();
            for (int index = 0; index < plan.Length && !reachedLimit; index++)
            {
                EnsureConnection();
                var block = plan[index];
                await SendErgCommand(ErgPowerRange.TargetCommand(block.Watts));
                token.ThrowIfCancellationRequested();
                if (workout == null)
                {
                    workout = new RideSession(name, 0, null, trainerName: ConnectedTrainerName());
                    StartRidePeripheralSearch();
                    live.SetStatus(UiText.Get("Jízda zahájena."));
                }
                var interval = Stopwatch.StartNew();
                DateTime lastIntervalPower = DateTime.UtcNow;
                double intervalPowerSum = 0;
                int intervalPowerSamples = 0;
                var powerLane = new ErgPowerLaneSmoothing();
                if (rampTest != null && index == 1) rampStarted = DateTime.UtcNow;
                intervals.Add(new(block.Seconds, block.Watts, index == 0 ? 0 : workout.ElapsedSeconds, coveredMeters));
                PlayCountdownSound(true);
                int lastTickSecond = 0;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    EnsureConnection();
                    var now = DateTime.UtcNow;
                    double seconds = workout.ElapsedSeconds;
                    double? actual = now - powerReceived <= ErgTelemetryTimeout ? currentPower : null;
                    double? newPower = null;
                    if (actual is double measuredPower && powerReceived > lastIntervalPower)
                    {
                        newPower = measuredPower;
                        intervalPowerSum += measuredPower;
                        intervalPowerSamples++;
                        lastIntervalPower = powerReceived;
                    }
                    double? speed = now - lastData <= ErgTelemetryTimeout ? trainerSpeed : null;
                    double? cadence = ReadCadence(now, ErgTelemetryTimeout).Rpm;
                    if (rampTest?.ObservePedaling(now, powerReceived, currentPower, cadenceReceived, currentCadence) == true)
                    {
                        reachedLimit = true;
                        break;
                    }
                    if (LastErgPedalSignal(now, powerReceived, actual, cadenceReceived, currentCadence) is { } signal)
                        lastMoving = Math.Max(lastMoving, seconds - (now - signal).TotalSeconds);
                    if (seconds - lastMoving >= ErgTelemetryTimeout.TotalSeconds)
                    {
                        interval.Stop();
                        workout.Pause();
                        live.ShowPowerLane(block.Watts, null);
                        rampTest?.ClearCurrentEffort();
                        await WaitForErgResumeAsync(block.Watts);
                        lastMoving = lastSample = workout.ElapsedSeconds;
                        lastIntervalPower = DateTime.UtcNow;
                        powerLane = new ErgPowerLaneSmoothing();
                        workout.Resume();
                        interval.Start();
                        continue;
                    }
                    if (rampTest != null && powerReceived >= rampStarted && HasFreshRampTelemetry(now) && actual is double rampWatts)
                        rampTest.AddPower((powerReceived - rampStarted).TotalSeconds, rampWatts);

                    double elapsed = interval.Elapsed.TotalSeconds;
                    double left = Math.Max(0, block.Seconds - elapsed);
                    powerLane.Update(Math.Min(elapsed, block.Seconds), elapsed <= block.Seconds ? newPower : null);
                    live.ShowPowerLane(block.Watts, powerLane.SmoothedWatts);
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
                    double? average = intervalPowerSamples > 0 ? intervalPowerSum / intervalPowerSamples : null;
                    live.ShowProgress(index, plan, left, plannedElapsed, actual, average, cadence, CurrentHeartRate,
                        sramFrontGear, sramRearGear, sample);
                    if (workoutSnapshot == null && plannedElapsed >= snapshotAt)
                        workoutSnapshot = live.Dispatcher.InvokeAsync(() => CaptureWindowSnapshot(live),
                            System.Windows.Threading.DispatcherPriority.Background).Task;
                    if (left <= 0 && rampTest?.StopPending != true) break;
                    await Task.Delay(100, token);
                }
                priorBlocks += block.Seconds;
            }
            result = "Dokončeno";
            finishedRamp = rampTest != null && !reachedLimit;
            canRecordFtp = rampTest != null && (reachedLimit || HasFreshRampTelemetry(DateTime.UtcNow));
            text = UiText.Get(reachedLimit ? "Test FTP ukončen po zastavení šlapání."
                : rampTest == null ? "Trénink dokončen." : "Test FTP dokončen.");
            PlaySound(rideFinish);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            result = "Ukončeno";
            canRecordFtp = rampTest != null && HasFreshRampTelemetry(DateTime.UtcNow);
            text = UiText.Get("Jízda zastavena.");
        }
        catch (Exception ex)
        {
            text = UiText.Get("Jízda zastavena: ") + ex.Message;
        }
        finally
        {
            var record = workout?.Finish(coveredMeters, result, null);
            var measurement = canRecordFtp && rampTest?.EstimatedFtp is int estimate && estimate is >= 1 and <= 1000
                ? new FtpTestMeasurement(estimate, rampTest.BestMinuteWatts)
                : null;
            if (attemptedStart && TrainerIsConnected && ReferenceEquals(control, trainerControl))
            {
                try { await SendErgCommand([8, 1]); }
                catch (Exception ex) { text += " " + UiText.Get("Jízda zastavena, trenažér nepotvrdil zastavení: ") + ex.Message; }
            }
            if (record is { DurationSeconds: >= 1 })
            {
                var indoor = record with { IndoorWorkout = true, Intervals = intervals.ToArray(), Ftp = measurement, IsFtpTest = rampTest != null };
                pendingRide = indoor;
                pendingRideSnapshot = workoutSnapshot;
                try { text += " " + SaveRideToHistory(indoor); }
                catch (Exception)
                {
                    RetrySaveButton.Visibility = Visibility.Visible;
                    text += UiText.Get(" Jízdu se nepodařilo uložit. Použij tlačítko Uložit čekající jízdu.");
                }
            }
            live.StopRequested -= cancellation.Cancel;
            if (rampTest != null && !live.CloseAfterStop)
                text += " " + (measurement != null ? OfferFtpResult(live, measurement, finishedRamp) : UiText.Get("Test nemá dostatek spolehlivých dat pro odhad FTP."));
            Status.Text = text;
            live.Finish(text);
        }

        async Task WaitForErgResumeAsync(short targetWatts)
        {
            string message = UiText.Get("Trénink pozastaven. Chybí údaje o šlapání.");
            live.SetStatus(message);
            bool trainerPaused = false;
            try
            {
                await SendErgCommand([8, 2], token);
                trainerPaused = true;
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                message += " " + UiText.Get("Trenažér pauzu nepotvrdil.");
            }

            while (true)
            {
                await live.WaitForResumeAsync(message, token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    EnsureConnection();
                    if (trainerPaused)
                    {
                        await SendErgCommand([7], token);
                        trainerPaused = false;
                    }
                    await SendErgCommand(ErgPowerRange.TargetCommand(targetWatts), token);
                    token.ThrowIfCancellationRequested();
                    live.ResumeWorkout();
                    return;
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    message = UiText.Get("Trénink se nepodařilo obnovit.") + " " + ex.Message;
                }
            }
        }

        void EnsureConnection()
        {
            if (!TrainerIsConnected || !ReferenceEquals(control, trainerControl))
                throw new InvalidOperationException(UiText.Get("Trenažér není připojen."));
        }
    }

    internal static DateTime? LastErgPedalSignal(DateTime now, DateTime powerAt, double? power,
        DateTime cadenceAt, double? cadence)
    {
        bool freshPower = power > 0 && now - powerAt >= TimeSpan.Zero && now - powerAt <= ErgTelemetryTimeout;
        bool freshCadence = cadence > 0 && now - cadenceAt >= TimeSpan.Zero && now - cadenceAt <= ErgTelemetryTimeout;
        if (freshPower && (!freshCadence || powerAt >= cadenceAt)) return powerAt;
        return freshCadence ? cadenceAt : null;
    }

    bool HasFreshRampTelemetry(DateTime now) =>
        FtpRampTest.IsFresh(now, lastData) && FtpRampTest.IsFresh(now, powerReceived);

    string OfferFtpResult(ErgLiveWindow live, FtpTestMeasurement measurement, bool finishedRamp)
    {
        int estimate = measurement.EstimatedWatts;
        var settings = ErgPreferences.Load();
        string result = UiText.Format($"Odhad FTP: {estimate} W. Nejlepší minuta: {measurement.BestMinuteWatts:F0} W.");
        if (finishedRamp)
            result += " " + UiText.Get("Dokončil jsi poslední stupeň rampy. Pokud jsi mohl pokračovat, odhad FTP může být nízký.");
        string prompt = result + Environment.NewLine + UiText.Format($"Použít místo dosavadních {settings.Ftp} W?");
        if (MessageBox.Show(live, prompt, UiText.Get("Test FTP"), MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return result;
        try
        {
            (settings with { Ftp = estimate }).Save();
            ShowConfiguredFtp(estimate);
            return result + " " + UiText.Get("Nastavení uloženo.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return result + " " + UiText.Get("Nastavení ERG se nepodařilo uložit.");
        }
    }

    async Task SendErgCommand(byte[] bytes, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        await Command(bytes, timeout.Token);
    }
}
