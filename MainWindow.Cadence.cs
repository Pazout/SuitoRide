using System.IO;
using System.Text.Json;
using System.Windows;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace SuitoRide;

public partial class MainWindow
{
    static readonly Guid CadenceServiceId = new("00001816-0000-1000-8000-00805f9b34fb");
    static readonly Guid CounterMeasurementId = new("00002a5b-0000-1000-8000-00805f9b34fb");
    CadenceDrivetrain cadenceDrivetrain = CadenceDrivetrain.Default;
    readonly WheelCounter wheelCounter = new();
    GattDeviceService? counterService;
    GattCharacteristic? counterMeasurement;
    CancellationTokenSource? counterConnection;
    DateTime sramGearReceived;
    string CadenceDrivetrainPath => Path.Combine(Path.GetDirectoryName(settingsFile)!, "cadence-drivetrain.json");

    void RestoreCadenceDrivetrain()
    {
        try
        {
            if (File.Exists(CadenceDrivetrainPath) &&
                JsonSerializer.Deserialize<CadenceDrivetrain>(File.ReadAllText(CadenceDrivetrainPath)) is { IsValid: true } saved)
                cadenceDrivetrain = saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    void OpenCadenceDrivetrain(Window owner)
    {
        var dialog = new CadenceDrivetrainWindow(cadenceDrivetrain, CadenceCounterStatus) { Owner = owner };
        if (dialog.ShowDialog() != true) return;
        try { ApplyCadenceDrivetrain(dialog.Settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, ex.Message, UiText.Get("Výpočet kadence"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void ApplyCadenceDrivetrain(CadenceDrivetrain settings)
    {
        string path = CadenceDrivetrainPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings));
        cadenceDrivetrain = settings;
        StopCadenceCounter();
        if (TrainerIsConnected && device is { } trainer) _ = StartCadenceCounterAsync(trainer);
        ShowCadence(DateTime.UtcNow);
    }

    async Task StartCadenceCounterAsync(BluetoothLEDevice trainer)
    {
        if (!cadenceDrivetrain.Enabled || counterConnection != null || counterMeasurement != null) return;
        using var attempt = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        counterConnection = attempt;
        GattDeviceService? found = null;
        try
        {
            var services = await trainer.GetGattServicesForUuidAsync(CadenceServiceId, BluetoothCacheMode.Uncached).AsTask(attempt.Token);
            found = services.Services.FirstOrDefault();
            foreach (var extra in services.Services.Skip(1)) extra.Dispose();
            if (services.Status != GattCommunicationStatus.Success || found == null) return;
            var characteristics = await found.GetCharacteristicsForUuidAsync(CounterMeasurementId).AsTask(attempt.Token);
            var measurement = characteristics.Characteristics.FirstOrDefault(c => c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify));
            if (characteristics.Status != GattCommunicationStatus.Success || measurement == null) return;
            if (await measurement.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(attempt.Token) != GattCommunicationStatus.Success)
                return;
            attempt.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(counterConnection, attempt) || !ReferenceEquals(device, trainer)) return;

            counterService = found;
            found = null;
            counterMeasurement = measurement;
            measurement.ValueChanged += WheelCounterChanged;
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Runtime.InteropServices.COMException or
                                          InvalidOperationException or UnauthorizedAccessException)
        {
            // The optional CSC service can fail independently of the FTMS connection.
        }
        finally
        {
            found?.Dispose();
            if (ReferenceEquals(counterConnection, attempt))
            {
                counterConnection = null;
                if (IsLoaded) ShowCadence(DateTime.UtcNow);
            }
        }
    }

    void StopCadenceCounter()
    {
        var attempt = counterConnection;
        counterConnection = null;
        attempt?.Cancel();
        if (counterMeasurement != null) counterMeasurement.ValueChanged -= WheelCounterChanged;
        counterMeasurement = null;
        counterService?.Dispose();
        counterService = null;
        wheelCounter.Reset();
    }

    void WheelCounterChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        var received = DateTime.UtcNow;
        if (args.CharacteristicValue.Length < 7) return;
        using var reader = DataReader.FromBuffer(args.CharacteristicValue);
        var packet = new byte[7];
        reader.ReadBytes(packet);
        if (WheelCounter.Read(packet, received) is not { } sample) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(sender, counterMeasurement)) return;
            wheelCounter.Update(sample);
            ShowCadence(DateTime.UtcNow);
        });
    }

    (double? Rpm, bool Calculated) ReadCadence(DateTime now, TimeSpan freshness)
    {
        // Make sure the drivetrain is under load. The trainer can keep spinning after the rider stops.
        if (cadenceDrivetrain.Enabled && (!riding || !demo) &&
            now - powerReceived <= TimeSpan.FromSeconds(2) && currentPower > 0 &&
            now - sramGearReceived <= WheelCounter.Freshness &&
            wheelCounter.RpmAt(now, WheelCounter.Freshness) is double counter &&
            cadenceDrivetrain.Cadence(counter, sramFrontGear, sramRearGear) is double rpm)
            return (rpm, true);

        return (now - cadenceReceived <= freshness ? currentCadence : null, false);
    }

    string CadenceCounterStatus() =>
        wheelCounter.RpmAt(DateTime.UtcNow, WheelCounter.Freshness) is double count
            ? UiText.Format($"Čítač Suito: {count:F0} impulzů/min")
            : cadenceDrivetrain.Enabled && counterMeasurement == null && counterConnection == null
                ? UiText.Get("Čítač otáček není dostupný. Kadence se přebírá z trenažéru.")
                : UiText.Get("Čekám na údaje z čítače.");

    void ShowCadence(DateTime now)
    {
        var reading = ReadCadence(now, TimeSpan.FromSeconds(5));
        Cadence.Text = reading.Rpm is double rpm ? UiText.Format($"{rpm:F0} ot/min") : UiText.Get("— ot/min");
        Cadence.ToolTip = reading.Calculated ? UiText.Get("Kadence z čítače Suito a převodu SRAM.") :
            cadenceDrivetrain.Enabled && counterMeasurement == null ? UiText.Get("Čítač otáček není dostupný. Kadence se přebírá z trenažéru.") :
            UiText.Get("Kadence se přebírá z trenažéru.");
    }
}
