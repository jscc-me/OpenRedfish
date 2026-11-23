#Requires -Version 7.0
<#
.SYNOPSIS
    Validates spec/ir/*.ir.yaml against spec/schemas/*.schema.json.

.DESCRIPTION
    Thin wrapper around tools/OpenRedfish.IrValidator. The validator checks every
    schema document against the JSON Schema 2020-12 meta-schema, lints keywords,
    validates each IR document, and enforces cross-file rules (referential
    integrity, approved verbs, tier discipline).

    Exit codes: 0 valid, 1 validation failure, 2 usage or I/O failure.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [string] $SpecDirectory,

    [string] $SchemaDirectory,

    [switch] $Json,

    [switch] $Strict,

    [string] $ReportPath,

    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$toolProject = Join-Path $repoRoot 'tools/OpenRedfish.IrValidator'

$arguments = @(
    'run'
    '--project', $toolProject
    '-c', $Configuration
    '--no-launch-profile'
)

if ($NoBuild) {
    $arguments += '--no-build'
}

# An unbound [string] parameter is '', not $null, so test for whitespace explicitly.
$effectiveSpecDirectory = if ([string]::IsNullOrWhiteSpace($SpecDirectory)) {
    Join-Path $repoRoot 'spec/ir'
}
else {
    $SpecDirectory
}

$effectiveSchemaDirectory = if ([string]::IsNullOrWhiteSpace($SchemaDirectory)) {
    Join-Path $repoRoot 'spec/schemas'
}
else {
    $SchemaDirectory
}

$arguments += @(
    '--'
    '--spec-dir', $effectiveSpecDirectory
    '--schema-dir', $effectiveSchemaDirectory
)

if ($Json) { $arguments += '--json' }
if ($Strict) { $arguments += '--strict' }
if ($ReportPath) { $arguments += @('--output', $ReportPath) }

& dotnet @arguments
exit $LASTEXITCODE
