using System.IO;
using System.Text;

namespace SuitoRide;

internal static class FitExporter
{
    const byte Enum = 0x00, UInt8 = 0x02, String = 0x07, SInt32 = 0x85, UInt16 = 0x84, UInt32 = 0x86;
    const byte Timestamp = 253, MessageIndex = 254;
    const int Cycling = 2, IndoorCycling = 6, VirtualActivity = 58;
    const int Timer = 0, Start = 0, Stop = 1, StopAll = 4;
    const int SessionEvent = 8, LapEvent = 9, ActivityEvent = 26;
    static readonly DateTimeOffset Epoch = new(1989, 12, 31, 0, 0, 0, TimeSpan.Zero);

    // FIT global message and field numbers from the activity profile.
    static readonly Layout FileId = new(0, 0, (0, Enum), (1, UInt16), (2, UInt16), (4, UInt32));
    static readonly Layout TrainerDeviceInfo = new(9, 23, (Timestamp, UInt32), (0, UInt8), (2, UInt16), (25, Enum));
    static readonly Layout Sport = new(1, 12, (0, Enum), (1, Enum));
    static readonly Layout Event = new(2, 21, (Timestamp, UInt32), (0, Enum), (1, Enum));
    static readonly Layout Record = new(3, 20, (Timestamp, UInt32), (0, SInt32), (1, SInt32),
        (2, UInt16), (78, UInt32), (5, UInt32), (6, UInt16), (73, UInt32),
        (7, UInt16), (4, UInt8), (3, UInt8));
    static readonly Layout Lap = new(4, 19, (MessageIndex, UInt16), (Timestamp, UInt32),
        (0, Enum), (1, Enum), (2, UInt32), (7, UInt32), (8, UInt32), (9, UInt32),
        (21, UInt16), (22, UInt16));
    static readonly Layout ErgLap = new(4, 19, (MessageIndex, UInt16), (Timestamp, UInt32),
        (0, Enum), (1, Enum), (2, UInt32), (7, UInt32), (8, UInt32), (9, UInt32),
        (15, UInt8), (16, UInt8), (19, UInt16), (20, UInt16), (24, Enum), (71, UInt16));
    static readonly Layout Workout = new(7, 26, (4, Enum), (6, UInt16), (11, Enum));
    static readonly Layout WorkoutStep = new(8, 27, (MessageIndex, UInt16), (1, Enum), (2, UInt32),
        (3, Enum), (4, UInt32), (5, UInt32), (6, UInt32));
    static readonly Layout Session = new(5, 18, (MessageIndex, UInt16), (Timestamp, UInt32),
        (0, Enum), (1, Enum), (2, UInt32), (5, Enum), (6, Enum), (7, UInt32), (8, UInt32),
        (9, UInt32), (20, UInt16), (22, UInt16), (23, UInt16), (25, UInt16), (26, UInt16));
    static readonly Layout Activity = new(6, 34, (Timestamp, UInt32), (0, UInt32), (1, UInt16),
        (2, Enum), (3, Enum), (4, Enum));

    public static byte[] Create(RideRecord ride)
    {
        int subSport = ride.IndoorWorkout ? IndoorCycling : VirtualActivity;
        long duration = Encode(ride.DurationSeconds, 1000, uint.MaxValue);
        long distance = Encode(ride.DistanceMeters, 100, uint.MaxValue);
        long start = (ride.StartedAt - Epoch).Ticks / TimeSpan.TicksPerSecond;
        long lastSecond = (long)Math.Max(1, Math.Ceiling(ride.DurationSeconds));
        if (ride.DurationSeconds <= 0 || duration == uint.MaxValue || distance == uint.MaxValue ||
            start < 0x10000000 || start + lastSecond >= uint.MaxValue)
            throw new InvalidDataException(UiText.Get("Jízda nemá platný čas nebo vzdálenost."));

        long end = start + lastSecond;
        var points = BuildPoints(ride, lastSecond);
        var intervals = RideIntervalSummary.Build(ride);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(new byte[14]);

        FileId.Define(writer);
        FileId.Write(writer, [4, 255, 1, start]); // Activity file, manufacturer Development.
        WriteTrainerDeviceInfo(writer, start, ride.TrainerName);
        Sport.Define(writer);
        Sport.Write(writer, [Cycling, subSport]);
        if (intervals.Length > 0) WriteWorkout(writer, ride.RouteName, intervals);
        Event.Define(writer);
        Event.Write(writer, [start, Timer, Start]);

        double ascent = 0, descent = 0;
        double? previousAltitude = null;
        Record.Define(writer);
        foreach (var point in points)
        {
            var position = point.Position;
            double? altitude = position?.AltitudeMeters;
            if (altitude.HasValue && !double.IsFinite(altitude.Value)) altitude = null;
            if (altitude is double current && previousAltitude is double previous)
            {
                ascent += Math.Max(0, current - previous);
                descent += Math.Max(0, previous - current);
            }
            previousAltitude = altitude;
            Record.Write(writer, [
                start + (long)point.ElapsedSeconds,
                Semicircles(position?.Latitude), Semicircles(position?.Longitude),
                Encode(altitude + 500, 5, ushort.MaxValue), Encode(altitude + 500, 5, uint.MaxValue),
                Encode(point.DistanceMeters, 100, uint.MaxValue),
                Encode(point.SpeedKmh / 3.6, 1000, ushort.MaxValue), Encode(point.SpeedKmh / 3.6, 1000, uint.MaxValue),
                Encode(point.PowerWatts, 1, ushort.MaxValue), Encode(point.CadenceRpm, 1, byte.MaxValue),
                Encode(point.HeartRateBpm is > 0 ? point.HeartRateBpm : null, 1, byte.MaxValue)
            ]);
        }

        var up = Encode(ascent, 1, ushort.MaxValue);
        var down = Encode(descent, 1, ushort.MaxValue);
        Event.Write(writer, [end, Timer, StopAll]);
        if (intervals.Length > 0)
            WriteErgLaps(writer, start, end, intervals);
        else
        {
            Lap.Define(writer);
            Lap.Write(writer, [0, end, LapEvent, Stop, start, duration, duration, distance, up, down]);
        }
        Session.Define(writer);
        Session.Write(writer, [0, end, SessionEvent, Stop, start, Cycling, subSport, duration,
            duration, distance, Encode(ride.AveragePowerWatts, 1, ushort.MaxValue), up, down, 0, Math.Max(1, intervals.Length)]);
        Activity.Define(writer);
        Activity.Write(writer, [end, duration, 1, 0, ActivityEvent, Stop]);

        int length = checked((int)stream.Length);
        stream.Position = 0;
        writer.Write((byte)14);
        writer.Write((byte)0x20); // FIT protocol 2.0.
        writer.Write((ushort)2100); // FIT profile 21.00.
        writer.Write((uint)(length - 14));
        writer.Write(".FIT"u8);
        writer.Write(FitCrc.Calculate(stream.GetBuffer().AsSpan(0, 12)));
        stream.Position = length;
        writer.Write(FitCrc.Calculate(stream.GetBuffer().AsSpan(0, length)));
        return stream.ToArray();
    }

    static void WriteTrainerDeviceInfo(BinaryWriter writer, long start, string? trainerName)
    {
        if (string.IsNullOrWhiteSpace(trainerName)) return;

        const int EliteManufacturer = 86, TrainerIndex = 1, BluetoothLowEnergy = 3;
        string name = trainerName.Trim();
        ushort manufacturer = ushort.MaxValue;
        var model = name.StartsWith("Elite ", StringComparison.OrdinalIgnoreCase) ? name[6..].TrimStart() : name;
        if (model.Equals("Suito-T", StringComparison.OrdinalIgnoreCase) ||
            model.StartsWith("Suito-T ", StringComparison.OrdinalIgnoreCase))
        {
            name = "Elite Suito-T";
            manufacturer = EliteManufacturer;
        }
        else if (model.Equals("Suito", StringComparison.OrdinalIgnoreCase) ||
                 model.StartsWith("Suito ", StringComparison.OrdinalIgnoreCase))
        {
            name = "Elite Suito";
            manufacturer = EliteManufacturer;
        }

        var bytes = FitText(name.Replace('\0', ' '));
        TrainerDeviceInfo.Define(writer, (27, (byte)(bytes.Length + 1)));
        TrainerDeviceInfo.Write(writer, [start, TrainerIndex, manufacturer, BluetoothLowEnergy], bytes, bytes.Length + 1);
    }

    static void WriteWorkout(BinaryWriter writer, string name, RideIntervalSummary[] intervals)
    {
        const int TimeDuration = 0, PowerTarget = 4, CustomTarget = 0, AbsolutePowerOffset = 1000;
        var nameBytes = FitText(name);
        Workout.Define(writer, (8, (byte)(nameBytes.Length + 1)));
        Workout.Write(writer, [Cycling, intervals.Length, IndoorCycling], nameBytes, nameBytes.Length + 1);

        var notes = intervals.Select((interval, i) => FitText(interval.Describe(i + 1))).ToArray();
        int noteSize = notes.Max(note => note.Length) + 1;
        WorkoutStep.Define(writer, (8, (byte)noteSize));
        for (int i = 0; i < intervals.Length; i++)
        {
            var interval = intervals[i].Interval;
            int watts = AbsolutePowerOffset + interval.TargetWatts;
            WorkoutStep.Write(writer, [i, TimeDuration, interval.PlannedSeconds * 1000,
                PowerTarget, CustomTarget, watts, watts], notes[i], noteSize);
        }
    }

    static void WriteErgLaps(BinaryWriter writer, long start, long end, RideIntervalSummary[] intervals)
    {
        const int TimeTrigger = 1, SessionEndTrigger = 7;
        ErgLap.Define(writer);
        long lapStart = start;
        for (int i = 0; i < intervals.Length; i++)
        {
            var interval = intervals[i];
            bool last = i == intervals.Length - 1;
            long lapEnd = last ? end : start + (long)Math.Round(interval.EndSeconds);
            long duration = Encode(interval.Duration, 1000, uint.MaxValue);
            ErgLap.Write(writer, [i, lapEnd, LapEvent, Stop, lapStart, duration, duration,
                Encode(interval.Distance, 100, uint.MaxValue),
                Encode(interval.AverageHeartRate, 1, byte.MaxValue), Encode(interval.MaxHeartRate, 1, byte.MaxValue),
                Encode(interval.AveragePower, 1, ushort.MaxValue), Encode(interval.MaxPower, 1, ushort.MaxValue),
                last ? SessionEndTrigger : TimeTrigger, i]);
            lapStart = lapEnd;
        }
    }

    static byte[] FitText(string value)
    {
        Span<byte> buffer = stackalloc byte[254]; // Field size is one byte and includes the terminating zero.
        Encoding.UTF8.GetEncoder().Convert(value, buffer, true, out _, out int bytes, out _);
        return buffer[..bytes].ToArray();
    }

    static List<RideSample> BuildPoints(RideRecord ride, long lastSecond)
    {
        List<RideSample> points = [new(0, 0, null, null, null, Position: ValidPosition(ride.StartPosition))];
        double lastDistance = 0;
        foreach (var sample in (ride.Samples ?? []).OrderBy(sample => sample.ElapsedSeconds))
        {
            if (!double.IsFinite(sample.ElapsedSeconds) || sample.ElapsedSeconds < 0 ||
                sample.ElapsedSeconds > ride.DurationSeconds || !double.IsFinite(sample.DistanceMeters))
                continue;

            long second = Math.Clamp((long)Math.Round(sample.ElapsedSeconds), 0, lastSecond);
            lastDistance = Math.Clamp(sample.DistanceMeters, lastDistance, ride.DistanceMeters);
            var position = ValidPosition(sample.Position);
            var point = sample with { ElapsedSeconds = second, DistanceMeters = lastDistance, Position = position };
            if (second == 0)
                points[0] = point with { DistanceMeters = 0, Position = points[0].Position ?? position };
            else if (second == points[^1].ElapsedSeconds)
                points[^1] = point with { Position = position ?? points[^1].Position };
            else
                points.Add(point);
        }

        var finish = ValidPosition(ride.EndPosition);
        if (points[^1].ElapsedSeconds == lastSecond)
            points[^1] = points[^1] with { DistanceMeters = ride.DistanceMeters, Position = finish ?? points[^1].Position };
        else
            points.Add(new(lastSecond, ride.DistanceMeters, null, null, null, Position: finish));
        return points;
    }

    static RidePosition? ValidPosition(RidePosition? position) =>
        position is { Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180 } ? position : null;

    static int Semicircles(double? degrees)
    {
        if (degrees is not double value) return int.MaxValue;
        if (value == 180) return int.MinValue;
        return (int)Math.Min(int.MaxValue - 1, Math.Round(value * (2147483648d / 180)));
    }

    static long Encode(double? value, double scale, long invalid)
    {
        if (value is not double number || number < 0 || !double.IsFinite(number)) return invalid;
        double scaled = Math.Round(number * scale, MidpointRounding.AwayFromZero);
        return scaled < invalid ? (long)scaled : invalid;
    }

    sealed class Layout(byte local, ushort global, params (byte Number, byte Type)[] fields)
    {
        public void Define(BinaryWriter writer, (byte Number, byte Size)? textField = null)
        {
            writer.Write((byte)(0x40 | local));
            writer.Write((byte)0); // Reserved.
            writer.Write((byte)0); // Little endian.
            writer.Write(global);
            writer.Write((byte)(fields.Length + (textField.HasValue ? 1 : 0)));
            foreach (var (number, type) in fields)
            {
                writer.Write(number);
                writer.Write(type switch { UInt16 => (byte)2, UInt32 or SInt32 => (byte)4, _ => (byte)1 });
                writer.Write(type);
            }
            if (textField is { } field)
            {
                writer.Write(field.Number);
                writer.Write(field.Size);
                writer.Write(String);
            }
        }

        public void Write(BinaryWriter writer, ReadOnlySpan<long> values, byte[]? text = null, int textSize = 0)
        {
            if (values.Length != fields.Length) throw new ArgumentException("Invalid FIT message length.");
            writer.Write(local);
            for (int i = 0; i < values.Length; i++)
            {
                switch (fields[i].Type)
                {
                    case UInt16: writer.Write((ushort)values[i]); break;
                    case UInt32: writer.Write((uint)values[i]); break;
                    case SInt32: writer.Write((int)values[i]); break;
                    default: writer.Write((byte)values[i]); break;
                }
            }
            if (text != null)
            {
                writer.Write(text);
                for (int i = text.Length; i < textSize; i++) writer.Write((byte)0);
            }
        }
    }
}
