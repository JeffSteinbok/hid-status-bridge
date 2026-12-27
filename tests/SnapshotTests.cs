using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using HidStatusBridge;

public sealed class SnapshotTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();
    private readonly Platform platform = new();
    private readonly Clock clock = new();
    private readonly Catalog catalog = new(Documents.Bundled("templates"), null);
    private const string Endpoint = "/v1/snapshot";

    public void Dispose() => temp.Delete(true);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Platform : IHidPlatform
    {
        public Unit[] Units = [];
        public IEnumerable<IHidInterface> Discover() => Units;
    }

    private sealed class Unit(string? serial, byte charge = 0) : IHidInterface
    {
        public Device Info => new(0, "0x0764", "0x0601", 132, 4, 5, [8, 11]);
        public string? ReadSerial() => serial;
        public int Reads;
        public Func<byte, byte[]> Read = id => id switch
        {
            8 => [8, charge, 0, 0],
            11 => [11, 0],
            _ => throw new IOException("private-path")
        };
        public byte[] ReadFeature(byte id)
        {
            Reads++;
            return Read(id);
        }
    }

    private async Task Serve(Func<HttpClient, Task> test, Catalog? templates = null, string? directory = null)
    {
        using var log = new BridgeLog(temp.FullName);
        await using var app = Rest.Build(new(IPAddress.Loopback, 0), platform, templates ?? catalog, log, null,
            directory ?? temp.FullName, clock);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        await test(client);
        await app.StopAsync();
    }

    private static async Task<JsonNode> Poll(HttpClient client)
    {
        var body = await client.GetStringAsync(Endpoint);
        foreach (var forbidden in new[] { "secret", "private-path", "interfaceIndex", "featureIds",
            "serial", "devicePath", "reportId", "hostname" })
            Assert.DoesNotContain(forbidden, body, StringComparison.OrdinalIgnoreCase);
        var result = JsonNode.Parse(body)!;
        Documents.Validate("snapshot-v1", result);
        return result;
    }

    [Fact]
    public async Task SyntheticSnapshotMatchesFixtureAndReadsOncePerReport()
    {
        var bytes = JsonSerializer.Deserialize<Dictionary<byte, string>>(
            File.ReadAllText(Path.Combine(Documents.Bundled("fixtures"), "reports.json")))!;
        var unit = new Unit("secret-one") { Read = id => Convert.FromHexString(bytes[id]) };
        platform.Units = [unit];
        await Serve(async client =>
        {
            var result = await Poll(client);
            Assert.Equal(bytes.Count, unit.Reads);
            result["bridgeId"] = new string('a', 32);
            var device = result["devices"]![0]!;
            device["deviceId"] = new string('b', 32);
            device["suggestedName"] = device["suggestedName"]!.ToString()[..^6] + "bbbbbb";
            var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(Documents.Bundled("fixtures"), "snapshot-v1.json")));
            Assert.True(JsonNode.DeepEquals(expected, result));
        });
    }

    [Fact]
    public async Task MissingAcIsNotAnOutageAndSlowReadsExpire()
    {
        var unit = new Unit("secret-one");
        platform.Units = [unit];
        await Serve(async client =>
        {
            var result = await Poll(client);
            var fields = result["devices"]![0]!["fields"]!;
            Assert.False(result["stale"]!.GetValue<bool>());
            Assert.False(fields["acPowerConnected"]!["value"]!.GetValue<bool>());
            Assert.Equal(0, fields["batteryPercent"]!["value"]!.GetValue<int>());
            unit.Read = _ => throw new IOException("private-path");
            var missing = (await Poll(client))["devices"]![0]!;
            Assert.False(missing["available"]!.GetValue<bool>());
            var ac = missing["fields"]!["acPowerConnected"]!;
            Assert.Null(ac["value"]);
            Assert.False(ac["available"]!.GetValue<bool>());
            Assert.True(JsonNode.DeepEquals(fields["acPowerConnected"]!["entity"], ac["entity"]));
            unit.Read = id => { clock.Now = clock.Now.AddSeconds(90); return [id, 0]; };
            Assert.True((await Poll(client))["stale"]!.GetValue<bool>());
        });
    }

    [Fact]
    public async Task IdentitySurvivesReorderingDisconnectAndRestartAndQuarantinesDuplicates()
    {
        var first = new Unit("secret-one", 77);
        var second = new Unit("secret-two", 55);
        string? bridge = null, id = null;
        await Serve(async client =>
        {
            platform.Units = [first, second];
            var result = await Poll(client);
            bridge = result["bridgeId"]!.ToString();
            id = result["devices"]![0]!["deviceId"]!.ToString();
            Assert.NotEqual(id, result["devices"]![1]!["deviceId"]!.ToString());
            platform.Units = [second, first];
            Assert.Equal(id, (await Poll(client))["devices"]![1]!["deviceId"]!.ToString());
            platform.Units = [];
            Assert.Empty((await Poll(client))["devices"]!.AsArray());
        });
        await Serve(async client =>
        {
            platform.Units = [first];
            var result = await Poll(client);
            Assert.Equal(bridge, result["bridgeId"]!.ToString());
            Assert.Equal(id, result["devices"]![0]!["deviceId"]!.ToString());
            platform.Units = [first, new Unit("secret-one"), new Unit(null), new Unit("0000")];
            Assert.All((await Poll(client))["devices"]!.AsArray(), d =>
            {
                Assert.True(d!["ambiguous"]!.GetValue<bool>());
                Assert.Null(d["deviceId"]);
            });
        });
        await Serve(async client =>
        {
            platform.Units = [first];
            Assert.Null((await Poll(client))["devices"]![0]!["deviceId"]);
        });
    }

    [Fact]
    public async Task StatusAndSnapshotShareOneGate()
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        platform.Units = [new Unit(null) { Read = id =>
        {
            started.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10));
            return [id, 0];
        }}];
        await Serve(async client =>
        {
            var pending = Poll(client);
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                using var response = await client.GetAsync("/status");
                Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
                Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
            }
            finally { release.Set(); }
            await pending;
        });
    }

    private Catalog Custom(string hints)
    {
        File.WriteAllText(Path.Combine(temp.FullName, "local.json"), """
            {"vendor":"Example","model":"Example","vid":"0x0764","pid":"0x0601","usagePage":132,
            "reports":{"myReading":{"id":8,"offset":1,"type":"u8"},
                       "myFlag":{"id":11,"offset":1,"type":"bit","bit":0}},
            "entities":
            """ + hints + "}");
        return new Catalog(temp.FullName, null);
    }

    [Fact]
    public async Task DashboardUsesOneSnapshotRequestAndNoLegacyPoll()
    {
        await Serve(async client =>
        {
            var page = await client.GetStringAsync("/");
            Assert.Single(page.Split("fetch(").Skip(1));
            Assert.Contains("fetch('/v1/snapshot'", page);
            Assert.DoesNotContain("innerHTML", page);
        });
    }

    [Fact]
    public void BundledGeometryHintsPreserveUnitsAndSemanticDefaults()
    {
        var deck = catalog.Templates.Single(t => t.Model == "Stream Deck MK.2");
        Assert.Equal("mdi:table-row", EntityMetadata.Describe(deck, "keyRows").Icon);
        Assert.Equal("mdi:table-column", EntityMetadata.Describe(deck, "keyColumns").Icon);
        var width = EntityMetadata.Describe(deck, "keyWidthPixels");
        Assert.Equal("mdi:arrow-expand-horizontal", width.Icon);
        Assert.Equal("px", width.Unit);
        Assert.Equal("mdi:arrow-expand-vertical", EntityMetadata.Describe(deck, "keyHeightPixels").Icon);
        Assert.Equal("mdi:monitor", EntityMetadata.Describe(deck, "lcdWidthPixels").Icon);
    }

    [Fact]
    public void CustomHintsAndFallbacksDoNotChangeFieldKeys()
    {
        var template = Custom("""{"myReading":{"kind":"outputWatts","name":"Pump","icon":"mdi:pump"}}""")
            .Templates.Single();
        Assert.Equal(new EntityMetadata("Pump", "sensor", "W", "power", "measurement", Icon: "mdi:pump"),
            EntityMetadata.Describe(template, "myReading"));
        Assert.Equal(new EntityMetadata("My Flag", "binary_sensor"), EntityMetadata.Describe(template, "myFlag"));
        Assert.Equal(new EntityMetadata("My Reading", "sensor"),
            EntityMetadata.Describe(Custom("{}").Templates.Single(), "myReading"));
    }

    [Theory]
    [InlineData("""{"missing":{"kind":"generic"}}""")]
    [InlineData("""{"myFlag":{"kind":"outputWatts"}}""")]
    [InlineData("""{"myReading":{"kind":"energy"}}""")]
    [InlineData("""{"myReading":{"script":"1"}}""")]
    [InlineData("""{"myReading":{"icon":"https://example.com/icon"}}""")]
    public void InvalidHintsAreRejected(string hints) => Assert.Throws<InvalidDataException>(() => Custom(hints));

    [Theory]
    [InlineData("keyRows", null)]
    [InlineData("keyColumns", null)]
    [InlineData("keyWidthPixels", "px")]
    [InlineData("keyHeightPixels", "px")]
    [InlineData("lcdWidthPixels", "px")]
    [InlineData("lcdHeightPixels", "px")]
    [InlineData("sleepTimeoutSeconds", "s")]
    public void StreamDeckFieldsAreReadOnlyDiagnostics(string key, string? unit)
    {
        var template = new Template("Example", "Example", "0x0000", "0x0000", 12,
            new() { [key] = new(8, 1, "u16le", null) });
        var metadata = EntityMetadata.Describe(template, key);
        Assert.Equal("sensor", metadata.Platform);
        Assert.Equal("diagnostic", metadata.Category);
        Assert.Equal(unit, metadata.Unit);
        Assert.Equal(unit == "s" ? "duration" : null, metadata.DeviceClass);
        Assert.Equal(unit == "s", metadata.ZeroMeansDisabled);
        Assert.Null(metadata.StateClass);
    }

    [Fact]
    public async Task CustomHttpSnapshotRetainsHintsEvenWithoutValues()
    {
        var templates = Custom("""{"myReading":{"kind":"inputVoltage"},"myFlag":{"name":"Active"}}""");
        platform.Units = [new Unit("secret-one") { Read = _ => [] }];
        await Serve(async client =>
        {
            var fields = (await Poll(client))["devices"]![0]!["fields"]!;
            Assert.Null(fields["myReading"]!["value"]);
            Assert.Equal("V", fields["myReading"]!["entity"]!["unit"]!.ToString());
            Assert.Equal("Active", fields["myFlag"]!["entity"]!["name"]!.ToString());
            Assert.Equal("binary_sensor", fields["myFlag"]!["entity"]!["platform"]!.ToString());
        }, templates);
    }

    [Fact]
    public async Task SeparateProfilesAreUnlinkableAndCorruptKeysFailClosed()
    {
        platform.Units = [new Unit("secret-one")];
        JsonNode? original = null;
        await Serve(async client => original = await Poll(client));
        await Serve(async client =>
        {
            var other = await Poll(client);
            Assert.NotEqual(original!["bridgeId"]!.ToString(), other["bridgeId"]!.ToString());
            Assert.NotEqual(original["devices"]![0]!["deviceId"]!.ToString(), other["devices"]![0]!["deviceId"]!.ToString());
        }, directory: temp.CreateSubdirectory("other").FullName);

        File.WriteAllText(Path.Combine(temp.FullName, "bridge.key"), "broken");
        await Serve(async client =>
        {
            using var error = await client.GetAsync(Endpoint);
            Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
            Assert.DoesNotContain(temp.Name, await error.Content.ReadAsStringAsync());
            var legacy = JsonNode.Parse(await client.GetStringAsync("/status"))!;
            Documents.Validate("status", legacy[0]);
        });
    }
}
