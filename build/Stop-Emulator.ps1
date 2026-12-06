#Requires -Version 7.0
<#
.SYNOPSIS
    Stops the native emulator (and optional session facade) started by
    build/Start-Emulator.ps1.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$emulatorRoot = Join-Path $repoRoot '.emulator'
$files = @(
    @{ Pid = Join-Path $emulatorRoot 'facade.pid'; Label = 'session facade' },
    @{ Pid = Join-Path $emulatorRoot 'emulator.pid'; Label = 'emulator' }
)

$stoppedAny = $false

foreach ($entry in $files) {
    if (-not (Test-Path $entry.Pid)) {
        continue
    }

    $processId = Get-Content $entry.Pid -ErrorAction SilentlyContinue
    if ($processId -and (Get-Process -Id $processId -ErrorAction SilentlyContinue)) {
        # The venv launcher may hand off to the base interpreter, so kill the tree.
        if ($IsWindows) {
            & taskkill /T /F /PID $processId 2>&1 | Out-Null
        }
        else {
            $children = & pgrep -P $processId 2>$null
            foreach ($child in $children) {
                if ($child) { & kill -TERM $child 2>$null }
            }

            & kill -TERM $processId 2>$null
        }

        Write-Host "Stopped $($entry.Label) (PID $processId)." -ForegroundColor Green
        $stoppedAny = $true
    }

    Remove-Item $entry.Pid -Force -ErrorAction SilentlyContinue
}

if (-not $stoppedAny) {
    Write-Host 'No recorded emulator or facade process.' -ForegroundColor Yellow
}

exit 0
