using System.Configuration;
using System.Data;
using System.Windows;

namespace SuitoRide;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var version = typeof(App).Assembly.GetName().Version!;
        if (MachineUpdates.TryOpenInstalledFromLegacyCopy(version))
        {
            Shutdown();
            return;
        }

        MainWindow = new MainWindow();
        MainWindow.Show();
    }
}
