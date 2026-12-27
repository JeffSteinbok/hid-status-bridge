using System.Text.RegularExpressions;

namespace HidStatusBridge;

public record EntityHint(string? Kind, string? Name, string? Icon);

public record EntityMetadata(string Name, string Platform, string? Unit = null,
    string? DeviceClass = null, string? StateClass = null, string? Category = null,
    string? Icon = null, string? IconOn = null, string? IconOff = null, bool ZeroMeansDisabled = false)
{
    private static readonly Dictionary<string, EntityMetadata> Kinds = new(StringComparer.Ordinal)
    {
        ["batteryPercent"] = new("Battery", "sensor", "%", "battery", "measurement"),
        ["runtimeSeconds"] = new("Remaining runtime", "sensor", "s", "duration", "measurement"),
        ["acPowerConnected"] = new("AC power", "binary_sensor", DeviceClass: "power"),
        ["batteryCharging"] = new("Charging", "binary_sensor", DeviceClass: "battery_charging"),
        ["batteryFull"] = new("Battery full", "binary_sensor", Icon: "mdi:battery",
            IconOn: "mdi:battery-check", IconOff: "mdi:battery-outline"),
        ["belowCapacity"] = new("Low battery", "binary_sensor", DeviceClass: "battery"),
        ["inputVoltage"] = new("Input voltage", "sensor", "V", "voltage", "measurement"),
        ["outputVoltage"] = new("Output voltage", "sensor", "V", "voltage", "measurement"),
        ["loadPercent"] = new("Load", "sensor", "%", StateClass: "measurement", Icon: "mdi:gauge"),
        ["nominalWatts"] = new("Rated power", "sensor", "W", "power", Category: "diagnostic"),
        ["outputWatts"] = new("Output power", "sensor", "W", "power", "measurement"),
        ["keyRows"] = new("Key rows", "sensor", Category: "diagnostic", Icon: "mdi:grid"),
        ["keyColumns"] = new("Key columns", "sensor", Category: "diagnostic", Icon: "mdi:grid"),
        ["keyWidthPixels"] = Pixels("Key width"),
        ["keyHeightPixels"] = Pixels("Key height"),
        ["lcdWidthPixels"] = Pixels("LCD width"),
        ["lcdHeightPixels"] = Pixels("LCD height"),
        ["sleepTimeoutSeconds"] = new("Sleep timeout", "sensor", "s", "duration",
            Category: "diagnostic", Icon: "mdi:timer-outline", ZeroMeansDisabled: true)
    };

    private static EntityMetadata Pixels(string name) =>
        new(name, "sensor", "px", Category: "diagnostic", Icon: "mdi:monitor");

    public static void Validate(Template template)
    {
        if (template.Entities == null) return;
        foreach (var (key, hint) in template.Entities)
        {
            if (!template.Reports.TryGetValue(key, out var field))
                throw new InvalidDataException($"No report field for entities.{key}.");
            if (hint.Kind is not (null or "generic") &&
                (!Kinds.TryGetValue(hint.Kind, out var type) || type.Platform != PlatformFor(field)))
                throw new InvalidDataException($"Invalid kind for entities.{key}.");
        }
    }

    private static string PlatformFor(Field field) => field.Type == "bit" ? "binary_sensor" : "sensor";

    public static EntityMetadata Describe(Template template, string key)
    {
        var hint = template.Entities?.GetValueOrDefault(key);
        var platform = PlatformFor(template.Reports[key]);
        var metadata = Kinds.GetValueOrDefault(hint?.Kind ?? key);
        if (metadata == null || metadata.Platform != platform)
        {
            var label = Regex.Replace(key, "([a-z0-9])([A-Z])", "$1 $2");
            metadata = new(char.ToUpperInvariant(label[0]) + label[1..], platform);
        }
        if (hint?.Icon != null)
            metadata = metadata with { Icon = hint.Icon, IconOn = null, IconOff = null };
        return metadata with { Name = hint?.Name ?? metadata.Name };
    }
}
