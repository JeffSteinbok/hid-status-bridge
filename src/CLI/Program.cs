using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using HidStatusBridge;

const string usage = """
    hidstatus list
    hidstatus choices [--config <file>]
    hidstatus validate [template-directory]
    hidstatus dump <interface-index> <decimal-feature-id> [--offset <payload-index>]
    hidstatus check-config --config <file>
    hidstatus serve [--wait-for-address] [--watchdog] [--config <file>] [--bind <ip>] [--port <number>] [--templates <directory>]
    hidstatus version
    Dump reads one feature. Only mapped bytes and the optional single offset are visible.
    """;

if (args is [] or ["--help"] or ["-h"])
{
    Console.WriteLine(usage);
    return 0;
}

if (args is ["version"] or ["--version"])
{
    Console.WriteLine(typeof(ServerOptions).Assembly.GetName().Version?.ToString(3) ?? "unknown");
    return 0;
}

BridgeLog log;
try { log = new BridgeLog(Documents.User("logs")); }
catch (InvalidDataException e)
{
    // A relative HIDSTATUS_HOME is rejected before any log exists.
    Console.Error.WriteLine(e.Message);
    return 1;
}
using var logScope = log;
try
{
    var bundled = Documents.Bundled("templates");
    if (args[0] == "validate" && args.Length <= 2)
    {
        var count = new Catalog(args.Length == 2 ? args[1] : bundled, null).Templates.Count();
        if (count == 0) throw new InvalidDataException("No JSON templates found.");
        Console.WriteLine($"Validated {count} templates.");
        return 0;
    }

    if (args is ["check-config", "--config", _])
    {
        var settings = ServerOptions.Resolve(args[2], null, null, Environment.GetEnvironmentVariable);
        _ = new Catalog(bundled, settings.TemplateDirectory ?? Documents.User("templates"));
        Console.WriteLine($"Valid configuration. Selected IDs: {settings.DeviceIds.Count}.");
        return 0;
    }

    IHidPlatform platform = OperatingSystem.IsWindows() ? new WindowsPlatform()
        : OperatingSystem.IsMacOS() ? new MacPlatform()
        : throw new PlatformNotSupportedException("HID access requires Windows.");
    if (args is ["list"])
    {
        Print(platform.Discover().Select(d => d.Info));
        return 0;
    }


    if (args is ["choices"] or ["choices", "--config", _])
    {
        var options = ServerOptions.Resolve(args.Length == 3 ? args[2] : null, null, null,
            Environment.GetEnvironmentVariable);
        var catalog = new Catalog(bundled, options.TemplateDirectory ?? Documents.User("templates"));
        Print(DeviceSelection.Choices(platform, catalog));
        return 0;
    }

    if (args[0] == "dump" && args.Length is 3 or 5 && int.TryParse(args[1], out var index)
        && byte.TryParse(args[2], out var id))
    {
        int? sample = null;
        if (args.Length == 5)
        {
            if (args[3] != "--offset" || !int.TryParse(args[4], out var offset) || offset < 1)
                throw new InvalidDataException("--offset must be a positive integer.");
            sample = offset;
        }
        var device = platform.Discover().SingleOrDefault(d => d.Info.InterfaceIndex == index)
            ?? throw new InvalidDataException("Unknown interface index. Run list again.");
        var catalog = new Catalog(bundled, Documents.User("templates"));
        var bytes = Reports.Mask(id, device.ReadFeature(id), catalog.Match(device.Info), sample);
        Print(new { device.Info, id, bytes });
        return 0;
    }
    if (args[0] == "serve")
    {
        var flags = new Dictionary<string, string>();
        for (int i = 1; i < args.Length; i++)
        {
            var key = args[i];
            if (key is "--wait-for-address" or "--watchdog")
            {
                if (!flags.TryAdd(key, "")) throw new InvalidDataException(usage);
            }
            else if (key is not ("--config" or "--bind" or "--port" or "--templates") || ++i >= args.Length
                || !flags.TryAdd(key, args[i]))
                throw new InvalidDataException(usage);
        }
        var options = ServerOptions.Resolve(flags.GetValueOrDefault("--config"), flags.GetValueOrDefault("--bind"),
            flags.GetValueOrDefault("--port"), Environment.GetEnvironmentVariable, flags.GetValueOrDefault("--templates"));
        var catalog = new Catalog(bundled, options.TemplateDirectory ?? Documents.User("templates"));
        if (flags.ContainsKey("--wait-for-address")) await WaitForAddress(options.BindAddress);
        Action? timeout = flags.ContainsKey("--watchdog") ? () =>
        {
            try { log.ScanTimedOut(); }
            finally { Environment.Exit(70); }
        } : null;
        await using var app = Rest.Build(options, platform, catalog, log,
            OperatingSystem.IsWindows() ? WindowsPlatform.ConfigureService : null, scanTimeout: timeout);
        await app.RunAsync();
        return 0;
    }
    throw new InvalidDataException(usage);
}
catch (Exception e)
{
    log.Failed(e);
    Console.Error.WriteLine(e switch
    {
        InvalidDataException or PlatformNotSupportedException => e.Message,
        IOException or UnauthorizedAccessException => "Check file permissions, feature ID, device access and port availability.",
        _ => "Unexpected error. Check the structured log for the error type."
    });
    return 1;
}

static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value, Documents.Json));

static async Task WaitForAddress(IPAddress address)
{
    if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        return;

    // DHCP may still be assigning the configured address at login. Never substitute another bind.
    for (var attempt = 0; ; attempt++)
    {
        if (NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .Any(entry => entry.Address.Equals(address) && (!OperatingSystem.IsWindows() ||
                entry.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred))) return;
        if (attempt == 60) throw new TimeoutException("The configured bind address did not become available.");
        await Task.Delay(TimeSpan.FromSeconds(2));
    }
}
