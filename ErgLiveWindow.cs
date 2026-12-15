using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace SuitoRide;

internal sealed record ErgBlock(int Seconds, short Watts);

internal sealed class ErgLiveWindow : SuitoDialog
{
    readonly TextBlock target, actual, remaining, cadence, heart, interval, average, next, status;
    readonly RunGear gear = new();
    readonly ErgChart chart;
    readonly ErgPowerLane powerLane = new() { Height = 38, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock powerLaneTitle;
    readonly TextBlock workoutElapsed, workoutRemaining;
    readonly int workoutDuration;
    readonly ActionButton resume = new(ButtonIcons.Play, "Pokračovat") { Visibility = Visibility.Collapsed };
    TaskCompletionSource? resumeRequest;
    readonly ActionButton stop = new(ButtonIcons.Stop, "Zastavit");
    readonly ActionButton close = new(ButtonIcons.Close, "Zavřít") { Visibility = Visibility.Collapsed, IsCancel = true };
    public bool Active { get; private set; } = true;
    public bool CloseAfterStop { get; private set; }
    public event Action? StopRequested;

    public ErgLiveWindow(string name, ErgBlock[] plan)
    {
        Title = UiText.Get("Intervalový trénink ERG");
        Width = 1000;
        Height = 680;
        MinWidth = 460;
        MinHeight = 564;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var layout = new DockPanel { Margin = new Thickness(22) };
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = name, FontSize = 26, FontWeight = FontWeights.SemiBold });
        interval = new TextBlock { FontSize = 16, Foreground = Brushes.LightSteelBlue, Margin = new Thickness(0, 4, 0, 6) };
        header.Children.Add(interval);
        workoutDuration = plan.Sum(block => block.Seconds);
        var primary = new UniformGrid { Columns = 3, Width = 720 };
        target = AddMetric(primary, "Cílový výkon", 52, Color.FromRgb(116, 216, 255));
        actual = AddMetric(primary, "Skutečný výkon", 52, Color.FromRgb(255, 207, 100));
        remaining = AddMetric(primary, "Do konce intervalu", 52, Colors.White);
        header.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Stretch, Child = primary });
        var workoutTimes = new UniformGrid { Columns = 2, Width = 600, Margin = new Thickness(0, 0, 0, 6) };
        workoutElapsed = new TextBlock { Foreground = Brushes.LightSteelBlue, FontSize = 17, TextAlignment = TextAlignment.Center };
        workoutRemaining = new TextBlock { Foreground = Brushes.LightSteelBlue, FontSize = 17, TextAlignment = TextAlignment.Center };
        Typography.SetNumeralAlignment(workoutElapsed, FontNumeralAlignment.Tabular);
        Typography.SetNumeralAlignment(workoutRemaining, FontNumeralAlignment.Tabular);
        workoutTimes.Children.Add(workoutElapsed);
        workoutTimes.Children.Add(workoutRemaining);
        header.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = workoutTimes });
        SetWorkoutTimes(0);

        average = new TextBlock
        {
            Text = "—", Foreground = ErgChart.AverageBrush, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 6)
        };
        AutomationProperties.SetName(average, UiText.Get("Průměrný výkon"));
        header.Children.Add(average);

        var lanePanel = new StackPanel { MaxWidth = 720, Margin = new Thickness(0, 0, 0, 6) };
        powerLaneTitle = new TextBlock { Text = UiText.Get("Drž stopu"), FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
        lanePanel.Children.Add(powerLaneTitle);
        AutomationProperties.SetName(powerLane, UiText.Get("Drž stopu"));
        lanePanel.Children.Add(powerLane);
        header.Children.Add(lanePanel);
        AddDock(layout, header, Dock.Top);

        var footer = new StackPanel();
        var secondary = new UniformGrid { Columns = 3, Margin = new Thickness(0, 10, 0, 0) };
        cadence = AddMetric(secondary, "Kadence", 24, Colors.White);
        heart = AddMetric(secondary, "Tep", 24, Colors.White);
        var gearDisplay = AddMetric(secondary, "Převod SRAM", 24, Colors.White);
        gearDisplay.Inlines.Clear();
        gearDisplay.Inlines.Add(gear.Front);
        gearDisplay.Inlines.Add(gear.Rear);
        footer.Children.Add(secondary);
        var actions = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { resume, stop, close })
        {
            button.SetResourceReference(StyleProperty, "HighContrastButton");
            button.Padding = new Thickness(16, 8, 16, 8);
            buttons.Children.Add(button);
        }
        stop.Background = new SolidColorBrush(Color.FromRgb(138, 39, 52));
        resume.Margin = new Thickness(0, 0, 8, 0);
        resume.Click += (_, _) =>
        {
            resume.IsEnabled = false;
            resumeRequest?.TrySetResult();
        };
        stop.Click += (_, _) => RequestStop();
        close.Click += (_, _) => Close();
        AddDock(actions, buttons, Dock.Right);
        status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        actions.Children.Add(status);
        footer.Children.Add(actions);
        AddDock(layout, footer, Dock.Bottom);

        next = new TextBlock { Margin = new Thickness(0, 6, 0, 0), Foreground = Brushes.LightSteelBlue };
        AddDock(layout, next, Dock.Bottom);
        chart = new(plan);
        AutomationProperties.SetName(chart, UiText.Get("Graf výkonu v čase"));
        layout.Children.Add(chart);
        Content = layout;

        Closing += (_, e) =>
        {
            if (!Active) return;
            e.Cancel = true;
            CloseAfterStop = true;
            RequestStop();
        };
    }

    static TextBlock AddMetric(Panel parent, string label, double size, Color color)
    {
        var card = new StackPanel { Margin = new Thickness(8, 5, 8, 5) };
        card.Children.Add(new TextBlock { Text = UiText.Get(label), Foreground = Brushes.LightSteelBlue, FontSize = 15, TextAlignment = TextAlignment.Center });
        var value = new TextBlock
        {
            Text = "—", FontSize = size, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(color), TextAlignment = TextAlignment.Center
        };
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        AutomationProperties.SetName(value, UiText.Get(label));
        card.Children.Add(value);
        parent.Children.Add(card);
        return value;
    }

    static void AddDock(DockPanel parent, UIElement child, Dock dock)
    {
        DockPanel.SetDock(child, dock);
        parent.Children.Add(child);
    }

    public void ShowProgress(int index, IReadOnlyList<ErgBlock> plan, double secondsLeft, double elapsed,
        double? watts, double? averageWatts, double? rpm, int? bpm, int? frontGear, int? rearGear, bool sample)
    {
        interval.Text = UiText.Format($"Interval {index + 1} z {plan.Count}");
        target.Text = $"{plan[index].Watts} W";
        actual.Text = watts is double power ? $"{power:F0} W" : "—";
        remaining.Text = $"{(int)Math.Ceiling(secondsLeft) / 60}:{(int)Math.Ceiling(secondsLeft) % 60:00}";
        cadence.Text = rpm is double pedals ? UiText.Format($"{pedals:F0} ot/min") : "—";
        heart.Text = bpm is int pulse ? $"{pulse} bpm" : "—";
        gear.Front.Text = frontGear?.ToString() ?? "—";
        gear.Rear.Text = rearGear.HasValue || frontGear.HasValue ? "/" + (rearGear?.ToString() ?? "—") : "";
        next.Text = index + 1 < plan.Count ? UiText.Format($"Další interval: {plan[index + 1].Watts} W") : "";
        average.Text = averageWatts is double mean
            ? UiText.Format($"Průměr intervalu: {mean:F0} W ({(mean - plan[index].Watts):+0;-0;0} W od cíle)")
            : "—";
        SetWorkoutTimes(elapsed);
        chart.Update(index, elapsed, watts, averageWatts, sample);
    }

    void SetWorkoutTimes(double elapsed)
    {
        int seconds = (int)Math.Clamp(Math.Floor(elapsed), 0, workoutDuration);
        workoutElapsed.Text = UiText.Format($"Čas tréninku: {FormatWorkoutTime(seconds)}");
        workoutRemaining.Text = UiText.Format($"Do konce tréninku: {FormatWorkoutTime(workoutDuration - seconds)}");
    }

    static string FormatWorkoutTime(int seconds) => seconds >= 3600
        ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
        : $"{seconds / 60}:{seconds % 60:00}";

    public void ShowPowerLane(double targetWatts, double? smoothedWatts)
    {
        double lower = targetWatts * (1 - ErgPowerLaneSmoothing.Tolerance);
        double upper = targetWatts * (1 + ErgPowerLaneSmoothing.Tolerance);
        powerLaneTitle.Text = $"{UiText.Get("Drž stopu")} · {lower:F0}–{upper:F0} W";
        powerLane.Update(targetWatts, smoothedWatts);
    }

    void RequestStop()
    {
        if (!stop.IsEnabled) return;
        stop.IsEnabled = false;
        resume.IsEnabled = false;
        status.Text = UiText.Get("Zastavuji trénink…");
        StopRequested?.Invoke();
    }

    public Task WaitForResumeAsync(string message, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        resumeRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);
        status.Text = message;
        stop.Content = UiText.Get("Ukončit trénink");
        resume.Visibility = Visibility.Visible;
        resume.IsEnabled = true;
        resume.Focus();
        return resumeRequest.Task.WaitAsync(token);
    }

    public void ResumeWorkout()
    {
        resumeRequest = null;
        resume.Visibility = Visibility.Collapsed;
        stop.Content = UiText.Get("Zastavit");
        status.Text = UiText.Get("Trénink pokračuje.");
    }

    public void SetStatus(string text) => status.Text = text;

    public void Finish(string text)
    {
        Active = false;
        status.Text = text;
        resumeRequest = null;
        resume.Visibility = Visibility.Collapsed;
        stop.Visibility = Visibility.Collapsed;
        close.Visibility = Visibility.Visible;
        if (CloseAfterStop) Close();
        else close.Focus();
    }

    sealed class RunGear
    {
        public System.Windows.Documents.Run Front { get; } = new("—") { FontSize = 30, FontWeight = FontWeights.Bold };
        public System.Windows.Documents.Run Rear { get; } = new();
    }
}

internal sealed class ErgChart(ErgBlock[] blocks) : FrameworkElement
{
    static readonly Brush PanelFill = Frozen(24, 42, 55), TargetFill = Frozen(47, 105, 133);
    public static Brush AverageBrush { get; } = Frozen(153, 241, 175);
    static readonly Pen TargetLine = Line(116, 216, 255, 2), ActualLine = Line(255, 207, 100, 2),
        GridLine = Line(63, 83, 97, 1), TimeGridLine = Line(76, 104, 119, 1),
        CursorLine = Line(238, 247, 255, 1);
    static readonly Pen AverageLine = CreateAverageLine();
    readonly int duration = blocks.Sum(block => block.Seconds);
    readonly List<(double Seconds, double? Watts)> actual = [];
    double elapsed;
    int intervalIndex;
    double? intervalAverage;
    double peak = blocks.Max(block => block.Watts);

    public void Update(int index, double seconds, double? watts, double? averageWatts, bool sample)
    {
        intervalIndex = index;
        elapsed = seconds;
        intervalAverage = averageWatts;
        if (sample)
        {
            actual.Add((seconds, watts));
            if (watts.HasValue) peak = Math.Max(peak, watts.Value);
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 100 || ActualHeight < 72) return;
        dc.DrawRoundedRectangle(PanelFill, null, new Rect(RenderSize), 8, 8);
        var area = new Rect(50, 14, ActualWidth - 66, ActualHeight - 44);
        double ceiling = Math.Max(50, Math.Ceiling(Math.Max(peak, intervalAverage ?? 0) * 1.15 / 50) * 50);
        double X(double seconds) => area.Left + area.Width * Math.Clamp(seconds / duration, 0, 1);
        double Y(double watts) => area.Bottom - area.Height * Math.Clamp(watts / ceiling, 0, 1);
        foreach (double watts in new[] { 0d, ceiling / 2, ceiling })
        {
            double y = Y(watts);
            dc.DrawLine(GridLine, new(area.Left, y), new(area.Right, y));
            dc.DrawText(FormatText($"{watts:F0} W"), new(6, y - 6));
        }
        int start = 0;
        double? previousTop = null;
        double averageLeft = 0, averageRight = 0;
        for (int i = 0; i < blocks.Length; i++)
        {
            var block = blocks[i];
            double x = X(start), end = X(start += block.Seconds), y = Y(block.Watts);
            if (i == intervalIndex)
            {
                averageLeft = x;
                averageRight = end;
            }
            dc.DrawRectangle(TargetFill, null, new Rect(x, y, end - x, area.Bottom - y));
            dc.DrawLine(TargetLine, new(x, y), new(end, y));
            if (previousTop is double last) dc.DrawLine(TargetLine, new(x, last), new(x, y));
            previousTop = y;
        }
        const int timeMarkSeconds = 5 * 60;
        var firstLabel = FormatText("0:00");
        var lastLabel = FormatText($"{duration / 60}:{duration % 60:00}");
        double labelY = area.Bottom + 5;
        double lastLabelX = area.Right - lastLabel.Width;
        double previousLabelRight = area.Left + firstLabel.Width;
        dc.DrawText(firstLabel, new(area.Left, labelY));
        if (previousLabelRight + 8 <= lastLabelX)
            dc.DrawText(lastLabel, new(lastLabelX, labelY));
        for (int tick = timeMarkSeconds; tick <= duration; tick += timeMarkSeconds)
        {
            double x = X(tick);
            dc.DrawLine(TimeGridLine, new(x, area.Top), new(x, area.Bottom));
            var label = FormatText($"{tick / 60}:00");
            double left = x - label.Width / 2;
            if (left < previousLabelRight + 8 || left + label.Width + 8 > lastLabelX) continue;
            dc.DrawText(label, new(left, labelY));
            previousLabelRight = left + label.Width;
        }
        if (intervalAverage is double mean)
        {
            double y = Y(mean);
            dc.DrawLine(AverageLine, new(averageLeft, y), new(averageRight, y));
        }

        var actualPath = new StreamGeometry();
        using (var path = actualPath.Open())
        {
            bool gap = true;
            foreach (var point in actual)
            {
                if (point.Watts is not double watts) { gap = true; continue; }
                var coords = new Point(X(point.Seconds), Y(watts));
                if (gap) path.BeginFigure(coords, false, false);
                else path.LineTo(coords, true, false);
                gap = false;
            }
        }
        dc.DrawGeometry(null, ActualLine, actualPath);
        double cursor = X(elapsed);
        dc.DrawLine(CursorLine, new(cursor, area.Top), new(cursor, area.Bottom));
        FormattedText FormatText(string text) => new(text, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.LightSteelBlue,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    static Pen CreateAverageLine()
    {
        var pen = new Pen(AverageBrush, 2) { DashStyle = DashStyles.Dash };
        pen.Freeze();
        return pen;
    }

    static Pen Line(byte r, byte g, byte b, double width)
    {
        var pen = new Pen(Frozen(r, g, b), width);
        pen.Freeze();
        return pen;
    }
}
