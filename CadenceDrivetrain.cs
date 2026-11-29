using System.Buffers.Binary;
using System.Globalization;

namespace SuitoRide;

internal sealed record CadenceDrivetrain(bool Enabled, int[] Front, int[] Rear, double CountsPerCassetteTurn)
{
    public static CadenceDrivetrain Default { get; } = new(false, [], [], 24.8);
    public bool IsValid => Front is { Length: >= 1 and <= 2 } && Rear is { Length: >= 1 and <= 13 } &&
        Front.All(teeth => teeth is >= 8 and <= 100) && Rear.All(teeth => teeth is >= 8 and <= 100) &&
        CountsPerCassetteTurn is >= 0.1 and <= 1000;

    public double? Cadence(double counterRpm, int? front, int? rear)
    {
        if (Front.Length == 1) front = 1;
        if (front is not int a || rear is not int b ||
            a < 1 || a > Front.Length || b < 1 || b > Rear.Length) return null;
        double cadence = counterRpm / CountsPerCassetteTurn * Rear[b - 1] / Front[a - 1];
        return cadence is > 0 and <= 250 ? cadence : null;
    }

    public static int[] ParseTeeth(string text) => text.Split([' ', '\t', ',', ';', '/', '-'],
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(value => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int teeth) ? teeth : 0)
        .ToArray();
}

internal sealed class WheelCounter
{
    public static readonly TimeSpan Freshness = TimeSpan.FromSeconds(3);
    Sample? last;
    double? rpm;

    public readonly record struct Sample(uint Turns, ushort EventTime, DateTime Received);

    public static Sample? Read(ReadOnlySpan<byte> packet, DateTime received) =>
        packet.Length >= 7 && (packet[0] & 1) != 0
            ? new(BinaryPrimitives.ReadUInt32LittleEndian(packet[1..]), BinaryPrimitives.ReadUInt16LittleEndian(packet[5..]), received)
            : null;

    public double? RpmAt(DateTime now, TimeSpan freshness) =>
        last is { } sample && now - sample.Received <= freshness ? rpm : null;

    public void Update(Sample sample)
    {
        if (last is { } previous)
        {
            if (sample.Received < previous.Received) return;
            if (sample.Turns == previous.Turns && sample.EventTime == previous.EventTime) return;
            int ticks = unchecked((ushort)(sample.EventTime - previous.EventTime));
            rpm = sample.Received - previous.Received <= Freshness && sample.Turns > previous.Turns && ticks > 0
                ? (sample.Turns - previous.Turns) * 61440d / ticks
                : null;
        }
        last = sample;
    }

    public void Reset()
    {
        last = null;
        rpm = null;
    }
}
