using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace OpenRedfish.IrValidator;

/// <summary>
/// Loads every JSON Schema in spec/schemas, resolves the shared common definitions
/// through an explicit local registry (never the network), and validates both the
/// schema documents themselves and the IR documents against them. A broken schema
/// is reported on its own line instead of taking the whole set down.
/// </summary>
internal sealed class SchemaSet
{
    public const string CanonicalBase = "https://open-redfish.dev/schemas/";
    private const string CommonFileName = "common.schema.json";

    private static readonly EvaluationOptions Hierarchical = new() { OutputFormat = OutputFormat.Hierarchical };

    private readonly Dictionary<string, JsonSchema> _byKind = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonNode> _documents = new(StringComparer.Ordinal);
    private readonly SchemaRegistry _registry = new();
    private BuildOptions? _buildOptions;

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

        // A fresh local registry per load: the process-wide registry cannot be
        // re-seeded with the same $id, which breaks repeated in-process validation.
        set._buildOptions = new BuildOptions { SchemaRegistry = set._registry };

        try
        {
            var commonText = File.ReadAllText(commonPath);
            var commonNode = JsonNode.Parse(commonText) ?? throw new JsonException("Schema document is empty.");
            set._documents[CommonFileName] = commonNode;

            var commonUri = new Uri(CanonicalBase + CommonFileName);
            var commonSchema = JsonSchema.FromText(commonText, set._buildOptions, commonUri);
            set._registry.Register(commonUri, commonSchema);
        }
        catch (Exception ex) when (ex is JsonException or JsonSchemaException or IOException)
        {
            report.Error(CommonFileName, "/", "IR001", $"Common schema failed to load: {ex.Message}");
            return set;
        }

        foreach (var path in Directory.GetFiles(directory, "*.ir.schema.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            var fileName = Path.GetFileName(path);

            try
            {
                var text = File.ReadAllText(path);
                var node = JsonNode.Parse(text) ?? throw new JsonException("Schema document is empty.");
                set._documents[fileName] = node;

                var uri = new Uri(CanonicalBase + fileName);
                var schema = JsonSchema.FromText(text, set._buildOptions, uri);
                set._registry.Register(uri, schema);
                set._byKind[KindOf(fileName)] = schema;
            }
            catch (Exception ex) when (ex is JsonException or JsonSchemaException or IOException)
            {
                report.Error(fileName, "/", "IR001", $"Schema failed to load: {ex.Message}");
            }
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

    private static string KindOf(string fileName) => fileName[..^".ir.schema.json".Length];
}
