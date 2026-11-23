#Requires -Version 7.0
<#
.SYNOPSIS
    Verifies a running Redfish Interface Emulator over HTTP.

.DESCRIPTION
    Tier 2 smoke test. Polls /redfish/v1 until the service answers, then checks the
    collections every MVP traversal depends on. Fails (exit 1) if any endpoint is
    not 200 OK, so it can gate `docker compose up --wait` in CI.
#>
[CmdletBinding()]
param(
    [string] $BaseUri = 'http://127.0.0.1:5000',

    [int] $TimeoutSeconds = 60
)

$ErrorActionPreference = 'Stop'
$BaseUri = $BaseUri.TrimEnd('/')

function Invoke-EmulatorRequest {
    param([string] $Uri)

    $response = Invoke-WebRequest -Uri $Uri -TimeoutSec 10 -SkipHttpErrorCheck -UseBasicParsing
    [pscustomobject]@{
        Uri         = $Uri
        StatusCode  = [int] $response.StatusCode
        ContentType = $response.Headers['Content-Type']
        Body        = $response.Content
    }
}

Write-Host "Waiting up to $TimeoutSeconds s for $BaseUri/redfish/v1 ..." -ForegroundColor Cyan
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$serviceRoot = $null

while ((Get-Date) -lt $deadline) {
    try {
        $candidate = Invoke-EmulatorRequest -Uri "$BaseUri/redfish/v1"
        if ($candidate.StatusCode -eq 200) {
            $serviceRoot = $candidate
            break
        }
    }
    catch {
        # Not serving yet; keep polling until the deadline.
    }

    Start-Sleep -Seconds 1
}

if ($null -eq $serviceRoot) {
    Write-Error "Emulator did not return 200 OK from $BaseUri/redfish/v1 within $TimeoutSeconds seconds."
    exit 1
}

$checks = [System.Collections.Generic.List[object]]::new()
$checks.Add([pscustomobject]@{ Endpoint = '/redfish/v1'; Expected = 200; Actual = $serviceRoot.StatusCode; Passed = $serviceRoot.StatusCode -eq 200 })

$parsed = $serviceRoot.Body | ConvertFrom-Json -Depth 20
$hasVersion = -not [string]::IsNullOrWhiteSpace($parsed.RedfishVersion)
$checks.Add([pscustomobject]@{ Endpoint = 'RedfishVersion present'; Expected = $true; Actual = $hasVersion; Passed = $hasVersion })

foreach ($path in @('/redfish/v1/SessionService', '/redfish/v1/Systems', '/redfish/v1/Chassis', '/redfish/v1/Managers')) {
    $result = Invoke-EmulatorRequest -Uri "$BaseUri$path"
    $checks.Add([pscustomobject]@{
            Endpoint = $path
            Expected = 200
            Actual   = $result.StatusCode
            Passed   = $result.StatusCode -eq 200
        })
}

$checks | Format-Table -AutoSize | Out-String | Write-Host

$failed = @($checks | Where-Object { -not $_.Passed })
if ($failed.Count -gt 0) {
    Write-Host "Tier 2 smoke FAILED: $($failed.Count) check(s) failed." -ForegroundColor Red
    exit 1
}

Write-Host "Tier 2 smoke PASSED: RedfishVersion $($parsed.RedfishVersion) at $BaseUri" -ForegroundColor Green
