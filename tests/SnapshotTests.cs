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
        public readonly List<Action> Callbacks = [];
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(TimeSpan.FromMinutes(2), dueTime);
            Assert.Equal(Timeout.InfiniteTimeSpan, period);
            Callbacks.Add(() => callback(state));
            return new Timer(callback, state, Timeout.Infinite, Timeout.Infinite);
        }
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
        public Device Info { get; init; } = new(17, "0x0764", "0x0601", 132, 4, 5, [8, 11]);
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

    private async Task Serve(Func<HttpClient, Task> test, Catalog? templates = null, string? directory = null,
        IReadOnlyList<string>? ids = null, Action? scanTimeout = null)
    {
        directory ??= temp.FullName;
        ids ??= DeviceSelection.Choices(platform, templates ?? catalog, directory).Select(c => c.DeviceId!).ToArray();
        using var log = new BridgeLog(temp.FullName);
        await using var app = Rest.Build(new(IPAddress.Loopback, 0) { DeviceIds = ids }, platform, templates ?? catalog, log, null,
            directory, clock, scanTimeout);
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
        platform.Units = [first, second];
        var ids = DeviceSelection.Choices(platform, catalog, temp.FullName).Select(c => c.DeviceId!).ToArray();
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
            await AssertHidden(client);
        }, ids: ids);
        await Serve(async client =>
        {
            platform.Units = [first];
            await AssertHidden(client);
            Assert.Null(DeviceSelection.Choices(platform, catalog, temp.FullName).Single().DeviceId);
        }, ids: ids);
    }

    private static async Task AssertHidden(HttpClient client)
    {
        foreach (var path in new[] { "/", "/devices", "/status", Endpoint })
        {
            using var response = await client.GetAsync(path);
            response.EnsureSuccessStatusCode();
            Assert.True(response.Headers.CacheControl?.NoStore);
            var body = await response.Content.ReadAsStringAsync();
            if (path == "/") Assert.DoesNotContain("CyberPower", body);
            else if (path == Endpoint) Assert.Empty(JsonNode.Parse(body)!["devices"]!.AsArray());
            else Assert.Equal("[]", body);
        }
    }

    [Fact]
    public async Task SameModelHotplugAndRevocationNeverReadUnselectedUnits()
    {
        var selected = new Unit("secret-one", 77);
        var other = new Unit("secret-two", 55);
        platform.Units = [selected];
        var choice = DeviceSelection.Choices(platform, catalog, temp.FullName).Single();
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(choice));
        var path = Path.Combine(temp.FullName, "bridge.yaml");
        File.WriteAllText(path, $"server: {{}}\ndeviceIds:\n  - \"{choice.DeviceId}\"");
        var options = ServerOptions.Resolve(path, null, null, _ => null);
        await Serve(async client =>
        {
            platform.Units = [other, selected, new Unit(null), new Unit("000")];
            var metadata = JsonNode.Parse(await client.GetStringAsync("/devices"))!.AsArray();
            Assert.Equal(0, Assert.Single(metadata)!["interfaceIndex"]!.GetValue<int>());
            Assert.Equal(0, selected.Reads);
            var status = Assert.Single(JsonNode.Parse(await client.GetStringAsync("/status"))!.AsArray());
            Assert.Equal(77, status!["attributes"]!["batteryPercent"]!.GetValue<int>());
            var snapshot = Assert.Single((await Poll(client))["devices"]!.AsArray());
            Assert.Equal(choice.DeviceId, snapshot!["deviceId"]!.ToString());
            platform.Units = [other];
            await AssertHidden(client);
            platform.Units = [selected, other];
            Assert.Single((await Poll(client))["devices"]!.AsArray());
        }, ids: options.DeviceIds);
        Assert.Equal(0, other.Reads);
        var reads = selected.Reads;
        await Serve(AssertHidden, ids: []);
        Assert.Equal(reads, selected.Reads);
        Assert.Equal(0, other.Reads);
    }

    [Fact]
    public async Task BothModelsRequireIndependentSelection()
    {
        var ups = new Unit("secret-ups");
        var deck = new Unit("secret-deck") { Info = new(9, "0x0FD9", "0x0080", 12, 1, 8, []) };
        platform.Units = [ups, deck];
        var ids = DeviceSelection.Choices(platform, catalog, temp.FullName).Select(c => c.DeviceId!).ToArray();
        Assert.Equal(2, ids.Length);
        await Serve(async client =>
        {
            foreach (var path in new[] { "/devices", "/status", Endpoint })
            {
                var body = await client.GetStringAsync(path);
                foreach (var hidden in new[] { "0x0FD9", "Elgato", "keyRows", ids[1] })
                    Assert.DoesNotContain(hidden, body);
            }
        }, ids: [ids[0]]);
        Assert.Equal(0, deck.Reads);
        await Serve(async client =>
        {
            var devices = (await Poll(client))["devices"]!.AsArray();
            Assert.Equal(11, devices[0]!["fields"]!.AsObject().Count);
            Assert.Equal(7, devices[1]!["fields"]!.AsObject().Count);
        }, ids: ids);
        Assert.True(deck.Reads > 0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{\"server\":{}}")]
    [InlineData("{\"server\":{},\"deviceIds\":[]}")]
    [InlineData("{\"server\":{},\"deviceIds\":[\"0123456789abcdef0123456789abcdef\"]}")]
    public async Task MissingEmptyOrUnknownSelectionSharesNothing(string? config)
    {
        var unit = new Unit("secret");
        platform.Units = [unit];
        var path = Path.Combine(temp.FullName, "bridge.json");
        if (config != null) File.WriteAllText(path, config);
        var options = ServerOptions.Resolve(config == null ? null : path, null, null, _ => null);
        await Serve(AssertHidden, ids: options.DeviceIds);
        Assert.Equal(0, unit.Reads);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("['*']")]
    [InlineData("[12]")]
    [InlineData("['UPPERCASE0123456789abcdef0123456']")]
    [InlineData("['0123456789abcdef0123456789abcdef', 'bad']")]
    [InlineData("['0123456789abcdef0123456789abcdef', '0123456789abcdef0123456789abcdef']")]
    public void InvalidSelectionRejectsEntireFile(string value)
    {
        var path = Path.Combine(temp.FullName, "bridge.yaml");
        File.WriteAllText(path, $"server: {{}}\ndeviceIds: {value}");
        Assert.Throws<InvalidDataException>(() => ServerOptions.Resolve(path, null, null, _ => null));
    }

    [Fact]
    public void InvalidJsonDoesNotEchoIdentifiersOrAcceptPartialSelection()
    {
        var path = Path.Combine(temp.FullName, "bridge.json");
        const string id = "0123456789abcdef0123456789abcdef";
        File.WriteAllText(path, $$"""{"server":{},"deviceIds":["{{id}}","{{id}}!"]}""");
        var error = Assert.Throws<InvalidDataException>(() => ServerOptions.Resolve(path, null, null, _ => null));
        Assert.DoesNotContain(id, error.Message);
    }

    [Fact]
    public async Task WatchdogOnlyFiresForAnActiveScanOwningTheSharedGate()
    {
        var timeouts = 0;
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        platform.Units = [new Unit("secret-one") { Read = id =>
        {
            started.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10));
            return [id, 0];
        }}];
        await Serve(async client =>
        {
            Assert.Empty(clock.Callbacks);
            await client.GetStringAsync("/devices");
            Assert.Single(clock.Callbacks);
            var pending = Poll(client);
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                using var response = await client.GetAsync("/status");
                Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
                Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
                Assert.Equal(2, clock.Callbacks.Count);
                clock.Callbacks[0](); // Late callback for the completed inventory.
                Assert.Equal(0, timeouts);
                clock.Callbacks[1]();
                clock.Callbacks[1]();
                Assert.Equal(1, timeouts);
            }
            finally { release.Set(); }
            await pending;
        }, scanTimeout: () => timeouts++);
    }

    [Fact]
    public async Task DisconnectedDeviceAndUnavailableReadingsDoNotTriggerRecovery()
    {
        var unit = new Unit("secret-one") { Read = _ => [] };
        platform.Units = [unit];
        await Serve(async client =>
        {
            await Poll(client);
            platform.Units = [];
            await Poll(client);
            Assert.Equal(2, clock.Callbacks.Count);
            foreach (var callback in clock.Callbacks) callback();
        }, scanTimeout: () => Assert.Fail("Completed scans must disarm the watchdog."));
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
            foreach (var path in new[] { "/status", "/devices" })
                Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync(path)).StatusCode);
        }, ids: [original!["devices"]![0]!["deviceId"]!.ToString()]);
    }
}
