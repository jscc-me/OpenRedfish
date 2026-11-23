using System.Text.Json;
using OpenRedfish.IrValidator;
using Xunit;

namespace OpenRedfish.Core.Tests;

/// <summary>
/// Tier 1 contract gate: the IR is the source of truth, so every build proves the
/// documents still satisfy the published JSON Schemas and the cross-file rules.
/// </summary>
public sealed class IrContractTests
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
    public void Validator_rejects_a_document_that_violates_the_schema()
    {
        using var temporary = new TemporarySpecDirectory();
        temporary.Write("resources.ir.yaml", """
            ir_version: 0.1.0
            kind: resources
            resources:
              - name: ServiceRoot
                odata_type: "#ServiceRoot.v1_15_0.ServiceRoot"
                preserve_oem: true
                fields:
                  - name: Broken
                    json_path: Broken
                    type: not_a_real_type
                    read_only: true
            """);

        var (exitCode, output) = RunValidator("--json", "--spec-dir", temporary.Path);

        using var document = JsonDocument.Parse(output);
        Assert.Equal(1, exitCode);
        Assert.False(document.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains(
            document.RootElement.GetProperty("issues").EnumerateArray(),
            issue => issue.GetProperty("rule").GetString() == "IR200");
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

    private static (int ExitCode, string Output) RunValidator(params string[] arguments)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var writer = new StringWriter();

        try
        {
            Console.SetOut(writer);
            Console.SetError(writer);

            var fullArguments = new List<string>(arguments);

            if (!fullArguments.Contains("--spec-dir"))
            {
                fullArguments.AddRange(["--spec-dir", TestPaths.SpecDirectory]);
            }

            if (!fullArguments.Contains("--schema-dir"))
            {
                fullArguments.AddRange(["--schema-dir", TestPaths.SchemaDirectory]);
            }

            var exitCode = Cli.Run([.. fullArguments]);
            return (exitCode, writer.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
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
        }

        public string Path { get; }

        public void Write(string fileName, string content) =>
            File.WriteAllText(System.IO.Path.Combine(Path, fileName), content);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup; a leaked temp directory must not fail the build.
            }
        }
    }
}
