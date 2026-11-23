using System.Globalization;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace OpenRedfish.IrValidator;

internal sealed class IrYamlException(string message) : Exception(message);

/// <summary>
/// Converts a YAML IR document into a <see cref="JsonNode"/> tree so that the exact
/// same JSON Schema documents used by every other language target can validate it.
///
/// Scalars are resolved with the YAML 1.2 core schema rather than YamlDotNet's
/// object binder (which returns every plain scalar as a string). Quoted, literal and
/// folded scalars are always strings, so `preserve_oem: "true"` stays textual while
/// `preserve_oem: true` becomes a boolean. Duplicate mapping keys are rejected:
/// they silently lose data in every mainstream YAML parser.
/// </summary>
internal static class YamlLoader
{
    public static JsonNode? Load(string path, out string? error)
    {
        error = null;
        try
        {
            var text = File.ReadAllText(path);
            var stream = new YamlStream();
            using (var reader = new StringReader(text))
            {
                stream.Load(reader);
            }

            if (stream.Documents.Count == 0)
            {
                return null;
            }

            if (stream.Documents.Count > 1)
            {
                error = "The document contains multiple YAML documents; an IR file must contain exactly one.";
                return null;
            }

            return ToNode(stream.Documents[0].RootNode);
        }
        catch (IrYamlException ex)
        {
            error = ex.Message;
            return null;
        }
        catch (YamlException ex)
        {
            error = ex.InnerException is null
                ? ex.Message
                : $"{ex.Message} ({ex.InnerException.Message})";
            return null;
        }
        catch (ArgumentException ex)
        {
            error = $"Duplicate mapping key: {ex.Message}";
            return null;
        }
        catch (IOException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private static JsonNode? ToNode(YamlNode node) => node switch
    {
        YamlMappingNode mapping => ToObject(mapping),
        YamlSequenceNode sequence => ToArray(sequence),
        YamlScalarNode scalar => ToScalar(scalar),
        _ => throw new IrYamlException($"Unsupported YAML node type '{node.NodeType}'."),
    };

    private static JsonObject ToObject(YamlMappingNode mapping)
    {
        var result = new JsonObject();
        foreach (var pair in mapping.Children)
        {
            if (pair.Key is not YamlScalarNode key || key.Value is null)
            {
                throw new IrYamlException(
                    $"Mapping keys must be scalars (line {pair.Key.Start.Line}, column {pair.Key.Start.Column}).");
            }

            if (!result.TryAdd(key.Value, ToNode(pair.Value)))
            {
                throw new IrYamlException(
                    $"Duplicate mapping key '{key.Value}' at line {key.Start.Line}, column {key.Start.Column}.");
            }
        }

        return result;
    }

    private static JsonArray ToArray(YamlSequenceNode sequence)
    {
        var result = new JsonArray();
        foreach (var child in sequence.Children)
        {
            result.Add(ToNode(child));
        }

        return result;
    }

    private static JsonValue? ToScalar(YamlScalarNode scalar)
    {
        var value = scalar.Value ?? string.Empty;

        if (scalar.Style is ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted
            or ScalarStyle.Literal or ScalarStyle.Folded)
        {
            return JsonValue.Create(value);
        }

        var tag = scalar.Tag.ToString();
        switch (tag)
        {
            case "tag:yaml.org,2002:str" or "!!str":
                return JsonValue.Create(value);
            case "tag:yaml.org,2002:null" or "!!null":
                return null;
            case "tag:yaml.org,2002:bool" or "!!bool":
                return JsonValue.Create(IsTrue(value));
            case "tag:yaml.org,2002:int" or "!!int":
                return TryParseInteger(value, out var explicitInteger)
                    ? JsonValue.Create(explicitInteger)
                    : throw new IrYamlException($"'{value}' is tagged !!int but is not an integer.");
            case "tag:yaml.org,2002:float" or "!!float":
                return TryParseReal(value, out var explicitReal)
                    ? JsonValue.Create(explicitReal)
                    : throw new IrYamlException($"'{value}' is tagged !!float but is not a number.");
        }

        return value switch
        {
            "" or "~" or "null" or "Null" or "NULL" => null,
            "true" or "True" or "TRUE" => JsonValue.Create(true),
            "false" or "False" or "FALSE" => JsonValue.Create(false),
            _ => TryParseInteger(value, out var integer)
                ? JsonValue.Create(integer)
                : TryParseReal(value, out var real)
                    ? JsonValue.Create(real)
                    : JsonValue.Create(value),
        };
    }

    private static bool IsTrue(string value) =>
        value is "true" or "True" or "TRUE";

    private static bool TryParseInteger(string value, out long result) =>
        long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);

    private static bool TryParseReal(string value, out double result)
    {
        result = 0;
        if (value.Length == 0)
        {
            return false;
        }

        var first = value[0];
        if (!char.IsAsciiDigit(first) && first != '-' && first != '+' && first != '.')
        {
            return false;
        }

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
        {
            return false;
        }

        if (!double.IsFinite(result))
        {
            throw new IrYamlException($"Number '{value}' is outside the range the validator can represent.");
        }

        return true;
    }
}
