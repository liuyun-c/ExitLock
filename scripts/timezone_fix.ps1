#Requires -RunAsAdministrator
<#
  Taipei time, kept (the button in the tray's time zone row, and its one-click finish after an
  update for an install that is on Taipei time already):
    - Windows' "Set time zone automatically" off: the tzautoupdate service's Start=4 (disabled),
      the same value Settings > Time & language > Date & time writes, which can turn it back on.
      Left on, Windows can put the zone back to Beijing time (Asia/Shanghai) by itself.
    - The zone set to (UTC+08:00) Taipei (tzutil), unless -AutoOnly: the clock stays the same.
  "Set time automatically" (the clock's sync, w32time) is not touched.

  Run elevated by the tray:
    timezone_fix.ps1 [-AutoOnly] [-LogFile <file>]
  -LogFile also appends the log lines to that file.

  The first run records the settings from before it in C:\Program Files\ExitLock\timezone-before.json
  (admin-only): the zone and tzautoupdate's Start. A later run keeps that record, so it stays the
  real "before". restore.ps1 (restore the pre-install state) puts both back from it.

  Exit codes: 0 done, 1 failed (FAIL line).
#>
param(
    [switch]$AutoOnly,
    [string]$LogFile = ''
)
$ErrorActionPreference = 'Stop'
$guard = 'C:\Program Files\ExitLock'
$log = Join-Path $guard 'timezone.log'
$beforeFile = Join-Path $guard 'timezone-before.json'
$autoKey = 'HKLM:\SYSTEM\CurrentControlSet\Services\tzautoupdate'
$taipei = 'Taipei Standard Time'
$tzutil = Join-Path $env:SystemRoot 'System32\tzutil.exe'

function Log([string]$m) {
    Write-Host $m
    $line = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m
    try { $line | Out-File -LiteralPath $log -Append -Encoding utf8 } catch { }
    if ($LogFile) {
        try { ('[' + (Get-Date -Format 'HH:mm:ss') + '] time zone: ' + $m) | Out-File -LiteralPath $LogFile -Append -Encoding utf8 } catch { }
    }
}
function Fail([string]$m) {
    Log ('FAIL: ' + $m)
    exit 1
}
# tzautoupdate's Start (3 on, 4 off), or $null when this Windows has no such service.
function Get-AutoStart {
    if (-not (Test-Path -LiteralPath $autoKey)) { return $null }
    $v = (Get-Item -LiteralPath $autoKey).GetValue('Start', $null)
    if ($null -eq $v) { return $null }
    return [int]$v
}
function Get-Zone {
    $z = & $tzutil /g
    if ($LASTEXITCODE -ne 0) { throw ('tzutil /g exit ' + $LASTEXITCODE) }
    return ([string]($z -join '')).Trim()
}

try {
    New-Item -ItemType Directory -Path $guard -Force | Out-Null
    Log ('time zone: start' + $(if ($AutoOnly) { ' (automatic time zone only)' } else { '' }))

    # a. The settings from before, recorded once, before anything changes.
    $zone = Get-Zone
    $start = Get-AutoStart
    if (Test-Path -LiteralPath $beforeFile) {
        Log ('settings from before already recorded, kept: ' + $beforeFile)
    } else {
        $before = [ordered]@{
            recorded  = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
            zone      = $zone
            autoStart = $start
        }
        [IO.File]::WriteAllText($beforeFile, ($before | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
        Log ('settings from before recorded in ' + $beforeFile + ': zone=' + $zone + ', tzautoupdate Start=' + $(if ($null -eq $start) { 'absent' } else { $start }))
    }

    # b. "Set time zone automatically" off, so Windows does not change the zone back by itself.
    if ($null -eq $start) {
        Log 'no automatic time zone on this Windows (tzautoupdate missing): nothing to turn off'
    } else {
        if ($start -ne 4) { Set-ItemProperty -Path $autoKey -Name 'Start' -Value 4 -Type DWord }
        try {
            $svc = Get-Service -Name 'tzautoupdate' -ErrorAction SilentlyContinue
            if ($svc -and $svc.Status -ne 'Stopped') { Stop-Service -Name 'tzautoupdate' -Force -ErrorAction Stop }
        } catch { Log ('note: tzautoupdate not stopped: ' + $_.Exception.Message) }
        $now = Get-AutoStart
        if ($now -ne 4) { Fail ('tzautoupdate Start is ' + $now + ', not 4') }
        Log 'Windows: set time zone automatically off (tzautoupdate Start=4); set time automatically left as it is'
    }

    # c. Taipei time (the same clock as Beijing time).
    if (-not $AutoOnly) {
        if ($zone -ne $taipei) {
            & $tzutil /s $taipei
            if ($LASTEXITCODE -ne 0) { Fail ('tzutil /s exit ' + $LASTEXITCODE) }
        }
        $zone = Get-Zone
        if ($zone -ne $taipei) { Fail ('the zone is ' + $zone + ', not ' + $taipei) }
        Log ('time zone ' + $taipei)
    }
    Log 'time zone OK'
    exit 0
} catch {
    Fail $_.Exception.Message
}
