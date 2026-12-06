#Requires -Version 7.0
<#
.SYNOPSIS
    Runs the Tier 2 integration suite against the emulator (and session facade).

.DESCRIPTION
    Tier 2 exercises real HTTP: anonymous discovery against the DMTF emulator, and
    authenticated connect/discover/dispose against the test-only session facade.
    The facade exists because the upstream emulator has no conformant Sessions
    collection (BLK-002).

    With -StartNative the emulator and facade are started locally from
    .emulator/src and .emulator/venv, then stopped afterwards. Without it, set
    OPENREDFISH_EMULATOR_URI and OPENREDFISH_FACADE_URI yourself (or run Docker
    compose).
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [switch] $StartNative,

    [switch] $SkipBuild,

    [switch] $SkipSmoke,

    [int] $EmulatorPort = 5000,

    [int] $FacadePort = 5001
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$integrationProject = Join-Path $repoRoot 'tests/OpenRedfish.Core.IntegrationTests'
$started = $false

try {
    if ($StartNative) {
        Write-Host '== start native emulator + facade ==' -ForegroundColor Cyan
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Start-Emulator.ps1') -Port $EmulatorPort -FacadePort $FacadePort -WithFacade
        if ($LASTEXITCODE -ne 0) { throw "Native harness failed with exit code $LASTEXITCODE." }
        $started = $true
    }

    $env:OPENREDFISH_EMULATOR_URI = "http://127.0.0.1:$EmulatorPort"
    $env:OPENREDFISH_FACADE_URI = "http://127.0.0.1:$FacadePort"

    if (-not $SkipSmoke) {
        Write-Host '== emulator smoke ==' -ForegroundColor Cyan
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Test-Emulator.ps1') -BaseUri $env:OPENREDFISH_EMULATOR_URI -TimeoutSeconds 30
        if ($LASTEXITCODE -ne 0) { throw "Emulator smoke test failed with exit code $LASTEXITCODE." }
    }

    if (-not $SkipBuild) {
        Write-Host '== build integration tests ==' -ForegroundColor Cyan
        & dotnet build $integrationProject -c $Configuration
        if ($LASTEXITCODE -ne 0) { throw "Integration test build failed with exit code $LASTEXITCODE." }
    }

    Write-Host '== Tier 2 integration tests ==' -ForegroundColor Cyan
    & dotnet run --project $integrationProject -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { throw "Tier 2 tests failed with exit code $LASTEXITCODE." }

    Write-Host ''
    Write-Host 'Tier 2 PASSED' -ForegroundColor Green
}
finally {
    if ($started) {
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Stop-Emulator.ps1')
    }

    Remove-Item Env:OPENREDFISH_EMULATOR_URI -ErrorAction SilentlyContinue
    Remove-Item Env:OPENREDFISH_FACADE_URI -ErrorAction SilentlyContinue
}
