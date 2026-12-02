using System.Windows;
using System.Windows.Media;

namespace SuitoRide;

internal sealed class ErgPowerLaneScore(double target)
{
    internal const double Tolerance = 0.05;
    const double WindowSeconds = 3;
    readonly Queue<(double Time, double Watts)> recent = new();
    double elapsed;
    double latestPowerTime;
    double inBandSeconds;
    double streak;
    bool inBand;

    public double? SmoothedWatts { get; private set; }
    public double LongestStreakSeconds { get; private set; }
    public double PercentInBand => elapsed > 0 ? 100 * inBandSeconds / elapsed : 0;

    public void Update(double seconds, double? newPower)
    {
        if (inBand)
        {
            // Credit the time since the last update only while a reading is still in the rolling window.
            double credited = Math.Max(0, Math.Min(seconds, latestPowerTime + WindowSeconds) - elapsed);
            inBandSeconds += credited;
            streak += credited;
            LongestStreakSeconds = Math.Max(LongestStreakSeconds, streak);
            if (seconds > latestPowerTime + WindowSeconds) streak = 0;
        }
        elapsed = seconds;

        while (recent.TryPeek(out var oldest) && oldest.Time <= seconds - WindowSeconds)
            recent.Dequeue();
        if (newPower is double watts)
        {
            latestPowerTime = seconds;
            recent.Enqueue((seconds, watts));
        }
        SmoothedWatts = recent.Count > 0 ? recent.Average(sample => sample.Watts) : null;
        inBand = SmoothedWatts is double power &&
            power >= target * (1 - Tolerance) && power <= target * (1 + Tolerance);
        if (!inBand) streak = 0;
    }
}

internal sealed class ErgPowerLane : FrameworkElement
{
    const double DisplayRange = 0.20;
    static readonly Brush Track = ColorBrush(46, 67, 82), Band = ColorBrush(40, 128, 83);
    static readonly Pen Rider = new(Brushes.White, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
    static readonly Pen Marker = new(Brushes.White, 1.5);
    double? relativePower;

    public void Update(double target, double? smoothedWatts)
    {
        relativePower = smoothedWatts / target - 1;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        const double inset = 14;
        if (ActualWidth <= 2 * inset || ActualHeight < 29) return;
        double center = ActualWidth / 2;
        double half = center - inset;
        double zoneHalf = half * ErgPowerLaneScore.Tolerance / DisplayRange;
        dc.DrawRoundedRectangle(Track, null, new Rect(inset, 19, 2 * half, 9), 4, 4);
        dc.DrawRoundedRectangle(Band, null, new Rect(center - zoneHalf, 19, 2 * zoneHalf, 9), 4, 4);

        if (relativePower is not double offset) return;
        double x = center + half * Math.Clamp(offset / DisplayRange, -1, 1);
        dc.DrawLine(Marker, new(x, 17), new(x, 28));
        dc.PushTransform(new TranslateTransform(x - 8, 0));
        dc.DrawEllipse(Brushes.White, null, new Point(10, 2), 1.6, 1.6);
        dc.DrawLine(Rider, new(9, 4), new(6.5, 8));
        dc.DrawLine(Rider, new(9, 4), new(12.5, 7));
        dc.DrawLine(Rider, new(6.5, 8), new(8.5, 12));
        dc.PushTransform(new TranslateTransform(0, 3));
        dc.DrawGeometry(null, Rider, ButtonIcons.Bike);
        dc.Pop();
        dc.Pop();
    }

    static SolidColorBrush ColorBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
