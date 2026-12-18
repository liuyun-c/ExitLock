#Requires -RunAsAdministrator
<#
  After an update of ExitLock: the tray's one-click "finish the update" runs this once, elevated
  (one administrator prompt), for the steps an update leaves that need an administrator. Each
  step is the script that does it on its own, unchanged:
    -Helpers   pause.ps1 -Helpers: the helper scripts in the guard dir (the watchdog that the
               ExitLock scheduled tasks run, wfp.cs, off.ps1...) brought up to this version, then
               one watchdog run. An app update does not touch them.
    -Browsers  browsers_fix.ps1 -AppData <dir>: the Chrome and Edge policies (WebRTC, secure DNS,
               QuicAllowed=0) and ExitLock's block in each Firefox profile's user.js.
    -TimeZone  timezone_fix.ps1 -AutoOnly: Windows' "Set time zone automatically" off, so the Taipei
               time already set stays (Windows could put Beijing time back by itself).
  Each step runs in its own powershell.exe, as the tray runs it on its own, so the exit or an
  error of one does not end the other. The profile (subscription rules, the built-in core's TUN
  mtu) needs no administrator: the tray applies it itself after this run.

  Run elevated by the tray:
    post_update.ps1 -Helpers -Browsers -TimeZone -AppData C:\Users\x\AppData\Roaming
  -AppData is the signed-in user's AppData\Roaming (an elevated run may see an administrator's).

  Exit codes: 0 every step done, 1 a step failed (a FAIL line names it), 2 no step asked for.
#>
param(
    [switch]$Helpers,
    [switch]$Browsers,
    [switch]$TimeZone,
    [string]$AppData = $env:APPDATA,
    # The signed-in user: may run the quick-actions task (pause.ps1 -Helpers -UserSid).
    [string]$UserSid = ''
)
# Continue, not Stop: in Windows PowerShell 5.1 a native program's stderr line under 2>&1 would
# otherwise end this script. The steps set their own.
$ErrorActionPreference = 'Continue'
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'

# One step: the script next to this one in its own powershell.exe, its output passed on. True when it exits 0.
function Invoke-Step([string]$Name, [string]$Script, [string[]]$StepArgs) {
    $path = Join-Path $PSScriptRoot $Script
    Write-Host ('post-update: ' + $Name + ' start (' + $Script + ')')
    if (-not (Test-Path -LiteralPath $path)) {
        Write-Host ('FAIL: ' + $Name + ': missing next to this script: ' + $Script)
        return $false
    }
    $global:LASTEXITCODE = 1
    & $ps -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $path @StepArgs 2>&1 | ForEach-Object { Write-Host ([string]$_) }
    $code = $LASTEXITCODE
    if ($code -eq 0) {
        Write-Host ('post-update: ' + $Name + ' OK')
        return $true
    }
    Write-Host ('FAIL: ' + $Name + ' (exit code ' + $code + ')')
    return $false
}

if (-not $Helpers -and -not $Browsers -and -not $TimeZone) {
    Write-Host 'FAIL: no step asked for (-Helpers, -Browsers, -TimeZone)'
    exit 2
}
$failed = @()
if ($Helpers) {
    if (-not (Invoke-Step -Name 'watchdog' -Script 'pause.ps1' -StepArgs $(if ($UserSid) { @('-Helpers', '-UserSid', $UserSid) } else { @('-Helpers') }))) { $failed += 'watchdog' }
}
if ($Browsers) {
    if (-not (Invoke-Step -Name 'browsers' -Script 'browsers_fix.ps1' -StepArgs @('-AppData', $AppData))) { $failed += 'browsers' }
}
if ($TimeZone) {
    if (-not (Invoke-Step -Name 'time zone' -Script 'timezone_fix.ps1' -StepArgs @('-AutoOnly'))) { $failed += 'time zone' }
}
if ($failed.Count -gt 0) {
    Write-Host ('FAIL: not done: ' + ($failed -join ', '))
    exit 1
}
Write-Host 'post-update OK: every step done'
exit 0
