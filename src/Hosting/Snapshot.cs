using System.Security.Cryptography;
using System.Text;

namespace HidStatusBridge;

// A profile-local secret keeps short serials out of both the API and offline guessing attacks.
internal sealed class BridgeIdentity(string directory)
{
    private readonly byte[] key = LoadKey(directory);

    private static byte[] LoadKey(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "bridge.key");
        if (!File.Exists(path))
        {
            var temporary = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                File.WriteAllBytes(temporary, RandomNumberGenerator.GetBytes(32));
                try { File.Move(temporary, path); }
                catch (IOException) when (File.Exists(path)) { } // Another host initialized first.
            }
            finally { File.Delete(temporary); }
        }
        var bytes = File.ReadAllBytes(path);
        return bytes.Length == 32 ? bytes : throw new InvalidDataException("Invalid bridge key.");
    }

    public string Token(string input) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(input)))[..32];

    // A duplicate must remain unsafe when just one of the pair returns after restart.
    public HashSet<string> Ambiguous(IEnumerable<string?> ids)
    {
        foreach (var group in ids.OfType<string>().GroupBy(id => id).Where(g => g.Count() > 1))
            using (File.Open(Path.Combine(directory, group.Key + ".ambiguous"), FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.ReadWrite)) { }
        return Directory.EnumerateFiles(directory, "*.ambiguous")
            .Select(path => Path.GetFileNameWithoutExtension(path)).ToHashSet();
    }
}

internal record Reading(string Type, object? Value, bool Available, EntityMetadata Entity);
internal record SnapshotDevice(string? DeviceId, bool Ambiguous, string Manufacturer, string Model,
    string TemplateId, string SuggestedName, bool Available, Dictionary<string, Reading> Fields);

internal record Snapshot(int SchemaVersion, string BridgeId, DateTimeOffset SampledAt,
    DateTimeOffset ExpiresAt, bool Stale, int PollIntervalSeconds, List<SnapshotDevice> Devices)
{
    public const int PollSeconds = 30;

    public static Snapshot Read(IHidPlatform platform, Catalog catalog, BridgeIdentity identity,
        BridgeLog log, TimeProvider clock)
    {
        var sampledAt = clock.GetUtcNow();
        var expiresAt = sampledAt.AddSeconds(3 * PollSeconds);
        var matches = new List<(IHidInterface Device, Template Template, string TemplateId, string? Id)>();
        foreach (var device in platform.Discover())
        {
            if (catalog.Match(device.Info) is not { } template) continue;
            var templateId = FormattableString.Invariant($"{template.Vid}:{template.Pid}:{template.UsagePage}");
            var serial = device.ReadSerial()?.Trim();
            var id = string.IsNullOrEmpty(serial) || serial.All(c => c == '0')
                ? null : identity.Token($"device:{templateId}:{serial}");
            matches.Add((device, template, templateId, id));
        }

        var ambiguous = identity.Ambiguous(matches.Select(m => m.Id));
        var devices = new List<SnapshotDevice>();
        foreach (var (device, template, templateId, id) in matches)
        {
            var deviceId = id != null && !ambiguous.Contains(id) ? id : null;
            var status = Reports.Decode(template, device.ReadFeature, log.ReadFailed);
            var fields = new Dictionary<string, Reading>();
            foreach (var (key, field) in template.Reports)
            {
                var available = status.Attributes.TryGetValue(key, out var value);
                fields[key] = new(field.Type == "bit" ? "boolean" : "integer", value,
                    available, EntityMetadata.Describe(template, key));
            }
            var name = $"{template.Vendor} {template.Model}";
            if (deviceId != null) name += $" {deviceId[..6]}";
            devices.Add(new(deviceId, deviceId == null, template.Vendor, template.Model,
                templateId, name, status.Attributes.Count > 0, fields));
        }
        return new(1, identity.Token("bridge"), sampledAt, expiresAt,
            clock.GetUtcNow() >= expiresAt, PollSeconds, devices);
    }
}
