# Stops and uninstalls the legacy standalone Aria2 Next Windows service,
# removes C:\Users\Zhang\.aria2-next, and uninstalls WinGet AnInsomniacy.Aria2Next.
# FluentAria manages its own embedded aria2-next engine under %LOCALAPPDATA%\FluentAria.

$ErrorActionPreference = 'Continue'

$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdmin) {
    Write-Host "Requesting Administrator elevation to stop and remove the legacy aria2 service..."
    $proc = Start-Process pwsh.exe -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`""
    ) -Verb RunAs -Wait -PassThru
    if ($proc.ExitCode -ne 0) {
        Write-Warning "Elevated cleanup exited with code $($proc.ExitCode)."
    }
    Write-Host "Uninstalling standalone WinGet package AnInsomniacy.Aria2Next..."
    winget uninstall --id AnInsomniacy.Aria2Next --silent --accept-source-agreements
    exit $LASTEXITCODE
}

$legacyDir = Join-Path $env:USERPROFILE '.aria2-next'
$winsw = Join-Path $legacyDir 'aria2-winsw.exe'

if (Test-Path $winsw) {
    Write-Host "Stopping legacy WinSW service..."
    & $winsw stop
    Start-Sleep -Seconds 1
    Write-Host "Uninstalling legacy WinSW service..."
    & $winsw uninstall
    Start-Sleep -Seconds 1
}

$svc = Get-Service -Name 'aria2' -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') {
        Stop-Service -Name 'aria2' -Force -ErrorAction SilentlyContinue
    }
    & sc.exe delete aria2
    Start-Sleep -Seconds 1
}

Get-Process -Name 'aria2-next' -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -notlike "$env:LOCALAPPDATA\FluentAria\*"
} | Stop-Process -Force -ErrorAction SilentlyContinue

Start-Sleep -Milliseconds 500
if (Test-Path $legacyDir) {
    Remove-Item -Path $legacyDir -Recurse -Force
    Write-Host "Removed $legacyDir"
}

Write-Host "Legacy aria2 service cleanup complete."
