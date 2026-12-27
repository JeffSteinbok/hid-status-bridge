using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace HidStatusBridge;

public record ServerOptions(IPAddress BindAddress, int Port)
{
    public sealed class Config
    {
        public required Server Server { get; set; }
    }

    public sealed class Server
    {
        public string BindAddress { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 8765;
    }

    private static Server Read(string file)
    {
        var text = File.ReadAllText(file);
        try
        {
            var config = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".json" => JsonSerializer.Deserialize<Config>(text, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                    AllowDuplicateProperties = false
                }),
                ".yaml" or ".yml" => new DeserializerBuilder().WithDuplicateKeyChecking()
                    .WithNamingConvention(CamelCaseNamingConvention.Instance).Build().Deserialize<Config>(text),
                _ => throw new InvalidDataException("Use a .json, .yaml or .yml config.")
            };
            return config?.Server ?? throw new InvalidDataException("Missing server section.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Invalid JSON config at {e.Path}, line {e.LineNumber}. Check server.bindAddress and server.port.");
        }
        catch (YamlException e)
        {
            throw new InvalidDataException($"Invalid YAML config at line {e.Start.Line}. Check server.bindAddress and server.port.");
        }
    }

    public static ServerOptions Resolve(string? file, string? bind, string? port, Func<string, string?> env)
    {
        var server = file == null ? new Server() : Read(file);
        var address = bind ?? env("HIDSTATUS_SERVER_BINDADDRESS") ?? server.BindAddress;
        var number = port ?? env("HIDSTATUS_SERVER_PORT") ?? server.Port.ToString();
        if (!IPAddress.TryParse(address, out var ip) ||
            (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && ip.ToString() != address))
            throw new InvalidDataException("server.bindAddress must be an IPv4 or IPv6 literal.");
        if (!int.TryParse(number, out var value) || value is < 1 or > 65535)
            throw new InvalidDataException("server.port must be an integer from 1 to 65535.");
        return new(ip, value);
    }
}
