using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace SuitoRide;

public partial class MainWindow
{
    sealed class SramAuxBattery(string label, string wakeHint, string settingsFileName)
    {
        public string Label { get; } = label;
        public string WakeHint { get; } = wakeHint;
        public string SettingsFileName { get; } = settingsFileName;
        public DispatcherTimer Timer { get; } = new() { Interval = SramBatteryInterval };
        public BluetoothDeviceChoice? Selection { get; set; }
        public CancellationTokenSource? Read { get; set; }
        public int? Percent { get; set; }
    }

    readonly SramAuxBattery sramFront = new("Přesmykač",
        "Probuď přesmykač tlačítkem AXS a vyber jeho Bluetooth zařízení.", "last-sram-front.json");
    readonly SramAuxBattery sramLeft = new("Levá páka",
        "Probuď pouze levou páku tlačítkem AXS a vyber její Bluetooth zařízení.", "last-sram-left.json");
    readonly SramAuxBattery sramRight = new("Pravá páka",
        "Probuď pouze pravou páku tlačítkem AXS a vyber její Bluetooth zařízení.", "last-sram-right.json");

    IEnumerable<SramAuxBattery> SramAuxBatteries => [sramFront, sramLeft, sramRight];

    string SramBatterySelectionPath(SramAuxBattery battery) => Path.Combine(SramBondDirectory, battery.SettingsFileName);

    void InitializeSramAuxBatteries()
    {
        foreach (var battery in SramAuxBatteries)
        {
            try { battery.Selection = BluetoothDeviceConnection.Load(SramBatterySelectionPath(battery)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            battery.Timer.Tick += async (_, _) =>
            {
                if (battery.Read != null || battery.Selection is not { } selected) return;
                if (battery.Percent == null && peripheralDiscovery.IsCancellationRequested)
                {
                    battery.Timer.Stop();
                    return;
                }
                await ReadSramAuxBatteryAsync(battery, selected, null);
            };
        }
        RenderSramDisplay();
    }

    void ResumeSramAuxBatteries()
    {
        foreach (var battery in SramAuxBatteries)
        {
            if (battery.Selection is not { } selected ||
                (battery.Percent == null && peripheralDiscovery.IsCancellationRequested)) continue;
            battery.Timer.Interval = battery.Percent.HasValue ? SramBatteryInterval : SramRetryInterval;
            battery.Timer.Start();
            if (battery.Read == null && battery.Percent == null)
                _ = ReadSramAuxBatteryAsync(battery, selected, null);
        }
    }

    void OpenSramAuxBattery(SramAuxBattery battery)
    {
        var dialog = new BluetoothDeviceWindow(battery.Label, "Vyhledat SRAM AXS",
            battery.WakeHint, "Zařízení SRAM AXS nebylo nalezeno.", battery.WakeHint,
            "Vyhledávání SRAM AXS selhalo.", "Čtu baterii SRAM AXS…",
            selected: battery.Selection, namePrefix: "SRAM ",
            includeDevice: device => !SramDeviceAssignedElsewhere(device, battery),
            scanDuration: battery == sramFront ? null : TimeSpan.FromSeconds(30)) { Owner = (Window?)sramDialog ?? this };
        dialog.UpdateConnection(battery.Selection != null, battery.Selection == null ? null : SramAuxBatteryLabel(battery));
        dialog.ConnectRequested += async selected =>
        {
            if (SramDeviceAssignedElsewhere(selected, battery))
            {
                dialog.UpdateConnection(battery.Selection != null, UiText.Get("Toto zařízení už je přiřazené jiné součásti SRAM."));
                return;
            }
            await ReadSramAuxBatteryAsync(battery, selected, dialog);
        };
        dialog.DisconnectRequested += () =>
        {
            StopSramAuxBattery(battery);
            try
            {
                File.Delete(SramBatterySelectionPath(battery));
                battery.Selection = null;
                battery.Percent = null;
                RenderSramDisplay();
                dialog.UpdateConnection(false, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                dialog.UpdateConnection(true, UiText.Get("Volbu zařízení se nepodařilo uložit."));
            }
        };
        try { dialog.ShowDialog(); }
        finally { StopSramAuxBattery(battery); }
    }

    async Task ReadSramAuxBatteryAsync(SramAuxBattery battery, BluetoothDeviceChoice selected, BluetoothDeviceWindow? dialog)
    {
        bool discover = dialog == null && battery.Percent == null;
        using var attempt = discover
            ? CancellationTokenSource.CreateLinkedTokenSource(peripheralDiscovery.Token)
            : new CancellationTokenSource();
        attempt.CancelAfter(TimeSpan.FromSeconds(30));
        battery.Read = attempt;
        try
        {
            var (percent, device) = dialog != null && battery != sramFront
                ? await ReadSelectedShifterAsync(battery, selected, dialog, attempt.Token)
                : await SramBattery.ReadAsync(selected, discover, attempt.Token);
            if (!ReferenceEquals(battery.Read, attempt)) return;
            if (SramDeviceAssignedElsewhere(device, battery))
            {
                dialog?.UpdateConnection(battery.Selection != null, UiText.Get("Toto zařízení už je přiřazené jiné součásti SRAM."));
                return;
            }
            string? saveError = null;
            if (dialog != null)
            {
                try { BluetoothDeviceConnection.Save(SramBatterySelectionPath(battery), device); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    saveError = UiText.Get("Volbu zařízení se nepodařilo uložit.");
                }
            }
            battery.Selection = device;
            battery.Percent = percent;
            string status = SramAuxBatteryLabel(battery);
            dialog?.UpdateConnection(true, saveError == null ? status : status + " " + saveError);
        }
        catch (Exception)
        {
            if (!ReferenceEquals(battery.Read, attempt)) return;
            if (dialog == null || IsSameSramDevice(selected, battery.Selection)) battery.Percent = null;
            dialog?.UpdateConnection(battery.Selection != null, UiText.Get(battery.WakeHint));
        }
        finally
        {
            if (ReferenceEquals(battery.Read, attempt))
            {
                battery.Read = null;
                battery.Timer.Interval = battery.Percent.HasValue ? SramBatteryInterval : SramRetryInterval;
                RenderSramDisplay();
            }
        }
    }

    static async Task<(int Battery, BluetoothDeviceChoice Device)> ReadSelectedShifterAsync(
        SramAuxBattery battery, BluetoothDeviceChoice selected, BluetoothDeviceWindow dialog, CancellationToken token)
    {
        using var direct = CancellationTokenSource.CreateLinkedTokenSource(token);
        direct.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            return await SramBattery.ReadAsync(selected, discover: false, direct.Token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is OperationCanceledException or IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            dialog.UpdateConnection(battery.Selection != null, UiText.Get(battery.WakeHint), isConnecting: true);
            return await SramBattery.ReadAsync(selected, discover: true, token);
        }
    }

    bool SramDeviceAssignedElsewhere(BluetoothDeviceChoice device, SramAuxBattery? target = null) =>
        (target != null && IsSameSramDevice(device, sramSelection)) ||
        SramAuxBatteries.Any(battery => battery != target && IsSameSramDevice(device, battery.Selection));

    internal static bool IsSameSramDevice(BluetoothDeviceChoice device, BluetoothDeviceChoice? other) =>
        other != null && (device.Address == other.Address ||
            (device.Name.StartsWith("SRAM ", StringComparison.OrdinalIgnoreCase) && !device.Name.Contains('·') &&
                string.Equals(device.Name, other.Name, StringComparison.OrdinalIgnoreCase)) ||
            (device.DeviceId != null && string.Equals(device.DeviceId, other.DeviceId, StringComparison.OrdinalIgnoreCase)));

    static string SramAuxBatteryLabel(SramAuxBattery battery) =>
        $"{UiText.Get(battery.Label)} {BatteryLabel(battery.Percent)}";

    void StopSramAuxBatteries()
    {
        foreach (var battery in SramAuxBatteries) StopSramAuxBattery(battery);
    }

    static void StopSramAuxBattery(SramAuxBattery battery)
    {
        battery.Timer.Stop();
        var attempt = battery.Read;
        battery.Read = null;
        attempt?.Cancel();
    }
}
