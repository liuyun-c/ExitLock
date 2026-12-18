<#
  ExitLock watchdog: runs as SYSTEM at startup, every minute (task ExitLock) and every
  5 minutes (task ExitLockRepair), and within seconds when the guard service (guard_service.cs)
  sees the filters or the core gone and runs task ExitLock. Puts the WFP filters back in one transaction when any is
  missing, disabled or different from what this machine needs (a new core path, a TUN address
  that changed, the programs in direct-apps.txt), starts the built-in core again when it stops
  or loses its TUN, stops Clash Verge's core when it takes the TUN from the built-in one, and
  re-registers its own tasks and the guard service.
#>
$ErrorActionPreference = 'Stop'
$guard = 'C:\Program Files\ExitLock'
$flag = Join-Path $guard 'off.flag'
$log = Join-Path $guard 'watchdog.log'
# The built-in core's TUN adapter (core-host.txt, read by corehost.ps1): ExitLock unless it names another.
function Get-TunName {
    if ($script:coreHost -and $script:coreHost.tun) { return [string]$script:coreHost.tun }
    return 'ExitLock'
}
# The built-in core (core-host.txt, read by corehost.ps1 next to this script). None recorded: its
# defaults (the filters then let only the built-in core out, failing closed).
. (Join-Path $PSScriptRoot 'corehost.ps1')
$coreHost = Read-CoreHost
if (-not $coreHost) { $coreHost = New-BuiltinHost }
function Log($m) {
    $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $line = "$ts $m"
    # Two tasks can overlap; serialize appends with a named mutex.
    $mtx = $null
    try {
        $mtx = New-Object System.Threading.Mutex($false, 'ExitLockLogMutex')
        if ($mtx.WaitOne(10000)) {
            # Two or three lines a minute: past 1 MB the log moves to watchdog.log.old (replacing the
            # previous one), so the two stay under 2 MB. Readers only look at the last lines.
            $fi = New-Object System.IO.FileInfo($log)
            if ($fi.Exists -and $fi.Length -gt 1MB) {
                [System.IO.File]::Copy($log, $log + '.old', $true)
                [System.IO.File]::WriteAllText($log, '', (New-Object System.Text.UTF8Encoding($false)))
            }
            [System.IO.File]::AppendAllText($log, $line + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false)))
        }
    } catch { } finally {
        if ($mtx) {
            try { $mtx.ReleaseMutex() } catch { }
            $mtx.Dispose()
        }
    }
}
function Stop-IfOff {
    if (Test-Path -LiteralPath $flag) { Log 'off.flag present; exit'; exit 0 }
}
# 暂停保护: pause.ps1 wrote when the pause ends (UTC, round-trip format). Until then every run
# leaves the filters off. Once that time has passed, or the file makes no sense, or it says more
# than a day ahead, the file goes and the filters are put back below.
$pauseFile = Join-Path $guard 'pause-until.txt'
$script:pauseOver = $false
function Stop-IfPaused {
    if (-not (Test-Path -LiteralPath $pauseFile)) { return }
    $until = $null
    try {
        $text = ([System.IO.File]::ReadAllText($pauseFile)).Trim()
        $until = [datetime]::Parse($text, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { $until = $null }
    $now = [datetime]::UtcNow
    if ($until -and $until -gt $now -and $until -le $now.AddHours(24)) {
        Log ('paused until ' + $until.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss') + '; filters left off')
        exit 0
    }
    Remove-Item -LiteralPath $pauseFile -Force -ErrorAction SilentlyContinue
    Log ('pause over' + $(if ($until) { ' (it was until ' + $until.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss') + ')' } else { ' (pause-until.txt unreadable)' }))
    $script:pauseOver = $true
}
# A pause under way (Stop-IfPaused ends the run then), for what still runs while paused.
function Test-PauseActive {
    $until = Read-UtcFile $pauseFile
    $now = [datetime]::UtcNow
    return [bool]($until -and $until -gt $now -and $until -le $now.AddHours(24))
}
# ExitLock's own core (run by its task) stopped: nothing else starts it again (the task's restart
# on failure covers a start that fails, not a core that ends later), so it is started at once,
# except while core_install.ps1 or deploy.ps1 runs (they stop it to restart, update or remove it).
# Returns clear (running), setup (one of them runs) or start.
function Get-CoreTaskStep([string]$Status, [bool]$Installing) {
    if ($Status -ne 'Stopped') { return 'clear' }
    if ($Installing) { return 'setup' }
    return 'start'
}
# ExitLock's own core that keeps ending (a config or a core it cannot run): started again at once the
# first 3 times in a row, then every 5 minutes, not every minute for ever. $Count: starts in this series
# so far, $Last: the last one (UTC). A series ends once the core has kept running 5 minutes after its
# last start (Repair-CoreTask). Returns start or wait.
function Get-CoreCrashStep([int]$Count, $Last, [datetime]$Now) {
    if ($Count -lt 3) { return 'start' }
    if (-not $Last -or $Last -gt $Now) { return 'start' }
    if (($Now - $Last).TotalMinutes -ge 5) { return 'start' }
    return 'wait'
}
# core_install.ps1 or deploy.ps1 running (see Get-CoreTaskStep).
function Test-CoreInstalling {
    return [bool](Get-CimInstance Win32_Process -Filter "Name='powershell.exe' OR Name='pwsh.exe'" -ErrorAction SilentlyContinue |
        Where-Object { [string]$_.CommandLine -match '(core_install|deploy)\.ps1' })
}
# Step 3's question for one watchdog task, read through the Task Scheduler's COM object: $true when it
# must be registered again (missing, disabled, stops on battery, not SYSTEM at the highest level),
# $false when it is fine, $null when COM could not tell (the caller asks Get-ScheduledTask then).
function Test-TaskNeedsRepair([string]$Name, [switch]$Wake) {
    try {
        $svc = New-Object -ComObject Schedule.Service
        $svc.Connect()
        $task = $null
        try { $task = $svc.GetFolder('\').GetTask($Name) } catch { return $true } # not there
        $d = $task.Definition
        $user = [string]$d.Principal.UserId
        $system = $user -eq 'SYSTEM' -or $user -eq 'S-1-5-18' -or $user -eq 'NT AUTHORITY\SYSTEM'
        # RunLevel 1 = TASK_RUNLEVEL_HIGHEST
        if ((-not $task.Enabled) -or [bool]$d.Settings.DisallowStartIfOnBatteries -or
            [bool]$d.Settings.StopIfGoingOnBatteries -or (-not $system) -or ([int]$d.Principal.RunLevel -ne 1)) { return $true }
        # Registered by an older version: no run on a wake from sleep yet (Type 0 = TASK_TRIGGER_EVENT).
        if ($Wake -and (Test-WakeTriggerRetry)) {
            $has = $false
            foreach ($tr in $d.Triggers) { if ([int]$tr.Type -eq 0 -and [string]$tr.Subscription -match 'Power-Troubleshooter') { $has = $true } }
            if (-not $has) { return $true }
        }
        return $false
    } catch {
        return $null
    }
}
# ExitLock's own core running without its TUN (it gave up creating the adapter, at startup
# say: it keeps running, with only its proxy port). Started again once that has lasted 50 s (two
# runs agree), then after 2, 4, 8, 16 and from then on 30 minutes. $Since: when first seen
# (UTC), $Tries: starts so far, $Last: the last start (UTC). Returns note, wait or start.
function Get-NoTunStep($Since, [int]$Tries, $Last, [datetime]$Now) {
    if (-not $Since -or $Since -gt $Now) { return 'note' }
    if (($Now - $Since).TotalSeconds -lt 50) { return 'wait' }
    if ($Tries -gt 0 -and $Last -and $Last -le $Now -and ($Now - $Last).TotalMinutes -lt [Math]::Min(30, [Math]::Pow(2, $Tries))) { return 'wait' }
    return 'start'
}
function ConvertTo-Utc([string]$Text) {
    if (-not $Text) { return $null }
    try { return [datetime]::Parse($Text, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() }
    catch { return $null }
}
# Step 2b: the built-in core runs; its TUN is checked and, per Get-NoTunStep, the core started again.
function Repair-BuiltinTun([string]$StateFile) {
    $tunName = if ($coreHost.tun) { [string]$coreHost.tun } else { $BuiltinTun }
    $label = $coreHost.name + ' core'
    if (Test-AdapterUp $tunName) {
        if (Test-Path -LiteralPath $StateFile) {
            Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
            Log ($label + ': its TUN ' + $tunName + ' is up again')
        }
        return
    }
    $boot = ''
    try { $boot = ([datetime](Get-CimInstance Win32_OperatingSystem -ErrorAction Stop).LastBootUpTime).ToUniversalTime().ToString('o') } catch { }
    $st = @{}
    if (Test-Path -LiteralPath $StateFile) {
        try {
            foreach ($line in [IO.File]::ReadAllLines($StateFile)) { $i = $line.IndexOf('='); if ($i -gt 0) { $st[$line.Substring(0, $i)] = $line.Substring($i + 1) } }
        } catch { $st = @{} }
        if ($boot -and $st['boot'] -ne $boot) { $st = @{} } # left from a boot before
    }
    $save = { [IO.File]::WriteAllLines($StateFile, [string[]]@($st.Keys | ForEach-Object { $_ + '=' + $st[$_] })) }
    $now = [datetime]::UtcNow
    $tries = 0
    [void][int]::TryParse([string]$st['tries'], [ref]$tries)
    $since = ConvertTo-Utc $st['since']
    $step = Get-NoTunStep $since $tries (ConvertTo-Utc $st['last']) $now
    if ($step -eq 'note') {
        $st = @{ since = $now.ToString('o'); tries = '0'; boot = $boot }
        & $save
        Log ($label + ' runs without its TUN ' + $tunName + '; starting it again if that lasts')
        return
    }
    if ($step -ne 'start') { return }
    # One start at a time: both watchdog tasks may run this minute.
    $mutex = Enter-CoreStart
    if (-not $mutex) { return }
    try {
        $tries++
        $st['tries'] = [string]$tries
        $st['last'] = $now.ToString('o')
        & $save
        $up = Restart-BuiltinCore $tunName
        $what = $label + ' ran without its TUN since ' + $since.ToLocalTime().ToString('HH:mm:ss') + '; started it again (' + $tries + ')'
        if ($up) {
            Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
            Log ($what + ': TUN up')
            return
        }
        Log ($what + ': still no TUN')
        if (-not $st['said']) {
            $r = Get-BuiltinCoreSays 8
            if ($r.Up) { Log '  run by the watchdog, the core brought its TUN up (only its start from the task failed)' }
            elseif ($r.Exited) { Log '  run by the watchdog, the core quit by itself' }
            $lines = @($r.Lines)
            if ($lines.Count -eq 0) { Log '  core: no error in its output' }
            foreach ($l in $lines) { Log ('  core: ' + $l) }
            $st['said'] = '1'
            & $save
            Start-ScheduledTask -TaskName $coreHost.task -ErrorAction SilentlyContinue
        }
    } catch {
        Log ($label + ' without its TUN; could not start it again: ' + $_.Exception.Message)
    } finally {
        $mutex.ReleaseMutex()
        $mutex.Dispose()
    }
}
# A machine-wide mutex that SYSTEM (the tasks) and an administrator (pause.ps1 runs this script)
# can both open, whichever made it: one SYSTEM makes gets a DACL that lets administrators only
# wait on it. $null when it cannot be had.
function New-SharedMutex([string]$Name) {
    try {
        $sec = New-Object System.Security.AccessControl.MutexSecurity
        foreach ($sid in 'S-1-5-18', 'S-1-5-32-544') {
            $sec.AddAccessRule((New-Object System.Security.AccessControl.MutexAccessRule(
                (New-Object System.Security.Principal.SecurityIdentifier $sid), 'FullControl', 'Allow')))
        }
        $made = $false
        return (New-Object System.Threading.Mutex($false, $Name, [ref]$made, $sec))
    } catch { return $null }
}
# The mutex for starting the built-in core (both watchdog tasks may run this minute), or $null
# when the other run holds it. The caller releases and disposes it.
function Enter-CoreStart {
    $mutex = New-SharedMutex 'Global\ExitLockCoreStart'
    if (-not $mutex) { return $null }
    $owned = $false
    try { $owned = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $owned = $true }
    if (-not $owned) { $mutex.Dispose(); return $null }
    return $mutex
}
# The built-in core started again from its task; $true when its TUN is up within 30 seconds.
function Restart-BuiltinCore([string]$TunName) {
    try { Stop-ScheduledTask -TaskName $coreHost.task -ErrorAction SilentlyContinue } catch { }
    Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 20 -and (Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 250 }
    Start-ScheduledTask -TaskName $coreHost.task -ErrorAction Stop
    $up = $false
    for ($i = 0; $i -lt 60 -and -not $up; $i++) {
        Start-Sleep -Milliseconds 500
        $up = Test-AdapterUp $TunName
    }
    return $up
}
# Step 2 for ExitLock's own core: started again when it ended (Get-CoreTaskStep), at once the first times
# and then every 5 minutes (Get-CoreCrashStep). core-crash.txt: the series (count, last: its last start
# UTC, said: what the core says is logged once per series, error: that, waiting: the wait is logged).
# From the 3rd start in a row core-crashing.txt tells the app (the time UTC, then what the core said),
# rewritten at each start; both go once the core has kept running 5 minutes. Also while paused (the
# pause is for the filters; the core is what ran when it began). Returns Running or Stopped.
function Repair-CoreTask {
    $label = $coreHost.name + ' core'
    $crashFile = Join-Path $guard 'core-crash.txt'
    $flagFile = Join-Path $guard 'core-crashing.txt'
    $status = if (Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue) { 'Running' } else { 'Stopped' }
    $now = [datetime]::UtcNow
    $st = Read-KeyFile $crashFile
    $count = 0
    [void][int]::TryParse([string]$st['count'], [ref]$count)
    $last = ConvertTo-Utc $st['last']
    if ($status -eq 'Running') {
        if ((Test-Path -LiteralPath $crashFile) -and (-not $last -or $last -gt $now -or ($now - $last).TotalMinutes -ge 5)) {
            Remove-Item -LiteralPath $crashFile, $flagFile -Force -ErrorAction SilentlyContinue
            if ($count -ge 3) { Log ($label + ' keeps running again (it had ended ' + $count + ' times in a row)') }
        }
        return 'Running'
    }
    $step = Get-CoreTaskStep $status ($status -eq 'Stopped' -and (Test-CoreInstalling))
    if ($step -eq 'setup') {
        Log ($label + ' is stopped; left alone while it is installed, updated or restarted')
        return $status
    }
    if ($step -ne 'start') { return $status }
    if ((Get-CoreCrashStep $count $last $now) -eq 'wait') {
        if ($st['waiting'] -ne [string]$count) {
            $st['waiting'] = [string]$count
            Write-KeyFile $crashFile $st
            Log ($label + ' ended ' + $count + ' times in a row; from now on started again every 5 minutes (next at ' +
                $last.AddMinutes(5).ToLocalTime().ToString('HH:mm') + '), see core-crashing.txt')
        }
        return $status
    }
    $mutex = Enter-CoreStart
    if (-not $mutex) { return $status }
    try {
        $count++
        $st['count'] = [string]$count
        $st['last'] = $now.ToString('o')
        Write-KeyFile $crashFile $st
        if ($count -ge 3 -and $st['said'] -ne '1' -and $coreHost.kind -eq 'builtin' -and (Get-Command Get-BuiltinCoreSays -ErrorAction SilentlyContinue)) {
            # Once per series: what the core says when run here (its task keeps no output).
            $r = Get-BuiltinCoreSays 8
            $lines = @($r.Lines)
            Log ($label + ' ended ' + ($count - 1) + ' times in a row; run here, it ' + $(if ($r.Up) { 'brought its TUN up' } elseif ($r.Exited) { 'quit by itself' } else { 'kept running without its TUN' }))
            if ($lines.Count -eq 0) { Log '  core: no error in its output' }
            foreach ($l in $lines) { Log ('  core: ' + $l) }
            $said = [string]($lines -join ' / ')
            if (-not $said) { $said = $(if ($r.Exited) { 'it quit by itself, with no error in its output' } else { 'no error in its output' }) }
            $said = ($said -replace '[\r\n]+', ' ').Trim()  # one line in the key=value file
            if ($said.Length -gt 400) { $said = $said.Substring(0, 400) }
            $st['said'] = '1'
            $st['error'] = $said
            Write-KeyFile $crashFile $st
        }
        Start-ScheduledTask -TaskName $coreHost.task -ErrorAction Stop | Out-Null
        Log ($label + ' was not running; started it' + $(if ($count -gt 1) { ' (' + $count + ' times in a row)' } else { '' }))
        if ($count -ge 3) {
            try { [IO.File]::WriteAllText($flagFile, $now.ToString('o') + "`r`n" + [string]$st['error'], (New-Object Text.UTF8Encoding($false))) } catch { }
        }
    } catch {
        Log ($label + ' is stopped; could not start it: ' + $_.Exception.Message)
    } finally {
        $mutex.ReleaseMutex()
        $mutex.Dispose()
    }
    return $status
}
# key=value lines (core-crash.txt) as a hashtable, and back.
function Read-KeyFile([string]$Path) {
    $h = @{}
    if (Test-Path -LiteralPath $Path) {
        try {
            foreach ($line in [IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8)) { $i = $line.IndexOf('='); if ($i -gt 0) { $h[$line.Substring(0, $i)] = $line.Substring($i + 1) } }
        } catch { $h = @{} }
    }
    return $h
}
function Write-KeyFile([string]$Path, $H) {
    try { [IO.File]::WriteAllLines($Path, [string[]]@($H.Keys | Sort-Object | ForEach-Object { $_ + '=' + $H[$_] }), (New-Object Text.UTF8Encoding($false))) } catch { }
}
# 2a's backoff: stopping Clash Verge's core and starting the built-in core again is done at most
# twice within 10 minutes; after that the next time waits until 15 minutes after the last.
# $Restarts: when it was done (UTC). Returns restart or wait.
function Get-ConflictStep([datetime[]]$Restarts, [datetime]$Now) {
    $r = @($Restarts | Where-Object { $_ -le $Now } | Sort-Object)
    if ($r.Count -lt 2) { return 'restart' }
    $last = $r[$r.Count - 1]
    if (($last - $r[$r.Count - 2]).TotalMinutes -le 10 -and ($Now - $last).TotalMinutes -lt 15) { return 'wait' }
    return 'restart'
}
# Whether 2a may stop Clash Verge's core now (Get-ConflictStep); a restart is recorded. The times
# are kept in verge-core-conflict.txt (UTC, one per line, the last 2 hours), rewritten on every
# run that finds the clash, so the app warns while the file is recent.
function Test-ConflictRestart {
    $file = Join-Path $guard 'verge-core-conflict.txt'
    $now = [datetime]::UtcNow
    $times = @()
    if (Test-Path -LiteralPath $file) {
        try { $times = @([IO.File]::ReadAllLines($file) | ForEach-Object { ConvertTo-Utc $_ } | Where-Object { $_ -and $_ -le $now -and ($now - $_).TotalHours -lt 2 }) }
        catch { $times = @() }
    }
    $step = Get-ConflictStep ([datetime[]]$times) $now
    if ($step -eq 'restart') { $times += $now }
    try { [IO.File]::WriteAllLines($file, [string[]]@($times | ForEach-Object { $_.ToString('o') })) } catch { }
    if ($step -eq 'wait') {
        $next = ($times | Sort-Object | Select-Object -Last 1).AddMinutes(15)
        Log ('Clash Verge core runs beside ' + $coreHost.name + ' core again; it was stopped twice within 10 minutes, so it is left until ' +
            $next.ToLocalTime().ToString('HH:mm') + '. Quit Clash Verge or turn off its start at login')
        return $false
    }
    return $true
}
# blocked.log lines for the drops of one run (oldest first): per program, tab-separated: the first
# drop's UTC time, the program ('?' when WFP had none), how many, one address it wanted, the last
# drop's UTC time, and the last drop's program path as WFP gave it (a device path, '' when none),
# so 记录 can let that very file go direct.
function Format-Blocked([object[]]$Drops) {
    $f = 'yyyy-MM-dd"T"HH:mm:ss"Z"'
    $sorted = @($Drops | Sort-Object Time)
    foreach ($g in ($sorted | Group-Object { if ($_.App) { $_.App } else { '?' } })) {
        $first = $g.Group[0]
        $last = $g.Group[$g.Count - 1]
        $first.Time.ToString($f, [Globalization.CultureInfo]::InvariantCulture) + "`t" + $g.Name + "`t" + $g.Count + "`t" +
            $first.Remote + ':' + $first.Port + '/' + $first.Protocol + "`t" + $last.Time.ToString($f, [Globalization.CultureInfo]::InvariantCulture) + "`t" +
            ([string]$last.AppPath -replace '[\t\r\n]', '')
    }
}
function Read-UtcFile([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    try {
        return [datetime]::Parse(([System.IO.File]::ReadAllText($Path)).Trim(), [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return $null }
}
try {
    # One run at a time: both tasks start at boot, and pause.ps1 runs this script too. Two runs
    # at once could undo each other's work (one taking the filters off for direct access while
    # the other puts them back). A run waits for the other (at most 2 minutes, then goes ahead).
    # Ending the process releases it, whichever way this script ends.
    $runMutex = New-SharedMutex 'Global\ExitLockWatchdog'
    if ($runMutex) { try { [void]$runMutex.WaitOne(120000) } catch [System.Threading.AbandonedMutexException] { } }
    Stop-IfOff
    # 暂停保护 is for the filters: ExitLock's own core that ended meanwhile is still started again (step 2).
    if ($coreHost.task -and (Test-PauseActive)) { [void](Repair-CoreTask) }
    Stop-IfPaused
    # wfp.cs from its DLL, compiled once (corehost.ps1 Import-WfpGuard); an older corehost.ps1
    # next to this script has no such helper: compiled as before.
    if (-not ('ExitLockWfp.Guard' -as [type])) {
        if (Get-Command Import-WfpGuard -ErrorAction SilentlyContinue) {
            $how = Import-WfpGuard (Join-Path $PSScriptRoot 'wfp.cs') $guard
            if ($how -eq 'built') { Log ('wfp.cs compiled once to ' + (Split-Path -Leaf (Get-WfpDllPath (Join-Path $PSScriptRoot 'wfp.cs') $guard))) }
            elseif ($how -eq 'source') { Log 'wfp.cs compiled for this run only (its DLL could not be written or loaded)' }
        } else { Add-Type -Path (Join-Path $PSScriptRoot 'wfp.cs') }
    }

    # 0. Files of 0.15.0 and earlier (direct access while Clash Verge was quit, its service):
    #    gone. Filters taken off because Clash Verge was quit go back in step 1.
    $wasOpen = Test-Path -LiteralPath (Join-Path $guard 'verge-closed.txt')
    foreach ($f in 'verge-closed.txt', 'verge-gone.txt', 'verge-seen.txt', 'verge-uninstalled.txt', 'strict-verge.txt', 'service-stopped.txt', 'service-test.txt') {
        $fp = Join-Path $guard $f
        if (Test-Path -LiteralPath $fp) { Remove-Item -LiteralPath $fp -Force -ErrorAction SilentlyContinue }
    }

    # 1. The WFP filters. The plan has the core program and the TUN address (from the adapter
    #    when it is up, else the one the installed filters use).
    $paths = @($coreHost.allow)
    $directFile = Join-Path $guard 'direct-apps.txt'
    $direct = @()
    if (Test-Path -LiteralPath $directFile) {
        $direct = @(Get-Content -LiteralPath $directFile -Encoding UTF8 -ErrorAction SilentlyContinue | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    }
    $plan = [ExitLockWfp.Guard]::MakePlan([string[]]$paths, (Get-TunName), [string[]]$direct)
    $diff = [ExitLockWfp.Guard]::Verify($plan)
    if ($diff) {
        # Last look at the flag and the pause: off.ps1 or pause.ps1 may have started meanwhile.
        Stop-IfOff
        Stop-IfPaused
        [ExitLockWfp.Guard]::Apply($plan)
        $after = [ExitLockWfp.Guard]::Verify($plan)
        if ($after) { throw ('WFP filters repaired but still not right: ' + $after) }
        if ($script:pauseOver) { Log ('WFP filters back after the pause; now ' + $plan) }
        elseif ($wasOpen) { Log ('WFP filters back (they were off while Clash Verge was quit, before 0.16.0); now ' + $plan) }
        else { Log ('WFP filters repaired (' + $diff + '); now ' + $plan) }
    } else {
        Log 'WFP filters verified'
    }
    # What is in place now: a failed install puts it back (corehost.ps1 Save-GoodPlan).
    if (Get-Command Save-GoodPlan -ErrorAction SilentlyContinue) { Save-GoodPlan $plan }
    Stop-IfOff

    # 2. The built-in core (Get-CoreTaskStep).
    $status = ''
    if ($coreHost.task) { $status = [string](Repair-CoreTask | Select-Object -Last 1) }

    # 2a. Clash Verge's core beside the built-in one: its service starts it at boot by itself, and
    #     it then holds the TUN address and the proxy port the built-in core needs. It is stopped,
    #     its service kept from starting at boot (Stop-VergeService), and ExitLock's own core
    #     started again, as it does not take the address or the port once they are free. Not
    #     every minute when it keeps coming back: see Test-ConflictRestart (the app warns).
    if ((Get-Command Stop-VergeService -ErrorAction SilentlyContinue) -and (Test-VergeCore) -and (Test-ConflictRestart)) {
        $mutex = Enter-CoreStart
        if ($mutex) {
            try {
                Log ('Clash Verge core runs beside ' + $coreHost.name + ' core, holding its TUN address and proxy port; stopping it')
                foreach ($l in (Stop-VergeService)) { Log ('  ' + $l) }
                if ($coreHost.kind -eq 'builtin' -and $coreHost.task -and $status -eq 'Running') {
                    $tunName = if ($coreHost.tun) { [string]$coreHost.tun } else { $BuiltinTun }
                    $up = Restart-BuiltinCore $tunName
                    Log ('  ' + $coreHost.name + ' core started again: ' + $(if ($up) { 'TUN up' } else { 'still no TUN' }))
                }
            } catch {
                Log ('  could not finish: ' + $_.Exception.Message)
            } finally {
                $mutex.ReleaseMutex()
                $mutex.Dispose()
            }
        }
    }

    # 2b. ExitLock's own core running without its TUN (see Get-NoTunStep). core-notun.txt: when
    #     that was first seen in this boot, the starts since and the last one. The first start
    #     that does not help keeps what the core says in this log.
    $noTunFile = Join-Path $guard 'core-notun.txt'
    if ($coreHost.kind -eq 'builtin' -and $coreHost.task -and (Get-Command Get-BuiltinCoreSays -ErrorAction SilentlyContinue)) {
        if ($status -eq 'Running') { Repair-BuiltinTun $noTunFile }
    } elseif (Test-Path -LiteralPath $noTunFile) {
        Remove-Item -LiteralPath $noTunFile -Force -ErrorAction SilentlyContinue
    }

    # 2d. ExitLock's own core started through core_start.ps1 (checked against its recorded hash before
    #     every start), once that is in the guard dir: an install from before it moves over here. Not
    #     while the core differs from its record (that start would be refused: core-hash-bad.txt says so).
    if ($coreHost.kind -eq 'builtin' -and $coreHost.task -eq 'ExitLockCore' -and (Get-Command Register-BuiltinCoreTask -ErrorAction SilentlyContinue) -and
        (Test-Path -LiteralPath $CoreStartScript) -and (Test-CoreTaskChecked) -eq $false) {
        try {
            if ((Test-CoreHash) -eq 'differs') { Log 'core task left as it is: the core differs from its recorded hash' }
            else { Register-BuiltinCoreTask; Log 'core task now checks the core''s hash before every start' }
        } catch { Log ('core task: ' + $_.Exception.Message) }
    }

    # 2c. The browser lock (browser_proxy.ps1; browser-proxy.json says it is on): Chrome, Edge, Brave
    #     and Firefox only through the core's proxy port. A policy gone or changed (another program,
    #     the user in regedit), or the core's port changed: put back. On its own: a failure is logged.
    $lockFile = Join-Path $guard 'browser-proxy.json'
    if (Test-Path -LiteralPath $lockFile) {
        try {
            $lockLib = Join-Path $guard 'browsers.ps1'
            if (-not (Test-Path -LiteralPath $lockLib)) { throw 'browsers.ps1 missing in the guard dir' }
            . $lockLib
            if (-not (Get-Command Test-BrowserProxy -ErrorAction SilentlyContinue)) { throw 'the guard dir''s browsers.ps1 has no browser lock' }
            $lock = Read-BrowserProxyLock $lockFile
            if (-not $lock) { throw 'browser-proxy.json unreadable' }
            $lockPort = if ($coreHost.port) { [int]$coreHost.port } else { 7897 }
            if ([int]$lock.port -ne $lockPort) { Write-BrowserProxyLock $lockPort $lock.before $lockFile }
            $lockBad = @(Test-BrowserProxy $lockPort)
            if ($lockBad.Count -gt 0) {
                Stop-IfOff
                [void](Set-BrowserProxy $lockPort)
                Log ('browser lock repaired (' + ($lockBad -join '; ') + ')')
            }
        } catch {
            Log ('browser lock not checked: ' + $_.Exception.Message)
        }
    }

    # 3. Self-heal both watchdog tasks: ExitLock every minute, ExitLockRepair every 5. The task
    #    objects to register are made only when one needs it (they cost time every minute).
    if (-not (Get-Command New-WatchdogTriggers -ErrorAction SilentlyContinue)) {
        # an older corehost.ps1 next to this script (the helpers not updated yet): time triggers only
        function New-WatchdogTriggers([int]$Every, [switch]$Wake) {
            return @((New-ScheduledTaskTrigger -AtStartup),
                (New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes($Every) -RepetitionInterval (New-TimeSpan -Minutes $Every)))
        }
        function Test-WakeTriggerRetry { return $false }
        function Set-WakeTriggerMark { }
    }
    #    ExitLock also runs 5 s after a wake from sleep or a network connecting (corehost.ps1 New-WatchdogTriggers);
    #    one registered by an older version gets those triggers here.
    foreach ($t in @(@{ Name = 'ExitLock'; Every = 1; Wake = $true }, @{ Name = 'ExitLockRepair'; Every = 5; Wake = $false })) {
        Stop-IfOff
        # Read through COM first (a few ms); Get-ScheduledTask (most of a second) only when COM cannot say.
        $needRegister = Test-TaskNeedsRepair $t.Name -Wake:$t.Wake
        if ($null -eq $needRegister) {
            $task = Get-ScheduledTask -TaskName $t.Name -ErrorAction SilentlyContinue
            $needRegister = (-not $task) -or ($task.State -eq 'Disabled') -or
                ([bool]$task.Settings.DisallowStartIfOnBatteries) -or ([bool]$task.Settings.StopIfGoingOnBatteries) -or
                ([string]$task.Principal.UserId -ne 'SYSTEM') -or ([string]$task.Principal.RunLevel -ne 'Highest') -or
                ($t.Wake -and (Test-WakeTriggerRetry) -and -not @($task.Triggers | Where-Object { [string]$_.Subscription -match 'Power-Troubleshooter' }).Count)
        }
        if ($needRegister) {
            $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 5) -MultipleInstances IgnoreNew
            $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument '-NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\watchdog.ps1"'
            $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
            $triggers = @(New-WatchdogTriggers $t.Every -Wake:$t.Wake)
            Register-ScheduledTask -TaskName $t.Name -Action $action -Trigger $triggers -Principal $principal -Settings $settings -Description 'ExitLock watchdog' -Force | Out-Null
            if ($t.Wake) { Set-WakeTriggerMark }
            Log ('task registered/repaired: ' + $t.Name)
        }
    }
    # 3b. The guard service (corehost.ps1 Install-GuardService), which runs this script's task within
    #     seconds when the filters or the core are gone: set up again when it is missing, stopped, or
    #     built from other sources than guard_service.cs and wfp.cs here. On its own: a failure is logged.
    if ((Get-Command Install-GuardService -ErrorAction SilentlyContinue) -and (Test-Path -LiteralPath (Join-Path $guard 'guard_service.cs'))) {
        Stop-IfOff
        try {
            $m = Install-GuardService $guard
            if ($m) { Log $m }
        } catch {
            Log ('guard service: ' + $_.Exception.Message)
        }
    }
    # 4. What the filters stopped, for the app's 记录 page: the connections ExitLock's own block
    #    filters dropped since the last run, one line per program (UTC time, program, count, one
    #    address it wanted, the last time, its path). Last and on its own: it never holds up the steps above,
    #    and a failure here is only logged. The engine keeps drop events only while its net event
    #    collection is on; when it was off, turn it on and note that (restore turns it off again).
    $mtx = $null
    try {
        $mtx = New-SharedMutex 'Global\ExitLockBlockedLog'
        if ($mtx -and $mtx.WaitOne(0)) {
            $blockedLog = Join-Path $guard 'blocked.log'
            $blockedMark = Join-Path $guard 'blocked-since.txt'
            $ne = [ExitLockWfp.Guard]::NetEventsOn()
            if ($ne -eq $false) {
                [ExitLockWfp.Guard]::SetNetEvents($true)
                [System.IO.File]::WriteAllText((Join-Path $guard 'netevents-on.txt'), [datetime]::UtcNow.ToString('o'))
                Log 'WFP drop events: collection turned on (it was off)'
            }
            $until = [datetime]::UtcNow
            $from = Read-UtcFile $blockedMark
            if (-not $from -or $from -gt $until -or ($until - $from).TotalHours -gt 24) { $from = $until.AddMinutes(-2) }
            $drops = @([ExitLockWfp.Guard]::BlockedSince($from, 20000))
            if ($drops.Count -gt 0) {
                $lines = @(Format-Blocked $drops)
                [System.IO.File]::AppendAllText($blockedLog, (($lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
                # Kept to about the last 30 days of lines (the app shows 30 days): past 2 MB, the last 1 MB
                # from the first whole line on, read as bytes (no 15000 lines through Get-Content) and
                # swapped in whole, so the app's Records page never reads half a file.
                if ((Get-Item -LiteralPath $blockedLog).Length -gt 2MB) {
                    $keepBytes = 1MB
                    $buf = New-Object byte[] $keepBytes
                    $got = 0
                    $fs = [System.IO.File]::Open($blockedLog, 'Open', 'Read', 'ReadWrite')
                    try {
                        [void]$fs.Seek(-$keepBytes, 'End')
                        while ($got -lt $keepBytes) { $r = $fs.Read($buf, $got, $keepBytes - $got); if ($r -le 0) { break }; $got += $r }
                    } finally { $fs.Dispose() }
                    $start = [Array]::IndexOf($buf, [byte]10) + 1
                    if ($start -gt 0 -and $start -lt $got) {
                        $tmpLog = $blockedLog + '.new'
                        $out = [System.IO.File]::Create($tmpLog)
                        try { $out.Write($buf, $start, $got - $start) } finally { $out.Dispose() }
                        try { [System.IO.File]::Replace($tmpLog, $blockedLog, $null) } catch {
                            Remove-Item -LiteralPath $tmpLog -Force -ErrorAction SilentlyContinue
                            Log ('blocked.log not trimmed: ' + $_.Exception.Message)
                        }
                    }
                }
                # the newest event read, so the next run starts after it
                $until = ($drops | Sort-Object Time | Select-Object -Last 1).Time.AddTicks(1)
            }
            [System.IO.File]::WriteAllText($blockedMark, $until.ToString('o'))
        }
    } catch {
        Log ('WFP drop events not read: ' + $_.Exception.Message)
    } finally {
        if ($mtx) { try { $mtx.ReleaseMutex() } catch { }; $mtx.Dispose() }
    }
    Log 'watchdog OK'
} catch {
    # The line too: a fault seen once (as at boot) can then be found.
    $at = ''
    try { if ($_.InvocationInfo -and $_.InvocationInfo.ScriptLineNumber -gt 0) { $at = ' (line ' + $_.InvocationInfo.ScriptLineNumber + ')' } } catch { }
    Log ("FAIL: " + $_ + $at)
    exit 1
}
