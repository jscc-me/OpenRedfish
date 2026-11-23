using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace OpenRedfish.IrValidator;

/// <summary>
/// Loads every JSON Schema in spec/schemas, resolves the shared common definitions
/// through an explicit local registry (never the network), and validates both the
/// schema documents themselves and the IR documents against them.
/// </summary>
internal sealed class SchemaSet
{
    public const string CanonicalBase = "https://open-redfish.dev/schemas/";
    private const string CommonFileName = "common.schema.json";

    private static readonly EvaluationOptions Hierarchical = new() { OutputFormat = OutputFormat.Hierarchical };

    private readonly Dictionary<string, JsonSchema> _byKind = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonNode> _documents = new(StringComparer.Ordinal);
    private readonly SchemaRegistry _registry = new();

    private SchemaSet()
    {
    }

    public int Count => _documents.Count;

    public IReadOnlyCollection<string> FileNames => _documents.Keys;

    public static SchemaSet Load(string directory, Report report)
    {
        var set = new SchemaSet();

        if (!Directory.Exists(directory))
        {
            report.Error("<schemas>", "/", "IR001", $"Schema directory not found: {directory}");
            return set;
        }

        var commonPath = Path.Combine(directory, CommonFileName);
        if (!File.Exists(commonPath))
        {
            report.Error(CommonFileName, "/", "IR001", $"Common schema not found: {commonPath}");
            return set;
        }

        try
        {
            var commonText = File.ReadAllText(commonPath);
            var commonNode = JsonNode.Parse(commonText) ?? throw new JsonException("Schema document is empty.");
            set._documents[CommonFileName] = commonNode;

            var commonUri = new Uri(CanonicalBase + CommonFileName);

            // Always build against a fresh local registry: the process-wide registry
            // cannot be re-seeded with the same $id, which breaks repeated validation
            // inside one process (tests, watch mode, a future language server).
            var buildOptions = new BuildOptions { SchemaRegistry = set._registry };
            var commonSchema = JsonSchema.FromText(commonText, buildOptions, commonUri);
            set._registry.Register(commonUri, commonSchema);

            foreach (var path in Directory.GetFiles(directory, "*.ir.schema.json").OrderBy(p => p, StringComparer.Ordinal))
            {
                var fileName = Path.GetFileName(path);
                var text = File.ReadAllText(path);
                var node = JsonNode.Parse(text) ?? throw new JsonException($"{fileName} is empty.");
                set._documents[fileName] = node;

                var uri = new Uri(CanonicalBase + fileName);
                set._byKind[KindOf(fileName)] = JsonSchema.FromText(text, buildOptions, uri);
                set._registry.Register(uri, set._byKind[KindOf(fileName)]);
            }
        }
        catch (Exception ex) when (ex is JsonException or JsonSchemaException or IOException)
        {
            report.Error("<schemas>", "/", "IR001", $"Failed to load schemas: {ex.Message}");
        }

        return set;
    }

    /// <summary>Validates each schema document against the 2020-12 meta-schema and lints keywords.</summary>
    public void ValidateDocuments(Report report)
    {
        foreach (var (fileName, node) in _documents.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            SchemaLinter.Lint(fileName, node, report);

            try
            {
                var element = JsonSerializer.SerializeToElement(node);
                var result = MetaSchemas.Draft202012.Evaluate(element, Hierarchical);
                EvaluationErrors.Collect(result, fileName, report, "IR101");
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                report.Error(fileName, "/", "IR101", $"Meta-schema evaluation failed: {ex.Message}");
            }
        }
    }

    public JsonSchema? ForKind(string kind) => _byKind.GetValueOrDefault(kind);

    public JsonSchema? ForDocument(string kind) => _byKind.GetValueOrDefault(kind);

    private static string KindOf(string fileName) =>
        fileName[..^".ir.schema.json".Length];
}
