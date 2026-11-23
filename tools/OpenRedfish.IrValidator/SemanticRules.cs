namespace OpenRedfish.IrValidator;

/// <summary>
/// Cross-document rules that JSON Schema cannot express: referential integrity,
/// cmdlet naming, tier discipline and the zero-orphaned-session contract.
/// </summary>
internal static class SemanticRules
{
    private static readonly HashSet<string> ReservedFieldNames = new(StringComparer.Ordinal)
    {
        "Oem",
        "RawJson",
    };

    private static readonly Lazy<HashSet<string>> ApprovedVerbs = new(LoadApprovedVerbs);

    public static void Run(SpecModel model, Report report)
    {
        var resourceNames = CheckResources(model, report);
        var quirkIds = CheckQuirks(model, report);
        var operationIds = CheckOperations(model, report, resourceNames, quirkIds);
        CheckScenarios(model, report, operationIds);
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

            for (var index = 0; index < resource.Fields.Count; index++)
            {
                var field = resource.Fields[index];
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

            for (var index = 0; index < resource.LazyLinks.Count; index++)
            {
                var link = resource.LazyLinks[index];
                if (!names.Contains(link.Target))
                {
                    report.Error(entry.File, $"{location}/lazy_links[{link.Name}]", "IR305",
                        $"Lazy link '{link.Name}' targets unknown resource '{link.Target}'.");
                }
            }
        }

        return names;
    }

    private static HashSet<string> CheckQuirks(SpecModel model, Report report)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in model.Quirks)
        {
            var quirk = entry.Value;
            if (!ids.Add(quirk.Id))
            {
                report.Error(entry.File, $"/quirks[{quirk.Id}]", "IR300", $"Duplicate quirk id '{quirk.Id}'.");
            }

            if (quirk.Backoff is { } backoff && backoff.MaxMs < backoff.BaseMs)
            {
                report.Error(entry.File, $"/quirks[{quirk.Id}]/backoff", "IR312",
                    $"backoff.max_ms ({backoff.MaxMs}) must be greater than or equal to base_ms ({backoff.BaseMs}).");
            }

            if (quirk.Action == "coerce_type" && quirk.Coerce is { } coerce &&
                string.Equals(coerce.FromType, coerce.ToType, StringComparison.Ordinal))
            {
                report.Error(entry.File, $"/quirks[{quirk.Id}]/coerce", "IR313",
                    "coerce.from_type and coerce.to_type are identical; the rule can never apply.");
            }

            if (quirk.Action == "retry_backoff" && quirk.MaxRetries == 0)
            {
                report.Warning(entry.File, $"/quirks[{quirk.Id}]", "IR320",
                    "retry_backoff with max_retries: 0 never retries; disable the quirk instead.");
            }
        }

        return ids;
    }

    private static HashSet<string> CheckOperations(
        SpecModel model,
        Report report,
        HashSet<string> resourceNames,
        HashSet<string> quirkIds)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var cmdlets = new Dictionary<string, Entry<OperationDef>>(StringComparer.OrdinalIgnoreCase);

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

            if (operation.OutputResource is { } outputResource && !resourceNames.Contains(outputResource))
            {
                report.Error(entry.File, location, "IR306",
                    $"output_resource '{outputResource}' is not defined in resources IR.");
            }

            if (operation.OutputCardinality == "collection" && operation.OutputResource is null)
            {
                report.Error(entry.File, location, "IR319",
                    "output_cardinality: collection requires an output_resource.");
            }

            foreach (var quirk in operation.RelatedQuirks.Where(quirk => !quirkIds.Contains(quirk)))
            {
                report.Error(entry.File, location, "IR307", $"related_quirks references unknown quirk '{quirk}'.");
            }

            if (operation.HttpMethod == "NONE" && operation.UriTemplate != "NONE")
            {
                report.Error(entry.File, location, "IR310",
                    "http_method: NONE requires uri_template: NONE.");
            }

            if (operation.UriTemplate == "NONE" && operation.HttpMethod != "NONE")
            {
                report.Error(entry.File, location, "IR310",
                    "uri_template: NONE requires http_method: NONE.");
            }

            if (operation.IsMutating && !operation.SupportsShouldProcess)
            {
                report.Error(entry.File, location, "IR311",
                    "Mutating operations must support ShouldProcess so -WhatIf and -Confirm are available.");
            }

            var parameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var positions = new HashSet<int>();
            for (var index = 0; index < operation.InputParams.Count; index++)
            {
                var parameter = operation.InputParams[index];
                var parameterLocation = $"{location}/input_params[{parameter.Name}]";

                if (!parameterNames.Add(parameter.Name))
                {
                    report.Error(entry.File, parameterLocation, "IR318",
                        $"Duplicate input parameter name '{parameter.Name}'.");
                }

                if (parameter.Position is { } position && !positions.Add(position))
                {
                    report.Error(entry.File, parameterLocation, "IR318",
                        $"Duplicate input parameter position {position}.");
                }
            }
        }

        return ids;
    }

    private static void CheckScenarios(SpecModel model, Report report, HashSet<string> operationIds)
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

            foreach (var step in scenario.When)
            {
                if (step.OperationId is { } operationId && !operationIds.Contains(operationId))
                {
                    report.Error(entry.File, location, "IR314",
                        $"'when' step references unknown operation '{operationId}'.");
                }
            }

            foreach (var step in scenario.Given)
            {
                if (step.OperationId is { } operationId && !operationIds.Contains(operationId))
                {
                    report.Error(entry.File, location, "IR314",
                        $"'given' step references unknown operation '{operationId}'.");
                }
            }

            var usesEmulator = scenario.Given.Any(step => step.Kind == "emulator");
            var usesChaos = scenario.Given.Any(step => step.Kind == "quirk_profile");

            if (scenario.Tier == 1 && (usesEmulator || usesChaos))
            {
                report.Error(entry.File, location, "IR315",
                    "Tier 1 scenarios are offline; they must not depend on the emulator or the chaos proxy.");
            }

            if (scenario.Tier == 2 && !usesEmulator)
            {
                report.Error(entry.File, location, "IR315",
                    "Tier 2 scenarios must declare a 'given' emulator step.");
            }

            if (scenario.Tier == 2 && usesChaos)
            {
                report.Error(entry.File, location, "IR315",
                    "Tier 2 scenarios must not use a chaos quirk profile; use Tier 3.");
            }

            if (scenario.Tier == 3 && !usesChaos)
            {
                report.Error(entry.File, location, "IR315",
                    "Tier 3 scenarios must declare a 'given' quirk_profile step.");
            }
        }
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
