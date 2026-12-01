using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace SuitoRide;

internal sealed class FtpHistoryWindow : SuitoDialog
{
    public FtpHistoryWindow(RideHistoryStore store)
    {
        Title = UiText.Get("Historie FTP");
        Width = 720;
        Height = 580;
        MinWidth = 480;
        MinHeight = 370;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var rows = ReadMeasurements(store);
        var layout = new Grid { Margin = new Thickness(18) };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (rows.Length == 0)
        {
            var empty = new TextBlock
            {
                Text = UiText.Get("Zatím nemáš uložený žádný výsledek testu FTP."),
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Grid.SetRowSpan(empty, 2);
            layout.Children.Add(empty);
        }
        else
        {
            var chart = new FtpHistoryChart(rows) { Margin = new Thickness(0, 0, 0, 12) };
            System.Windows.Automation.AutomationProperties.SetName(chart, UiText.Get("Vývoj FTP v čase"));
            layout.Children.Add(chart);

            var grid = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column, ItemsSource = rows.Reverse().ToArray()
            };
            AddColumn(grid, "Datum testu", nameof(FtpHistoryEntry.DateDisplay));
            AddColumn(grid, "Odhad FTP (W)", nameof(FtpHistoryEntry.EstimatedWatts));
            AddColumn(grid, "Nejlepší minuta (W)", nameof(FtpHistoryEntry.BestMinuteWatts), "F1");
            Grid.SetRow(grid, 1);
            layout.Children.Add(grid);
        }

        var close = new ActionButton(ButtonIcons.Close, "Zavřít") { IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.SetResourceReference(StyleProperty, "HighContrastButton");
        close.Click += (_, _) => Close();
        Grid.SetRow(close, 2);
        layout.Children.Add(close);
        Content = layout;
    }

    internal static FtpHistoryEntry[] ReadMeasurements(RideHistoryStore store) => store.Load().Rides
        .Where(ride => ride.Ftp is { EstimatedWatts: >= 1 and <= 1000, BestMinuteWatts: > 0 and <= 3000 })
        .OrderBy(ride => ride.StartedAt)
        .Select(ride => new FtpHistoryEntry(ride.StartedAt, ride.Ftp!.EstimatedWatts, ride.Ftp.BestMinuteWatts))
        .ToArray();

    static void AddColumn(DataGrid grid, string label, string field, string? format = null) =>
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = UiText.Get(label), Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            Binding = new Binding(field) { StringFormat = format }
        });
}

internal sealed record FtpHistoryEntry(DateTimeOffset Date, int EstimatedWatts, double BestMinuteWatts)
{
    public string DateDisplay => Date.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}

internal sealed class FtpHistoryChart(FtpHistoryEntry[] entries) : FrameworkElement
{
    static readonly Brush PanelFill = Frozen(24, 42, 55), Trace = Frozen(116, 216, 255);
    static readonly Pen GridLine = new(Frozen(63, 83, 97), 1);
    static readonly Pen TraceLine = new(Trace, 2);

    protected override void OnRender(DrawingContext dc)
    {
        if (entries.Length == 0 || ActualWidth < 175 || ActualHeight < 105) return;
        dc.DrawRoundedRectangle(PanelFill, null, new Rect(RenderSize), 8, 8);
        var area = new Rect(65, 34, ActualWidth - 86, ActualHeight - 63);
        int min = entries.Min(point => point.EstimatedWatts);
        int max = entries.Max(point => point.EstimatedWatts);
        double padding = Math.Max(5, (max - min) * .1);
        double low = Math.Max(0, Math.Floor((min - padding) / 5) * 5);
        double high = Math.Ceiling((max + padding) / 5) * 5;
        var start = entries[0].Date;
        var end = entries[^1].Date;
        double span = (end - start).TotalSeconds;
        double X(DateTimeOffset date) => span > 0 ? area.Left + area.Width * (date - start).TotalSeconds / span : area.Left + area.Width / 2;
        double Y(double watts) => area.Bottom - area.Height * (watts - low) / (high - low);

        Text(UiText.Get("Vývoj FTP v čase"), new(12, 9));
        foreach (double watts in new[] { low, (low + high) / 2, high })
        {
            double y = Y(watts);
            dc.DrawLine(GridLine, new(area.Left, y), new(area.Right, y));
            Text($"{watts:F0} W", new(10, y - 7));
        }

        Point? previous = null;
        foreach (var measurement in entries)
        {
            var p = new Point(X(measurement.Date), Y(measurement.EstimatedWatts));
            if (previous is Point last) dc.DrawLine(TraceLine, last, p);
            dc.DrawEllipse(Trace, null, p, 4, 4);
            previous = p;
        }

        var firstDate = start.LocalDateTime.Date;
        var lastDate = end.LocalDateTime.Date;
        double labelsY = area.Bottom + 8;
        if (firstDate == lastDate)
            Text(firstDate.ToString("d"), new(area.Left + area.Width / 2, labelsY), 0.5);
        else
        {
            Text(firstDate.ToString("d"), new(area.Left, labelsY));
            Text(lastDate.ToString("d"), new(area.Right, labelsY), 1);
        }

        void Text(string text, Point position, double alignment = 0)
        {
            var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 13, Brushes.LightSteelBlue, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            position.X -= formatted.Width * alignment;
            dc.DrawText(formatted, position);
        }
    }

    static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
