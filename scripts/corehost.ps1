<#
  The core ExitLock guards: its built-in core (kind=builtin, scripts\core_install.ps1), recorded in
  core-host.txt in the admin-only guard dir. An install of 0.15.0 or earlier that guarded Clash
  Verge's core has no such file (it moves with one click: setup_builtin.ps1 -Move), and one that
  guarded another client's core (Mihomo Party, FlClash ...) has kind=client (it goes through the
  setup wizard again). The scripts that need the built-in core refuse both until then.

  core-host.txt holds one key=value per line; allow and coreproc may repeat:
    kind      builtin (client: before 0.16.0)
    name      shown to the user (ExitLock)
    allow     a program the kill switch lets out directly (the core)
    coreproc  the core's process name, without .exe
    task      the scheduled task that runs the core (ExitLockCore)
    tun       the TUN adapter's name
    config    the core's config file (controller, secret, ports)
    controller pipe:<name> or http:<host:port>, when the config does not say
    port      the proxy port (mixed-port)
  (gui, guiproc, service and setup were a client's, before 0.16.0: still read, never written now.)

  Dot-sourced from the repo and from the guard dir, so it only defines functions.
#>

$CoreHostFile = 'C:\Program Files\ExitLock\core-host.txt'
$BuiltinCoreDir = 'C:\Program Files\ExitLock\core'
$BuiltinHome = 'C:\ProgramData\ExitLock\core'
$BuiltinCoreExe = 'exitlock-mihomo.exe'
$BuiltinTask = 'ExitLockCore'
$BuiltinTun = 'ExitLock'
# The core's SHA-256 as installed or updated (core_install.ps1), next to it in the admin-only folder, and
# what the task runs in its place: core_start.ps1 checks the core against it before every start and
# refuses a core that differs (core-hash-bad.txt tells the app). The kill switch keeps blocking then.
$CoreHashFile = 'C:\Program Files\ExitLock\core\exitlock-mihomo.sha256'
$CoreStartScript = 'C:\Program Files\ExitLock\core_start.ps1'
$CoreHashBadFile = 'C:\Program Files\ExitLock\core-hash-bad.txt'

# The watchdog tasks' triggers: at startup and every $Every minutes. With -Wake also 5 seconds after a
# wake from sleep and after a network connects (Wi-Fi switched, cable back), so a repair comes within
# seconds instead of at the next minute. Event triggers come through CIM; where that fails, only the
# time triggers (the watchdog still runs every minute) and $script:WakeTriggersFailed is set.
$WakeTriggerQueries = @(
    '<QueryList><Query Id="0" Path="System"><Select Path="System">*[System[Provider[@Name=''Microsoft-Windows-Power-Troubleshooter''] and EventID=1]]</Select></Query></QueryList>',
    '<QueryList><Query Id="0" Path="Microsoft-Windows-NetworkProfile/Operational"><Select Path="Microsoft-Windows-NetworkProfile/Operational">*[System[EventID=10000]]</Select></Query></QueryList>')
$WakeTriggerMark = 'C:\Program Files\ExitLock\wake-triggers-failed.txt'
function New-WatchdogTriggers([int]$Every, [switch]$Wake) {
    $script:WakeTriggersFailed = $false
    $t = @((New-ScheduledTaskTrigger -AtStartup),
        (New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes($Every) -RepetitionInterval (New-TimeSpan -Minutes $Every)))
    if (-not $Wake) { return $t }
    $events = @()
    try {
        $cls = Get-CimClass -ClassName MSFT_TaskEventTrigger -Namespace 'Root/Microsoft/Windows/TaskScheduler' -ErrorAction Stop
        foreach ($q in $WakeTriggerQueries) {
            $e = New-CimInstance -CimClass $cls -ClientOnly -ErrorAction Stop
            $e.Subscription = $q
            $e.Delay = 'PT5S'
            $e.Enabled = $true
            $events += $e
        }
    } catch {
        $script:WakeTriggersFailed = $true
        $events = @()
        if (Get-Command Log -ErrorAction SilentlyContinue) { Log ('wake triggers not made: ' + $_.Exception.Message) }
    }
    return ($t + $events)
}
# After a registration with -Wake: note a failure (the watchdog then tries again only a day later
# instead of every minute), or clear an old note.
function Set-WakeTriggerMark {
    try {
        if ($script:WakeTriggersFailed) { [IO.File]::WriteAllText($WakeTriggerMark, [datetime]::UtcNow.ToString('o')) }
        elseif (Test-Path -LiteralPath $WakeTriggerMark) { Remove-Item -LiteralPath $WakeTriggerMark -Force -ErrorAction SilentlyContinue }
    } catch { }
}
# True when a missing wake trigger is worth registering again: no failure noted in the last day.
function Test-WakeTriggerRetry {
    try {
        if (-not (Test-Path -LiteralPath $WakeTriggerMark)) { return $true }
        $at = [datetime]::Parse([IO.File]::ReadAllText($WakeTriggerMark).Trim(), [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
        return ([datetime]::UtcNow - $at).TotalHours -ge 24 -or $at -gt [datetime]::UtcNow
    } catch { return $true }
}

function New-CoreHost {
    return @{ kind = ''; name = ''; gui = ''; service = ''; task = ''; tun = ''; config = ''; controller = ''; setup = ''; port = 0
              allow = @(); coreproc = @(); guiproc = @() }
}

# The core-host.txt in the guard dir, or $null (none: an install of 0.15.0 or earlier that guarded
# Clash Verge's core, or no install).
function Read-CoreHost([string]$Path = $CoreHostFile) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    try { $lines = [IO.File]::ReadAllLines($Path) } catch { return $null }
    return (ConvertFrom-CoreHost $lines)
}

function ConvertFrom-CoreHost([string[]]$Lines) {
    $h = New-CoreHost
    foreach ($line in $Lines) {
        $t = ([string]$line).Trim()
        if (-not $t -or $t.StartsWith('#')) { continue }
        $i = $t.IndexOf('=')
        if ($i -lt 1) { continue }
        $k = $t.Substring(0, $i).Trim().ToLowerInvariant()
        $v = $t.Substring($i + 1).Trim()
        if (-not $v) { continue }
        if ($k -eq 'allow' -or $k -eq 'coreproc' -or $k -eq 'guiproc') { $h[$k] = @($h[$k]) + $v }
        elseif ($k -eq 'port') { $n = 0; if ([int]::TryParse($v, [ref]$n) -and $n -gt 0 -and $n -lt 65536) { $h.port = $n } }
        elseif ($h.ContainsKey($k)) { $h[$k] = $v }
    }
    if ($h.kind -ne 'builtin' -and $h.kind -ne 'client') { return $null }
    if (-not $h.name) { $h.name = if ($h.kind -eq 'builtin') { 'ExitLock' } else { 'Clash' } }
    return $h
}

function ConvertTo-CoreHost($H) {
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($k in 'kind', 'name', 'gui', 'service', 'task', 'tun', 'config', 'controller', 'setup') {
        if ($H[$k]) { $out.Add($k + '=' + $H[$k]) }
    }
    if ($H.port) { $out.Add('port=' + $H.port) }
    foreach ($k in 'allow', 'coreproc', 'guiproc') {
        foreach ($v in @($H[$k])) { if ($v) { $out.Add($k + '=' + $v) } }
    }
    return [string[]]$out
}

function Write-CoreHost($H, [string]$Path = $CoreHostFile) {
    New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force | Out-Null
    # Written whole: to <file>.new, then swapped in, so the app never reads half a file.
    $lines = ConvertTo-CoreHost $H
    $enc = New-Object System.Text.UTF8Encoding($false)
    $tmp = $Path + '.new'
    try {
        [IO.File]::WriteAllLines($tmp, $lines, $enc)
        if (Test-Path -LiteralPath $Path) { [IO.File]::Replace($tmp, $Path, $null) } else { [IO.File]::Move($tmp, $Path) }
    } catch {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
        [IO.File]::WriteAllLines($Path, $lines, $enc)
    }
}

# ExitLock's own core (scripts\core_install.ps1 puts it in place).
function New-BuiltinHost([int]$Port = 7897) {
    $h = New-CoreHost
    $h.kind = 'builtin'
    $h.name = 'ExitLock'
    $h.task = $BuiltinTask
    $h.tun = $BuiltinTun
    $h.config = Join-Path $BuiltinHome 'config.yaml'
    $h.port = $Port
    $h.allow = @(Join-Path $BuiltinCoreDir $BuiltinCoreExe)
    $h.coreproc = @([IO.Path]::GetFileNameWithoutExtension($BuiltinCoreExe))
    return $h
}

# An adapter, by its name, is up. Read from .NET's list: Get-NetAdapter loads the NetAdapter CIM
# module first, which costs the watchdog time every minute. Get-NetAdapter only when that list fails.
function Test-AdapterUp([string]$Name) {
    try {
        foreach ($n in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            if ($n.Name -eq $Name -and $n.OperationalStatus -eq [Net.NetworkInformation.OperationalStatus]::Up) { return $true }
        }
        return $false
    } catch {
        return [bool](Get-NetAdapter -Name $Name -ErrorAction SilentlyContinue | Where-Object { [string]$_.Status -eq 'Up' })
    }
}

# The built-in core's TUN adapter is up.
function Test-BuiltinTun {
    return (Test-AdapterUp $BuiltinTun)
}

# The mutex the watchdog holds while it starts the built-in core (its Enter-CoreStart): held, the
# watchdog leaves the core alone. SYSTEM and administrators can both open it, whichever made it.
# Waits up to $WaitMs; $null when not had. The caller releases and disposes it.
function Enter-CoreStartMutex([int]$WaitMs = 30000) {
    try {
        $sec = New-Object System.Security.AccessControl.MutexSecurity
        foreach ($sid in 'S-1-5-18', 'S-1-5-32-544') {
            $sec.AddAccessRule((New-Object System.Security.AccessControl.MutexAccessRule(
                (New-Object System.Security.Principal.SecurityIdentifier $sid), 'FullControl', 'Allow')))
        }
        $made = $false
        $m = New-Object System.Threading.Mutex($false, 'Global\ExitLockCoreStart', [ref]$made, $sec)
        $owned = $false
        try { $owned = $m.WaitOne($WaitMs) } catch [Threading.AbandonedMutexException] { $owned = $true }
        if ($owned) { return $m }
        $m.Dispose()
    } catch { }
    return $null
}

# The core's log lines worth keeping when it starts without its TUN: errors, and warnings about
# the TUN, without the time; connection lines are left out (they name the sites visited), web
# addresses (a subscription's carries its token) and public IPv4 addresses (a node's) masked.
function Select-CoreSays([string[]]$Lines, [int]$Max = 6) {
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($l in $Lines) {
        $t = [string]$l
        if ($t -notmatch 'level=(error|fatal)|^panic|(?i)level=warn\w*.*(tun|interface|adapter|wintun|route)') { continue }
        if ($t -match 'msg="?\[(TCP|UDP)\]') { continue }
        $t = $t -replace '^time="[^"]*"\s*', ''
        $t = $t -replace '(?i)\b[a-z][a-z0-9+.-]*://\S+', '<url>'
        $t = [regex]::Replace($t, '\b(\d{1,3})\.(\d{1,3})\.\d{1,3}\.\d{1,3}\b', {
            param($m)
            $a = [int]$m.Groups[1].Value; $b = [int]$m.Groups[2].Value
            $keep = $a -eq 10 -or $a -eq 127 -or $a -eq 0 -or ($a -eq 192 -and $b -eq 168) -or ($a -eq 172 -and $b -ge 16 -and $b -le 31) -or
                    ($a -eq 198 -and ($b -eq 18 -or $b -eq 19)) -or ($a -eq 169 -and $b -eq 254) -or $a -ge 224
            if ($keep) { $m.Value } else { 'x.x.x.x' }
        })
        $out.Add($t.Trim())
    }
    return [string[]]@($out | Select-Object -Last $Max)
}

# What the built-in core says as it starts: its task stopped, the core run here for up to
# $Seconds with its output kept, then stopped again (the caller starts the task). @{ Up = its TUN
# came up meanwhile; Exited = it quit by itself; Lines = Select-CoreSays of its output }.
function Get-BuiltinCoreSays([int]$Seconds = 8) {
    $exe = Join-Path $BuiltinCoreDir $BuiltinCoreExe
    $cfg = Join-Path $BuiltinHome 'config.yaml'
    $name = [IO.Path]::GetFileNameWithoutExtension($BuiltinCoreExe)
    $r = @{ Up = $false; Exited = $false; Lines = @() }
    # never a core that differs from the one installed: core_start.ps1 refuses it too
    if ((Test-CoreHash) -eq 'differs') { $r.Exited = $true; $r.Lines = @('the core file differs from the one installed (SHA-256): not started'); return $r }
    try { Stop-ScheduledTask -TaskName $BuiltinTask -ErrorAction SilentlyContinue } catch { }
    Get-Process -Name $name -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 20 -and (Get-Process -Name $name -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 250 }
    $base = Join-Path $env:TEMP ('exitlock-core-' + [guid]::NewGuid().ToString('N'))
    try {
        $p = Start-Process -FilePath $exe -ArgumentList @('-d', ('"' + $BuiltinHome + '"'), '-f', ('"' + $cfg + '"')) -NoNewWindow -PassThru `
            -RedirectStandardOutput ($base + '.out') -RedirectStandardError ($base + '.err')
        $deadline = (Get-Date).AddSeconds($Seconds)
        while ((Get-Date) -lt $deadline -and -not $p.HasExited) {
            if (Test-BuiltinTun) { $r.Up = $true; Start-Sleep -Seconds 1; break }
            Start-Sleep -Milliseconds 500
        }
        $r.Exited = $p.HasExited
        if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; $p.WaitForExit(5000) | Out-Null }
        $lines = @()
        foreach ($f in ($base + '.out'), ($base + '.err')) { if (Test-Path -LiteralPath $f) { $lines += @(Get-Content -LiteralPath $f -Encoding UTF8 -ErrorAction SilentlyContinue) } }
        $r.Lines = Select-CoreSays ([string[]]$lines)
    } catch {
        $r.Lines = @('could not run the core here: ' + $_.Exception.Message)
    } finally {
        Remove-Item -LiteralPath ($base + '.out'), ($base + '.err') -Force -ErrorAction SilentlyContinue
    }
    return $r
}

# The SHA-256 of a file, upper-case hex ('' when it cannot be read).
function Get-CoreFileHash([string]$Path) {
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        $fs = [IO.File]::Open($Path, 'Open', 'Read', 'Read')
        try { return (-join ($sha.ComputeHash($fs) | ForEach-Object { $_.ToString('X2') })) } finally { $fs.Dispose(); $sha.Dispose() }
    } catch { return '' }
}

# The built-in core's hash recorded for core_start.ps1 (after an install, an update or its undo).
function Save-CoreHash {
    $exe = Join-Path $BuiltinCoreDir $BuiltinCoreExe
    $h = Get-CoreFileHash $exe
    if (-not $h) { throw ('cannot read ' + $exe) }
    [IO.File]::WriteAllText($CoreHashFile, $h, (New-Object Text.UTF8Encoding($false)))
    Remove-Item -LiteralPath $CoreHashBadFile -Force -ErrorAction SilentlyContinue
}

# The core as recorded: ok, differs, or none (no record yet).
function Test-CoreHash {
    if (-not (Test-Path -LiteralPath $CoreHashFile)) { return 'none' }
    $want = ''
    try { $want = ([IO.File]::ReadAllText($CoreHashFile)).Trim().ToUpperInvariant() } catch { }
    $got = Get-CoreFileHash (Join-Path $BuiltinCoreDir $BuiltinCoreExe)
    if ($want -and $got -eq $want) { return 'ok' }
    return 'differs'
}

# The core's task (ExitLockCore), run as SYSTEM at startup and started again within a minute when it
# stops. With core_start.ps1 in the guard dir the task runs that, which checks the core first (a record
# of its hash is made now when there is none); without it, the core itself.
function Register-BuiltinCoreTask {
    $exe = Join-Path $BuiltinCoreDir $BuiltinCoreExe
    $config = Join-Path $BuiltinHome 'config.yaml'
    if (Test-Path -LiteralPath $CoreStartScript) {
        if (-not (Test-Path -LiteralPath $CoreHashFile)) { Save-CoreHash }
        $ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $action = New-ScheduledTaskAction -Execute $ps -WorkingDirectory $BuiltinHome `
            -Argument ('-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $CoreStartScript + '"')
    } else {
        $action = New-ScheduledTaskAction -Execute $exe -Argument ('-d "' + $BuiltinHome + '" -f "' + $config + '"') -WorkingDirectory $BuiltinHome
    }
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    # No time limit, normal priority (a task runs below normal by default), and started again
    # within a minute when it stops (the watchdog also starts it if it stays stopped).
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -DontStopOnIdleEnd `
        -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew -Priority 4
    Register-ScheduledTask -TaskName $BuiltinTask -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
        -Description 'ExitLock core (mihomo, GPL-3.0)' -Force | Out-Null
}

# The core's task runs core_start.ps1 (checked starts): $true, $false, or $null when it cannot tell.
function Test-CoreTaskChecked {
    try {
        $svc = New-Object -ComObject Schedule.Service
        $svc.Connect()
        $task = $svc.GetFolder('\').GetTask($BuiltinTask)
        foreach ($a in $task.Definition.Actions) { if ([string]$a.Arguments -match 'core_start\.ps1') { return $true } }
        return $false
    } catch { return $null }
}

# Quick actions (quick.ps1 in the guard dir): a SYSTEM task run on demand with one argument, so the tray can
# pause for up to an hour, resume and restart the core without the administrator prompt. Its security
# descriptor: SYSTEM and administrators full control, the user who set ExitLock up read and run only
# (an administrator under UAC runs the app with a filtered token, so the user's own SID is named).
# $false when the user is not a local or domain account, or quick.ps1 is not in the guard dir.
$QuickTask = 'ExitLockQuick'
$QuickScript = 'C:\Program Files\ExitLock\quick.ps1'
function Register-QuickTask([string]$UserSid) {
    if ($UserSid -notmatch '^S-1-5-21-\d+-\d+-\d+-\d+$') { return $false }
    if (-not (Test-Path -LiteralPath $QuickScript)) { return $false }
    $svc = New-Object -ComObject Schedule.Service
    $svc.Connect()
    $def = $svc.NewTask(0)
    $def.RegistrationInfo.Description = 'ExitLock quick actions: pause up to an hour, resume, restart the core (quick.ps1)'
    $def.Principal.RunLevel = 1
    $set = $def.Settings
    $set.Enabled = $true
    $set.AllowDemandStart = $true
    $set.DisallowStartIfOnBatteries = $false
    $set.StopIfGoingOnBatteries = $false
    $set.ExecutionTimeLimit = 'PT5M'
    $set.MultipleInstances = 1
    $set.Priority = 4
    $act = $def.Actions.Create(0)
    $act.Path = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $act.Arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $QuickScript + '" "$(Arg0)"'
    $sddl = 'D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;' + $UserSid + ')'
    [void]$svc.GetFolder('\').RegisterTaskDefinition($QuickTask, $def, 6, 'SYSTEM', $null, 5, $sddl)
    return $true
}

# Clash Verge, when it is still installed beside ExitLock: its service starts the core it ran last
# as soon as the service starts, window or not. At boot that core takes the TUN address
# (198.18.0.1) and port 7897, and the built-in core is left without its TUN. So the service starts
# on demand only; its start type before is kept for restore.ps1 (Restore-VergeServiceStart).
$VergeService = 'clash_verge_service'
$VergeServiceStartFile = 'C:\Program Files\ExitLock\verge-service-start.txt'
$VergeCoreNames = @('verge-mihomo', 'verge-mihomo-alpha')

# A core process that runs, by its command line: not a config test (-t), which ends by itself in a
# moment and holds nothing. No command line to read: counted as running.
function Test-RunningCoreCommand([string]$CommandLine) {
    return ($CommandLine -notmatch '(^|\s)-t(\s|$)')
}

# Clash Verge's cores that run (config tests left alone).
function Get-VergeCores {
    $filter = (@($VergeCoreNames | ForEach-Object { "Name='" + $_ + ".exe'" }) -join ' OR ')
    $ids = @(Get-CimInstance Win32_Process -Filter $filter -ErrorAction SilentlyContinue |
        Where-Object { Test-RunningCoreCommand ([string]$_.CommandLine) } | ForEach-Object { [int]$_.ProcessId })
    if ($ids.Count -eq 0) { return @() }
    return @(Get-Process -Id $ids -ErrorAction SilentlyContinue)
}

# Clash Verge's core running (it holds the TUN address and the port another core needs).
function Test-VergeCore {
    return (@(Get-VergeCores).Count -gt 0)
}

# Clash Verge's service kept from starting at boot, then it and its core stopped. Returns what
# was done, one line each.
function Stop-VergeService {
    $said = @()
    $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\' + $VergeService
    $p = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
    if ($p -and [int]$p.Start -eq 2) {
        if (-not (Test-Path -LiteralPath $VergeServiceStartFile)) {
            $was = if ([int]$p.DelayedAutostart -eq 1) { 'delayed-auto' } else { 'auto' }
            [IO.File]::WriteAllText($VergeServiceStartFile, $was)
        }
        & sc.exe config $VergeService start= demand | Out-Null
        if ($LASTEXITCODE -eq 0) { $said += 'Clash Verge service set to start on demand (was automatic; kept in verge-service-start.txt)' }
        else { $said += ('WARN: Clash Verge service still starts automatically (sc.exe exit ' + $LASTEXITCODE + ')') }
    }
    # The service first: it starts a core ended under it again at once.
    $svc = Get-Service -Name $VergeService -ErrorAction SilentlyContinue
    if ($svc -and [string]$svc.Status -ne 'Stopped') {
        try { Stop-Service -Name $VergeService -Force -ErrorAction Stop; $said += 'Clash Verge service stopped' }
        catch { $said += ('WARN: Clash Verge service not stopped: ' + $_.Exception.Message) }
    }
    $cores = @(Get-VergeCores)
    if ($cores.Count -gt 0) {
        $cores | Stop-Process -Force -ErrorAction SilentlyContinue
        for ($i = 0; $i -lt 20 -and (Test-VergeCore); $i++) { Start-Sleep -Milliseconds 250 }
        $said += 'Clash Verge core ended'
    }
    return [string[]]$said
}

# Clash Verge's service starting at boot again, as it did before (Stop-VergeService). Returns
# what was done, or nothing.
function Restore-VergeServiceStart {
    if (-not (Test-Path -LiteralPath $VergeServiceStartFile)) { return }
    $mode = ''
    try { $mode = ([IO.File]::ReadAllText($VergeServiceStartFile)).Trim() } catch { }
    if ($mode -ne 'delayed-auto') { $mode = 'auto' }
    if (Get-Service -Name $VergeService -ErrorAction SilentlyContinue) {
        & sc.exe config $VergeService start= $mode | Out-Null
        if ($LASTEXITCODE -ne 0) { return ('WARN: Clash Verge service start type not restored (sc.exe exit ' + $LASTEXITCODE + ')') }
    }
    Remove-Item -LiteralPath $VergeServiceStartFile -Force -ErrorAction SilentlyContinue
    return ('Clash Verge service starts at boot again (' + $mode + ')')
}

# Clash Verge's start at login back as it was before the built-in core: core_install.ps1's
# Stop-Verge kept its Run entry in verge-autostart.txt and set enable_auto_launch to false in its
# verge.yaml. Only when that file is there (it started at login then). Each step on its own;
# returns the lines for the caller's log. $UserSid: the signed-in user's (their Run key), else
# this account's.
$VergeAutostartFile = 'C:\Program Files\ExitLock\verge-autostart.txt'
function Restore-VergeAutostart([string]$UserSid, [string]$UserAppData) {
    if (-not (Test-Path -LiteralPath $VergeAutostartFile)) { return }
    $out = @()
    $runKey = if ($UserSid) { 'Registry::HKEY_USERS\' + $UserSid + '\Software\Microsoft\Windows\CurrentVersion\Run' } else { 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' }
    try {
        $cmd = ([IO.File]::ReadAllText($VergeAutostartFile, [Text.Encoding]::UTF8)).Trim()
        if ($cmd -and -not (Get-ItemProperty -LiteralPath $runKey -Name 'Clash Verge' -ErrorAction SilentlyContinue)) {
            # An account that never signed in here has no Run key yet.
            if (-not (Test-Path -LiteralPath $runKey)) { New-Item -Path $runKey -Force -ErrorAction Stop | Out-Null }
            New-ItemProperty -LiteralPath $runKey -Name 'Clash Verge' -Value $cmd -PropertyType String -Force -ErrorAction Stop | Out-Null
            $out += 'Clash Verge start at login restored'
        }
        Remove-Item -LiteralPath $VergeAutostartFile -Force -ErrorAction SilentlyContinue
    } catch { $out += ('WARN: Clash Verge start at login not restored (kept in verge-autostart.txt): ' + $_.Exception.Message) }
    try {
        $vy = if ($UserAppData) { Join-Path $UserAppData 'io.github.clash-verge-rev.clash-verge-rev\verge.yaml' } else { '' }
        if ($vy -and (Test-Path -LiteralPath $vy)) {
            $t = [IO.File]::ReadAllText($vy, [Text.Encoding]::UTF8)
            $n = [regex]::Replace($t, '(?m)^enable_auto_launch:[ \t]*\S+', 'enable_auto_launch: true')
            if ($n -ne $t) { [IO.File]::WriteAllText($vy, $n, (New-Object Text.UTF8Encoding($false))); $out += 'Clash Verge: enable_auto_launch true' }
        }
    } catch { $out += ('WARN: Clash Verge enable_auto_launch not restored: ' + $_.Exception.Message) }
    return [string[]]$out
}

# The signed-in user (the owner of the oldest Explorer), for a script run elevated with another
# account's credentials: their SID and Roaming folder, or $null at the sign-in screen.
function Get-SignedInUser {
    try {
        $ex = Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" -ErrorAction Stop | Sort-Object CreationDate | Select-Object -First 1
        if (-not $ex) { return $null }
        $sid = [string](Invoke-CimMethod -InputObject $ex -MethodName GetOwnerSid -ErrorAction Stop).Sid
        if (-not $sid) { return $null }
        $prof = Get-CimInstance Win32_UserProfile -Filter ("SID='" + $sid + "'") -ErrorAction SilentlyContinue
        $roaming = if ($prof -and $prof.LocalPath) { Join-Path $prof.LocalPath 'AppData\Roaming' } else { '' }
        return [pscustomobject]@{ Sid = $sid; AppData = $roaming }
    } catch { return $null }
}

# A top-level scalar of a YAML config ('' when absent): mixed-port, secret, external-controller ...
function Get-YamlTop([string]$Text, [string]$Key) {
    $m = [regex]::Match([string]$Text, '(?m)^' + [regex]::Escape($Key) + ':[ \t]*["'']?([^"''\r\n#]*?)["'']?[ \t]*(?:#.*)?\r?$')
    if ($m.Success) { return $m.Groups[1].Value.Trim() }
    return ''
}

# tun.device of a YAML config ('' when none).
function Get-YamlTunDevice([string]$Text) {
    $m = [regex]::Match([string]$Text, '(?m)^tun:[ \t]*\r?\n(?:[ \t]+.*\r?\n|[ \t]*\r?\n)*?[ \t]+device:[ \t]*["'']?([^"''\r\n#]*?)["'']?[ \t]*(?:#.*)?\r?$')
    if ($m.Success) { return $m.Groups[1].Value.Trim() }
    return ''
}

function Get-HostConfigText($H) {
    if (-not $H -or -not $H.config -or -not (Test-Path -LiteralPath $H.config)) { return '' }
    try { return [IO.File]::ReadAllText($H.config) } catch { return '' }
}

# Where the core's API listens: @{ Endpoint = 'pipe:<name>' | 'http:<host:port>' | ''; Secret = '...' }.
function Get-HostController($H) {
    $t = Get-HostConfigText $H
    $secret = Get-YamlTop $t 'secret'
    $ep = [string]$H.controller
    if (-not $ep) {
        $pipe = Get-YamlTop $t 'external-controller-pipe'
        $http = Get-YamlTop $t 'external-controller'
        if ($pipe) { $ep = 'pipe:' + ($pipe -replace '^\\\\\.\\pipe\\', '') }
        elseif ($http) { $ep = 'http:' + ($http -replace '^0\.0\.0\.0:', '127.0.0.1:' -replace '^:', '127.0.0.1:') }
    }
    return @{ Endpoint = $ep; Secret = $secret }
}

# A stream to the core's API (named pipe or TCP), or $null.
function Open-ClashStream([string]$Endpoint, [int]$TimeoutMs = 3000) {
    try {
        if ($Endpoint -like 'pipe:*') {
            $c = New-Object System.IO.Pipes.NamedPipeClientStream('.', $Endpoint.Substring(5), [System.IO.Pipes.PipeDirection]::InOut)
            $c.Connect($TimeoutMs)
            return $c
        }
        if ($Endpoint -like 'http:*') {
            $hp = $Endpoint.Substring(5)
            $i = $hp.LastIndexOf(':')
            $tcp = New-Object System.Net.Sockets.TcpClient
            $ar = $tcp.BeginConnect($hp.Substring(0, $i), [int]$hp.Substring($i + 1), $null, $null)
            if (-not $ar.AsyncWaitHandle.WaitOne($TimeoutMs)) { $tcp.Close(); return $null }
            $tcp.EndConnect($ar)
            return $tcp.GetStream()
        }
    } catch { }
    return $null
}

# ---------------------------------------------------------------- the kill switch's code (wfp.cs)

# wfp.cs is compiled once instead of on every run: csc takes seconds, and the watchdog starts a
# new PowerShell every minute. The DLL sits in the admin-only guard dir and is named after the
# first 12 hex digits of wfp.cs's SHA-256 (wfp-<hash>.dll), so a changed wfp.cs gets a DLL of its
# own and an old one is never loaded for it. '' when wfp.cs cannot be read.
function Get-WfpDllPath([string]$Source, [string]$Dir = 'C:\Program Files\ExitLock') {
    try { $h = [string](Get-FileHash -LiteralPath $Source -Algorithm SHA256 -ErrorAction Stop).Hash }
    catch { return '' }
    if ($h.Length -lt 12) { return '' }
    return (Join-Path $Dir ('wfp-' + $h.Substring(0, 12).ToLowerInvariant() + '.dll'))
}
# Compiles $Source to $Dll without loading it: the C# compiler Add-Type uses (CodeDom, C# 5), but
# to a file, with its temporary files in the guard dir too. Written under a name of its own and
# then renamed, so a run that starts meanwhile never loads half a file. $true when the DLL is there.
function Build-WfpDll([string]$Source, [string]$Dll) {
    $tmp = $Dll -replace '\.dll$', ('.' + $PID + '.tmp.dll')
    try {
        $opt = New-Object 'System.Collections.Generic.Dictionary[string,string]'
        $opt['CompilerVersion'] = 'v4.0'
        $cp = [Microsoft.CSharp.CSharpCodeProvider]::new($opt)
        $p = New-Object System.CodeDom.Compiler.CompilerParameters
        $p.GenerateExecutable = $false
        $p.GenerateInMemory = $false
        $p.IncludeDebugInformation = $false
        $p.OutputAssembly = $tmp
        $p.CompilerOptions = '/optimize+'
        $p.TempFiles = New-Object System.CodeDom.Compiler.TempFileCollection((Split-Path -Parent $Dll), $false)
        [void]$p.ReferencedAssemblies.Add('System.dll')
        [void]$p.ReferencedAssemblies.Add('System.Core.dll')
        $r = $cp.CompileAssemblyFromFile($p, [string[]]@($Source))
        if ($r.Errors.HasErrors -or -not (Test-Path -LiteralPath $tmp)) { return $false }
        Move-Item -LiteralPath $tmp -Destination $Dll -Force
        return (Test-Path -LiteralPath $Dll)
    } catch {
        return $false
    } finally {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }
}
# Deletes the DLLs of other wfp.cs versions (and leftover temporary ones). One a running script
# still has loaded cannot be deleted: it goes at a later build.
function Remove-OldWfpDll([string]$Dir, [string]$Keep) {
    Get-ChildItem -LiteralPath $Dir -Filter 'wfp-*.dll' -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -ne $Keep } |
        ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }
}
# Loads ExitLockWfp.Guard for $Source: from its DLL in $Dir when that is there; else compiled once
# into that DLL (the DLLs of other versions deleted) and loaded from it; else compiled in memory
# as Add-Type always did. Returns how: loaded (it already was), dll, built or source. Throws only
# when wfp.cs cannot be compiled at all.
function Import-WfpGuard([string]$Source, [string]$Dir = 'C:\Program Files\ExitLock') {
    if ('ExitLockWfp.Guard' -as [type]) { return 'loaded' }
    $dll = Get-WfpDllPath $Source $Dir
    $how = 'dll'
    if ($dll -and -not (Test-Path -LiteralPath $dll)) {
        $how = 'built'
        if (-not (Build-WfpDll $Source $dll)) { $dll = '' }
    }
    if ($dll) {
        try {
            [void][Reflection.Assembly]::LoadFrom($dll)
            if ('ExitLockWfp.Guard' -as [type]) {
                if ($how -eq 'built') { Remove-OldWfpDll $Dir $dll }
                return $how
            }
        } catch { }
    }
    Add-Type -Path $Source
    return 'source'
}

# The last filters known to work: what the install or the watchdog put in place and checked
# (plan-good.txt in the guard dir). A failed change of the filters can put these back instead of
# leaving the PC without protection. Written only when it changes.
$GoodPlanFile = 'C:\Program Files\ExitLock\plan-good.txt'
function Save-GoodPlan($Plan, [string]$Path = $GoodPlanFile) {
    $lines = @(('tun=' + $Plan.TunV4), ('boot=' + $(if ($Plan.Boot) { '1' } else { '0' })))
    foreach ($c in $Plan.CorePaths) { $lines += 'core=' + $c }
    foreach ($c in $Plan.DirectPaths) { $lines += 'direct=' + $c }
    try {
        if ((Test-Path -LiteralPath $Path) -and (([IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8)) -join "`n") -ceq ($lines -join "`n")) { return }
        [IO.File]::WriteAllLines($Path, [string[]]$lines, (New-Object Text.UTF8Encoding($false)))
    } catch { }
}
# The plan in plan-good.txt, or $null (no file, unreadable, or no core program in it). Needs
# ExitLockWfp.Guard loaded.
function Read-GoodPlan([string]$Path = $GoodPlanFile) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    try {
        $p = New-Object ExitLockWfp.Plan
        foreach ($l in [IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8)) {
            $i = $l.IndexOf('=')
            if ($i -le 0) { continue }
            $k = $l.Substring(0, $i)
            $v = $l.Substring($i + 1)
            if ($k -eq 'tun') { $p.TunV4 = $v }
            elseif ($k -eq 'boot') { $p.Boot = ($v -eq '1') }
            elseif ($k -eq 'core') { $p.CorePaths.Add($v) }
            elseif ($k -eq 'direct') { $p.DirectPaths.Add($v) }
        }
        if ($p.CorePaths.Count -eq 0) { return $null }
        return $p
    } catch { return $null }
}

# The guard service (guard_service.cs): a Windows service, LocalSystem, that runs the watchdog's own
# task within seconds when the filters are gone outside a pause or the core has ended, not at the
# task's next minute. Compiled here with wfp.cs into guard-service.exe in the admin-only guard dir;
# guard-service.hash names the sources it was built from. It takes no request from other programs.
# killswitch_install.ps1 and the watchdog (step 3) set it up, off.ps1 and restore.ps1 remove it.
$GuardServiceName = 'ExitLockGuard'
# The SHA-256 of guard_service.cs and of the wfp.cs beside it, together ('' when either cannot be read).
function Get-GuardServiceSourceHash([string]$Source) {
    $wfp = Join-Path (Split-Path -Parent $Source) 'wfp.cs'
    try {
        $a = [string](Get-FileHash -LiteralPath $Source -Algorithm SHA256 -ErrorAction Stop).Hash
        $b = [string](Get-FileHash -LiteralPath $wfp -Algorithm SHA256 -ErrorAction Stop).Hash
        return ($a + $b).ToLowerInvariant()
    } catch { return '' }
}
# Compiles $Source with the wfp.cs beside it into $Exe (the compiler Add-Type uses, C# 5, as
# Build-WfpDll does). '' when the exe is there, else what went wrong (the first compiler errors).
function Build-GuardService([string]$Source, [string]$Exe) {
    $wfp = Join-Path (Split-Path -Parent $Source) 'wfp.cs'
    try {
        $opt = New-Object 'System.Collections.Generic.Dictionary[string,string]'
        $opt['CompilerVersion'] = 'v4.0'
        $cp = [Microsoft.CSharp.CSharpCodeProvider]::new($opt)
        $p = New-Object System.CodeDom.Compiler.CompilerParameters
        $p.GenerateExecutable = $true
        $p.GenerateInMemory = $false
        $p.IncludeDebugInformation = $false
        $p.OutputAssembly = $Exe
        $p.MainClass = 'ExitLockService.GuardService'
        $p.CompilerOptions = '/optimize+ /platform:anycpu'
        $p.TempFiles = New-Object System.CodeDom.Compiler.TempFileCollection((Split-Path -Parent $Exe), $false)
        foreach ($a in 'System.dll', 'System.Core.dll', 'System.ServiceProcess.dll') { [void]$p.ReferencedAssemblies.Add($a) }
        $r = $cp.CompileAssemblyFromFile($p, [string[]]@($Source, $wfp))
        if ($r.Errors.HasErrors) { return ((@($r.Errors | Where-Object { -not $_.IsWarning } | Select-Object -First 3 | ForEach-Object { [string]$_ })) -join '; ') }
        if (-not (Test-Path -LiteralPath $Exe)) { return 'no exe written' }
        return ''
    } catch {
        return [string]$_.Exception.Message
    }
}
# The guard service as this version has it, from guard_service.cs in $Dir: built again when its
# sources changed, registered when missing (LocalSystem, automatic start, started again by Windows
# when it ends), started when it does not run. Returns what it did ('' for nothing); throws when it
# could not. A build that failed is not tried again for the same sources within the hour.
function Install-GuardService([string]$Dir = 'C:\Program Files\ExitLock') {
    $source = Join-Path $Dir 'guard_service.cs'
    if (-not (Test-Path -LiteralPath $source)) { return '' }
    $exe = Join-Path $Dir 'guard-service.exe'
    $hashFile = Join-Path $Dir 'guard-service.hash'
    $failFile = Join-Path $Dir 'guard-service-failed.txt'
    $want = Get-GuardServiceSourceHash $source
    if (-not $want) { throw 'guard_service.cs or wfp.cs cannot be read' }
    $did = @()
    $have = ''
    try { $have = ([IO.File]::ReadAllText($hashFile)).Trim() } catch { }
    $svc = Get-Service -Name $GuardServiceName -ErrorAction SilentlyContinue
    if ($have -ne $want -or -not (Test-Path -LiteralPath $exe)) {
        $lastFail = ''
        try {
            $f = @([IO.File]::ReadAllLines($failFile))
            if ($f.Count -ge 2 -and $f[0] -eq $want -and ([datetime]::UtcNow - [datetime]::Parse($f[1], [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()).TotalMinutes -lt 60) {
                $lastFail = $(if ($f.Count -ge 3) { $f[2] } else { 'see guard-service-failed.txt' })
            }
        } catch { }
        if ($lastFail) { throw ('not built again: it failed less than an hour ago (' + $lastFail + ')') }
        $tmp = Join-Path $Dir ('guard-service.' + $PID + '.tmp.exe')
        $err = Build-GuardService $source $tmp
        if ($err) {
            Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
            try { [IO.File]::WriteAllLines($failFile, [string[]]@($want, [datetime]::UtcNow.ToString('o'), $err), (New-Object Text.UTF8Encoding($false))) } catch { }
            throw ('guard_service.cs did not compile: ' + $err)
        }
        Remove-Item -LiteralPath $failFile -Force -ErrorAction SilentlyContinue
        $wasRunning = $svc -and $svc.Status -ne 'Stopped'
        if ($wasRunning) {
            Stop-Service -Name $GuardServiceName -Force -ErrorAction SilentlyContinue
            try { $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20)) } catch { }
        }
        try {
            Move-Item -LiteralPath $tmp -Destination $exe -Force
        } catch {
            Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
            if ($wasRunning) { Start-Service -Name $GuardServiceName -ErrorAction SilentlyContinue }
            throw ('guard-service.exe not replaced: ' + $_.Exception.Message)
        }
        [IO.File]::WriteAllText($hashFile, $want, (New-Object Text.UTF8Encoding($false)))
        $did += 'built'
    }
    $bin = '"' + $exe + '"'
    $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\' + $GuardServiceName
    if ($svc) {
        # Set up otherwise (another program, an older version): removed and registered again.
        $reg = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
        if (-not $reg -or [string]$reg.ImagePath -ne $bin -or [string]$reg.ObjectName -ne 'LocalSystem' -or [int]$reg.Start -ne 2) {
            [void](Remove-GuardService)
            $svc = $null
            $did += 'removed (set up otherwise)'
        }
    }
    if (-not $svc) {
        New-Service -Name $GuardServiceName -BinaryPathName $bin -DisplayName 'ExitLock Guard' -StartupType Automatic `
            -Description 'ExitLock: runs the kill switch watchdog within seconds when its filters or the core are gone' | Out-Null
        $did += 'registered'
        & sc.exe failure $GuardServiceName reset= 86400 actions= restart/5000/restart/10000/restart/60000 | Out-Null
    }
    $svc = Get-Service -Name $GuardServiceName -ErrorAction Stop
    if ($svc.Status -ne 'Running') {
        Start-Service -Name $GuardServiceName -ErrorAction Stop
        try { $svc.WaitForStatus('Running', [TimeSpan]::FromSeconds(20)) } catch { throw ('the guard service did not start within 20 s (' + $svc.Status + ')') }
        $did += 'started'
    }
    if ($did.Count -eq 0) { return '' }
    return ('guard service ' + ($did -join ', '))
}
# Stops the guard service and removes its registration (its files stay; restore.ps1 removes them).
# $true when there was one.
function Remove-GuardService {
    $svc = Get-Service -Name $GuardServiceName -ErrorAction SilentlyContinue
    if (-not $svc) { return $false }
    if ($svc.Status -ne 'Stopped') {
        Stop-Service -Name $GuardServiceName -Force -ErrorAction SilentlyContinue
        try { $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20)) } catch { }
    }
    & sc.exe delete $GuardServiceName | Out-Null
    return $true
}
