using System.Windows;

namespace SuitoRide;

public partial class MainWindow
{
    async void InstallForAllUsers(object sender, RoutedEventArgs e) => await UseSharedInstallationAsync();

    async Task UseSharedInstallationAsync()
    {
        if (!SharedInstallButton.IsEnabled || installingUpdate || riding || starting || pendingRide != null) return;
        SharedInstallButton.IsEnabled = false;
        try
        {
            Status.Text = UiText.Get("Kontroluji aktualizace na GitHubu…");
            var installed = MachineUpdates.InstalledVersion;
            var update = await AppUpdates.FindAsync(installed ?? new Version(0, 0, 0));
            if (!IsLoaded || HasPendingRideWork || installingUpdate || riding || starting || pendingRide != null) return;
            if (update == null && installed == null)
                throw new InvalidOperationException(UiText.Get("Veřejný balíček pro společnou instalaci není dostupný."));

            if (update != null) AppUpdates.EnsureRuntime(update);
            string prompt = update == null
                ? UiText.Format($"Spustit společnou instalaci Suito Ride {installed}?")
                : UiText.Format($"Nainstalovat Suito Ride {update.Version} do Program Files pro všechny účty Windows? Windows požádá o oprávnění správce.");
            if (MessageBox.Show(this, prompt, "Suito Ride", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                Status.Text = "";
                return;
            }

            installingUpdate = true;
            StartButton.IsEnabled = DemoButton.IsEnabled = false;
            if (update != null) await MachineUpdates.StartAsync(update);
            else MachineUpdates.OpenInstalled();
            installingUpdate = false;
            Close();
        }
        catch (Exception ex)
        {
            Status.Text = UiText.Get("Instalaci pro všechny uživatele se nepodařilo spustit.") + " " + ex.Message;
        }
        finally
        {
            if (installingUpdate) StartButton.IsEnabled = DemoButton.IsEnabled = true;
            installingUpdate = false;
            SharedInstallButton.IsEnabled = true;
        }
    }
}
