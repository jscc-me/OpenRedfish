using System.Text.Json;
using OpenRedfish.IrValidator;
using Xunit;

namespace OpenRedfish.Core.Tests;

/// <summary>
/// Tier 1 contract gate: the IR is the source of truth, so every build proves the
/// documents still satisfy the published JSON Schemas and the cross-file rules.
/// The validator is invoked in-process with explicit writers, so tests never touch
/// process-global Console state and cannot interleave under parallel execution.
/// </summary>
public sealed partial class IrContractTests
{
    [Fact]
    public void Spec_documents_satisfy_schemas_and_semantic_rules()
    {
        var (exitCode, output) = RunValidator("--json");

        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;

        Assert.Equal(0, exitCode);
        Assert.True(root.GetProperty("ok").GetBoolean(), output);
        Assert.Equal(0, root.GetProperty("counts").GetProperty("errors").GetInt32());

        var documents = root.GetProperty("documents").EnumerateArray().ToArray();
        Assert.Contains(documents, d => d.GetProperty("kind").GetString() == "resources");
        Assert.Contains(documents, d => d.GetProperty("kind").GetString() == "operations");
        Assert.Contains(documents, d => d.GetProperty("kind").GetString() == "quirks");
        Assert.Contains(documents, d => d.GetProperty("kind").GetString() == "scenarios");
        Assert.All(documents, d => Assert.True(d.GetProperty("schemaValid").GetBoolean()));
    }

    [Fact]
    public void Every_schema_is_a_draft_2020_12_document_with_a_stable_id()
    {
        var schemas = Directory.GetFiles(TestPaths.SchemaDirectory, "*.schema.json");
        Assert.NotEmpty(schemas);

        foreach (var schemaPath in schemas)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(schemaPath));
            var root = document.RootElement;

            Assert.Equal("https://json-schema.org/draft/2020-12/schema", root.GetProperty("$schema").GetString());
            Assert.StartsWith("https://open-redfish.dev/schemas/", root.GetProperty("$id").GetString(), StringComparison.Ordinal);
        }
    }

    public static TheoryData<string, string, string, string, string> InvalidSpecifications => new()
    {
        { "preserve_oem must be true", "resources.ir.yaml", "preserve_oem: true", "preserve_oem: false", "IR200" },
        { "duplicate json_path", "resources.ir.yaml", "json_path: RedfishVersion", "json_path: Id", "IR302" },
        { "OEM projection", "resources.ir.yaml", "json_path: RedfishVersion", "json_path: Oem.Contoso.Mode", "IR328" },
        { "unapproved verb", "operations.ir.yaml", "Get-RedfishRoot", "Fetch-RedfishRoot", "IR308" },
        { "unknown output resource", "operations.ir.yaml", "output_resource: ServiceRoot", "output_resource: GhostSystem", "IR306" },
        { "service root operation shape", "operations.ir.yaml", "output_resource: ServiceRoot", "output_resource: Session", "IR336" },
        { "unknown quirk reference", "operations.ir.yaml", "related_quirks: [transient-503-retry]", "related_quirks: [ghost-quirk]", "IR307" },
        { "scenario references unknown operation", "scenarios.ir.yaml", "operation_id: connect-session", "operation_id: ghost-operation", "IR314" },
        { "fixture must exist", "scenarios.ir.yaml", "tests/fixtures/service-root.json", "tests/fixtures/ghost.json", "IR326" },
        { "ir_version must agree", "scenarios.ir.yaml", "ir_version: 0.2.0", "ir_version: 0.3.0", "IR329" },
    };

    [Theory]
    [MemberData(nameof(InvalidSpecifications))]
    public void Invalid_specification_is_rejected_with_a_specific_rule(
        string name,
        string file,
        string oldText,
        string newText,
        string expectedRule)
    {
        using var spec = new TemporarySpecDirectory();
        spec.Mutate(file, oldText, newText);

        var (exitCode, output) = RunValidator("--json", "--spec-dir", spec.Path);
        using var document = JsonDocument.Parse(output);

        Assert.Equal(1, exitCode);
        Assert.False(document.RootElement.GetProperty("ok").GetBoolean(), name);

        var rules = document.RootElement.GetProperty("issues").EnumerateArray()
            .Select(issue => issue.GetProperty("rule").GetString())
            .ToArray();

        Assert.True(rules.Contains(expectedRule), $"{name}: expected {expectedRule}, got [{string.Join(", ", rules)}]\n{output}");
    }

    [Fact]
    public void Discovery_block_is_only_valid_on_ServiceRoot()
    {
        using var spec = new TemporarySpecDirectory();
        spec.Append("resources.ir.yaml", string.Join(
            "\n",
            "  - name: GhostThing",
            "    odata_type: \"#GhostThing.v1_0_0.GhostThing\"",
            "    description: \"Ghost resource used to test discovery placement.\"",
            "    preserve_oem: true",
            "    discovery: { preserve_unmodelled_links: true }",
            "    fields:",
            "      - { name: Id, json_path: Id, type: string, read_only: true, required: true, description: \"Identifier of the ghost.\" }"));

        var (exitCode, output) = RunValidator("--json", "--spec-dir", spec.Path);

        Assert.Equal(1, exitCode);
        Assert.Contains("IR335", RuleNames(output));
    }

    [Fact]
    public void Request_side_remap_quirk_is_expressible()
    {
        using var spec = new TemporarySpecDirectory();
        spec.Append("quirks.ir.yaml", string.Join(
            "\n",
            "  - id: storage-remap",
            "    description: \"Retry storage discovery through the system path.\"",
            "    vendor_match: \"*\"",
            "    trigger: { phase: request, uri_matches: \"/redfish/v1/Storage\" }",
            "    action: remap_uri",
            "    max_retries: 1",
            "    remap: { from: \"/redfish/v1/Storage\", to: \"/redfish/v1/Systems/System-1/Storage\" }"));

        var (exitCode, output) = RunValidator("--json", "--spec-dir", spec.Path);

        Assert.Equal(0, exitCode);
        Assert.Empty(RuleNames(output));
    }

    [Fact]
    public void Missing_session_parameter_is_rejected()
    {
        using var spec = new TemporarySpecDirectory();
        spec.ReplaceLineContaining(
            "operations.ir.yaml",
            "name: Session, type: pscustomobject, required: false",
            "- { name: RootPath, type: string, required: false, description: \"Unused replacement parameter.\" }");

        var (exitCode, output) = RunValidator("--json", "--spec-dir", spec.Path);

        Assert.Equal(1, exitCode);
        Assert.Contains("IR321", RuleNames(output));
    }

    [Fact]
    public void Session_lifecycle_rules_are_enforced()
    {
        using var withoutTeardown = new TemporarySpecDirectory();
        withoutTeardown.RemoveOperation("disconnect-session");
        var (createExit, createOutput) = RunValidator("--json", "--spec-dir", withoutTeardown.Path);
        Assert.Equal(1, createExit);
        Assert.Contains("IR322", RuleNames(createOutput));
    }

    [Fact]
    public void Zero_orphan_scenario_is_required()
    {
        using var noLeakScenario = new TemporarySpecDirectory();
        noLeakScenario.Mutate("scenarios.ir.yaml", "      - { kind: no_leaked_sessions }", "      - { kind: session_count, expected: 0 }");
        var (exitCode, output) = RunValidator("--json", "--spec-dir", noLeakScenario.Path);
        Assert.Equal(1, exitCode);
        Assert.Contains("IR323", RuleNames(output));
    }

    [Fact]
    public void Duplicate_yaml_keys_are_rejected()
    {
        using var spec = new TemporarySpecDirectory();
        spec.Append("resources.ir.yaml", "kind: resources");
        var (exitCode, output) = RunValidator("--json", "--spec-dir", spec.Path);
        Assert.Equal(1, exitCode);
        Assert.Contains("IR000", RuleNames(output));
    }

    [Fact]
    public void Multiple_yaml_documents_are_rejected()
    {
        using var spec = new TemporarySpecDirectory();
        spec.Append("resources.ir.yaml", "---\nkind: resources");
        var (exitCode, output) = RunValidator("--json", "--spec-dir", spec.Path);
        Assert.Equal(1, exitCode);
        Assert.Contains("IR000", RuleNames(output));
    }

    [Fact]
    public void Non_finite_numbers_are_rejected()
    {
        using var spec = new TemporarySpecDirectory();
        spec.Mutate("operations.ir.yaml", "required: true, position: 0, description", "required: true, position: 0, default: 1e999, description");
        var (exitCode, output) = RunValidator("--json", "--spec-dir", spec.Path);
        Assert.Equal(1, exitCode);
        Assert.Contains("IR000", RuleNames(output));
    }

    [Fact]
    public void Usage_errors_exit_two()
    {
        using var writer = new StringWriter();
        Assert.Equal(2, Cli.Run(["--bogus"], writer, writer));
        Assert.Equal(2, Cli.Run(["--spec-dir", ""], writer, writer));
        Assert.Equal(0, Cli.Run(["--help"], writer, writer));
    }

    private static string[] RuleNames(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("issues").EnumerateArray()
            .Select(issue => issue.GetProperty("rule").GetString() ?? string.Empty)
            .ToArray();
    }

    private static (int ExitCode, string Output) RunValidator(params string[] arguments)
    {
        using var writer = new StringWriter();
        var fullArguments = new List<string>(arguments);

        if (!fullArguments.Contains("--spec-dir"))
        {
            fullArguments.AddRange(["--spec-dir", TestPaths.SpecDirectory]);
        }

        if (!fullArguments.Contains("--schema-dir"))
        {
            fullArguments.AddRange(["--schema-dir", TestPaths.SchemaDirectory]);
        }

        var exitCode = Cli.Run([.. fullArguments], writer, writer);
        return (exitCode, writer.ToString());
    }

    private sealed class TemporarySpecDirectory : IDisposable
    {
        public TemporarySpecDirectory()
        {
            // Scratch space lives inside the repository (gitignored artifacts/) rather than
            // the OS temp directory, which is not writable under every build sandbox.
            Path = System.IO.Path.Combine(
                TestPaths.RepositoryRoot,
                "artifacts",
                "ir-validator-tests",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(Path);

            foreach (var (name, content) in Baseline)
            {
                Write(name, content);
            }
        }

        public string Path { get; }

        public void Write(string fileName, string content) =>
            File.WriteAllText(
                System.IO.Path.Combine(Path, fileName),
                content.Replace("\r\n", "\n", StringComparison.Ordinal));

        public void Permute(string fileName, Func<string, string> transform) =>
            Write(fileName, transform(File.ReadAllText(System.IO.Path.Combine(Path, fileName))));

        public void Mutate(string fileName, string oldText, string newText)
        {
            var current = File.ReadAllText(System.IO.Path.Combine(Path, fileName))
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var target = oldText.Replace("\r\n", "\n", StringComparison.Ordinal);

            if (!current.Contains(target, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Mutation target not found in {fileName}: {target}");
            }

            Write(fileName, current.Replace(target, newText.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal));
        }

        public void Append(string fileName, string text) =>
            Permute(fileName, current => current + "\n" + text);

        public void ReplaceLineContaining(string fileName, string token, string replacement) =>
            Permute(fileName, current => string.Join(
                "\n",
                current.Split('\n').Select(line =>
                {
                    if (!line.Contains(token, StringComparison.Ordinal))
                    {
                        return line;
                    }

                    var indent = line[..(line.Length - line.TrimStart().Length)];
                    return indent + replacement;
                })));

        public void RemoveOperation(string operationId) =>
            Permute("operations.ir.yaml", current => RemoveBlock(current, $"  - id: {operationId}"));

        private static string RemoveBlock(string yaml, string header)
        {
            var lines = yaml.Split('\n').ToList();
            var start = lines.FindIndex(line => line.TrimEnd() == header);
            if (start < 0)
            {
                throw new InvalidOperationException($"Operation block not found: {header}");
            }

            var end = lines.FindIndex(start + 1, line => line.StartsWith("  - id: ", StringComparison.Ordinal));
            lines.RemoveRange(start, (end < 0 ? lines.Count : end) - start);
            return string.Join('\n', lines);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup; a leaked scratch directory must not fail the build.
            }
        }
    }
}
