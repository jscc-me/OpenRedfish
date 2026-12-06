#Requires -Version 7.0
<#
.SYNOPSIS
    Enforces a minimum line-coverage rate from a Cobertura report.

.DESCRIPTION
    Reads the report produced by Microsoft.Testing.Extensions.CodeCoverage and
    checks a single package (OpenRedfish.Core by default). The validator, tests and
    tooling are deliberately excluded from the threshold.

.PARAMETER Path
    Path to coverage.cobertura.xml.

.PARAMETER MinimumLineRate
    Minimum line rate in the range 0..1. Defaults to 0.90.

.PARAMETER Package
    Cobertura package name to check. Defaults to OpenRedfish.Core.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Path,

    [ValidateRange(0.0, 1.0)]
    [double] $MinimumLineRate = 0.90,

    [string] $Package = 'OpenRedfish.Core'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Path)) {
    throw "Coverage report not found: $Path"
}

[xml] $coverage = Get-Content -LiteralPath $Path
$packageNode = @($coverage.coverage.packages.package | Where-Object { $_.name -eq $Package }) |
    Select-Object -First 1

if ($null -eq $packageNode) {
    throw "Coverage report does not contain package '$Package'."
}

$rate = [double] $packageNode.'line-rate'
$percent = [math]::Round($rate * 100, 2)
$threshold = [math]::Round($MinimumLineRate * 100, 2)

Write-Host ("Coverage {0}: {1}% (minimum {2}%)" -f $Package, $percent, $threshold) -ForegroundColor Cyan

if ($rate -lt $MinimumLineRate) {
    Write-Host "Coverage gate FAILED." -ForegroundColor Red
    exit 1
}

Write-Host "Coverage gate PASSED." -ForegroundColor Green
exit 0
