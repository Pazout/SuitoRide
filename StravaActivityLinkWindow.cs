using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace SuitoRide;

internal sealed class StravaActivityLinkWindow : SuitoDialog
{
    public long? ActivityId { get; private set; }

    public StravaActivityLinkWindow(RideRecord ride, long? existing)
    {
        Title = UiText.Get("Přiřadit aktivitu na Stravě");
        Width = 530;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = $"{ride.DateDisplay}  ·  {ride.RouteName}",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
        });
        var input = new TextBox
        {
            Text = existing is long id ? "https://www.strava.com/activities/" + id.ToString(CultureInfo.InvariantCulture) : "",
            Margin = new Thickness(0, 2, 0, 8)
        };
        panel.Children.Add(new Label { Content = UiText.Get("Odkaz na aktivitu nebo její ID"), Target = input });
        panel.Children.Add(input);
        panel.Children.Add(new TextBlock
        {
            Text = UiText.Get("Například https://www.strava.com/activities/123456789"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var save = new ActionButton(ButtonIcons.Save, "Uložit odkaz")
        { IsDefault = true, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 8, 0) };
        save.IsEnabled = StravaService.TryParseActivityId(input.Text, out _);
        input.TextChanged += (_, _) => save.IsEnabled = StravaService.TryParseActivityId(input.Text, out _);
        save.Click += (_, _) =>
        {
            if (!StravaService.TryParseActivityId(input.Text, out long activity)) return;
            ActivityId = activity;
            DialogResult = true;
        };
        buttons.Children.Add(save);
        if (existing != null)
        {
            var remove = new ActionButton(ButtonIcons.Trash, "Odebrat odkaz")
            { Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 8, 0) };
            remove.Click += (_, _) => DialogResult = true;
            buttons.Children.Add(remove);
        }
        buttons.Children.Add(new ActionButton(ButtonIcons.Close, "Zrušit")
        { IsCancel = true, Padding = new Thickness(9, 5, 9, 5) });
        panel.Children.Add(buttons);
        Content = panel;
        Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
    }
}
