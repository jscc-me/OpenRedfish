using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Json.Schema;

namespace OpenRedfish.IrValidator;

internal sealed class CliUsageException(string message) : Exception(message);

internal sealed class CliOptions
{
    public const string HelpText = """
        openredfish-ir - validate the OpenRedfish Intermediate Representation

        USAGE
          openredfish-ir [options]

        OPTIONS
          --spec-dir <path>      Directory containing *.ir.yaml (default: <repo>/spec/ir)
          --schema-dir <path>    Directory containing the JSON Schemas (default: <repo>/spec/schemas)
          --json                 Emit a machine-readable JSON report (stdout unless --output)
          --output <path>        Write the report to <path> instead of stdout
          --strict               Treat warnings as failures
          --quiet                Suppress the human-readable report (JSON is still emitted)
          -h, --help             Show this help

        EXIT CODES
          0  every document is valid
          1  validation errors (or warnings in --strict mode)
          2  usage or I/O failure
        """;

    public string? SpecDirectory { get; private set; }
    public string? SchemaDirectory { get; private set; }
    public string? OutputPath { get; private set; }
    public bool Json { get; private set; }
    public bool Strict { get; private set; }
    public bool Quiet { get; private set; }
    public bool ShowHelp { get; private set; }

    public static CliOptions Parse(string[] args)
    {
        var options = new CliOptions();

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            switch (argument)
            {
                case "-h":
                case "--help":
                    options.ShowHelp = true;
                    break;
                case "--json":
                    options.Json = true;
                    break;
                case "--strict":
                    options.Strict = true;
                    break;
                case "--quiet":
                    options.Quiet = true;
                    break;
                case "--spec-dir":
                    options.SpecDirectory = NextValue(args, ref index, argument);
                    break;
                case "--schema-dir":
                    options.SchemaDirectory = NextValue(args, ref index, argument);
                    break;
                case "--output":
                    options.OutputPath = NextValue(args, ref index, argument);
                    break;
                default:
                    throw new CliUsageException($"Unknown argument '{argument}'.");
            }
        }

        return options;
    }

    private static string NextValue(string[] args, ref int index, string argument)
    {
        if (index + 1 >= args.Length)
        {
            throw new CliUsageException($"Option '{argument}' requires a value.");
        }

        index++;
        var value = args[index];
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new CliUsageException($"Option '{argument}' requires a non-empty value.");
        }

        return value;
    }
}

internal static class Cli
{
    private static readonly JsonSerializerOptions ModelOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    private static readonly EvaluationOptions Hierarchical = new() { OutputFormat = OutputFormat.Hierarchical };

    public static int Run(string[] args, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        var output = stdout ?? Console.Out;
        var error = stderr ?? Console.Error;

        CliOptions options;
        try
        {
            options = CliOptions.Parse(args);
        }
        catch (CliUsageException ex)
        {
            error.WriteLine($"error: {ex.Message}");
            error.WriteLine();
            error.WriteLine(CliOptions.HelpText);
            return 2;
        }

        if (options.ShowHelp)
        {
            output.WriteLine(CliOptions.HelpText);
            return 0;
        }

        try
        {
            return Validate(options, output, error);
        }
        catch (Exception ex)
        {
            error.WriteLine($"error: {ex.GetType().Name}: {ex.Message}");
            return 2;
        }
    }

    private static int Validate(CliOptions options, TextWriter output, TextWriter error)
    {
        var watch = Stopwatch.StartNew();
        var repoRoot = RepoLocator.FindRepositoryRoot();
        var specDirectory = Path.GetFullPath(options.SpecDirectory ?? Path.Combine(repoRoot, "spec", "ir"));
        var schemaDirectory = Path.GetFullPath(options.SchemaDirectory ?? Path.Combine(repoRoot, "spec", "schemas"));

        if (!Directory.Exists(specDirectory))
        {
            error.WriteLine($"error: spec directory not found: {specDirectory}");
            return 2;
        }

        var report = new Report();
        var schemas = SchemaSet.Load(schemaDirectory, report);
        schemas.ValidateDocuments(report);

        var files = Directory
            .GetFiles(specDirectory, "*.ir.yaml", SearchOption.TopDirectoryOnly)
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToArray();

        if (files.Length == 0)
        {
            report.Error("<spec>", "/", "IR001", $"No *.ir.yaml documents found in {specDirectory}.");
        }

        var model = new SpecModel();
        foreach (var file in files)
        {
            ProcessDocument(file, schemas, model, report);
        }

        var context = new ValidationContext(
            repoRoot,
            model.ValidatedKinds.Contains("resources"),
            model.ValidatedKinds.Contains("operations"),
            model.ValidatedKinds.Contains("quirks"));

        SemanticRules.Run(model, report, context);
        watch.Stop();

        var rendered = options.Json
            ? report.RenderJson(repoRoot, specDirectory, schemas.Count, watch.ElapsedMilliseconds, options.Strict)
            : report.RenderText(repoRoot, specDirectory, schemas.Count, watch.ElapsedMilliseconds, options.Strict);

        if (options.OutputPath is { Length: > 0 } outputPath)
        {
            var fullPath = Path.GetFullPath(outputPath);
            var parent = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.WriteAllText(fullPath, rendered + Environment.NewLine);
            error.WriteLine($"Report written to {fullPath}");
        }
        else if (!options.Quiet || options.Json)
        {
            output.WriteLine(rendered);
        }

        return report.HasErrors || (options.Strict && report.WarningCount > 0) ? 1 : 0;
    }

    private static void ProcessDocument(string file, SchemaSet schemas, SpecModel model, Report report)
    {
        var fileName = Path.GetFileName(file);
        var node = YamlLoader.Load(file, out var loadError);

        if (loadError is not null)
        {
            report.Error(fileName, "/", "IR000", $"Invalid YAML: {loadError}");
            report.AddDocument(new DocumentResult(fileName, "unknown", false, 0));
            return;
        }

        if (node is not JsonObject root)
        {
            report.Error(fileName, "/", "IR002", "The document root must be a mapping.");
            report.AddDocument(new DocumentResult(fileName, "unknown", false, 0));
            return;
        }

        var kind = ReadString(root, "kind");
        if (kind is null)
        {
            report.Error(fileName, "/kind", "IR002", "Missing or invalid 'kind' property.");
            report.AddDocument(new DocumentResult(fileName, "unknown", false, 0));
            return;
        }

        var expectedStem = kind + ".ir";
        if (!string.Equals(Path.GetFileNameWithoutExtension(fileName), expectedStem, StringComparison.Ordinal))
        {
            report.Error(fileName, "/kind", "IR003",
                $"File name must be '{expectedStem}.yaml' to match kind '{kind}'.");
        }

        var schema = schemas.ForKind(kind);
        if (schema is null)
        {
            report.Error(fileName, "/kind", "IR004", $"No JSON Schema is registered for kind '{kind}'.");
            report.AddDocument(new DocumentResult(fileName, kind, false, 0));
            return;
        }

        var element = JsonSerializer.SerializeToElement(root);
        var result = schema.Evaluate(element, Hierarchical);
        EvaluationErrors.Collect(result, fileName, report, "IR200");

        if (!result.IsValid)
        {
            report.AddDocument(new DocumentResult(fileName, kind, false, 0));
            return;
        }

        var version = ReadString(root, "ir_version");
        if (!string.IsNullOrEmpty(version))
        {
            model.IrVersions.Add(new Entry<string>(fileName, version));
        }

        var entityCount = Populate(kind, root, fileName, model, report);
        model.ValidatedKinds.Add(kind);
        report.AddDocument(new DocumentResult(fileName, kind, true, entityCount));
    }

    private static string? ReadString(JsonObject root, string name) =>
        root[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int Populate(string kind, JsonObject root, string fileName, SpecModel model, Report report)
    {
        try
        {
            switch (kind)
            {
                case "resources":
                {
                    var document = JsonSerializer.Deserialize<ResourcesDocument>(root, ModelOptions);
                    if (document is null)
                    {
                        return 0;
                    }

                    foreach (var resource in document.Resources)
                    {
                        model.Resources.Add(new Entry<ResourceDef>(fileName, resource));
                    }

                    return document.Resources.Count;
                }

                case "operations":
                {
                    var document = JsonSerializer.Deserialize<OperationsDocument>(root, ModelOptions);
                    if (document is null)
                    {
                        return 0;
                    }

                    foreach (var operation in document.Operations)
                    {
                        model.Operations.Add(new Entry<OperationDef>(fileName, operation));
                    }

                    return document.Operations.Count;
                }

                case "quirks":
                {
                    var document = JsonSerializer.Deserialize<QuirksDocument>(root, ModelOptions);
                    if (document is null)
                    {
                        return 0;
                    }

                    foreach (var quirk in document.Quirks)
                    {
                        model.Quirks.Add(new Entry<QuirkDef>(fileName, quirk));
                    }

                    return document.Quirks.Count;
                }

                case "scenarios":
                {
                    var document = JsonSerializer.Deserialize<ScenariosDocument>(root, ModelOptions);
                    if (document is null)
                    {
                        return 0;
                    }

                    foreach (var scenario in document.Scenarios)
                    {
                        model.Scenarios.Add(new Entry<ScenarioDef>(fileName, scenario));
                    }

                    return document.Scenarios.Count;
                }

                default:
                    return 0;
            }
        }
        catch (JsonException ex)
        {
            report.Error(fileName, "/", "IR005", $"Document could not be bound to the IR model: {ex.Message}");
            return 0;
        }
    }
}

internal static class RepoLocator
{
    public static string FindRepositoryRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "OpenRedfish.sln")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }
        }

        return Environment.CurrentDirectory;
    }
}
