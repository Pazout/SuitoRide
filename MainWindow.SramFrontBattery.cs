using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace SuitoRide;

public partial class MainWindow
{
    readonly DispatcherTimer sramFrontBatteryTimer = new() { Interval = SramBatteryInterval };
    BluetoothDeviceChoice? sramFrontSelection;
    CancellationTokenSource? sramFrontRead;
    int? sramFrontBatteryPercent;
    string SramFrontSelectionPath => Path.Combine(SramBondDirectory, "last-sram-front.json");

    void InitializeSramFrontBattery()
    {
        try { sramFrontSelection = BluetoothDeviceConnection.Load(SramFrontSelectionPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        sramFrontBatteryTimer.Tick += async (_, _) =>
        {
            if (sramFrontRead != null || sramFrontSelection is not { } selected) return;
            if (sramFrontBatteryPercent == null && peripheralDiscovery.IsCancellationRequested)
            {
                sramFrontBatteryTimer.Stop();
                return;
            }
            await ReadSramFrontBatteryAsync(selected, null);
        };
        RenderSramDisplay();
    }

    void ResumeSramFrontBattery()
    {
        if (sramFrontSelection is not { } selected ||
            (sramFrontBatteryPercent == null && peripheralDiscovery.IsCancellationRequested)) return;
        sramFrontBatteryTimer.Interval = sramFrontBatteryPercent.HasValue ? SramBatteryInterval : SramRetryInterval;
        sramFrontBatteryTimer.Start();
        if (sramFrontRead == null && sramFrontBatteryPercent == null)
            _ = ReadSramFrontBatteryAsync(selected, null);
    }

    void OpenSramFrontBattery()
    {
        var front = new BluetoothDeviceWindow("Přesmykač", "Vyhledat SRAM AXS",
            "Probuď přesmykač tlačítkem AXS a vyber jeho Bluetooth zařízení.",
            "Zařízení SRAM AXS nebylo nalezeno.", "Probuď přesmykač tlačítkem AXS a vyber jeho Bluetooth zařízení.",
            "Vyhledávání SRAM AXS selhalo.", "Čtu baterii SRAM AXS…",
            selected: sramFrontSelection, namePrefix: "SRAM ") { Owner = (Window?)sramDialog ?? this };
        string? status = sramFrontSelection == null ? null : $"{UiText.Get("Přesmykač")} · {BatteryLabel(sramFrontBatteryPercent)}";
        front.UpdateConnection(sramFrontSelection != null, status);
        front.ConnectRequested += async selected =>
        {
            if (IsSameSramDevice(selected, sramSelection))
            {
                front.UpdateConnection(sramFrontSelection != null, UiText.Get("Toto zařízení už je přiřazené druhému měniči."));
                return;
            }
            await ReadSramFrontBatteryAsync(selected, front);
        };
        front.DisconnectRequested += () =>
        {
            StopSramFrontBattery();
            try
            {
                File.Delete(SramFrontSelectionPath);
                sramFrontSelection = null;
                sramFrontBatteryPercent = null;
                RenderSramDisplay();
                front.UpdateConnection(false, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                front.UpdateConnection(true, UiText.Get("Volbu zařízení se nepodařilo uložit."));
            }
        };
        try { front.ShowDialog(); }
        finally { StopSramFrontBattery(); }
    }

    async Task ReadSramFrontBatteryAsync(BluetoothDeviceChoice selected, BluetoothDeviceWindow? dialog)
    {
        bool discover = dialog == null && sramFrontBatteryPercent == null;
        using var attempt = discover
            ? CancellationTokenSource.CreateLinkedTokenSource(peripheralDiscovery.Token)
            : new CancellationTokenSource();
        attempt.CancelAfter(TimeSpan.FromSeconds(30));
        sramFrontRead = attempt;
        try
        {
            var (battery, device) = await SramBattery.ReadAsync(selected, discover, attempt.Token);
            if (!ReferenceEquals(sramFrontRead, attempt)) return;
            if (IsSameSramDevice(device, sramSelection))
            {
                dialog?.UpdateConnection(sramFrontSelection != null, UiText.Get("Toto zařízení už je přiřazené druhému měniči."));
                return;
            }
            string status = $"{UiText.Get("Přesmykač")} · {BatteryLabel(battery)}";
            if (dialog != null)
            {
                try { BluetoothDeviceConnection.Save(SramFrontSelectionPath, device); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    status += " " + UiText.Get("Volbu zařízení se nepodařilo uložit.");
                }
            }
            sramFrontSelection = device;
            sramFrontBatteryPercent = battery;
            dialog?.UpdateConnection(true, status);
        }
        catch (Exception)
        {
            if (!ReferenceEquals(sramFrontRead, attempt)) return;
            if (dialog == null || IsSameSramDevice(selected, sramFrontSelection)) sramFrontBatteryPercent = null;
            dialog?.UpdateConnection(sramFrontSelection != null, UiText.Get("Baterie přesmykače není dostupná. Probuď ho tlačítkem AXS."));
        }
        finally
        {
            if (ReferenceEquals(sramFrontRead, attempt))
            {
                sramFrontRead = null;
                sramFrontBatteryTimer.Interval = sramFrontBatteryPercent.HasValue ? SramBatteryInterval : SramRetryInterval;
                RenderSramDisplay();
            }
        }
    }

    internal static bool IsSameSramDevice(BluetoothDeviceChoice device, BluetoothDeviceChoice? other) =>
        other != null && (device.Address == other.Address ||
            (device.DeviceId != null && string.Equals(device.DeviceId, other.DeviceId, StringComparison.OrdinalIgnoreCase)));

    void StopSramFrontBattery()
    {
        sramFrontBatteryTimer.Stop();
        var attempt = sramFrontRead;
        sramFrontRead = null;
        attempt?.Cancel();
    }
}
