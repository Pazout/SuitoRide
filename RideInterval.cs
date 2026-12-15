namespace SuitoRide;

public sealed record RideInterval(int PlannedSeconds, int TargetWatts, double StartSeconds, double StartMeters);

internal sealed record RideIntervalSummary(
    RideInterval Interval, double EndSeconds, double EndMeters, double? AveragePower, double? MaxPower,
    double? AverageHeartRate, int? MaxHeartRate)
{
    public double Duration => EndSeconds - Interval.StartSeconds;
    public double Distance => EndMeters - Interval.StartMeters;

    public string Describe(int number)
    {
        long seconds = (long)Math.Round(Duration, MidpointRounding.AwayFromZero);
        string duration = FormatDuration(seconds);
        if (seconds < Interval.PlannedSeconds)
            duration += " / " + FormatDuration(Interval.PlannedSeconds);
        string text = $"{number}. {duration} @ {Interval.TargetWatts} W";
        if (AveragePower is double watts) text += $" · Ø {Math.Round(watts, MidpointRounding.AwayFromZero):F0} W";
        if (AverageHeartRate is double bpm) text += $" · Ø {Math.Round(bpm, MidpointRounding.AwayFromZero):F0} bpm (max {MaxHeartRate} bpm)";
        return text;
    }

    static string FormatDuration(long seconds) => $"{seconds / 60} min {seconds % 60} s";

    public static RideIntervalSummary[] Build(RideRecord ride)
    {
        if (!ride.IndoorWorkout || ride.Intervals is not { Count: > 0 and <= ErgWorkout.MaximumBlocks } intervals)
            return [];

        if (intervals.Any(interval => interval == null || interval.PlannedSeconds is < 1 or > 7200 ||
            interval.TargetWatts is < 1 or > 3000 ||
            !double.IsFinite(interval.StartSeconds) || interval.StartSeconds < 0 ||
            !double.IsFinite(interval.StartMeters) || interval.StartMeters < 0))
            return [];

        var samples = (ride.Samples ?? []).Where(sample => double.IsFinite(sample.ElapsedSeconds)).OrderBy(sample => sample.ElapsedSeconds).ToArray();
        var summary = new List<RideIntervalSummary>(intervals.Count);
        int sampleIndex = 0;
        for (int i = 0; i < intervals.Count; i++)
        {
            var start = intervals[i];
            var next = i + 1 < intervals.Count ? intervals[i + 1] : null;
            double end = next?.StartSeconds ?? ride.DurationSeconds;
            double endMeters = next?.StartMeters ?? ride.DistanceMeters;
            if (start.StartSeconds >= end || end > ride.DurationSeconds || start.StartMeters > endMeters || endMeters > ride.DistanceMeters)
                return [];

            while (sampleIndex < samples.Length && samples[sampleIndex].ElapsedSeconds < start.StartSeconds) sampleIndex++;
            int first = sampleIndex;
            while (sampleIndex < samples.Length && (samples[sampleIndex].ElapsedSeconds < end ||
                next == null && samples[sampleIndex].ElapsedSeconds == end)) sampleIndex++;

            var slice = samples.AsSpan(first, sampleIndex - first).ToArray();
            var power = slice.Select(sample => sample.PowerWatts is double watts && double.IsFinite(watts) && watts >= 0 ? watts : (double?)null).ToArray();
            var heartRate = slice.Select(sample => sample.HeartRateBpm is > 0 and < 255 ? sample.HeartRateBpm : null).ToArray();
            summary.Add(new(start, end, endMeters, power.Average(), power.Max(), heartRate.Average(), heartRate.Max()));
        }
        return summary.ToArray();
    }
}
