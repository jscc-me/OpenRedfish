#Requires -Version 7.0
<#
.SYNOPSIS
    Stops the native emulator started by build/Start-Emulator.ps1.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$pidFile = Join-Path $repoRoot '.emulator/emulator.pid'

if (-not (Test-Path $pidFile)) {
    Write-Host 'No recorded emulator process.' -ForegroundColor Yellow
    exit 0
}

$processId = Get-Content $pidFile -ErrorAction SilentlyContinue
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

    Write-Host "Stopped emulator (PID $processId)." -ForegroundColor Green
}

Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
