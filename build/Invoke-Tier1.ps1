#Requires -Version 7.0
<#
.SYNOPSIS
    Runs the complete Tier 1 gate: restore, build, IR validation, xUnit suite.

.DESCRIPTION
    Tier 1 is offline and must pass on every commit. It proves the IR contracts,
    the validator, and the shared Core library build identically for net8.0 and
    net10.0.

    The xUnit project runs on Microsoft.Testing.Platform, so it is launched
    directly instead of through a VSTest testhost. That keeps the gate portable to
    CI runners, developer machines and constrained build sandboxes.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [switch] $SkipRestore
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$testProject = Join-Path $repoRoot 'tests/OpenRedfish.Core.Tests'
$solution = Join-Path $repoRoot 'OpenRedfish.sln'

Push-Location $repoRoot
try {
    if (-not $SkipRestore) {
        Write-Host '== restore ==' -ForegroundColor Cyan
        & dotnet restore $solution
        if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed with exit code $LASTEXITCODE." }
    }

    Write-Host '== build ==' -ForegroundColor Cyan
    & dotnet build $solution -c $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE." }

    Write-Host '== IR contracts ==' -ForegroundColor Cyan
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Validate-IR.ps1') -Configuration $Configuration -NoBuild -Strict
    if ($LASTEXITCODE -ne 0) { throw "IR validation failed with exit code $LASTEXITCODE." }

    Write-Host '== xUnit (Tier 1) ==' -ForegroundColor Cyan
    & dotnet run --project $testProject -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { throw "Tier 1 tests failed with exit code $LASTEXITCODE." }

    Write-Host ''
    Write-Host 'Tier 1 PASSED' -ForegroundColor Green
}
finally {
    Pop-Location
}
