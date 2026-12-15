using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SuitoRide;

internal sealed class ErgPowerLaneSmoothing
{
    internal const double Tolerance = 0.05;
    const double WindowSeconds = 3;
    readonly Queue<(double Time, double Watts)> recent = new();
    internal static bool IsInBand(double target, double watts) =>
        watts >= target * (1 - Tolerance) && watts <= target * (1 + Tolerance);

    public double? SmoothedWatts { get; private set; }

    public void Update(double seconds, double? newPower)
    {
        while (recent.TryPeek(out var oldest) && oldest.Time <= seconds - WindowSeconds)
            recent.Dequeue();
        if (newPower is double watts) recent.Enqueue((seconds, watts));
        SmoothedWatts = recent.Count > 0 ? recent.Average(sample => sample.Watts) : null;
    }
}

internal sealed class ErgPowerLane : FrameworkElement
{
    const double DisplayRange = 0.20;
    static readonly Brush Track = ColorBrush(46, 67, 82), Band = ColorBrush(40, 128, 83);
    static readonly Pen Target = Stroke(Brushes.White, 1.5);
    static readonly Pen RiderInBand = Stroke(ColorBrush(99, 238, 255), 1.8);
    static readonly Pen RiderOutside = Stroke(ColorBrush(255, 171, 75), 1.8);
    static readonly DependencyProperty RiderPositionProperty = DependencyProperty.Register(
        "RiderPosition", typeof(double), typeof(ErgPowerLane),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    double? nextPosition;
    bool riderInBand;

    public void Update(double target, double? smoothedWatts)
    {
        double? position = smoothedWatts is double watts
            ? Math.Clamp((watts / target - 1) / DisplayRange, -1, 1)
            : null;
        bool inBand = smoothedWatts is double power && ErgPowerLaneSmoothing.IsInBand(target, power);
        if (nextPosition == position && riderInBand == inBand) return;

        double current = (double)GetValue(RiderPositionProperty);
        bool hasPreviousPosition = nextPosition.HasValue;
        nextPosition = position;
        riderInBand = inBand;
        if (position is double destination)
        {
            SetValue(RiderPositionProperty, destination);
            if (hasPreviousPosition)
            {
                BeginAnimation(RiderPositionProperty, new DoubleAnimation(current, destination, TimeSpan.FromMilliseconds(320))
                {
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                });
            }
        }
        else BeginAnimation(RiderPositionProperty, null);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        const double inset = 14, trackTop = 23, trackHeight = 9;
        if (ActualWidth <= 2 * inset || ActualHeight < trackTop + trackHeight + 5) return;
        double center = ActualWidth / 2;
        double half = center - inset;
        double zoneHalf = half * ErgPowerLaneSmoothing.Tolerance / DisplayRange;
        dc.DrawRoundedRectangle(Track, null, new Rect(inset, trackTop, 2 * half, trackHeight), 4, 4);
        dc.DrawRoundedRectangle(Band, null, new Rect(center - zoneHalf, trackTop, 2 * zoneHalf, trackHeight), 4, 4);
        dc.DrawLine(Target, new(center, trackTop - 1), new(center, trackTop + trackHeight + 4));

        if (nextPosition == null) return;
        double x = center + half * (double)GetValue(RiderPositionProperty);
        var rider = riderInBand ? RiderInBand : RiderOutside;
        dc.DrawLine(rider, new(x, trackTop - 3), new(x, trackTop + 3));
        const double scale = 1.2;
        dc.PushTransform(new TranslateTransform(x - 8 * scale, 0));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawEllipse(rider.Brush, null, new Point(10, 2), 1.6, 1.6);
        dc.DrawLine(rider, new(9, 4), new(6.5, 8));
        dc.DrawLine(rider, new(9, 4), new(12.5, 7));
        dc.DrawLine(rider, new(6.5, 8), new(8.5, 12));
        dc.PushTransform(new TranslateTransform(0, 3));
        dc.DrawGeometry(null, rider, ButtonIcons.Bike);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    static Pen Stroke(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    static SolidColorBrush ColorBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
