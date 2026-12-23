using System.Buffers.Binary;
using System.IO;
using System.Text.Json;

namespace SuitoRide;

internal sealed record ErgInterval(int Seconds, int Intensity, bool PercentFtp)
{
    public int WattsAt(int ftp) => PercentFtp ? (int)Math.Round(ftp * Intensity / 100d, MidpointRounding.AwayFromZero) : Intensity;
    public string DurationText => $"{Seconds / 60}:{Seconds % 60:00}";
    public string TargetText => PercentFtp ? $"{Intensity} %" : $"{Intensity} W";
    public bool IsValid => Seconds is >= 1 and <= 7200 &&
        (PercentFtp ? Intensity is >= 1 and <= 200 : Intensity is >= 1 and <= 3000);

    public static bool TryParse(string duration, string target, out ErgInterval interval)
    {
        interval = new(0, 0, false);
        var parts = duration.Trim().Split(':');
        if (parts.Length is < 1 or > 2 || !int.TryParse(parts[0], out int minutes) || minutes is < 0 or > 120)
            return false;
        int seconds = 0;
        if (parts.Length == 2 && (!int.TryParse(parts[1], out seconds) || seconds is < 0 or >= 60)) return false;
        target = target.Trim();
        bool percentage = target.EndsWith('%');
        if (percentage || target.EndsWith('W') || target.EndsWith('w')) target = target[..^1].TrimEnd();
        if (!int.TryParse(target, out int intensity)) return false;
        interval = new(minutes * 60 + seconds, intensity, percentage);
        return interval.IsValid;
    }
}

internal sealed record ErgWorkout(string Name, ErgInterval[] Intervals)
{
    public const int MaximumBlocks = 100;
    public const int MaximumNameLength = 64;
    public const int MaximumDurationSeconds = 8 * 60 * 60;
    public int TotalSeconds => Intervals.Sum(interval => interval.Seconds);

    public static IReadOnlyList<ErgWorkout> Presets { get; } =
    [
        new("Lehká vytrvalost", [At(8, 50), At(22, 65), At(5, 45)]),
        new("Sweet spot", [At(8, 55), At(8, 90), At(4, 55), At(8, 90), At(4, 55), At(8, 90), At(6, 45)]),
        new("Krátké intenzivní intervaly", [At(10, 55), At(3, 110), At(3, 55), At(3, 110), At(3, 55),
            At(3, 110), At(3, 55), At(3, 110), At(3, 55), At(3, 110), At(8, 45)]),
        new("Tempo 3 × 8 min", [At(8, 55), At(8, 82), At(3, 55), At(8, 82), At(3, 55), At(8, 82), At(5, 45)]),
        new("Práh 2 × 20 min", [At(10, 55), At(20, 95), At(5, 55), At(20, 95), At(5, 45)]),
        new("Pod a nad prahem 2 × 12 min", [At(10, 55), .. Repeat(3, At(2, 95), At(2, 105)), At(4, 55),
            .. Repeat(3, At(2, 95), At(2, 105)), At(6, 45)]),
        new("VO₂ max 30/30", [At(10, 55), .. Repeat(8, new(30, 115, true), new(30, 50, true)), At(4, 55),
            .. Repeat(8, new(30, 115, true), new(30, 50, true)), At(6, 45)]),
        new("Regenerace", [At(5, 40), At(15, 45), At(5, 40)])
    ];

    static ErgInterval At(int minutes, int percent) => new(minutes * 60, percent, true);

    static IEnumerable<ErgInterval> Repeat(int count, params ErgInterval[] intervals) =>
        Enumerable.Range(0, count).SelectMany(_ => intervals);

    internal static bool IsValidPlan(ErgInterval[]? intervals) =>
        intervals is { Length: > 0 and <= MaximumBlocks } &&
        intervals.All(block => block?.IsValid == true) && intervals.Sum(block => block.Seconds) <= MaximumDurationSeconds;
}

internal sealed record ErgPreferences(int Ftp, ErgInterval[] CustomIntervals, ErgWorkout[]? SavedWorkouts = null)
{
    static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuitoRide", "erg.json");

    public static ErgPreferences Load() => LoadSaved() ?? new(200, [new(300, 55, true)]);

    public static ErgPreferences? LoadSaved()
    {
        try
        {
            if (File.Exists(PathName) && JsonSerializer.Deserialize<ErgPreferences>(File.ReadAllText(PathName)) is { } saved &&
                saved.Ftp is >= 1 and <= 1000 && ErgWorkout.IsValidPlan(saved.CustomIntervals))
            {
                var workouts = (saved.SavedWorkouts ?? [])
                    .Where(workout => workout?.Name is { Length: > 0 and <= ErgWorkout.MaximumNameLength } &&
                        !string.IsNullOrWhiteSpace(workout.Name) && ErgWorkout.IsValidPlan(workout.Intervals))
                    .DistinctBy(workout => workout.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                return saved with { SavedWorkouts = workouts };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    public void Save()
    {
        var path = PathName;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}

internal readonly record struct ErgPowerRange(short Minimum, short Maximum, ushort Increment)
{
    public static ErgPowerRange? Read(ReadOnlySpan<byte> data)
    {
        if (data.Length != 6) return null;
        short min = BinaryPrimitives.ReadInt16LittleEndian(data);
        short max = BinaryPrimitives.ReadInt16LittleEndian(data[2..]);
        ushort increment = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        return min <= max && max > 0 && increment > 0 ? new(min, max, increment) : null;
    }

    public bool TrySetpoint(int watts, out short setpoint)
    {
        setpoint = 0;
        if (watts < Math.Max(1, (int)Minimum) || watts > Maximum) return false;
        int steps = (int)Math.Round((watts - Minimum) / (double)Increment, MidpointRounding.AwayFromZero);
        setpoint = (short)(Minimum + Math.Min(steps, (Maximum - Minimum) / Increment) * Increment);
        return setpoint > 0;
    }

    public static byte[] TargetCommand(short watts) => [0x05, (byte)(watts & 0xFF), (byte)(watts >> 8)];
}
