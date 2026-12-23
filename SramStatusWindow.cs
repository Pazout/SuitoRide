using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SuitoRide;

internal sealed class SramStatusWindow : SuitoDialog
{
    static readonly Brush PanelBrush = MakeBrush(28, 44, 56);
    static readonly Brush MutedBrush = MakeBrush(164, 191, 203);
    static readonly Brush AccentBrush = MakeBrush(123, 225, 200);
    static readonly Brush LowBatteryBrush = MakeBrush(255, 195, 101);
    static readonly Brush CriticalBatteryBrush = MakeBrush(255, 140, 155);

    sealed record ComponentRow(TextBlock Device, ProgressBar Level, TextBlock Percent);
    readonly ComponentRow[] components;
    readonly TextBlock frontGear, rearGear;

    internal SramStatusWindow(IReadOnlyList<(string Label, Action Configure)> actions)
    {
        Title = "SRAM AXS";
        Width = 690;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = Title, FontSize = 25, FontWeight = FontWeights.Bold });
        var layout = new Grid { Margin = new Thickness(0, 14, 0, 14) };
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(166) });
        panel.Children.Add(layout);

        var batteries = new StackPanel();
        batteries.Children.Add(Heading("Stav baterií"));
        components = new ComponentRow[actions.Count];
        for (int i = 0; i < actions.Count; i++)
        {
            var (heading, configure) = actions[i];
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(94) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock
            {
                Text = UiText.Get(heading), FontSize = 15, FontWeight = FontWeights.SemiBold
            });
            var device = new TextBlock { Foreground = MutedBrush, TextTrimming = TextTrimming.CharacterEllipsis };
            names.Children.Add(device);
            row.Children.Add(names);

            var charge = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(charge, 1);
            var percent = new TextBlock
            {
                FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right
            };
            var level = new ProgressBar
            {
                Minimum = 0, Maximum = 100, Height = 6, Margin = new Thickness(0, 4, 0, 0),
                Foreground = AccentBrush
            };
            charge.Children.Add(percent);
            charge.Children.Add(level);
            row.Children.Add(charge);

            var settings = new ActionButton(ButtonIcons.Settings, "Zařízení", prompt: true)
            {
                Margin = new Thickness(14, 0, 0, 0), Padding = new Thickness(9, 5, 9, 5),
                VerticalAlignment = VerticalAlignment.Center
            };
            settings.Click += (_, _) => configure();
            System.Windows.Automation.AutomationProperties.SetName(settings,
                UiText.Get(heading) + " · " + settings.Content);
            Grid.SetColumn(settings, 2);
            row.Children.Add(settings);

            batteries.Children.Add(Card(row));
            components[i] = new ComponentRow(device, level, percent);
        }
        layout.Children.Add(batteries);

        var gears = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(gears, 1);
        gears.Children.Add(Heading("Aktuální převod"));
        frontGear = AddGear(gears, "Přední převodník");
        rearGear = AddGear(gears, "Zadní pastorek");
        layout.Children.Add(gears);

        var close = new ActionButton(ButtonIcons.Close, "Zavřít")
        {
            IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(12, 5, 12, 5)
        };
        close.Click += (_, _) => Close();
        panel.Children.Add(close);
        Content = panel;
    }

    internal void UpdateComponent(int index, string? name, int? battery)
    {
        var row = components[index];
        row.Device.Text = name ?? UiText.Get("Nevybráno");
        row.Device.ToolTip = name;
        row.Percent.Text = battery is int value ? $"{value} %" : "—";
        row.Level.Value = battery ?? 0;
        row.Level.Foreground = battery switch
        {
            <= 10 => CriticalBatteryBrush,
            <= 25 => LowBatteryBrush,
            _ => AccentBrush
        };
        row.Level.Opacity = battery.HasValue ? 1 : .45;
    }

    internal void UpdateGears(int? front, int? rear, object? details)
    {
        frontGear.Text = front?.ToString() ?? "—";
        rearGear.Text = rear?.ToString() ?? "—";
        frontGear.ToolTip = rearGear.ToolTip = details;
    }

    static TextBlock Heading(string title) => new()
    {
        Text = UiText.Get(title), Foreground = AccentBrush, FontSize = 15, FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 0, 0, 7)
    };

    static Border Card(UIElement content) => new()
    {
        Child = content, Background = PanelBrush, CornerRadius = new CornerRadius(4),
        Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 0, 0, 5)
    };

    static TextBlock AddGear(Panel parent, string title)
    {
        var card = new StackPanel();
        card.Children.Add(new TextBlock { Text = UiText.Get(title), Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap });
        var value = new TextBlock { FontSize = 28, FontWeight = FontWeights.Bold };
        card.Children.Add(value);
        parent.Children.Add(Card(card));
        return value;
    }

    static SolidColorBrush MakeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
