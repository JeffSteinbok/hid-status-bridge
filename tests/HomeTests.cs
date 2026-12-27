using System.Text.Json.Nodes;
using HidStatusBridge;

namespace HidStatusBridge.Tests;

// Mutates a process-wide environment variable, so it must not share a collection with other tests.
[Collection("HIDSTATUS_HOME")]
public sealed class HomeTests : IDisposable
{
    private readonly string? previous = Environment.GetEnvironmentVariable("HIDSTATUS_HOME");
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("hidstatus-home");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("HIDSTATUS_HOME", previous);
        temp.Delete(true);
    }

    [Fact]
    public void ExplicitHomeRelocatesLogsTemplatesAndIdentity()
    {
        Environment.SetEnvironmentVariable("HIDSTATUS_HOME", temp.FullName);
        Assert.Equal(Path.Combine(temp.FullName, "logs"), Documents.User("logs"));
        Assert.Equal(Path.Combine(temp.FullName, "templates"), Documents.User("templates"));
    }

    [Fact]
    public void WithoutHomeDefaultsStayUnderPerUserFolders()
    {
        Environment.SetEnvironmentVariable("HIDSTATUS_HOME", null);
        Assert.Contains("HidStatusBridge", Documents.User("logs"));
        Environment.SetEnvironmentVariable("HIDSTATUS_HOME", "");
        Assert.Contains("HidStatusBridge", Documents.User("logs"));
    }

    [Fact]
    public void RelativeHomeIsRejected()
    {
        Environment.SetEnvironmentVariable("HIDSTATUS_HOME", "relative");
        Assert.Throws<InvalidDataException>(() => Documents.User("logs"));
        Assert.Throws<InvalidDataException>(() => DeviceSelection.Choices(new Platform(), new Catalog(Documents.Bundled("templates"), null)));
    }

    private sealed class Unit : IHidInterface
    {
        public Device Info { get; } = new(17, "0x0764", "0x0601", 132, 4, 5, [8, 11]);
        public string? ReadSerial() => "serial-one";
        public byte[] ReadFeature(byte id) => id switch { 8 => [8, 90, 0, 0], 11 => [11, 0], _ => throw new IOException() };
    }

    private sealed class Platform : IHidPlatform
    {
        public IEnumerable<IHidInterface> Discover() => [new Unit()];
    }

    private async Task<(string BridgeId, string DeviceId)> Run(string home)
    {
        Environment.SetEnvironmentVariable("HIDSTATUS_HOME", home);
        var catalog = new Catalog(Documents.Bundled("templates"), null);
        var deviceId = DeviceSelection.Choices(new Platform(), catalog).Single().DeviceId!;
        using var log = new BridgeLog(Path.Combine(home, "logs"));
        await using var app = Rest.Build(new(System.Net.IPAddress.Loopback, 0) { DeviceIds = [deviceId] },
            new Platform(), catalog, log, null);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        var snapshot = JsonNode.Parse(await client.GetStringAsync("/v1/snapshot"))!;
        await app.StopAsync();
        return (snapshot["bridgeId"]!.ToString(), snapshot["devices"]![0]!["deviceId"]!.ToString());
    }

    [Fact]
    public async Task TwoHomesYieldDifferentBridgeIdsAndKeepTheirOwnKeys()
    {
        var first = Path.Combine(temp.FullName, "a");
        var second = Path.Combine(temp.FullName, "b");
        var one = await Run(first);
        var two = await Run(second);
        Assert.NotEqual(one.BridgeId, two.BridgeId);
        Assert.NotEqual(one.DeviceId, two.DeviceId);
        Assert.True(File.Exists(Path.Combine(first, "identity", "bridge.key")));
        Assert.True(File.Exists(Path.Combine(second, "identity", "bridge.key")));
        Assert.Equal(one, await Run(first));
    }
}
