using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OpenRedfish.IrValidator;

internal sealed class ResourcesDocument
{
    [JsonPropertyName("resources")]
    public List<ResourceDef> Resources { get; set; } = [];
}

internal sealed class ResourceDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("odata_type")]
    public string OdataType { get; set; } = string.Empty;

    [JsonPropertyName("uri_template")]
    public string? UriTemplate { get; set; }

    [JsonPropertyName("collection_uri_template")]
    public string? CollectionUriTemplate { get; set; }

    [JsonPropertyName("is_singleton")]
    public bool IsSingleton { get; set; }

    [JsonPropertyName("preserve_oem")]
    public bool PreserveOem { get; set; }

    [JsonPropertyName("fields")]
    public List<FieldDef> Fields { get; set; } = [];

    [JsonPropertyName("lazy_links")]
    public List<LazyLinkDef> LazyLinks { get; set; } = [];
}

internal sealed class FieldDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("json_path")]
    public string JsonPath { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("read_only")]
    public bool ReadOnly { get; set; }

    [JsonPropertyName("items_type")]
    public string? ItemsType { get; set; }

    [JsonPropertyName("resource")]
    public string? Resource { get; set; }
}

internal sealed class LazyLinkDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("json_path")]
    public string JsonPath { get; set; } = string.Empty;

    [JsonPropertyName("target")]
    public string Target { get; set; } = string.Empty;

    [JsonPropertyName("is_collection")]
    public bool IsCollection { get; set; }
}

internal sealed class OperationsDocument
{
    [JsonPropertyName("operations")]
    public List<OperationDef> Operations { get; set; } = [];
}

internal sealed class OperationDef
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("ps_cmdlet")]
    public string PsCmdlet { get; set; } = string.Empty;

    [JsonPropertyName("http_method")]
    public string HttpMethod { get; set; } = string.Empty;

    [JsonPropertyName("uri_template")]
    public string UriTemplate { get; set; } = string.Empty;

    [JsonPropertyName("is_mutating")]
    public bool IsMutating { get; set; }

    [JsonPropertyName("requires_etag")]
    public bool RequiresEtag { get; set; }

    [JsonPropertyName("is_async_202")]
    public bool IsAsync202 { get; set; }

    [JsonPropertyName("supports_should_process")]
    public bool SupportsShouldProcess { get; set; }

    [JsonPropertyName("input_params")]
    public List<InputParamDef> InputParams { get; set; } = [];

    [JsonPropertyName("output_resource")]
    public string? OutputResource { get; set; }

    [JsonPropertyName("output_cardinality")]
    public string OutputCardinality { get; set; } = "single";

    [JsonPropertyName("session_effect")]
    public string SessionEffect { get; set; } = "none";

    [JsonPropertyName("related_quirks")]
    public List<string> RelatedQuirks { get; set; } = [];
}

internal sealed class InputParamDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("required")]
    public bool Required { get; set; }

    [JsonPropertyName("position")]
    public int? Position { get; set; }
}

internal sealed class QuirksDocument
{
    [JsonPropertyName("quirks")]
    public List<QuirkDef> Quirks { get; set; } = [];
}

internal sealed class QuirkDef
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("max_retries")]
    public int MaxRetries { get; set; }

    [JsonPropertyName("retry_on_methods")]
    public List<string> RetryOnMethods { get; set; } = [];

    [JsonPropertyName("backoff")]
    public BackoffDef? Backoff { get; set; }

    [JsonPropertyName("coerce")]
    public CoerceDef? Coerce { get; set; }
}

internal sealed class BackoffDef
{
    [JsonPropertyName("base_ms")]
    public int BaseMs { get; set; }

    [JsonPropertyName("max_ms")]
    public int MaxMs { get; set; }
}

internal sealed class CoerceDef
{
    [JsonPropertyName("json_path")]
    public string JsonPath { get; set; } = string.Empty;

    [JsonPropertyName("from_type")]
    public string FromType { get; set; } = string.Empty;

    [JsonPropertyName("to_type")]
    public string ToType { get; set; } = string.Empty;
}

internal sealed class ScenariosDocument
{
    [JsonPropertyName("scenarios")]
    public List<ScenarioDef> Scenarios { get; set; } = [];
}

internal sealed class ScenarioDef
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("tier")]
    public int Tier { get; set; }

    [JsonPropertyName("given")]
    public List<GivenStepDef> Given { get; set; } = [];

    [JsonPropertyName("when")]
    public List<WhenStepDef> When { get; set; } = [];

    [JsonPropertyName("then")]
    public List<JsonNode?> Then { get; set; } = [];
}

internal sealed class GivenStepDef
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("profile")]
    public string? Profile { get; set; }

    [JsonPropertyName("operation_id")]
    public string? OperationId { get; set; }

    [JsonPropertyName("resource")]
    public string? Resource { get; set; }
}

internal sealed class WhenStepDef
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("operation_id")]
    public string? OperationId { get; set; }

    [JsonPropertyName("count")]
    public int? Count { get; set; }
}

internal sealed record Entry<T>(string File, T Value);

internal sealed class SpecModel
{
    public List<Entry<ResourceDef>> Resources { get; } = [];

    public List<Entry<OperationDef>> Operations { get; } = [];

    public List<Entry<QuirkDef>> Quirks { get; } = [];

    public List<Entry<ScenarioDef>> Scenarios { get; } = [];
}
