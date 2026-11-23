using Json.Schema;

namespace OpenRedfish.IrValidator;

/// <summary>
/// Turns a hierarchical evaluation result into human-readable findings.
///
/// Three filters are essential for a useful report:
///  * failures inside an `if` subschema are not findings when the condition simply
///    did not match;
///  * only failing subschemas are traversed, so succeeding branches of anyOf/oneOf
///    cannot contribute phantom errors;
///  * applicator keywords (allOf/anyOf/then/...) add a summary error that duplicates
///    the concrete child findings, so it is dropped when children exist.
/// </summary>
internal static class EvaluationErrors
{
    private static readonly HashSet<string> ApplicatorKeywords = new(StringComparer.Ordinal)
    {
        "allOf", "anyOf", "oneOf", "then", "else", "properties", "patternProperties",
        "items", "prefixItems", "contains", "dependentSchemas", "propertyNames",
        "unevaluatedProperties", "unevaluatedItems", "$ref", "additionalProperties",
    };

    public static void Collect(
        EvaluationResults result,
        string document,
        Report report,
        string rule,
        string? locationPrefix = null)
    {
        if (result.IsValid)
        {
            return;
        }

        Walk(result, document, report, rule, locationPrefix, insideIf: false);
    }

    private static void Walk(
        EvaluationResults result,
        string document,
        Report report,
        string rule,
        string? locationPrefix,
        bool insideIf)
    {
        var currentInsideIf = insideIf || IsIfCondition(result.EvaluationPath);
        var hasDetails = result.Details is { Count: > 0 };

        if (!currentInsideIf && result.Errors is { Count: > 0 } errors)
        {
            var location = result.InstanceLocation.ToString();
            if (string.IsNullOrEmpty(location))
            {
                location = "/";
            }

            if (!string.IsNullOrEmpty(locationPrefix))
            {
                location = locationPrefix + location;
            }

            foreach (var (keyword, message) in errors)
            {
                if (hasDetails && ApplicatorKeywords.Contains(keyword))
                {
                    continue;
                }

                report.Error(document, location, rule, $"[{keyword}] {message}");
            }
        }

        if (result.Details is null)
        {
            return;
        }

        foreach (var detail in result.Details)
        {
            if (detail.IsValid)
            {
                continue;
            }

            Walk(detail, document, report, rule, locationPrefix, currentInsideIf);
        }
    }

    private static bool IsIfCondition(Json.Pointer.JsonPointer evaluationPath)
    {
        var segments = evaluationPath.ToString().Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < segments.Length; index++)
        {
            if (segments[index] != "if")
            {
                continue;
            }

            var container = index == 0 ? string.Empty : segments[index - 1];
            if (container is not ("properties" or "patternProperties" or "$defs" or "dependentSchemas"))
            {
                return true;
            }
        }

        return false;
    }
}
