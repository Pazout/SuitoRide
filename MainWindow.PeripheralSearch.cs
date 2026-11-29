namespace SuitoRide;

public partial class MainWindow
{
    static readonly TimeSpan PeripheralSearchAfterRideStart = TimeSpan.FromMinutes(5);
    CancellationTokenSource peripheralDiscovery = new();

    void StartRidePeripheralSearch()
    {
        if (peripheralDiscovery.IsCancellationRequested)
        {
            peripheralDiscovery.Dispose();
            peripheralDiscovery = new CancellationTokenSource();
            discoveryRestartRequested = sramGearRead != null && !sramGearRejected;
        }

        peripheralDiscovery.CancelAfter(PeripheralSearchAfterRideStart);
        StartHeartRateRestore();
        ResumeSramMonitoring();
    }

    void StopPeripheralSearch()
    {
        peripheralDiscovery.Cancel();
        peripheralDiscovery.Dispose();
    }
}
