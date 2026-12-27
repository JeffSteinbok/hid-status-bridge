using System.Buffers.Binary;

namespace HidStatusBridge;

public record Device(int InterfaceIndex, string Vid, string Pid, int? UsagePage, int? Usage,
    int? FeatureLength, IReadOnlyList<byte> FeatureIds);

public interface IHidPlatform
{
    IEnumerable<IHidInterface> Discover();
}

public interface IHidInterface
{
    Device Info { get; }
    // Private input to bridge identity only. Never include in Device or Status.
    string? ReadSerial() => null;
    byte[] ReadFeature(byte id);
}

public record Field(byte Id, int Offset, string Type, int? Bit, bool LengthPrefixed = false, int? Minimum = null);
public record Template(string Vendor, string Model, string Vid, string Pid, int UsagePage,
    Dictionary<string, Field> Reports)
{
    public Dictionary<string, EntityHint>? Entities { get; init; }
}
public record Status(string Vendor, string Model, string Vid, string Pid,
    Dictionary<string, object> Attributes, List<string> Unavailable);

public static class Reports
{
    public static Status Decode(Template template, Func<byte, byte[]> read, Action<byte> readFailed)
    {
        var status = new Status(template.Vendor, template.Model, template.Vid, template.Pid, [], []);
        foreach (var group in template.Reports.GroupBy(pair => pair.Value.Id))
        {
            byte[] data;
            try { data = read(group.Key); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                readFailed(group.Key);
                data = [];
            }
            foreach (var (name, field) in group)
            {
                if (data.Length < field.Offset + Width(field) || data[0] != field.Id ||
                    (field.LengthPrefixed && data[field.Offset - 1] != Width(field)))
                {
                    status.Unavailable.Add(name);
                    continue;
                }
                object value = field.Type switch
                {
                    "u8" => data[field.Offset],
                    "u16le" => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(field.Offset)),
                    "i32le" => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(field.Offset)),
                    "bit" => (data[field.Offset] & (1 << field.Bit!.Value)) != 0,
                    _ => throw new InvalidDataException("Unknown field type.")
                };
                if (field.Minimum is int minimum && Convert.ToInt32(value) < minimum)
                    status.Unavailable.Add(name);
                else
                    status.Attributes[name] = value;
            }
        }
        return status;
    }

    private static int Width(Field field) => field.Type switch
    {
        "i32le" => 4,
        "u16le" => 2,
        _ => 1
    };

    public static string[] Mask(byte id, byte[] data, Template? template, int? sampleOffset)
    {
        if (data.Length == 0 || data[0] != id)
            throw new IOException("Unexpected report ID.");
        var result = Enumerable.Repeat("**", data.Length).ToArray();
        result[0] = id.ToString("X2");
        if (sampleOffset is int offset)
        {
            if (offset < 1 || offset >= data.Length)
                throw new InvalidDataException("Sample offset must be inside the report payload.");
            result[offset] = data[offset].ToString("X2");
        }
        if (template != null)
            foreach (var field in template.Reports.Values.Where(f => f.Id == id))
                for (int i = field.Offset; i < field.Offset + Width(field) && i < data.Length; i++)
                    result[i] = data[i].ToString("X2");
        return result;
    }
}
