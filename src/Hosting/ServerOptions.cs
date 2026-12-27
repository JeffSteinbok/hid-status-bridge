using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace HidStatusBridge;

public record ServerOptions(IPAddress BindAddress, int Port, string? TemplateDirectory = null)
{
    public IReadOnlyList<string> DeviceIds { get; init; } = [];

    // Extra DNS names accepted in the Host header. IP literals and localhost are always accepted.
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    private static JsonNode Read(string file)
    {
        var text = File.ReadAllText(file);
        try
        {
            var node = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".json" => JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
                    { AllowDuplicateProperties = false }),
                ".yaml" or ".yml" => JsonSerializer.SerializeToNode(new DeserializerBuilder()
                    .WithDuplicateKeyChecking().WithAttemptingUnquotedStringTypeDeserialization()
                    .Build().Deserialize<object>(text)),
                _ => throw new InvalidDataException("Use a .json, .yaml or .yml config.")
            };
            try { Documents.Validate("config", node); }
            catch (InvalidDataException) when (node is JsonObject obj && obj.ContainsKey("deviceIds"))
            {
                // Schema errors can include the rejected value. Keep local IDs out of diagnostics.
                throw new InvalidDataException("Invalid config. Check server settings and deviceIds (unique 32-character lowercase hex strings).");
            }
            if (node!["server"]!["bindAddress"] is { } address) ParseAddress(address.ToString());
            return node;
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Invalid config. Check syntax and duplicate keys.");
        }
        catch (YamlException e)
        {
            throw new InvalidDataException($"Invalid YAML config at line {e.Start.Line}.");
        }
    }

    private static IPAddress ParseAddress(string address)
    {
        if (!IPAddress.TryParse(address, out var ip) ||
            (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && ip.ToString() != address))
            throw new InvalidDataException("server.bindAddress must be an IPv4 or IPv6 literal.");
        return ip;
    }

    public static ServerOptions Resolve(string? file, string? bind, string? port, Func<string, string?> env,
        string? templates = null)
    {
        var config = file == null ? null : Read(file);
        var server = config?["server"];
        var address = bind ?? env("HIDSTATUS_SERVER_BINDADDRESS") ?? server?["bindAddress"]?.ToString() ?? "127.0.0.1";
        var number = port ?? env("HIDSTATUS_SERVER_PORT") ?? server?["port"]?.ToString() ?? "8765";
        if (!int.TryParse(number, out var value) || value is < 1 or > 65535)
            throw new InvalidDataException("server.port must be an integer from 1 to 65535.");
        templates ??= env("HIDSTATUS_TEMPLATEDIRECTORY");
        if (templates == null && config?["templateDirectory"] is { } path)
            templates = Path.GetFullPath(path.ToString(), Path.GetDirectoryName(Path.GetFullPath(file!))!);
        if (templates != null && !Directory.Exists(templates))
            throw new InvalidDataException("templateDirectory must point to an existing directory.");
        return new(ParseAddress(address), value, templates)
        {
            DeviceIds = config?["deviceIds"]?.Deserialize<string[]>() ?? [],
            AllowedHosts = (server?["allowedHosts"]?.Deserialize<string[]>() ?? [])
                .Select(h => h.Trim().TrimEnd('.').ToLowerInvariant()).Distinct().ToArray()
        };
    }
}
