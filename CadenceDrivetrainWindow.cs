using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SuitoRide;

internal sealed class CadenceDrivetrainWindow : SuitoDialog
{
    public CadenceDrivetrain Settings { get; private set; }

    public CadenceDrivetrainWindow(CadenceDrivetrain current, Func<string> counterStatus)
    {
        Settings = current;
        Title = UiText.Get("Výpočet kadence");
        Width = 510;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(16) };
        var enabled = new CheckBox
        {
            Content = UiText.Get("Počítat kadenci z převodu SRAM"),
            IsChecked = current.Enabled
        };
        panel.Children.Add(enabled);
        panel.Children.Add(new TextBlock
        {
            Text = UiText.Get("Zadej počty zubů v pořadí pozic, které ukazuje SRAM. Odděl je mezerou. U jednoho převodníku zadej jedno číslo."),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        });
        var front = Field("Zuby převodníků (pozice 1 a 2)", string.Join(" ", current.Front));
        var rear = Field("Zuby kazety (od pozice 1)", string.Join(" ", current.Rear));
        var factor = Field("Impulzy na otáčku kazety", current.CountsPerCassetteTurn.ToString(CultureInfo.CurrentCulture));
        panel.Children.Add(new TextBlock
        {
            Text = UiText.Get("Výchozí přepočet pro Suito je 24,8. Před použitím ho ověř se skutečnými otáčkami."),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });
        var counter = new TextBlock { Text = counterStatus(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(counter);
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        refresh.Tick += (_, _) => counter.Text = counterStatus();
        Loaded += (_, _) => refresh.Start();
        Closed += (_, _) => refresh.Stop();

        var status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };
        panel.Children.Add(status);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(new ActionButton(ButtonIcons.Close, "Zrušit") { IsCancel = true, Margin = new Thickness(0, 8, 8, 0) });
        var save = new ActionButton(ButtonIcons.Save, "Uložit") { IsDefault = true, Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(save);
        panel.Children.Add(actions);
        Content = panel;

        save.Click += (_, _) =>
        {
            if (!double.TryParse(factor.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double counts))
                double.TryParse(factor.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out counts);
            var entered = new CadenceDrivetrain(enabled.IsChecked == true, CadenceDrivetrain.ParseTeeth(front.Text),
                CadenceDrivetrain.ParseTeeth(rear.Text), counts);
            if (entered.Enabled && !entered.IsValid)
            {
                status.Text = UiText.Get("Zkontroluj počty zubů a přepočet čítače.");
                return;
            }
            Settings = entered.IsValid ? entered : current with { Enabled = false };
            DialogResult = true;
        };

        TextBox Field(string title, string text)
        {
            var input = new TextBox { Text = text, MaxLength = 100 };
            panel.Children.Add(new Label { Content = UiText.Get(title), Target = input, Padding = new Thickness(0, 8, 0, 2) });
            panel.Children.Add(input);
            return input;
        }
    }
}
