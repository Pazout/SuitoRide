namespace SuitoRide;

internal sealed class FtpRampTest
{
    const double WindowSeconds = 60;
    const double MaximumSampleGap = 2.5;
    const double FtpFactor = 0.75;
    readonly Queue<PowerSpan> window = new();
    (double Time, double Watts)? previous;
    double wattSeconds;
    DateTime? lastPedalObservation, stoppedSince;

    public bool StopPending => stoppedSince.HasValue;

    public void ClearCurrentEffort()
    {
        previous = null;
        window.Clear();
        wattSeconds = 0;
        lastPedalObservation = stoppedSince = null;
    }

    public bool ObservePedaling(DateTime now, DateTime powerAt, double? power, DateTime cadenceAt, double? cadence)
    {
        // Prefer power because the flywheel and estimated cadence can stay above zero while coasting.
        bool hasPower = power.HasValue && IsFresh(now, powerAt);
        DateTime observedAt = hasPower ? powerAt : cadenceAt;
        double? observed = hasPower ? power : cadence;
        if (!observed.HasValue || !IsFresh(now, observedAt))
        {
            stoppedSince = null;
            return false;
        }
        if (lastPedalObservation is DateTime last && observedAt <= last) return false;

        bool gap = lastPedalObservation is DateTime prior && !IsFresh(observedAt, prior);
        lastPedalObservation = observedAt;
        if (observed > (hasPower ? 5 : 0))
        {
            stoppedSince = null;
            return false;
        }

        if (gap || stoppedSince == null) stoppedSince = observedAt;
        return observedAt - stoppedSince.Value >= TimeSpan.FromSeconds(3);
    }

    public static bool IsFresh(DateTime now, DateTime observedAt) =>
        (now - observedAt).TotalSeconds is >= 0 and <= MaximumSampleGap;

    public double BestMinuteWatts { get; private set; }
    public int? EstimatedFtp => BestMinuteWatts > 0
        ? (int)Math.Round(BestMinuteWatts * FtpFactor, MidpointRounding.AwayFromZero)
        : null;

    public static ErgBlock[] BuildPlan(ErgPowerRange range)
    {
        const int WarmupSeconds = 300, WarmupWatts = 60, InitialWatts = 80, StepWatts = 20, MaximumWatts = 400;
        var blocks = new List<ErgBlock>();
        int warmup = Math.Max(WarmupWatts, (int)range.Minimum);
        if (warmup > InitialWatts || !range.TrySetpoint(warmup, out short setpoint))
            throw new InvalidOperationException(UiText.Get("Trenažér neposkytl podporovaný rozsah výkonu pro ERG."));
        blocks.Add(new(WarmupSeconds, setpoint));
        for (int target = InitialWatts; target <= Math.Min(MaximumWatts, (int)range.Maximum); target += StepWatts)
            if (range.TrySetpoint(target, out short watts) && watts <= MaximumWatts &&
                (blocks.Count == 1 || watts > blocks[^1].Watts))
                blocks.Add(new((int)WindowSeconds, watts));
        if (blocks.Count < 3)
            throw new InvalidOperationException(UiText.Get("Trenažér neposkytl podporovaný rozsah výkonu pro ERG."));
        return blocks.ToArray();
    }

    public void AddPower(double seconds, double watts)
    {
        if (!double.IsFinite(seconds) || !double.IsFinite(watts) || watts < 0 || watts > 3000) return;
        if (previous is { } last)
        {
            double elapsed = seconds - last.Time;
            if (elapsed <= 0) return;
            if (elapsed <= MaximumSampleGap)
            {
                window.Enqueue(new(last.Time, seconds, last.Watts));
                wattSeconds += elapsed * last.Watts;
                double from = seconds - WindowSeconds;
                while (window.TryPeek(out var span) && span.End <= from)
                {
                    window.Dequeue();
                    wattSeconds -= (span.End - span.Start) * span.Watts;
                }
                if (window.TryPeek(out var first) && first.Start <= from)
                    BestMinuteWatts = Math.Max(BestMinuteWatts,
                        (wattSeconds - (from - first.Start) * first.Watts) / WindowSeconds);
            }
            else
            {
                window.Clear();
                wattSeconds = 0;
            }
        }
        previous = (seconds, watts);
    }

    readonly record struct PowerSpan(double Start, double End, double Watts);
}
