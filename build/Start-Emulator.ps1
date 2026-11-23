#Requires -Version 7.0
<#
.SYNOPSIS
    Starts the DMTF Redfish Interface Emulator without Docker.

.DESCRIPTION
    Fallback Tier 2 harness for machines that cannot run containers. It clones the
    emulator at the pinned commit into .emulator/src, installs the locked Python
    dependencies into .emulator/venv, starts the service and waits for
    /redfish/v1 to answer 200 OK.

    The Docker path (tests/emulator/docker-compose.yml) remains canonical.
#>
[CmdletBinding()]
param(
    [int] $Port = 5000,

    [string] $Ref = '5f51d8ac48e46665a2a85242434f125aa7b25172',

    [switch] $Force
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$emulatorRoot = Join-Path $repoRoot '.emulator'
$sourceRoot = Join-Path $emulatorRoot 'src'
$venvRoot = Join-Path $emulatorRoot 'venv'
$pidFile = Join-Path $emulatorRoot 'emulator.pid'
$logFile = Join-Path $emulatorRoot 'emulator.log'
$errorLogFile = Join-Path $emulatorRoot 'emulator.err.log'
$lockFile = Join-Path $repoRoot 'tests/emulator/requirements.lock.txt'

New-Item -ItemType Directory -Force -Path $emulatorRoot | Out-Null

if (Test-Path $pidFile) {
    $existing = Get-Content $pidFile -ErrorAction SilentlyContinue
    if ($existing -and (Get-Process -Id $existing -ErrorAction SilentlyContinue)) {
        Write-Host "Emulator already running (PID $existing). Use build/Stop-Emulator.ps1 first." -ForegroundColor Yellow
        exit 0
    }

    Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
}

if ($Force -or -not (Test-Path (Join-Path $sourceRoot 'emulator.py'))) {
    Write-Host "Fetching emulator $Ref ..." -ForegroundColor Cyan
    if (Test-Path $sourceRoot) { Remove-Item $sourceRoot -Recurse -Force }

    & git clone --quiet --no-checkout https://github.com/dmtf/Redfish-Interface-Emulator.git $sourceRoot
    if ($LASTEXITCODE -ne 0) { throw 'git clone failed.' }

    & git -C $sourceRoot fetch --quiet --depth 1 origin $Ref
    if ($LASTEXITCODE -ne 0) { throw "git fetch of $Ref failed." }

    & git -C $sourceRoot checkout --quiet --detach $Ref
    if ($LASTEXITCODE -ne 0) { throw "git checkout of $Ref failed." }
}

if (-not (Test-Path $venvRoot)) {
    Write-Host 'Creating Python virtual environment ...' -ForegroundColor Cyan
    & python -m venv $venvRoot
    if ($LASTEXITCODE -ne 0) { throw 'python -m venv failed.' }
}

$python = if ($IsWindows) { Join-Path $venvRoot 'Scripts/python.exe' } else { Join-Path $venvRoot 'bin/python' }

Write-Host 'Installing locked emulator dependencies ...' -ForegroundColor Cyan
& $python -m pip install --quiet --disable-pip-version-check --no-cache-dir -r $lockFile
if ($LASTEXITCODE -ne 0) { throw 'pip install of tests/emulator/requirements.lock.txt failed.' }

Write-Host "Starting emulator on port $Port ..." -ForegroundColor Cyan
$process = Start-Process -FilePath $python     -ArgumentList @('emulator.py', '-port', $Port)     -WorkingDirectory $sourceRoot     -RedirectStandardOutput $logFile     -RedirectStandardError $errorLogFile     -PassThru -WindowStyle Hidden

Set-Content -Path $pidFile -Value $process.Id

$deadline = (Get-Date).AddSeconds(60)
$healthy = $false
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 1
    if ($process.HasExited) { break }

    try {
        $response = Invoke-WebRequest -Uri "http://127.0.0.1:$Port/redfish/v1" -TimeoutSec 3 -SkipHttpErrorCheck -UseBasicParsing
        if ([int] $response.StatusCode -eq 200) {
            $healthy = $true
            break
        }
    }
    catch {
        # Keep polling until the deadline.
    }
}

if (-not $healthy) {
    Write-Host "Emulator did not become healthy. Logs: $logFile / $errorLogFile" -ForegroundColor Red
    Get-Content $logFile -Tail 30 -ErrorAction SilentlyContinue | Write-Host
    Get-Content $errorLogFile -Tail 30 -ErrorAction SilentlyContinue | Write-Host
    exit 1
}

Write-Host "Emulator healthy: http://127.0.0.1:$Port/redfish/v1 (PID $($process.Id))" -ForegroundColor Green
