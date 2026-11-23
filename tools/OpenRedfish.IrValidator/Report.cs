using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenRedfish.IrValidator;

internal enum Severity
{
    Warning,
    Error,
}

internal sealed record IrIssue(
    string Document,
    string Location,
    string Rule,
    string Message,
    Severity Severity);

internal sealed record DocumentResult(
    string File,
    string Kind,
    bool SchemaValid,
    int EntityCount);

/// <summary>
/// Collects every finding produced by schema and semantic validation and renders it
/// for humans (text) or CI (JSON).
/// </summary>
internal sealed class Report
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly List<IrIssue> _issues = [];
    private readonly List<DocumentResult> _documents = [];
    private readonly HashSet<(string, string, string)> _seen = [];

    public IReadOnlyList<IrIssue> Issues => _issues;

    public IReadOnlyList<DocumentResult> Documents => _documents;

    public int ErrorCount => _issues.Count(i => i.Severity == Severity.Error);

    public int WarningCount => _issues.Count(i => i.Severity == Severity.Warning);

    public bool HasErrors => ErrorCount > 0;

    public void AddDocument(DocumentResult result) => _documents.Add(result);

    public void Error(string document, string location, string rule, string message)
    {
        Add(new IrIssue(document, location, rule, message, Severity.Error));
    }

    public void Warning(string document, string location, string rule, string message)
    {
        Add(new IrIssue(document, location, rule, message, Severity.Warning));
    }

    private void Add(IrIssue issue)
    {
        var key = (issue.Document, issue.Location, issue.Message);
        if (_seen.Add(key))
        {
            _issues.Add(issue);
        }
    }

    public string RenderText(string repoRoot, string specDir, int schemaCount, long elapsedMs, bool strict)
    {
        using var writer = new StringWriter();
        writer.WriteLine("OpenRedfish IR validation");
        writer.WriteLine($"  repository : {repoRoot}");
        writer.WriteLine($"  spec dir   : {specDir}");
        writer.WriteLine($"  schemas    : {schemaCount}");
        writer.WriteLine($"  documents  : {_documents.Count}");
        writer.WriteLine();

        foreach (var document in _documents.OrderBy(d => d.File, StringComparer.Ordinal))
        {
            var label = document.SchemaValid ? "PASS" : "FAIL";
            writer.WriteLine($"  {label}  {document.File,-28} kind={document.Kind,-12} entities={document.EntityCount}");
        }

        if (_issues.Count > 0)
        {
            writer.WriteLine();
            foreach (var issue in _issues
                .OrderByDescending(i => i.Severity)
                .ThenBy(i => i.Document, StringComparer.Ordinal)
                .ThenBy(i => i.Location, StringComparer.Ordinal)
                .ThenBy(i => i.Rule, StringComparer.Ordinal))
            {
                writer.WriteLine($"  {issue.Severity.ToString().ToUpperInvariant(),-7} {issue.Document}{issue.Location}");
                writer.WriteLine($"          {issue.Rule}: {issue.Message}");
            }
        }

        writer.WriteLine();
        writer.WriteLine(
            $"Summary: {_documents.Count} documents, {ErrorCount} errors, {WarningCount} warnings " +
            $"({elapsedMs} ms){(strict ? ", strict mode" : string.Empty)}");

        writer.Write(HasErrors || (strict && WarningCount > 0) ? "RESULT: FAILED" : "RESULT: PASSED");
        return writer.ToString();
    }

    public string RenderJson(string repoRoot, string specDir, int schemaCount, long elapsedMs, bool strict)
    {
        var payload = new
        {
            tool = "openredfish-ir",
            repository = repoRoot,
            specDir,
            schemaCount,
            durationMs = elapsedMs,
            strict,
            ok = !HasErrors && !(strict && WarningCount > 0),
            counts = new { documents = _documents.Count, errors = ErrorCount, warnings = WarningCount },
            documents = _documents.Select(d => new
            {
                file = d.File,
                kind = d.Kind,
                schemaValid = d.SchemaValid,
                entities = d.EntityCount,
            }),
            issues = _issues.Select(i => new
            {
                document = i.Document,
                location = i.Location,
                rule = i.Rule,
                severity = i.Severity.ToString().ToLowerInvariant(),
                message = i.Message,
            }),
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }
}
