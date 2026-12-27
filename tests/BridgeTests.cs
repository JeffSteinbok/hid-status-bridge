using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using HidStatusBridge;

public sealed class BridgeTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();
    private readonly string bundled = Documents.Bundled("templates");
    private readonly Device ups = new(0, "0x0764", "0x0601", 132, 4, 5, [8, 11]);
    private readonly Device deck = new(1, "0x0FD9", "0x0080", 12, 1, 32, [8, 10]);

    public void Dispose() => temp.Delete(true);

    [Fact]
    public void AssemblyVersionUsesReleaseVersion()
    {
        Assert.Equal(typeof(BridgeTests).Assembly.GetName().Version, typeof(ServerOptions).Assembly.GetName().Version);
    }

    [Fact]
    public void VerifiedFieldsRoundTripToNormalizedStatus() => VerifyFixture(ups, "");

    [Fact]
    public void StreamDeckFieldsRoundTripToNormalizedStatus() => VerifyFixture(deck, "elgato-");

    private void VerifyFixture(Device device, string prefix)
    {
        var template = new Catalog(bundled, null).Match(device)!;
        var reports = JsonSerializer.Deserialize<Dictionary<byte, string>>(Fixture(prefix + "reports"))!;
        var status = Reports.Decode(template, id =>
        {
            Assert.True(reports.Remove(id, out var hex));
            return Convert.FromHexString(hex);
        }, _ => Assert.Fail());
        Assert.Empty(reports);
        var node = JsonSerializer.SerializeToNode(status, Documents.Json);
        Documents.Validate("status", node);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture(prefix + "status")), node));
    }

    [Theory]
    [InlineData("0A0400000000", 0)]
    [InlineData("0A042C010000", 300)]
    [InlineData("0A04FFFFFFFF", null)]
    [InlineData("0A04000000", null)]
    [InlineData("0A0000000000", null)]
    [InlineData("090400000000", null)]
    public void SleepTimeoutRequiresValidDuration(string hex, int? expected)
    {
        var catalog = new Catalog(bundled, null);
        Assert.Null(catalog.Match(deck with { UsagePage = 1 }));
        var status = Reports.Decode(catalog.Match(deck)!,
            id => id == 10 ? Convert.FromHexString(hex) : [], _ => Assert.Fail());
        const string key = "sleepTimeoutSeconds";
        Assert.Equal(expected, status.Attributes.GetValueOrDefault(key));
        Assert.Equal(expected is null, status.Unavailable.Contains(key));
    }

    [Fact]
    public void TimeoutMaskExposesOnlyIdAndFourValueBytes()
    {
        var template = new Catalog(bundled, null).Match(deck);
        Assert.Equal(["0A", "**", "2C", "01", "00", "00", "**"],
            Reports.Mask(10, [10, 4, 44, 1, 0, 0, 255], template, null));
    }

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(Documents.Bundled("fixtures"), $"{name}.json"));

    [Fact]
    public void PartialReadsNeverInventValues()
    {
        var template = new Catalog(bundled, null).Match(ups)!;
        var failed = new List<byte>();
        var status = Reports.Decode(template, id => id switch
        {
            8 => [8, 70],
            11 => [12, 255],
            _ => throw new IOException()
        }, failed.Add);
        Assert.Single(status.Attributes);
        Assert.Contains("runtimeSeconds", status.Unavailable);
        Assert.Contains("batteryFull", status.Unavailable);
        Assert.Contains((byte)25, failed);
    }

    [Fact]
    public void DiagnosticsMaskUnmappedPayloadAndRejectWrongIds()
    {
        var template = new Catalog(bundled, null).Match(ups);
        byte[] data = [15, 120, 65, 66];
        Assert.Equal(["0F", "78", "**", "**"], Reports.Mask(15, data, template, null));
        Assert.Equal(["0F", "**", "41", "**"], Reports.Mask(15, data, null, 2));
        Assert.Throws<IOException>(() => Reports.Mask(11, data, template, null));
    }

    [Fact]
    public void OverridesAreExactReadOnlyAndUnambiguous()
    {
        var original = File.ReadAllText(Directory.GetFiles(bundled, "cyberpower-*.json").Single());
        var local = original.Replace("CP1500PFCLCDa", "Local");
        var path = Path.Combine(temp.FullName, "override.json");
        File.WriteAllText(path, local);
        var catalog = new Catalog(bundled, temp.FullName);
        Assert.Equal("Local", catalog.Match(ups)!.Model);
        Assert.Null(catalog.Match(ups with { UsagePage = 1 }));
        Assert.Null(catalog.Match(ups with { Pid = "0x0001" }));
        Assert.Equal(local, File.ReadAllText(path));
        File.WriteAllText(Path.Combine(temp.FullName, "second.json"), local);
        Assert.Throws<InvalidDataException>(() => new Catalog(bundled, temp.FullName));
    }

    [Theory]
    [InlineData("{}", "vendor")]
    [InlineData("""{"value":{"id":256,"type":"u8","offset":1}}""", "id")]
    [InlineData("""{"value":{"id":1,"type":"bit","offset":1}}""", "bit")]
    [InlineData("""{"value":{"id":1,"type":"i32le","offset":1,"lengthPrefixed":true}}""", "offset")]
    [InlineData("""{"value":{"id":1,"type":"i32le","offset":65532}}""", "offset")]
    public void SchemaErrorsIdentifyBadFields(string json, string field)
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Documents.Validate(json == "{}" ? "template" : "report-map", JsonNode.Parse(json)));
        Assert.Contains(field, error.Message);
    }

    [Theory]
    [InlineData("config.yaml", "server:\n  bindAddress: 127.0.0.2\n  port: 8989")]
    [InlineData("config.json", """{"server":{"bindAddress":"127.0.0.2","port":8989}}""")]
    public void CliBeatsEnvironmentThenFileThenLoopback(string file, string text)
    {
        var path = Path.Combine(temp.FullName, file);
        File.WriteAllText(path, text);
        static string? Env(string key) => key switch
        {
            "HIDSTATUS_SERVER_BINDADDRESS" => "::1",
            "HIDSTATUS_SERVER_PORT" => "9999",
            _ => null
        };
        Assert.Equal(new ServerOptions(IPAddress.Loopback, 8765), ServerOptions.Resolve(null, null, null, _ => null));
        Assert.Equal(new ServerOptions(IPAddress.Parse("127.0.0.2"), 8989), ServerOptions.Resolve(path, null, null, _ => null));
        Assert.Equal(new ServerOptions(IPAddress.IPv6Loopback, 9999), ServerOptions.Resolve(path, null, null, Env));
        Assert.Equal(new ServerOptions(IPAddress.Loopback, 9876), ServerOptions.Resolve(path, "127.0.0.1", "9876", Env));
    }

    [Fact]
    public void AllowedHostsAreReadAndValidated()
    {
        var path = Path.Combine(temp.FullName, "hosts.json");
        File.WriteAllText(path, """{"server":{"allowedHosts":["Bridge.Example."]}}""");
        Assert.Equal(["bridge.example"], ServerOptions.Resolve(path, null, null, _ => null).AllowedHosts);
        File.WriteAllText(path, """{"server":{"allowedHosts":["http://bridge.example:8765"]}}""");
        Assert.Throws<InvalidDataException>(() => ServerOptions.Resolve(path, null, null, _ => null));
    }

    [Theory]
    [InlineData("localhost", "9000")]
    [InlineData("0", "9000")]
    [InlineData("::1", "65536")]
    [InlineData("::1", "0")]
    public void InvalidEndpointsFailClosed(string address, string port) =>
        Assert.Throws<InvalidDataException>(() => ServerOptions.Resolve(null, address, port, _ => null));

    [Theory]
    [InlineData("x.json", """{"server":{"port":"123"}}""")]
    [InlineData("x.json", """{"server":{"port":1,"port":2}}""")]
    [InlineData("x.yml", "server:\n  port: '123'")]
    [InlineData("x.yml", "server:\n  port: 0")]
    [InlineData("x.yml", "server:\n  port: 1\n  port: 2")]
    [InlineData("x.yml", "server:\n  typo: 1")]
    public void ConfigRejectsInvalidSettingsEvenWithOverrides(string file, string text)
    {
        var path = Path.Combine(temp.FullName, file);
        File.WriteAllText(path, text);
        Assert.Throws<InvalidDataException>(() => ServerOptions.Resolve(path, null, "9000", _ => null));
    }

    [Fact]
    public void TemplateDirectoryResolvesBesideConfigUnlessOverridden()
    {
        var path = Path.Combine(temp.FullName, "bridge.yaml");
        File.WriteAllText(path, "server: {}\ntemplateDirectory: local");
        Assert.Throws<InvalidDataException>(() => ServerOptions.Resolve(path, null, null, _ => null));
        var local = temp.CreateSubdirectory("local");
        Assert.Equal(local.FullName, ServerOptions.Resolve(path, null, null, _ => null).TemplateDirectory);
        Assert.Equal(bundled, ServerOptions.Resolve(path, null, null, _ => null, bundled).TemplateDirectory);
    }

    private sealed class FixturePlatform(Device device) : IHidPlatform, IHidInterface
    {
        public Device Info => device;
        public string ReadSerial() => "synthetic";
        public IEnumerable<IHidInterface> Discover() => [this];
        public byte[] ReadFeature(byte id) => id == 8 ? [8, 70, 60, 0] : throw new IOException("private-path");
    }

    [Fact]
    public async Task LoopbackRoutesExposeMetadataAndStatusButNotDiagnostics()
    {
        using var log = new BridgeLog(temp.FullName);
        var platform = new FixturePlatform(ups);
        var catalog = new Catalog(bundled, null);
        var id = DeviceSelection.Choices(platform, catalog, temp.FullName).Single().DeviceId!;
        await using var app = Rest.Build(new(IPAddress.Loopback, 0) { DeviceIds = [id] },
            platform, catalog, log, null, temp.FullName);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        using var page = await client.GetAsync("/");
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Device status", html);
        Assert.DoesNotContain("9bf4d3", html);
        Assert.DoesNotContain("http", html.Replace("http://www.w3.org/2000/svg", ""));
        foreach (var route in new[] { "/favicon.ico", "/favicon-16.png", "/favicon-32.png", "/apple-touch-icon.png", "/logo.png" })
        {
            Assert.Contains(route == "/logo.png" ? "src=\"/logo.png\"" : $"href=\"{route}\"", html);
            using var icon = await client.GetAsync(route);
            Assert.Equal(HttpStatusCode.OK, icon.StatusCode);
            Assert.Equal(route.EndsWith(".ico") ? "image/x-icon" : "image/png", icon.Content.Headers.ContentType?.MediaType);
            Assert.True((await icon.Content.ReadAsByteArrayAsync()).Length > 100);
        }
        var devices = JsonNode.Parse(await client.GetStringAsync("/devices"))!;
        Assert.Equal(8, devices[0]!["featureIds"]![0]!.GetValue<int>());
        var body = await client.GetStringAsync("/status");
        Assert.DoesNotContain("private-path", body);
        var status = JsonNode.Parse(body)![0]!;
        Documents.Validate("status", status);
        Assert.Equal(70, status["attributes"]!["batteryPercent"]!.GetValue<int>());
        using var response = await client.GetAsync("/dump");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await app.StopAsync();
    }

    [Theory]
    [InlineData("127.0.0.1:8799", HttpStatusCode.OK)]
    [InlineData("[::1]:8799", HttpStatusCode.OK)]
    [InlineData("192.168.1.5", HttpStatusCode.OK)]
    [InlineData("localhost:8799", HttpStatusCode.OK)]
    [InlineData("Bridge.Example:8765", HttpStatusCode.OK)]
    [InlineData("evil.example:8799", HttpStatusCode.MisdirectedRequest)]
    [InlineData("localhost.evil.example", HttpStatusCode.MisdirectedRequest)]
    public async Task HostHeaderIsRestrictedToExpectedNames(string host, HttpStatusCode expected)
    {
        using var log = new BridgeLog(temp.FullName);
        await using var app = Rest.Build(new(IPAddress.Loopback, 0) { AllowedHosts = ["bridge.example"] },
            new FixturePlatform(ups), new Catalog(bundled, null), log, null, temp.FullName);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/snapshot");
        request.Headers.Host = host;
        using var response = await client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        await app.StopAsync();
    }

    [Fact]
    public void LogsRotateAndNeverSerializeExceptionDetails()
    {
        using (var log = new BridgeLog(temp.FullName, 1, 2))
            for (int i = 0; i < 4; i++)
                log.Failed(new IOException("private-device-path"));
        var files = temp.GetFiles("*.log");
        Assert.Equal(2, files.Length);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file.FullName);
            Assert.DoesNotContain("private-device-path", text);
            Assert.Equal("IOException", JsonNode.Parse(text)!["Properties"]!["ErrorType"]!.GetValue<string>());
        }
    }
}
