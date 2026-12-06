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

    With -Coverage the run also collects Cobertura coverage and enforces a minimum
    line rate for OpenRedfish.Core. The coverage collector writes intermediate
    files under the OS temp directory, which some sandboxes deny; TMP/TEMP are
    redirected into artifacts/tmp for the duration of the run.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [switch] $SkipRestore,

    [switch] $Coverage,

    [ValidateRange(0.0, 1.0)]
    [double] $CoverageThreshold = 0.90
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$testProject = Join-Path $repoRoot 'tests/OpenRedfish.Core.Tests'
$solution = Join-Path $repoRoot 'OpenRedfish.sln'
$coveragePath = Join-Path $repoRoot 'artifacts/coverage/coverage.cobertura.xml'
$originalTemp = $env:TEMP
$originalTmp = $env:TMP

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

    $testArguments = @(
        'run'
        '--project', $testProject
        '-c', $Configuration
        '--no-build'
    )

    if ($Coverage) {
        $tempDirectory = Join-Path $repoRoot 'artifacts/tmp'
        New-Item -ItemType Directory -Force -Path $tempDirectory | Out-Null
        New-Item -ItemType Directory -Force -Path (Split-Path $coveragePath) | Out-Null
        $env:TMP = $tempDirectory
        $env:TEMP = $tempDirectory

        $testArguments += @(
            '--'
            '--coverage'
            '--coverage-output', $coveragePath
            '--coverage-output-format', 'cobertura'
        )
    }

    Write-Host '== xUnit (Tier 1) ==' -ForegroundColor Cyan
    & dotnet @testArguments
    if ($LASTEXITCODE -ne 0) { throw "Tier 1 tests failed with exit code $LASTEXITCODE." }

    if ($Coverage) {
        Write-Host '== coverage gate ==' -ForegroundColor Cyan
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Test-Coverage.ps1') -Path $coveragePath -MinimumLineRate $CoverageThreshold
        if ($LASTEXITCODE -ne 0) { throw "Coverage gate failed with exit code $LASTEXITCODE." }
    }

    Write-Host ''
    Write-Host 'Tier 1 PASSED' -ForegroundColor Green
}
finally {
    $env:TEMP = $originalTemp
    $env:TMP = $originalTmp
    Pop-Location
}
