#Requires -Version 7.0
<#
.SYNOPSIS
    Read-only contract probe for a real Redfish BMC, plus an opt-in session-lifetime test.

.DESCRIPTION
    Phase 1 tooling: there is no OpenRedfish client yet, so this probes the service
    directly and records what the IR must model. It never mutates a resource.

    With -Credential the script creates one session, uses it for the probe, deletes
    it, and verifies that the token no longer works. That is the manual proof of the
    zero-orphaned-session invariant before Phase 2 exists.

    With -CaptureDirectory it writes sanitized ServiceRoot/Systems captures suitable
    for tests/fixtures/. Review them before committing: redaction covers the usual
    identifiers, not every vendor-specific field.

.PARAMETER ComputerName
    Host name, IP address, or full base URI (https://bmc.example.test).

.PARAMETER Credential
    Service account used to create a session. Omit for an anonymous read-only sweep.

.PARAMETER SkipCertificateCheck
    Skip TLS validation for this process only. Never set this globally or in a profile.

.PARAMETER TestSessionLifecycle
    Additionally assert POST/GET/DELETE semantics and that the deleted token fails.

.PARAMETER CaptureDirectory
    Directory for sanitized service-root.json, systems.json and summary.json.

.EXAMPLE
    pwsh ./build/Test-Bmc.ps1 -ComputerName bmc-lab-01.example.test

.EXAMPLE
    pwsh ./build/Test-Bmc.ps1 -ComputerName 10.0.0.10 -Credential (Get-Credential) -SkipCertificateCheck -TestSessionLifecycle -CaptureDirectory ./artifacts/bmc-lab-01

.NOTES
    Exit codes: 0 = ServiceRoot reachable and all requested assertions passed;
                1 = a probe or assertion failed; 2 = usage error.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [string] $ComputerName,

    [pscredential] $Credential,

    [switch] $SkipCertificateCheck,

    [switch] $TestSessionLifecycle,

    [string] $CaptureDirectory,

    [int] $TimeoutSeconds = 20
)

$ErrorActionPreference = 'Stop'

if ($TestSessionLifecycle -and -not $Credential) {
    Write-Error '-TestSessionLifecycle requires -Credential.'
    exit 2
}

$bmcUri = if ($ComputerName -match '^https?://') {
    $ComputerName.TrimEnd('/')
}
else {
    "https://$($ComputerName.TrimEnd('/'))"
}

$failures = [System.Collections.Generic.List[string]]::new()

function Invoke-ProbeRequest {
    param(
        [string] $Uri,
        [string] $Method = 'GET',
        [hashtable] $Headers,
        [string] $Body
    )

    $request = @{
        Uri                  = $Uri
        Method               = $Method
        SkipHttpErrorCheck   = $true
        SkipCertificateCheck = $SkipCertificateCheck.IsPresent
        TimeoutSec           = $TimeoutSeconds
        UseBasicParsing      = $true
    }

    if ($Headers) { $request.Headers = $Headers }
    if ($Body) { $request.Body = $Body; $request.ContentType = 'application/json' }

    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $response = Invoke-WebRequest @request
        $stopwatch.Stop()
        [pscustomobject]@{
            Status     = [int] $response.StatusCode
            Headers    = $response.Headers
            Content    = $response.Content
            ElapsedMs  = $stopwatch.ElapsedMilliseconds
            Error      = $null
        }
    }
    catch {
        $stopwatch.Stop()
        [pscustomobject]@{
            Status     = -1
            Headers    = @{}
            Content    = $null
            ElapsedMs  = $stopwatch.ElapsedMilliseconds
            Error      = $_.Exception.Message
        }
    }
}

function Get-HeaderValue {
    param($Headers, [string] $Name)

    if ($null -eq $Headers) { return $null }
    foreach ($key in $Headers.Keys) {
        if ($key -ieq $Name) {
            return (@($Headers[$key]) -join ',')
        }
    }

    return $null
}

function ConvertFrom-JsonSafe {
    param([string] $Text)

    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try { return ($Text | ConvertFrom-Json -Depth 30) } catch { return $null }
}

function Protect-Capture {
    param([string] $Text)

    $rules = @(
        @('("SerialNumber"\s*:\s*")[^"]*(")', '$1<redacted-serial>$2'),
        @('("UUID"\s*:\s*")[^"]*(")', '$1<redacted-uuid>$2'),
        @('("MACAddress"\s*:\s*")[^"]*(")', '$1<redacted-mac>$2'),
        @('("Password"\s*:\s*")[^"]*(")', '$1<redacted>$2')
    )

    foreach ($rule in $rules) {
        $Text = $Text -replace $rule[0], $rule[1]
    }

    return $Text
}

Write-Host "Probing $bmcUri (TLS check skipped: $($SkipCertificateCheck.IsPresent))" -ForegroundColor Cyan

$token = $null
$sessionUri = $null
$sessionHeaders = @{}
$sessionReport = $null

try {
    if ($Credential) {
        $sessionBody = @{
            UserName = $Credential.UserName
            Password = $Credential.GetNetworkCredential().Password
        } | ConvertTo-Json -Depth 5

        $created = Invoke-ProbeRequest -Uri "$bmcUri/redfish/v1/SessionService/Sessions" -Method POST -Body $sessionBody
        $token = Get-HeaderValue -Headers $created.Headers -Name 'X-Auth-Token'
        $sessionUri = Get-HeaderValue -Headers $created.Headers -Name 'Location'

        $sessionReport = [pscustomobject]@{
            CreateStatus = $created.Status
            HasToken     = [bool] $token
            HasLocation  = [bool] $sessionUri
            DeleteStatus = $null
            TokenAfterDeleteStatus = $null
        }

        if ($created.Status -notin 200, 201) {
            $failures.Add("Session creation returned $($created.Status)$(if ($created.Error) { ' (' + $created.Error + ')' })")
            Write-Host "Session creation FAILED: $($created.Status)" -ForegroundColor Red
        }
        elseif (-not $token) {
            $failures.Add('Session creation returned no X-Auth-Token header.')
        }
        else {
            $sessionHeaders = @{ 'X-Auth-Token' = $token }
            Write-Host 'Session created; probes will use the token.' -ForegroundColor Green
        }
    }

    $probes = @(
        @{ Label = 'ServiceRoot';        Path = '/redfish/v1' }
        @{ Label = 'Systems';            Path = '/redfish/v1/Systems' }
        @{ Label = 'Chassis';            Path = '/redfish/v1/Chassis' }
        @{ Label = 'Managers';           Path = '/redfish/v1/Managers' }
        @{ Label = 'SessionService';     Path = '/redfish/v1/SessionService' }
        @{ Label = 'SessionCollection';  Path = '/redfish/v1/SessionService/Sessions' }
        @{ Label = 'TaskService';        Path = '/redfish/v1/TaskService' }
        @{ Label = 'Storage';            Path = '/redfish/v1/Storage' }
        @{ Label = 'AccountService';     Path = '/redfish/v1/AccountService' }
    )

    $results = [System.Collections.Generic.List[object]]::new()
    $serviceRoot = $null

    foreach ($probe in $probes) {
        $response = Invoke-ProbeRequest -Uri ($bmcUri + $probe.Path) -Headers $sessionHeaders
        $json = ConvertFrom-JsonSafe -Text $response.Content

        $results.Add([pscustomobject]@{
                Probe    = $probe.Label
                Path     = $probe.Path
                Status   = $response.Status
                OdataType = if ($json) { $json.'@odata.type' } else { $null }
                Count    = if ($json) { $json.'Members@odata.count' } else { $null }
                ElapsedMs = $response.ElapsedMs
                Error    = $response.Error
            })

        if ($probe.Label -eq 'ServiceRoot' -and $response.Status -eq 200) {
            $serviceRoot = $json
        }
    }

    if ($null -eq $serviceRoot) {
        $failures.Add('GET /redfish/v1 did not return 200; is this a Redfish service?')
    }

    if ($TestSessionLifecycle -and $Credential -and $token -and $sessionUri) {
        $sessionGet = Invoke-ProbeRequest -Uri $sessionUri -Headers $sessionHeaders
        if ($sessionGet.Status -ne 200) {
            $failures.Add("GET on the created session returned $($sessionGet.Status), expected 200.")
        }

        $deleted = Invoke-ProbeRequest -Uri $sessionUri -Method DELETE -Headers $sessionHeaders
        $sessionReport.DeleteStatus = $deleted.Status
        if ($deleted.Status -notin 200, 202, 204) {
            $failures.Add("DELETE on the session returned $($deleted.Status), expected 200/202/204.")
        }

        Start-Sleep -Milliseconds 500
        $afterDelete = Invoke-ProbeRequest -Uri $sessionUri -Headers $sessionHeaders
        $sessionReport.TokenAfterDeleteStatus = $afterDelete.Status
        if ($afterDelete.Status -notin 401, 403, 404) {
            $failures.Add("The deleted session still answers $($afterDelete.Status); the BMC did not invalidate the token.")
        }

        $sessionUri = $null
        $token = $null
        $sessionHeaders = @{}
    }
}
finally {
    if ($sessionUri -and $token) {
        $cleanup = Invoke-ProbeRequest -Uri $sessionUri -Method DELETE -Headers @{ 'X-Auth-Token' = $token }
        Write-Host "Cleanup DELETE returned $($cleanup.Status)." -ForegroundColor Yellow
        if ($cleanup.Status -notin 200, 202, 204, 404) {
            $failures.Add("Cleanup DELETE returned $($cleanup.Status); verify the BMC session table manually.")
        }
    }
}

$results | Format-Table Probe, Status, OdataType, Count, ElapsedMs -AutoSize | Out-String -Width 200 | Write-Host

$capabilities = $null
$serviceLinks = @{}

if ($serviceRoot) {
    Write-Host ("RedfishVersion: {0}  Vendor: {1}  Product: {2}" -f $serviceRoot.RedfishVersion, $serviceRoot.Vendor, $serviceRoot.Product) -ForegroundColor Cyan

    if ($serviceRoot.PSObject.Properties.Name -contains 'ProtocolFeaturesSupported') {
        $capabilities = $serviceRoot.ProtocolFeaturesSupported
    }

    foreach ($property in $serviceRoot.PSObject.Properties) {
        if ($property.Name -like '@*') { continue }
        if ($property.Name -in @('Oem', 'Links', 'Actions', 'ProtocolFeaturesSupported')) { continue }

        $value = $property.Value
        if ($value -is [pscustomobject] -and $value.'@odata.id') {
            $serviceLinks[$property.Name] = $value.'@odata.id'
        }
    }
}

if ($capabilities) {
    Write-Host ''
    Write-Host 'Protocol features (ProtocolFeaturesSupported):' -ForegroundColor Cyan
    $capabilities.PSObject.Properties | ForEach-Object {
        $value = $_.Value
        if ($value -is [pscustomobject]) {
            $value = ($value.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ', '
        }

        [pscustomobject]@{ Feature = $_.Name; Value = $value }
    } | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
}

if ($serviceLinks.Count -gt 0) {
    Write-Host 'Advertised top-level services:' -ForegroundColor Cyan
    $serviceLinks.GetEnumerator() |
        Sort-Object Name |
        ForEach-Object { [pscustomobject]@{ Service = $_.Name; Uri = $_.Value } } |
        Format-Table -AutoSize | Out-String -Width 200 | Write-Host
}

if ($sessionReport) {
    $sessionReport | Format-List | Out-String | Write-Host
}

if ($CaptureDirectory) {
    New-Item -ItemType Directory -Force -Path $CaptureDirectory | Out-Null
    $serviceRootProbe = Invoke-ProbeRequest -Uri "$bmcUri/redfish/v1" -Headers $sessionHeaders
    $systemsProbe = Invoke-ProbeRequest -Uri "$bmcUri/redfish/v1/Systems" -Headers $sessionHeaders

    if ($serviceRootProbe.Content) {
        Protect-Capture -Text $serviceRootProbe.Content | Set-Content -Path (Join-Path $CaptureDirectory 'service-root.json') -Encoding utf8
    }

    if ($systemsProbe.Content) {
        Protect-Capture -Text $systemsProbe.Content | Set-Content -Path (Join-Path $CaptureDirectory 'systems.json') -Encoding utf8
    }

    [pscustomobject]@{
        CapturedAt  = (Get-Date).ToUniversalTime().ToString('o')
        BaseUri     = $bmcUri
        RedfishVersion = $serviceRoot.RedfishVersion
        Vendor      = $serviceRoot.Vendor
        Product     = $serviceRoot.Product
        Capabilities = $capabilities
        ServiceLinks = $serviceLinks
        Probes      = $results
        Session     = $sessionReport
        Failures    = $failures
    } | ConvertTo-Json -Depth 8 | Set-Content -Path (Join-Path $CaptureDirectory 'summary.json') -Encoding utf8

    Write-Host "Sanitized capture written to $CaptureDirectory. Review before committing." -ForegroundColor Yellow
}

if ($failures.Count -gt 0) {
    Write-Host ''
    Write-Host 'FAILURES:' -ForegroundColor Red
    $failures | ForEach-Object { Write-Host " - $_" -ForegroundColor Red }
    exit 1
}

Write-Host ''
Write-Host 'Probe PASSED.' -ForegroundColor Green
exit 0
