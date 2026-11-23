using System.Text.Json.Nodes;

namespace OpenRedfish.IrValidator;

/// <summary>
/// Detects misspelled JSON Schema keywords. JSON Schema ignores unknown keywords by
/// default, so a typo such as "requird" would silently weaken every generated type.
/// The linter walks only structural schema positions to stay fast and deterministic.
/// </summary>
internal static class SchemaLinter
{
    private static readonly HashSet<string> KnownKeywords = new(StringComparer.Ordinal)
    {
        "$schema", "$id", "$ref", "$anchor", "$dynamicRef", "$dynamicAnchor", "$vocabulary",
        "$comment", "$defs", "definitions", "dependencies",
        "allOf", "anyOf", "oneOf", "not", "if", "then", "else", "dependentSchemas",
        "prefixItems", "items", "contains", "properties", "patternProperties",
        "additionalProperties", "propertyNames", "unevaluatedItems", "unevaluatedProperties",
        "type", "enum", "const", "multipleOf", "maximum", "exclusiveMaximum", "minimum",
        "exclusiveMinimum", "maxLength", "minLength", "pattern", "maxItems", "minItems",
        "uniqueItems", "maxContains", "minContains", "maxProperties", "minProperties",
        "required", "dependentRequired", "format", "contentEncoding", "contentMediaType",
        "contentSchema", "title", "description", "default", "deprecated", "readOnly",
        "writeOnly", "examples",
    };

    public static void Lint(string document, JsonNode? schema, Report report)
    {
        Walk(document, schema, string.Empty, report);
    }

    private static void Walk(string document, JsonNode? node, string pointer, Report report)
    {
        if (node is not JsonObject schemaObject)
        {
            return;
        }

        foreach (var property in schemaObject)
        {
            if (!KnownKeywords.Contains(property.Key) && !property.Key.StartsWith("x-", StringComparison.Ordinal))
            {
                report.Error(document, pointer.Length == 0 ? "/" : pointer, "IR100",
                    $"Unknown JSON Schema keyword '{property.Key}'. Misspelled keywords are silently ignored by validators.");
            }
        }

        foreach (var container in new[] { "$defs", "definitions", "properties", "patternProperties", "dependentSchemas" })
        {
            if (schemaObject[container] is JsonObject children)
            {
                foreach (var child in children)
                {
                    Walk(document, child.Value, $"{pointer}/{container}/{child.Key}", report);
                }
            }
        }

        foreach (var container in new[] { "allOf", "anyOf", "oneOf", "prefixItems" })
        {
            if (schemaObject[container] is JsonArray children)
            {
                for (var index = 0; index < children.Count; index++)
                {
                    Walk(document, children[index], $"{pointer}/{container}/{index}", report);
                }
            }
        }

        foreach (var keyword in new[]
                 {
                     "not", "if", "then", "else", "items", "contains", "additionalProperties",
                     "propertyNames", "unevaluatedItems", "unevaluatedProperties", "contentSchema",
                 })
        {
            Walk(document, schemaObject[keyword], $"{pointer}/{keyword}", report);
        }
    }
}
