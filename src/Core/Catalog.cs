using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace HidStatusBridge;

public static class Documents
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Bundled(string folder) => Path.Combine(AppContext.BaseDirectory, folder);
    public static string User(string folder) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "HidStatusBridge", folder);

    public static void Validate(string schema, JsonNode? node)
    {
        JsonSchema Load(string name) => JsonSchema.FromFile(Path.Combine(Bundled("schemas"), $"{name}.schema.json"));
        var options = new EvaluationOptions { OutputFormat = OutputFormat.List };
        if (schema == "template")
            options.SchemaRegistry.Register(Load("report-map"));
        var result = Load(schema).Evaluate(node, options);
        if (result.IsValid) return;

        var errors = result.Details.Prepend(result).Where(d => d.HasErrors)
            .SelectMany(d => d.Errors!.Values.Select(message => $"{d.InstanceLocation}: {message}"));
        throw new InvalidDataException($"Invalid {schema}: {string.Join("; ", errors)}");
    }
}

public sealed class Catalog
{
    private readonly Dictionary<(string, string, int), Template> entries = [];
    public IEnumerable<Template> Templates => entries.Values;

    public Template? Match(Device info) => info.UsagePage is int page
        ? entries.GetValueOrDefault((info.Vid, info.Pid, page)) : null;

    public Catalog(string bundled, string? user)
    {
        Load(bundled);
        if (user != null && Directory.Exists(user)) Load(user);
    }

    private void Load(string directory)
    {
        var seen = new HashSet<(string, string, int)>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.json").Order())
        {
            try
            {
                var node = JsonNode.Parse(File.ReadAllText(file), documentOptions:
                    new JsonDocumentOptions { AllowDuplicateProperties = false });
                Documents.Validate("template", node);
                var item = node!.Deserialize<Template>(Documents.Json)!;
                EntityMetadata.Validate(item);
                var key = (item.Vid, item.Pid, item.UsagePage);
                if (!seen.Add(key)) throw new InvalidDataException($"Duplicate device match {key}.");
                entries[key] = item;
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"{Path.GetFileName(file)}: check JSON at line {e.LineNumber}, path {e.Path}.");
            }
            catch (InvalidDataException e)
            {
                throw new InvalidDataException($"{Path.GetFileName(file)}: {e.Message}");
            }
        }
    }
}
