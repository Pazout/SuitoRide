using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SuitoRide;

public partial class MainWindow
{
    static readonly TimeSpan RideSplitInterval = TimeSpan.FromMinutes(5);
    TimeSpan nextRideSplit = RideSplitInterval;
    DispatcherTimer? rideSplitTimer;

    void UpdateRideSplit()
    {
        if (session is not { } activeSession) return;
        TimeSpan elapsed = rideClock.Elapsed;
        if (elapsed < nextRideSplit) return;

        nextRideSplit = RideSplitInterval * (Math.Floor(elapsed / RideSplitInterval) + 1);
        double ridden = distance - rideStartDistance;
        double averageSpeed = ridden * 3.6 / elapsed.TotalSeconds;
        string power = activeSession.AveragePowerWatts is double watts ? $"{watts:F0} W" : "—";
        RideSplitText.Text = UiText.Format($"{ridden / 1000:F1} km  ·  Čas {Elapsed.Text}  ·  Průměr {averageSpeed:F1} km/h  ·  {power}");
        RideSplitPanel.Visibility = Visibility.Visible;
        if (rideSplitTimer == null)
        {
            rideSplitTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            rideSplitTimer.Tick += (_, _) => HideRideSplit();
        }
        rideSplitTimer.Stop();
        rideSplitTimer.Start();
    }

    void HideRideSplit()
    {
        rideSplitTimer?.Stop();
        RideSplitPanel.Visibility = Visibility.Collapsed;
    }

    void ShowRideSummary(RideRecord ride, double ascent)
    {
        if (!IsVisible) return;

        var overlay = new Window
        {
            Owner = this,
            Title = UiText.Get("Souhrn jízdy"),
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            Background = new SolidColorBrush(Color.FromArgb(210, 16, 27, 37)),
            Foreground = Brushes.White
        };
        var panel = new StackPanel { Width = 720, Margin = new Thickness(28) };
        panel.Children.Add(new TextBlock
        {
            Text = overlay.Title, FontSize = 40, FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"{ride.RouteName} · {ride.ResultDisplay}",
            FontSize = 22, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(Color.FromRgb(168, 215, 220)), Margin = new Thickness(0, 8, 0, 24)
        });

        var stats = new UniformGrid { Columns = 2 };
        AddStat("Vzdálenost", ride.DistanceDisplay);
        AddStat("Čas", ride.DurationDisplay);
        AddStat("Celkem nastoupáno", $"{ascent:F0} m");
        AddStat("Průměrná rychlost", ride.AverageSpeedDisplay);
        AddStat("Průměrný výkon", ride.PowerDisplay);
        if (ride.Samples?.Average(s => s.HeartRateBpm) is double bpm)
            AddStat("Průměrný tep", $"{bpm:F0} bpm");
        panel.Children.Add(stats);

        var close = new ActionButton(ButtonIcons.Close, "Zavřít")
        {
            Style = (Style)FindResource("HighContrastButton"),
            FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0),
            Padding = new Thickness(28, 9, 28, 9)
        };
        close.Click += (_, _) => overlay.Close();
        overlay.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            overlay.Close();
        };
        panel.Children.Add(close);
        overlay.Content = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = panel };

        if (GetMonitorBounds(this) is Rect bounds)
        {
            overlay.WindowStartupLocation = WindowStartupLocation.Manual;
            overlay.Left = bounds.Left;
            overlay.Top = bounds.Top;
            overlay.Width = bounds.Width;
            overlay.Height = bounds.Height;
        }
        overlay.Show();
        PlaceOnOwnerMonitor(overlay, this);
        close.Focus();

        void AddStat(string label, string value)
        {
            var stat = new StackPanel { Margin = new Thickness(8, 8, 8, 18) };
            stat.Children.Add(new TextBlock { Text = UiText.Get(label), FontSize = 18, TextAlignment = TextAlignment.Center });
            stat.Children.Add(new TextBlock
            {
                Text = value, FontSize = 34, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center
            });
            stats.Children.Add(stat);
        }
    }
}
