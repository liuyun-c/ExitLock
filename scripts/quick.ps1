<#
  快速操作: the few steps the tray may take without the administrator prompt. The ExitLockQuick task
  (SYSTEM, run on demand, corehost.ps1 Register-QuickTask) runs this copy in the admin-only guard dir
  with one argument from the app: what to do, a colon and the app's nonce, e.g. pause-15:1a2b3c4d.

    pause-5|15|30|60   暂停保护 for that many minutes (pause.ps1 -Minutes), only when no pause runs
                       now (a running one is not stretched) and at most 6 times in 24 hours
    resume             立即恢复 (pause.ps1 -Resume)
    core-restart       重启内核 (core_install.ps1 -Restart) when the core's task is already as this
                       version registers it

  Anything else, a longer pause, a 7th in a day, or a task to register first answers code 10: the app
  then runs the same step through the administrator prompt as before. Turning protection off,
  restore and the programs that go direct always go through that prompt.

  Only SYSTEM, administrators and the user who set ExitLock up may run the task. Any program that
  runs as that user can too, so a pause here is capped (an hour, 6 a day, never stretched), logged
  to quick.log, and the tray says so when a pause starts that it did not ask for.

  Writes quick-result.txt: the nonce, what happened (one line each), then code=N.
#>
[CmdletBinding()]
param([Parameter(Position = 0)][string]$Request = '')
$ErrorActionPreference = 'Stop'
$guard = 'C:\Program Files\ExitLock'
$pauseFile = Join-Path $guard 'pause-until.txt'
$countFile = Join-Path $guard 'quick-count.txt'
$resultFile = Join-Path $guard 'quick-result.txt'
$log = Join-Path $guard 'quick.log'
$MaxMinutes = 60
$MaxPerDay = 6
$enc = New-Object System.Text.UTF8Encoding($false)
$said = New-Object System.Collections.Generic.List[string]
$nonce = ''
function Log($m) {
    $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    try { [IO.File]::AppendAllText($log, "$ts $m`r`n", $enc) } catch { }
    $said.Add([string]$m)
}
function Done([int]$Code, [string]$Message) {
    Log $Message
    $lines = @($nonce) + @($said) + @('code=' + $Code)
    try { [IO.File]::WriteAllLines($resultFile, [string[]]$lines, $enc) } catch { }
    exit $Code
}

if ($Request -notmatch '^(pause-(5|15|30|60)|resume|core-restart):([0-9a-f]{8})$') {
    Log ('refused: not a request this script takes (' + $Request.Length + ' characters)')
    exit 2
}
$what = $Matches[1]
$minutes = $(if ($Matches[2]) { [int]$Matches[2] } else { 0 })
$nonce = $Matches[3]
Log ('request ' + $what)
# Anything that goes wrong from here still answers the app (it waits for the nonce).
trap { Done 1 ('error: ' + $_.Exception.Message) }

if (-not (Test-Path -LiteralPath (Join-Path $guard 'off.ps1'))) { Done 1 'ExitLock is not deployed on this machine' }
if (Test-Path -LiteralPath (Join-Path $guard 'off.flag')) { Done 1 'protection is turned off (off.flag): there is nothing to pause, resume or restart' }
$builtin = $false
try { $builtin = [bool](([IO.File]::ReadAllLines((Join-Path $guard 'core-host.txt'))) -match '^\s*kind\s*=\s*builtin\s*$') } catch { }
if (-not $builtin) { Done 10 'this install still guards the core of 0.15.0 or earlier: needs the administrator prompt' }
. (Join-Path $guard 'corehost.ps1')

if ($what -eq 'core-restart') {
    if (-not (Get-ScheduledTask -TaskName $BuiltinTask -ErrorAction SilentlyContinue)) { Done 10 ('task ' + $BuiltinTask + ' is missing: needs the administrator prompt to register it') }
    if ((Test-CoreTaskChecked) -ne $true) { Done 10 'the core task does not check the core yet: needs the administrator prompt' }
    if ((Test-CoreHash) -eq 'differs') { Done 1 'the core differs from the one installed (SHA-256): not started; run the setup wizard again to install it' }
    $coreName = [IO.Path]::GetFileNameWithoutExtension($BuiltinCoreExe)
    try { Stop-ScheduledTask -TaskName $BuiltinTask -ErrorAction SilentlyContinue } catch { }
    Get-Process -Name $coreName -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 20 -and (Get-Process -Name $coreName -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 250 }
    Start-ScheduledTask -TaskName $BuiltinTask
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 500
        if ((Get-Process -Name $coreName -ErrorAction SilentlyContinue) -and (Test-BuiltinTun)) { Done 0 'core restart OK: TUN up' }
    }
    Done 1 'the core did not come up within 30 seconds; the watchdog starts it again within 1-2 minutes'
}

try { Import-WfpGuard (Join-Path $guard 'wfp.cs') $guard | Out-Null } catch { Done 1 ('cannot load wfp.cs: ' + $_) }
$watchdog = Join-Path $guard 'watchdog.ps1'
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'

if ($what -eq 'resume') {
    Remove-Item -LiteralPath $pauseFile -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $pauseFile) { Done 1 'could not remove pause-until.txt' }
    & $ps -NoProfile -ExecutionPolicy Bypass -File $watchdog | Out-Null
    $s = [ExitLockWfp.Guard]::Read()
    Log ('WFP filters: ' + $s)
    if (-not $s.On) { Done 1 'the filters are not back; the watchdog tries again every minute (see watchdog.log)' }
    Done 0 'resume OK: protection is on again'
}

# A pause: never over an hour, never over a running one, at most 6 in 24 hours.
if ($minutes -gt $MaxMinutes) { Done 10 'a pause over an hour needs the administrator prompt' }
if (Test-Path -LiteralPath $pauseFile) {
    $running = $true
    try { $running = [datetime]::Parse(([IO.File]::ReadAllText($pauseFile)).Trim(), $null, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() -gt [datetime]::UtcNow } catch { }
    if ($running) { Done 10 'a pause runs already: changing it needs the administrator prompt' }
}
$now = [datetime]::UtcNow
$recent = @()
try {
    foreach ($l in [IO.File]::ReadAllLines($countFile)) {
        $t = [datetime]::MinValue
        if ([datetime]::TryParse($l.Trim(), $null, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$t) -and ($now - $t.ToUniversalTime()).TotalHours -lt 24) { $recent += $t.ToUniversalTime().ToString('o') }
    }
} catch { }
if ($recent.Count -ge $MaxPerDay) { Done 10 ('already ' + $recent.Count + ' quick pauses in 24 hours: the next needs the administrator prompt') }

$until = $now.AddMinutes($minutes)
Log ('pause start: ' + $minutes + ' min, until ' + $until.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss'))
# The same steps as pause.ps1: the end time first, then no watchdog run left that may put filters back
# (not halfway through starting the core: the core-start mutex), then the filters off in one go.
[IO.File]::WriteAllText($pauseFile, $until.ToString('o'), $enc)
try { [IO.File]::WriteAllLines($countFile, [string[]](@($recent) + @($now.ToString('o'))), $enc) } catch { }
$coreStart = Enter-CoreStartMutex 90000
try {
    Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -match 'ExitLock\\watchdog\.ps1' } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
} finally {
    if ($coreStart) { try { $coreStart.ReleaseMutex() } catch { }; $coreStart.Dispose() }
}
try {
    $n = [ExitLockWfp.Guard]::Open()
    $s = [ExitLockWfp.Guard]::Read()
    Log ('WFP filters removed: ' + $n + ' (boot-time copies kept); now ' + $s)
    if (-not $s.Known -or $s.On -or $s.Filters -gt 0 -or $s.DirectFilters -gt 0) { throw ('still there: ' + $s) }
} catch {
    Remove-Item -LiteralPath $pauseFile -Force -ErrorAction SilentlyContinue
    Done 1 ('WFP filters: ' + $_)
}
Done 0 ('pause OK: protection comes back at ' + $until.ToLocalTime().ToString('HH:mm') + ' (the watchdog runs every minute)')
