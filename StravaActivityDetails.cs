namespace SuitoRide;

internal sealed record StravaActivityDetails(string Name, string Description)
{
    public static StravaActivityDetails FromRide(RideRecord ride)
    {
        var lines = new List<string>
        {
            $"{UiText.Get("Čas")} {ride.DurationDisplay} · {UiText.Get("Vzdálenost")} {ride.DistanceDisplay}"
        };
        if (!string.IsNullOrWhiteSpace(ride.TrainerName))
            lines.Add($"{UiText.Get("Trenažér")} {ride.TrainerName}");
        if (ride.Ftp is { } ftp)
            lines.Add(UiText.Format($"Odhad FTP: {ftp.EstimatedWatts} W. Nejlepší minuta: {ftp.BestMinuteWatts:F0} W."));
        lines.AddRange(RideIntervalSummary.Build(ride).Select((interval, i) => interval.Describe(i + 1)));
        return new($"Suito Ride: {ride.RouteName}", string.Join(Environment.NewLine, lines));
    }
}
