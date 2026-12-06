using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenRedfish.IrValidator;

/// <summary>
/// Cross-document rules that JSON Schema cannot express: referential integrity,
/// cmdlet naming, session lifecycle, placeholder binding and tier discipline.
/// Rules only run when their target document validated, so one typo cannot
/// cascade into dozens of secondary findings.
/// </summary>
internal static class SemanticRules
{
    private static readonly HashSet<string> ReservedFieldNames = new(StringComparer.Ordinal)
    {
        "Oem",
        "RawJson",
    };

    private static readonly string[] ObjectParameterTypes = ["pscustomobject", "hashtable", "json"];

    private static readonly Regex PlaceholderPattern = new(
        "\\{([A-Za-z_][A-Za-z0-9_]*)\\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Lazy<HashSet<string>> ApprovedVerbs = new(LoadApprovedVerbs);

    public static void Run(SpecModel model, Report report, ValidationContext context)
    {
        CheckIrVersions(model, report);

        var resourceNames = CheckResources(model, report);
        var quirks = CheckQuirks(model, report);
        var operationIds = CheckOperations(model, report, resourceNames, quirks, context);
        CheckScenarios(model, report, operationIds, model.Operations, context);
    }

    private static void CheckIrVersions(SpecModel model, Report report)
    {
        if (model.IrVersions.Count < 2)
        {
            return;
        }

        var distinct = model.IrVersions
            .Select(entry => entry.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (distinct.Count > 1)
        {
            report.Error(model.IrVersions[0].File, "/ir_version", "IR329",
                $"All IR documents must share one ir_version; found {string.Join(", ", distinct)}.");
        }
    }

    private static HashSet<string> CheckResources(SpecModel model, Report report)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var seen = new Dictionary<string, Entry<ResourceDef>>(StringComparer.Ordinal);

        foreach (var entry in model.Resources)
        {
            var resource = entry.Value;
            names.Add(resource.Name);

            if (!seen.TryAdd(resource.Name, entry))
            {
                report.Error(entry.File, $"/resources[{resource.Name}]", "IR300",
                    $"Duplicate resource name '{resource.Name}' (first defined in {seen[resource.Name].File}).");
            }
        }

        if (model.Resources.Count > 0 && !names.Contains("ServiceRoot"))
        {
            report.Error(model.Resources[0].File, "/resources", "IR316",
                "The resources IR must define ServiceRoot; every traversal starts there.");
        }

        foreach (var entry in model.Resources)
        {
            var resource = entry.Value;
            var location = $"/resources[{resource.Name}]";

            if (resource.IsSingleton && resource.UriTemplate?.Contains('{', StringComparison.Ordinal) == true)
            {
                report.Error(entry.File, $"{location}/uri_template", "IR317",
                    "A singleton resource URI must not contain placeholders.");
            }

            var fieldNames = new HashSet<string>(StringComparer.Ordinal);
            var jsonPaths = new HashSet<string>(StringComparer.Ordinal);

            foreach (var field in resource.Fields)
            {
                var fieldLocation = $"{location}/fields[{field.Name}]";

                if (!fieldNames.Add(field.Name))
                {
                    report.Error(entry.File, fieldLocation, "IR301",
                        $"Duplicate field name '{field.Name}' on resource '{resource.Name}'.");
                }

                if (!jsonPaths.Add(field.JsonPath))
                {
                    report.Error(entry.File, fieldLocation, "IR302",
                        $"Duplicate json_path '{field.JsonPath}' on resource '{resource.Name}'.");
                }

                if (ReservedFieldNames.Contains(field.Name) ||
                    field.JsonPath.StartsWith("@odata", StringComparison.Ordinal))
                {
                    report.Error(entry.File, fieldLocation, "IR303",
                        $"'{field.Name}' is reserved: OEM payloads and @odata metadata are preserved by the serializer, not declared as fields.");
                }

                if (field.JsonPath.Equals("Oem", StringComparison.Ordinal) ||
                    field.JsonPath.StartsWith("Oem.", StringComparison.Ordinal))
                {
                    report.Error(entry.File, fieldLocation, "IR328",
                        "A field must not project out of Oem: the whole OEM payload is preserved and exposed as .Oem, and a second typed view would diverge on round-trip.");
                }

                if (field.Type == "reference" && !string.IsNullOrEmpty(field.Resource) && !names.Contains(field.Resource))
                {
                    report.Error(entry.File, fieldLocation, "IR304",
                        $"Field references unknown resource '{field.Resource}'.");
                }

                if (field.ItemsType == "reference" && !string.IsNullOrEmpty(field.Resource) && !names.Contains(field.Resource))
                {
                    report.Error(entry.File, fieldLocation, "IR304",
                        $"Array items reference unknown resource '{field.Resource}'.");
                }
            }

            if (resource.Discovery is not null && !resource.Name.Equals("ServiceRoot", StringComparison.Ordinal))
            {
                report.Error(entry.File, $"{location}/discovery", "IR335",
                    "The discovery block is only valid on ServiceRoot; it declares the top-level service-link map.");
            }

            foreach (var link in resource.LazyLinks)
            {
                if (!names.Contains(link.Target))
                {
                    report.Error(entry.File, $"{location}/lazy_links[{link.Name}]", "IR305",
                        $"Lazy link '{link.Name}' targets unknown resource '{link.Target}'.");
                }
            }
        }

        return names;
    }

    private static List<Entry<QuirkDef>> CheckQuirks(SpecModel model, Report report)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var valid = new List<Entry<QuirkDef>>();

        foreach (var entry in model.Quirks)
        {
            var quirk = entry.Value;
            if (!ids.Add(quirk.Id))
            {
                report.Error(entry.File, $"/quirks[{quirk.Id}]", "IR300", $"Duplicate quirk id '{quirk.Id}'.");
            }

            valid.Add(entry);

            if (quirk.Backoff is { } backoff && backoff.MaxMs < backoff.BaseMs)
            {
                report.Error(entry.File, $"/quirks[{quirk.Id}]/backoff", "IR312",
                    $"backoff.max_ms ({backoff.MaxMs}) must be greater than or equal to base_ms ({backoff.BaseMs}).");
            }

            if (quirk.Action == "coerce_type" && quirk.Coerce is { } coerce)
            {
                if (string.Equals(coerce.FromType, coerce.ToType, StringComparison.Ordinal))
                {
                    report.Error(entry.File, $"/quirks[{quirk.Id}]/coerce", "IR313",
                        "coerce.from_type and coerce.to_type are identical; the rule can never apply.");
                }

                if (quirk.Trigger?.Payload is { } payload &&
                    !string.Equals(payload.JsonPath, coerce.JsonPath, StringComparison.Ordinal))
                {
                    report.Error(entry.File, $"/quirks[{quirk.Id}]", "IR330",
                        $"trigger.payload.json_path ('{payload.JsonPath}') and coerce.json_path ('{coerce.JsonPath}') must agree.");
                }
            }

            if (quirk.Action == "retry_backoff" && quirk.MaxRetries == 0)
            {
                report.Warning(entry.File, $"/quirks[{quirk.Id}]", "IR320",
                    "retry_backoff with max_retries: 0 never retries; disable the quirk instead.");
            }
        }

        return valid;
    }

    private static HashSet<string> CheckOperations(
        SpecModel model,
        Report report,
        HashSet<string> resourceNames,
        List<Entry<QuirkDef>> quirks,
        ValidationContext context)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var cmdlets = new Dictionary<string, Entry<OperationDef>>(StringComparer.OrdinalIgnoreCase);
        var quirkById = quirks.ToDictionary(entry => entry.Value.Id, entry => entry.Value, StringComparer.Ordinal);

        foreach (var entry in model.Operations)
        {
            var operation = entry.Value;
            var location = $"/operations[{operation.Id}]";

            if (!ids.Add(operation.Id))
            {
                report.Error(entry.File, location, "IR300", $"Duplicate operation id '{operation.Id}'.");
            }

            if (!cmdlets.TryAdd(operation.PsCmdlet, entry))
            {
                report.Error(entry.File, location, "IR309",
                    $"Cmdlet '{operation.PsCmdlet}' is already defined by operation '{cmdlets[operation.PsCmdlet].Value.Id}'.");
            }

            var separator = operation.PsCmdlet.IndexOf('-', StringComparison.Ordinal);
            var verb = separator > 0 ? operation.PsCmdlet[..separator] : operation.PsCmdlet;
            if (!ApprovedVerbs.Value.Contains(verb))
            {
                report.Error(entry.File, location, "IR308",
                    $"'{verb}' is not an approved PowerShell verb. Run Get-Verb for the supported list.");
            }

            if (context.ResourcesValidated && operation.OutputResource is { } outputResource &&
                !resourceNames.Contains(outputResource))
            {
                report.Error(entry.File, location, "IR306",
                    $"output_resource '{outputResource}' is not defined in resources IR.");
            }

            if (operation.OutputCardinality == "collection" && operation.OutputResource is null)
            {
                report.Error(entry.File, location, "IR319",
                    "output_cardinality: collection requires an output_resource.");
            }

            if (operation.IsMutating && !operation.SupportsShouldProcess && !operation.Teardown)
            {
                report.Error(entry.File, location, "IR311",
                    "Mutating operations must support ShouldProcess so -WhatIf and -Confirm are available.");
            }

            var parameterNames = operation.InputParams
                .Select(parameter => parameter.Name)
                .ToHashSet(StringComparer.Ordinal);

            CheckSessionParameter(entry.File, location, operation, report);

            if (operation.UriTemplate.Equals("/redfish/v1", StringComparison.Ordinal) &&
                (operation.HttpMethod != "GET" || operation.IsMutating ||
                 !string.Equals(operation.OutputResource, "ServiceRoot", StringComparison.Ordinal)))
            {
                report.Error(entry.File, location, "IR336",
                    "An operation on /redfish/v1 must be a non-mutating GET whose output_resource is ServiceRoot.");
            }

            if (operation.HttpMethod == "NONE" && operation.UriTemplate != "NONE")
            {
                report.Error(entry.File, location, "IR310", "http_method: NONE requires uri_template: NONE.");
            }

            if (operation.UriTemplate == "NONE" && operation.HttpMethod != "NONE")
            {
                report.Error(entry.File, location, "IR310", "uri_template: NONE requires http_method: NONE.");
            }

            CheckPathParameters(entry.File, location, operation, parameterNames, report);
            CheckListing(entry.File, location, operation, report);
            CheckDispatch(entry.File, location, operation, parameterNames, report);

            foreach (var parameter in operation.InputParams)
            {
                if (parameter.Required && parameter.Default is not null)
                {
                    report.Error(entry.File, $"{location}/input_params[{parameter.Name}]", "IR327",
                        "A required parameter must not declare a default value.");
                }

                if (!DefaultMatchesType(parameter))
                {
                    report.Error(entry.File, $"{location}/input_params[{parameter.Name}]/default", "IR327",
                        $"The default value does not match declared type '{parameter.Type}'.");
                }
            }

            foreach (var quirkId in operation.RelatedQuirks)
            {
                if (quirkById.TryGetValue(quirkId, out var quirk))
                {
                    if (quirk.Action == "retry_backoff" && quirk.RetryOnMethods.Count > 0 &&
                        operation.HttpMethod is not ("NONE" or "") &&
                        !quirk.RetryOnMethods.Contains(operation.HttpMethod))
                    {
                        report.Error(entry.File, location, "IR325",
                            $"Quirk '{quirkId}' does not retry {operation.HttpMethod}, so it cannot apply to this operation.");
                    }
                }
                else if (context.QuirksValidated)
                {
                    report.Error(entry.File, location, "IR307", $"related_quirks references unknown quirk '{quirkId}'.");
                }
            }
        }

        var creates = model.Operations.Where(entry => entry.Value.SessionEffect == "creates").ToList();
        var destroys = model.Operations.Where(entry => entry.Value.SessionEffect == "destroys").ToList();
        if (creates.Count > 0 && destroys.Count == 0)
        {
            report.Error(creates[0].File, $"/operations[{creates[0].Value.Id}]", "IR322",
                "A session-creating operation exists without a matching session-destroying operation.");
        }

        return ids;
    }

    private static void CheckSessionParameter(string file, string location, OperationDef operation, Report report)
    {
        var sessionParameters = operation.InputParams.Count(parameter => parameter.IsSession);

        if (operation.SessionEffect == "creates")
        {
            if (sessionParameters > 0)
            {
                report.Error(file, location, "IR321",
                    "A session-creating operation must not declare an is_session parameter.");
            }

            return;
        }

        if (sessionParameters != 1)
        {
            report.Error(file, location, "IR321",
                $"Every operation except session creation must declare exactly one is_session parameter; found {sessionParameters}.");
        }
    }

    private static void CheckPathParameters(
        string file,
        string location,
        OperationDef operation,
        HashSet<string> parameterNames,
        Report report)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);

        foreach (var pathParam in operation.PathParams)
        {
            if (!declared.Add(pathParam.Placeholder))
            {
                report.Error(file, $"{location}/path_params", "IR324",
                    $"Placeholder '{{{pathParam.Placeholder}}}' is declared more than once.");
            }

            if (!parameterNames.Contains(pathParam.From))
            {
                report.Error(file, $"{location}/path_params", "IR324",
                    $"path_params.from '{pathParam.From}' is not an input parameter.");
                continue;
            }

            if (pathParam.Extract is { } extract)
            {
                var source = operation.InputParams.First(parameter => parameter.Name == pathParam.From);
                if (!ObjectParameterTypes.Contains(source.Type, StringComparer.Ordinal))
                {
                    report.Error(file, $"{location}/path_params", "IR324",
                        $"extract is only valid for object parameters; '{source.Name}' is '{source.Type}'.");
                }

                if (string.IsNullOrWhiteSpace(extract))
                {
                    report.Error(file, $"{location}/path_params", "IR324", "extract must name a property.");
                }
            }
        }

        foreach (var template in new[] { operation.UriTemplate, operation.ListUriTemplate })
        {
            if (string.IsNullOrEmpty(template) || template == "NONE")
            {
                continue;
            }

            foreach (Match match in PlaceholderPattern.Matches(template))
            {
                var placeholder = match.Groups[1].Value;
                if (!declared.Contains(placeholder))
                {
                    report.Error(file, $"{location}/uri_template", "IR324",
                        $"Placeholder '{{{placeholder}}}' is not declared in path_params.");
                }
            }
        }
    }

    private static void CheckListing(string file, string location, OperationDef operation, Report report)
    {
        if (operation.ListUriTemplate is not { } listUri)
        {
            return;
        }

        if (!operation.UriTemplate.StartsWith(listUri + "/", StringComparison.Ordinal))
        {
            report.Error(file, $"{location}/list_uri_template", "IR332",
                $"list_uri_template '{listUri}' must be a path prefix of uri_template '{operation.UriTemplate}'.");
            return;
        }

        var selector = operation.PathParams.FirstOrDefault(pathParam =>
            operation.UriTemplate.Contains("{" + pathParam.Placeholder + "}", StringComparison.Ordinal) &&
            !listUri.Contains("{" + pathParam.Placeholder + "}", StringComparison.Ordinal));

        if (selector is null)
        {
            report.Error(file, $"{location}/list_uri_template", "IR332",
                "list_uri_template requires at least one path parameter that only the item URI uses.");
            return;
        }

        var source = operation.InputParams.FirstOrDefault(parameter => parameter.Name == selector.From);
        if (source is null || source.Required)
        {
            report.Error(file, $"{location}/list_uri_template", "IR332",
                $"The selector parameter '{selector.From}' must exist and be optional for list mode to be reachable.");
        }
    }

    private static void CheckDispatch(
        string file,
        string location,
        OperationDef operation,
        HashSet<string> parameterNames,
        Report report)
    {
        if (operation.Dispatch is not { } dispatch)
        {
            return;
        }

        foreach (var name in new[] { dispatch.MethodParam, dispatch.UriParam, dispatch.BodyParam, dispatch.HeadersParam })
        {
            if (!string.IsNullOrEmpty(name) && !parameterNames.Contains(name))
            {
                report.Error(file, $"{location}/dispatch", "IR333",
                    $"dispatch parameter '{name}' is not an input parameter.");
            }
        }
    }

    private static void CheckScenarios(
        SpecModel model,
        Report report,
        HashSet<string> operationIds,
        List<Entry<OperationDef>> operations,
        ValidationContext context)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in model.Scenarios)
        {
            var scenario = entry.Value;
            var location = $"/scenarios[{scenario.Id}]";

            if (!ids.Add(scenario.Id))
            {
                report.Error(entry.File, location, "IR300", $"Duplicate scenario id '{scenario.Id}'.");
            }

            if (context.OperationsValidated)
            {
                foreach (var operationId in scenario.When
                             .Select(step => step.OperationId)
                             .Concat(scenario.Given.Select(step => step.OperationId))
                             .Where(id => id is not null))
                {
                    if (!operationIds.Contains(operationId!))
                    {
                        report.Error(entry.File, location, "IR314",
                            $"Scenario step references unknown operation '{operationId}'.");
                    }
                }
            }

            foreach (var given in scenario.Given.Where(given => given.Path is not null))
            {
                var fixture = Path.Combine(
                    context.RepositoryRoot,
                    given.Path!.Replace('/', Path.DirectorySeparatorChar));

                if (!File.Exists(fixture))
                {
                    report.Error(entry.File, location, "IR326",
                        $"Fixture '{given.Path}' does not exist.");
                }
            }

            var usesEmulator = scenario.Given.Any(given => given.Kind == "emulator");
            var usesChaos = scenario.Given.Any(given => given.Kind == "quirk_profile");

            if (scenario.Tier == 1 && (usesEmulator || usesChaos))
            {
                report.Error(entry.File, location, "IR315",
                    "Tier 1 scenarios are offline; they must not depend on the emulator or the chaos proxy.");
            }

            if (scenario.Tier == 1 && scenario.When.Any(step => step.Kind != "replay"))
            {
                report.Error(entry.File, location, "IR334",
                    "Tier 1 scenarios must use 'when: { kind: replay }' so no runner can turn them into network calls.");
            }

            if (scenario.Tier == 2 && !usesEmulator)
            {
                report.Error(entry.File, location, "IR315", "Tier 2 scenarios must declare a 'given' emulator step.");
            }

            if (scenario.Tier == 2 && usesChaos)
            {
                report.Error(entry.File, location, "IR315", "Tier 2 scenarios must not use a chaos quirk profile; use Tier 3.");
            }

            if (scenario.Tier == 3 && !usesChaos)
            {
                report.Error(entry.File, location, "IR315", "Tier 3 scenarios must declare a 'given' quirk_profile step.");
            }
        }

        var creatingIds = operations
            .Where(entry => entry.Value.SessionEffect == "creates")
            .Select(entry => entry.Value.Id)
            .ToHashSet(StringComparer.Ordinal);

        if (creatingIds.Count == 0)
        {
            return;
        }

        var exercisesCreateAndLeakCheck = model.Scenarios.Any(entry =>
            entry.Value.When.Any(step => step.OperationId is { } id && creatingIds.Contains(id)) &&
            entry.Value.Then.Any(node => StepKind(node) == "no_leaked_sessions"));

        if (!exercisesCreateAndLeakCheck)
        {
            var file = model.Scenarios.Count > 0 ? model.Scenarios[0].File : "<scenarios>";
            report.Error(file, "/scenarios", "IR323",
                "No scenario creates a session and asserts no_leaked_sessions; the zero-orphaned-session invariant is untested.");
        }
    }

    private static string? StepKind(JsonNode? node) =>
        node is JsonObject step && step["kind"] is JsonValue value && value.TryGetValue<string>(out var kind)
            ? kind
            : null;

    private static bool DefaultMatchesType(InputParamDef parameter)
    {
        if (parameter.Default is not JsonValue value || parameter.Type == "json")
        {
            return true;
        }

        var kind = value.GetValueKind();
        return parameter.Type switch
        {
            "string[]" => kind == JsonValueKind.Array,
            "string" or "uri" or "datetime" => kind == JsonValueKind.String,
            "int" or "long" => kind == JsonValueKind.Number && value.TryGetValue<long>(out _),
            "double" => kind == JsonValueKind.Number,
            "bool" or "switch" => kind is JsonValueKind.True or JsonValueKind.False,
            _ => true,
        };
    }

    private static HashSet<string> LoadApprovedVerbs()
    {
        var verbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var stream = typeof(SemanticRules).Assembly
            .GetManifestResourceStream("OpenRedfish.IrValidator.Data.approved-verbs.txt");
        if (stream is null)
        {
            return verbs;
        }

        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            var verb = line.Trim();
            if (verb.Length > 0)
            {
                verbs.Add(verb);
            }
        }

        return verbs;
    }
}
