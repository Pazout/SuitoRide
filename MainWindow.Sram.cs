using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;

namespace SuitoRide;

public partial class MainWindow
{
    static readonly TimeSpan SramRetryInterval = TimeSpan.FromSeconds(4);
    static readonly TimeSpan SramBatteryInterval = TimeSpan.FromMinutes(1);
    readonly DispatcherTimer sramBatteryTimer = new() { Interval = SramBatteryInterval };
    bool sramRestoreSuperseded;
    bool sramManuallySelected;
    bool CanDiscoverSram => !peripheralDiscovery.IsCancellationRequested &&
        (!sramRestoreSuperseded || sramManuallySelected);
    BluetoothDeviceChoice? sramSelection;
    BluetoothDeviceWindow? sramDialog;
    SramStatusWindow? sramStatusWindow;
    bool sramConfiguring;
    CancellationTokenSource? sramRead;
    string? sramStatus;
    string? lastSramDisplayText;
    string SramSelectionPath => Path.Combine(Path.GetDirectoryName(settingsFile)!, "last-sram.json");


    string SramBondDirectory => Path.GetDirectoryName(SramSelectionPath)!;
    CancellationTokenSource? sramGearRead;
    Task? sramGearTask;
    bool discoveryRestartRequested;
    int? sramFrontGear, sramRearGear;
    bool sramGearPaired;
    bool sramGearRejected;
    int? sramBatteryPercent;

    async Task PairSramAsync(BluetoothDeviceChoice selected, BluetoothDeviceWindow dialog)
    {
        if (sramRead != null) return;
        using var attempt = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        sramRead = attempt;
        byte[]? key = null;
        dialog.UpdateConnection(sramSelection != null, UiText.Get("Připojuji se k SRAM AXS…"), isConnecting: true);
        try
        {
            if (sramGearTask != null) await sramGearTask;
            key = await SramGear.PairAsync(selected, () => !attempt.IsCancellationRequested &&
                MessageBox.Show(dialog, UiText.Get("Podrž tlačítko AXS do pomalého blikání LED a potvrď. Mobilní aplikace SRAM AXS může potom požádat o nové připojení."),
                    "SRAM AXS", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK,
                attempt.Token);
            attempt.Token.ThrowIfCancellationRequested();
            SramBondStore.Save(SramBondDirectory, selected.Name, key);
            BluetoothDeviceConnection.Save(SramSelectionPath, selected);
            if (!Equals(sramSelection, selected)) sramBatteryPercent = null;
            sramSelection = selected;
            sramManuallySelected = true;
            sramGearPaired = true;
            sramGearRejected = false;
            sramStatus = UiText.Get("Převod SRAM AXS spárován.");
        }
        catch (OperationCanceledException) when (!attempt.IsCancellationRequested) { }
        catch (Exception)
        {
            if (ReferenceEquals(sramRead, attempt))
                sramStatus = UiText.Get("Převod SRAM AXS se nepodařilo spárovat.");
        }
        finally
        {
            if (key != null) CryptographicOperations.ZeroMemory(key);
            if (ReferenceEquals(sramRead, attempt))
            {
                sramRead = null;
                RenderSramDisplay();
                dialog.UpdateConnection(sramSelection != null, sramStatus);
            }
        }
    }

    void StartSramGear(bool connectOnce = false)
    {
        if (sramGearRead != null || sramSelection is not { } selected || (!connectOnce && !CanDiscoverSram)) return;
        var lifetime = new CancellationTokenSource();
        sramGearRead = lifetime;
        sramGearTask = TrackSramGearAsync(selected, lifetime, connectOnce);
    }

    async Task TrackSramGearAsync(BluetoothDeviceChoice selected, CancellationTokenSource lifetime, bool connectOnce)
    {
        var token = lifetime.Token;
        byte[]? key = null;
        try
        {
            sramGearRejected = false;
            try { key = SramBondStore.Load(SramBondDirectory, selected.Name); }
            catch (CryptographicException) { sramGearRejected = true; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            sramGearPaired = key != null || sramGearRejected;
            RenderSramDisplay();


            while (!token.IsCancellationRequested && (connectOnce || CanDiscoverSram))
            {
                var discovery = connectOnce ? CancellationToken.None : peripheralDiscovery.Token;
                connectOnce = false;
                try
                {
                    await SramGear.ObserveAsync(selected, key, gear =>
                    {
                        if (!ReferenceEquals(sramGearRead, lifetime)) return;
                        if (gear.Front.HasValue || gear.Rear.HasValue)
                        {
                            sramGearPaired = true;
                            sramGearRejected = false;
                        }
                        if (sramFrontGear != gear.Front || sramRearGear != gear.Rear)
                            wheelCounter.Reset();
                        sramGearReceived = DateTime.UtcNow;
                        sramFrontGear = gear.Front;
                        sramRearGear = gear.Rear;
                        RenderSramDisplay();
                    }, discovery, token);
                    return;
                }
                catch (CryptographicException)
                {
                    if (ReferenceEquals(sramGearRead, lifetime))
                    {
                        sramFrontGear = sramRearGear = null;
                        sramGearRejected = true;
                        RenderSramDisplay();
                    }
                    return;
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    if (!ReferenceEquals(sramGearRead, lifetime)) return;
                    sramFrontGear = sramRearGear = null;
                    RenderSramDisplay();
                    if (CanDiscoverSram) await Task.Delay(SramRetryInterval, token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (ReferenceEquals(sramGearRead, lifetime))
            {
                sramGearPaired = true;
                sramGearRejected = true;
                RenderSramDisplay();
            }
        }
        finally
        {
            if (key != null) CryptographicOperations.ZeroMemory(key);
            if (ReferenceEquals(sramGearRead, lifetime))
            {
                sramGearRead = null;
                RenderSramDisplay();
                if (peripheralDiscovery.IsCancellationRequested == false && !sramConfiguring &&
                    discoveryRestartRequested && CanDiscoverSram && !sramGearRejected)
                {
                    discoveryRestartRequested = false;
                    _ = Dispatcher.BeginInvoke(() => StartSramGear());
                }
            }
            lifetime.Dispose();
        }
    }

    void StopSramGear()
    {
        var lifetime = sramGearRead;
        sramGearRead = null;
        discoveryRestartRequested = false;
        lifetime?.Cancel();
        sramFrontGear = sramRearGear = null;
        RenderSramDisplay();
    }

    void InitializeSram()
    {
        try { sramSelection = BluetoothDeviceConnection.Load(SramSelectionPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        InitializeSramAuxBatteries();
        sramBatteryTimer.Tick += async (_, _) =>
        {
            if (sramRead != null || sramSelection is not { } selected) return;
            if (sramBatteryPercent == null && !CanDiscoverSram)
            {
                sramBatteryTimer.Stop();
                RenderSramDisplay();
                return;
            }
            await RefreshSramBatteryAsync(selected, remember: false);
        };
        ResumeSramMonitoring();
    }

    void ResumeSramMonitoring(bool connectOnce = false)
    {
        if (sramConfiguring) return;
        ResumeSramAuxBatteries();
        if (sramSelection is not { } selected ||
            (sramRestoreSuperseded && !sramManuallySelected)) return;

        if (sramBatteryPercent != null || CanDiscoverSram)
        {
            sramBatteryTimer.Interval = sramBatteryPercent.HasValue ? SramBatteryInterval : SramRetryInterval;
            sramBatteryTimer.Start();
            if (sramBatteryPercent == null && sramRead == null)
                _ = RefreshSramBatteryAsync(selected, remember: false);
        }
        StartSramGear(connectOnce);
    }

    void SupersedeSramRestore(BluetoothDeviceChoice? selected = null)
    {
        sramRestoreSuperseded = true;
        sramManuallySelected = selected != null && Equals(selected, sramSelection);
    }

    void OpenSram(object sender, RoutedEventArgs e)
    {
        var window = new SramStatusWindow([
            ("Přehazovačka", () => ConfigureSram(OpenSramRear)),
            (sramFront.Label, () => ConfigureSram(() => OpenSramAuxBattery(sramFront))),
            (sramLeft.Label, () => ConfigureSram(() => OpenSramAuxBattery(sramLeft))),
            (sramRight.Label, () => ConfigureSram(() => OpenSramAuxBattery(sramRight)))
        ]) { Owner = this };
        sramStatusWindow = window;
        try
        {
            RenderSramDisplay();
            window.ShowDialog();
        }
        finally { sramStatusWindow = null; }
    }

    void ConfigureSram(Action configure)
    {
        sramConfiguring = true;
        StopSramGear();
        StopSramAuxBatteries();
        StopSramRead();
        try { configure(); }
        finally
        {
            sramConfiguring = false;
            if (IsLoaded) ResumeSramMonitoring(connectOnce: sramManuallySelected);
        }
    }

    void OpenSramRear()
    {
        var dialog = new BluetoothDeviceWindow("SRAM AXS", "Vyhledat SRAM AXS",
            "Vyhledávám SRAM AXS… Probuď přehazovačku.",
            "Zařízení SRAM AXS nebylo nalezeno.", "Vyber přehazovačku SRAM ze seznamu.",
            "Vyhledávání SRAM AXS selhalo.", "Čtu baterii SRAM AXS…",
            selected: sramSelection, namePrefix: "SRAM ", pairLabel: "Spárovat převod",
            includeDevice: device => !SramDeviceAssignedElsewhere(device)) { Owner = sramStatusWindow };
        sramDialog = dialog;
        dialog.UpdateConnection(sramSelection != null, sramStatus);
        dialog.ManualScanRequested += () => SupersedeSramRestore();
        dialog.ConnectRequested += async selected =>
        {
            if (SramDeviceAssignedElsewhere(selected))
            {
                dialog.UpdateConnection(sramSelection != null, UiText.Get("Toto zařízení už je přiřazené jiné součásti SRAM."));
                return;
            }
            SupersedeSramRestore(selected);
            await RefreshSramBatteryAsync(selected, remember: true);
        };
        dialog.PairRequested += async selected =>
        {
            if (SramDeviceAssignedElsewhere(selected))
            {
                dialog.UpdateConnection(sramSelection != null, UiText.Get("Toto zařízení už je přiřazené jiné součásti SRAM."));
                return;
            }
            SupersedeSramRestore(selected);
            await PairSramAsync(selected, dialog);
        };
        dialog.DisconnectRequested += () =>
        {
            SupersedeSramRestore();
            StopSramRead();
            sramSelection = null;
            sramStatus = null;
            sramGearPaired = sramGearRejected = false;
            UpdateSramDisplay(null);
        };
        try { dialog.ShowDialog(); }
        finally
        {
            sramDialog = null;
            if (sramRead != null) StopSramRead();
        }
    }

    async Task RefreshSramBatteryAsync(BluetoothDeviceChoice selected, bool remember)
    {
        bool discover = !remember && sramBatteryPercent == null;
        using var attempt = discover
            ? CancellationTokenSource.CreateLinkedTokenSource(peripheralDiscovery.Token)
            : new CancellationTokenSource();
        attempt.CancelAfter(TimeSpan.FromSeconds(15));
        sramRead = attempt;
        try
        {
            var (battery, device) = await SramBattery.ReadAsync(selected, discover, attempt.Token);
            if (!ReferenceEquals(sramRead, attempt)) return;
            sramSelection = device;
            sramStatus = UiText.Format($"Baterie SRAM AXS: {battery} %");
            if (remember)
            {
                sramManuallySelected = true;
                sramGearPaired = sramGearRejected = false;
                try { BluetoothDeviceConnection.Save(SramSelectionPath, device); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    sramStatus += " " + UiText.Get("Volbu zařízení se nepodařilo uložit.");
                }
            }
            UpdateSramDisplay(battery);
        }
        catch (Exception)
        {
            if (!ReferenceEquals(sramRead, attempt)) return;
            sramStatus = UiText.Get("Baterie SRAM AXS není dostupná. Probuď přehazovačku.");
            // A failed selection must not keep showing an old value as current.
            UpdateSramDisplay(null);
        }
        finally
        {
            if (ReferenceEquals(sramRead, attempt))
            {
                sramRead = null;
                sramBatteryTimer.Interval = sramBatteryPercent.HasValue ? SramBatteryInterval : SramRetryInterval;
                RenderSramDisplay();
            }
        }
    }

    void UpdateSramDisplay(int? battery)
    {
        sramBatteryPercent = battery;
        RenderSramDisplay();
        sramDialog?.UpdateConnection(sramSelection != null, sramStatus);
    }

    void RenderSramDisplay()
    {
        string text = $"SRAM · {UiText.Get("Přehazovačka")} {BatteryLabel(sramBatteryPercent)} · {UiText.Get("Přesmykač")} {BatteryLabel(sramFront.Percent)}";
        string rearLabel = sramRearGear is int gear ? UiText.Format($"Zadní převod {gear}") : UiText.Get("Zadní převod —");
        string? gearDetails = null;
        int chainringIndex = -1;
        if (sramFrontGear is int chainring)
        {
            string ratio = $"{chainring}/{sramRearGear?.ToString() ?? "—"}";
            text += " · ";
            string gearLabel = UiText.Format($"Převod {ratio}");
            int ratioIndex = gearLabel.IndexOf(ratio, StringComparison.Ordinal);
            if (ratioIndex >= 0) chainringIndex = text.Length + ratioIndex;
            text += gearLabel;
            gearDetails = UiText.Format($"Přední převodník {chainring}") + " · " + rearLabel;
        }
        else if (sramGearPaired)
        {
            text += " · " + rearLabel;
        }
        if (sramBatteryPercent == null && sramFront.Percent == null && sramFrontGear == null && sramRearGear == null && !sramConfiguring &&
            sramSelection != null && CanDiscoverSram && !sramGearRejected)
            text += " · " + UiText.Get("Hledám SRAM AXS…");
        if (lastSramDisplayText != text)
        {
            lastSramDisplayText = text;
            if (chainringIndex < 0)
                SramBatteryStatus.Text = text;
            else
            {
                var inlines = SramBatteryStatus.Inlines;
                inlines.Clear();
                inlines.Add(new Run(text[..chainringIndex]));
                inlines.Add(new Run(text.Substring(chainringIndex, 1))
                {
                    FontSize = SramBatteryStatus.FontSize + 4,
                    FontWeight = FontWeights.Bold
                });
                inlines.Add(new Run(text[(chainringIndex + 1)..]));
            }
        }
        SramBatteryStatus.Visibility = sramSelection == null && sramFront.Selection == null ? Visibility.Collapsed : Visibility.Visible;
        SramBatteryStatus.ToolTip = SramButton.ToolTip = gearDetails ?? (sramGearRejected
            ? UiText.Get("Převod SRAM AXS vyžaduje nové spárování.")
            : sramGearPaired && sramFrontGear == null && sramRearGear == null ? UiText.Get("Čekám na ověřenou změnu převodu SRAM AXS.") : sramStatus);

        if (sramStatusWindow is { } window)
        {
            window.UpdateComponent(0, sramSelection?.Name, sramBatteryPercent);
            window.UpdateComponent(1, sramFront.Selection?.Name, sramFront.Percent);
            window.UpdateComponent(2, sramLeft.Selection?.Name, sramLeft.Percent);
            window.UpdateComponent(3, sramRight.Selection?.Name, sramRight.Percent);
            window.UpdateGears(sramFrontGear, sramRearGear, SramBatteryStatus.ToolTip);
        }
    }

    static string BatteryLabel(int? percent) => percent is int value ? $"{value} %" : "—";

    void StopSramRead()
    {
        sramBatteryTimer.Stop();
        var attempt = sramRead;
        sramRead = null;
        attempt?.Cancel();
    }
}
