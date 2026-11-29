using System.Buffers.Binary;
using System.IO;

namespace SuitoRide;

// Reads native FIT Activity time and GPS fields for the reference ride matcher.
internal static class FitReferenceReader
{
    const int MaxFileBytes = 32 * 1024 * 1024;
    const int MaxPoints = 500_000;
    const byte TimestampField = 253;
    const double SemicircleDegrees = 180d / 2147483648;
    readonly record struct Field(byte Number, byte Size, byte Type);
    sealed record Definition(ushort Message, bool BigEndian, Field[] Fields, int DeveloperBytes);

    public static ReferenceSource Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is < 14 or > MaxFileBytes) throw InvalidFit();
        byte[] bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);

        int headerSize = bytes[0];
        if (headerSize < 12 || headerSize > bytes.Length - 2 || !bytes.AsSpan(8, 4).SequenceEqual(".FIT"u8))
            throw InvalidFit();
        uint dataBytes = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
        if (dataBytes != bytes.Length - headerSize - 2 || FitCrc.Calculate(bytes) != 0)
            throw InvalidFit();

        var points = ReadPoints(bytes.AsSpan(headerSize, (int)dataBytes));
        return new(Path.GetFileNameWithoutExtension(path), points);
    }

    static List<ReferencePoint> ReadPoints(ReadOnlySpan<byte> data)
    {
        var definitions = new Definition?[16];
        var points = new List<ReferencePoint>();
        byte? fileType = null;
        uint? lastTimestamp = null, start = null;
        while (!data.IsEmpty)
        {
            byte header = Take(ref data, 1)[0];
            bool compressed = (header & 0x80) != 0;
            int local = compressed ? (header >> 5) & 3 : header & 15;
            if (!compressed && (header & 0x40) != 0)
            {
                definitions[local] = ReadDefinition(ref data, (header & 0x20) != 0);
                continue;
            }

            var definition = definitions[local] ?? throw InvalidFit();
            uint? time = compressed ? ExpandTimestamp(lastTimestamp, header & 31) : null;
            int latitude = int.MaxValue, longitude = int.MaxValue;
            foreach (var field in definition.Fields)
            {
                if (compressed && field is { Number: TimestampField, Size: 4, Type: 0x86 }) continue;
                var raw = Take(ref data, field.Size);
                if (field is { Number: TimestampField, Size: 4, Type: 0x86 })
                {
                    uint value = ReadUInt32(raw, definition.BigEndian);
                    if (value != uint.MaxValue) time = value;
                }
                if (definition.Message == 0 && field is { Number: 0, Size: 1, Type: 0 })
                    fileType = raw[0];
                if (definition.Message == 20 && field is { Size: 4, Type: 0x85 })
                {
                    if (field.Number == 0) latitude = unchecked((int)ReadUInt32(raw, definition.BigEndian));
                    if (field.Number == 1) longitude = unchecked((int)ReadUInt32(raw, definition.BigEndian));
                }
            }
            Take(ref data, definition.DeveloperBytes);
            if (!time.HasValue) continue;
            lastTimestamp = time;
            if (definition.Message != 20) continue;

            start ??= time;
            if (time.Value < start.Value || points.Count >= MaxPoints) throw InvalidFit();
            RidePosition? position = latitude == int.MaxValue || longitude == int.MaxValue
                ? null : new(latitude * SemicircleDegrees, longitude * SemicircleDegrees, 0);
            points.Add(new(time.Value - start.Value, position));
        }
        if (fileType != 4) throw InvalidFit();
        return points;
    }

    static Definition ReadDefinition(ref ReadOnlySpan<byte> data, bool hasDeveloperFields)
    {
        var header = Take(ref data, 5);
        if (header[1] > 1) throw InvalidFit();
        bool bigEndian = header[1] == 1;
        ushort message = bigEndian
            ? BinaryPrimitives.ReadUInt16BigEndian(header[2..])
            : BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);
        var fields = new Field[header[4]];
        for (int i = 0; i < fields.Length; i++)
        {
            var entry = Take(ref data, 3);
            fields[i] = new(entry[0], entry[1], entry[2]);
        }

        int developerBytes = 0;
        if (hasDeveloperFields)
        {
            int count = Take(ref data, 1)[0];
            for (int i = 0; i < count; i++) developerBytes += Take(ref data, 3)[1];
        }
        return new(message, bigEndian, fields, developerBytes);
    }

    static uint ExpandTimestamp(uint? previous, int offset)
    {
        if (previous is not uint last) throw InvalidFit();
        uint difference = ((uint)offset - (last & 31)) & 31;
        if (last >= uint.MaxValue - difference) throw InvalidFit();
        return last + difference;
    }

    static uint ReadUInt32(ReadOnlySpan<byte> value, bool bigEndian) => bigEndian
        ? BinaryPrimitives.ReadUInt32BigEndian(value)
        : BinaryPrimitives.ReadUInt32LittleEndian(value);

    static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> input, int length)
    {
        if (input.Length < length) throw InvalidFit();
        var taken = input[..length];
        input = input[length..];
        return taken;
    }

    static InvalidDataException InvalidFit() => new(UiText.Get("Soubor FIT není platný záznam aktivity."));
}
