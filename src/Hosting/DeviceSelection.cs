namespace HidStatusBridge;

internal record SelectedDevice(IHidInterface Device, Template Template, string TemplateId, string Id);

public record DeviceChoice(int InterfaceIndex, string Vendor, string Model, string? DeviceId);

public static class DeviceSelection
{
    internal static string Profile => Documents.Home is { } home ? Path.Combine(home, "identity") : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HidStatusBridge", "identity");

    // Local CLI only. Never serialize the interface or its private identity inputs.
    public static IEnumerable<DeviceChoice> Choices(IHidPlatform platform, Catalog catalog, string? directory = null) =>
        Scan(platform, catalog, new BridgeIdentity(directory ?? Profile))
            .Select(m => new DeviceChoice(m.Device.Info.InterfaceIndex, m.Template.Vendor, m.Template.Model, m.Id));

    internal static IEnumerable<SelectedDevice> Select(IHidPlatform platform, Catalog catalog,
        BridgeIdentity identity, IReadOnlySet<string> allowed)
    {
        if (allowed.Count == 0) yield break;
        foreach (var (device, template, templateId, id) in Scan(platform, catalog, identity))
            if (id != null && allowed.Contains(id))
                yield return new(device, template, templateId, id);
    }

    // Complete collision detection before releasing even the first match to a feature reader.
    private static IEnumerable<(IHidInterface Device, Template Template, string TemplateId, string? Id)>
        Scan(IHidPlatform platform, Catalog catalog, BridgeIdentity identity)
    {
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
        foreach (var (device, template, templateId, id) in matches)
            yield return (device, template, templateId, id != null && !ambiguous.Contains(id) ? id : null);
    }
}
