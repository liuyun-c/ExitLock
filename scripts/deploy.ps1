#Requires -RunAsAdministrator
<#
.SYNOPSIS
  ExitLock one-shot deploy: preflight -> backup -> kill switch -> acceptance.

.DESCRIPTION
  Requires the built-in core installed and running with its TUN (core_install.ps1, which the
  setup wizard runs through setup_builtin.ps1).

  Run from the repo root (-Mode chain|direct|jump is the connection mode the user chose):
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\deploy.ps1 -Mode chain
#>
param(
    # The connection mode the user chose: chain (jump -> residential), direct
    # (residential only) or jump (jump only, no residential yet). Passed to
    # acceptance test 2; auto accepts any.
    [ValidateSet('auto', 'chain', 'direct', 'jump')][string]$Mode = 'auto',
    # The core to guard: the built-in one (core_install.ps1 installs it and records it in
    # core-host.txt). keep and builtin are the same since 0.16.0 (keep: what the tray passes).
    [ValidateSet('keep', 'builtin')][string]$Core = 'keep',
    # The signed-in user's AppData\Roaming (the tray passes it: an elevated run may see an
    # administrator's): Firefox profiles are found there.
    [string]$UserAppData = $env:APPDATA,
    # The signed-in user's SID (the tray passes it, for the same reason): that user keeps write
    # access to the program folder (harden_appdir.ps1). Default: the account running this.
    [string]$UserSid = '',
    # Turning protection back on from the tray: the acceptance (about a minute) is left out here,
    # and the tray runs it quietly once the filters are in.
    [switch]$SkipAcceptance,
    [string]$BackupDir = (Join-Path $env:USERPROFILE ('exitlock-backup\deploy-' + (Get-Date -Format 'yyyyMMdd-HHmmss')))
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$log = Join-Path $BackupDir 'deploy.log'
New-Item -ItemType Directory -Path $BackupDir -Force | Out-Null

# The built-in core's TUN adapter (core-host.txt, read by corehost.ps1): ExitLock unless it names another.
function Get-TunName {
    if ($script:coreHost -and $script:coreHost.tun) { return [string]$script:coreHost.tun }
    return 'ExitLock'
}
function Log($m) {
    $line = '[' + (Get-Date -Format 'HH:mm:ss') + '] ' + $m
    $line | Out-File $log -Append -Encoding utf8
    Write-Host $line
}
function Fail($m) {
    Log ('FAIL: ' + $m)
    exit 1
}
# A network adapter's status by its name ('' when there is none, or it is disabled). .NET
# answers in a few ms; the first Get-NetAdapter in a process takes most of a second.
function Get-NicStatus([string]$Name) {
    foreach ($n in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if ($n.Name -eq $Name) { return [string]$n.OperationalStatus }
    }
    return ''
}
# An ExitLock scheduled task. Through COM this takes a few ms; Get-ScheduledTask (the
# fallback) most of a second.
function Test-GuardTask {
    try {
        $s = New-Object -ComObject Schedule.Service
        $s.Connect()
        foreach ($t in $s.GetFolder('\').GetTasks(1)) { if ($t.Name -match '^ExitLock') { return $true } }
        return $false
    } catch {
        return [bool](Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -match '^ExitLock' })
    }
}
# One 204 request in the background; Wait-Curl gives the HTTP code. Through the proxy chain it
# takes 2 s or more, so other steps run meanwhile.
function Start-Curl([string]$Via, [int]$MaxTime) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $env:SystemRoot 'System32\curl.exe'
    $psi.Arguments = $Via + ' -s -o NUL -w %{http_code} --max-time ' + $MaxTime + ' https://www.google.com/generate_204'
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.CreateNoWindow = $true
    return [Diagnostics.Process]::Start($psi)
}
function Wait-Curl($P) {
    $out = $P.StandardOutput.ReadToEnd()
    $P.WaitForExit()
    return $out.Trim()
}
# Each turn-on makes a deploy-<time> backup. Of the folder names in $Names, the deploy backups to delete, oldest first: all but the
# newest $Newest and those in $Keep (the first backup, the state before ExitLock, which
# backup-path.txt names for restore.ps1; and this run's). Other folders are never touched.
function Select-PrunedBackups([string[]]$Names, [string[]]$Keep, [int]$Newest = 3) {
    $all = @($Names | Where-Object { $_ -match '^deploy-\d{8}-\d{6}$' } | Sort-Object)
    $drop = @()
    for ($i = 0; $i -lt $all.Count - $Newest; $i++) {
        if ($Keep -notcontains $all[$i]) { $drop += $all[$i] }
    }
    return $drop
}
Log 'ExitLock deploy start'
Log ('repo=' + $root)
Log ('backup=' + $BackupDir)

# 0. An install from when this program was called ClashGuard: taken over first (its tasks, folders
#    and core under the new names; the filters stay in place). Nothing to do returns at once.
$migrate = Join-Path $root 'migrate_legacy.ps1'
if (Test-Path -LiteralPath $migrate) {
    $global:LASTEXITCODE = 0
    & $migrate -LogFile $log
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { Fail 'taking over the ClashGuard install failed (see the lines above); run this again' }
}

# 0a. The built-in core, as core_install.ps1 recorded it in core-host.txt. An install of 0.15.0 or
#     earlier that guarded Clash Verge's core or another client's has none: ExitLock moves it to
#     the built-in core first (Move to the built-in core: setup_builtin.ps1 -Move).
. (Join-Path $root 'corehost.ps1')
$coreHost = Read-CoreHost
if (-not $coreHost -or $coreHost.kind -ne 'builtin') { Fail 'the built-in core is not installed (core_install.ps1): open ExitLock and move to the built-in core, or run the setup wizard' }
Log ('core: ExitLock built-in, port ' + $coreHost.port)

# ExitLock's own core stopped (Turn off and stop the built-in core): started again with protection.
if ($coreHost.task -and -not (Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue)) {
    if (-not (Get-ScheduledTask -TaskName $coreHost.task -ErrorAction SilentlyContinue)) {
        # 0.12.0's off.ps1 removed the core's task with the watchdog's: core_install.ps1 -Restart
        # registers it again and starts the core.
        Log ('the core task ' + $coreHost.task + ' is missing; registering it again')
        $global:LASTEXITCODE = 0
        & (Join-Path $root 'core_install.ps1') -Restart
    } else {
        Log ('starting the core (task ' + $coreHost.task + ')')
        Start-ScheduledTask -TaskName $coreHost.task
        for ($i = 0; $i -lt 60 -and (Get-NicStatus (Get-TunName)) -ne 'Up'; $i++) { Start-Sleep -Milliseconds 500 }
    }
}

# Clash Verge's core beside ExitLock's own (Clash Verge opened while protection was off, or its
# service started it at boot): it holds the TUN address and the proxy port, so until it goes the
# traffic and the checks below and after this (the acceptance) may go through it. Stopped now, as
# the watchdog would within a minute, and ExitLock's core started again, as it does not take the
# address or the port once they are free. The watchdog's mutex keeps the two from doing it at once.
if ($coreHost.task -and (Get-Command Test-VergeCore -ErrorAction SilentlyContinue) -and (Test-VergeCore)) {
    $mutex = $null
    $owned = $false
    try {
        $sec = New-Object System.Security.AccessControl.MutexSecurity
        foreach ($sid in 'S-1-5-18', 'S-1-5-32-544') {
            $sec.AddAccessRule((New-Object System.Security.AccessControl.MutexAccessRule(
                (New-Object System.Security.Principal.SecurityIdentifier $sid), 'FullControl', 'Allow')))
        }
        $made = $false
        $mutex = New-Object System.Threading.Mutex($false, 'Global\ExitLockCoreStart', [ref]$made, $sec)
        try { $owned = $mutex.WaitOne(30000) } catch [Threading.AbandonedMutexException] { $owned = $true }
    } catch { $owned = $false }
    try {
        if (Test-VergeCore) {
            Log 'Clash Verge core runs beside the ExitLock core, holding its TUN address and proxy port; stopping it'
            foreach ($l in (Stop-VergeService)) { Log ('  ' + $l) }
            try { Stop-ScheduledTask -TaskName $coreHost.task -ErrorAction SilentlyContinue } catch { }
            Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            for ($i = 0; $i -lt 20 -and (Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 250 }
            Start-ScheduledTask -TaskName $coreHost.task
            for ($i = 0; $i -lt 60 -and (Get-NicStatus ([string]$coreHost.tun)) -ne 'Up'; $i++) { Start-Sleep -Milliseconds 500 }
            Log ('  ExitLock core started again: ' + $(if ((Get-NicStatus ([string]$coreHost.tun)) -eq 'Up') { 'TUN up' } else { 'no TUN yet' }))
        }
    } finally {
        if ($mutex) { if ($owned) { $mutex.ReleaseMutex() }; $mutex.Dispose() }
    }
}

# 1a. The preflight's 204 through the TUN runs in the background during the folder check, the
#     preflight and the backup; its result is needed only after them (1b).
$egress = Start-Curl '--noproxy "*"' 20

# 0a. The program folder: this script and the kill switch's scripts (copied from here to run as
#     SYSTEM) come from it, so only administrators, SYSTEM and the user may change it. Leaves
#     anything but an ExitLock release folder alone (the repo itself, for one).
$harden = Join-Path $root 'harden_appdir.ps1'
if (Test-Path -LiteralPath $harden) {
    & $harden -Dir (Split-Path -Parent $root) -UserSid $UserSid -LogFile $log
    $hc = $LASTEXITCODE
    if ($hc -eq 1) { Log 'WARN: program folder permissions not changed (see the lines above); protection continues' }
    elseif ($hc -eq 2) { Log 'program folder left as it is (not an ExitLock release folder)' }
} else {
    Log 'WARN: harden_appdir.ps1 missing; program folder permissions not checked'
}
# A script that ends without exit leaves $LASTEXITCODE as the last program it ran set it: zero it
# before each script checked below, or this 2 (folder left as it is) reads as their failure.
$global:LASTEXITCODE = 0

# 1. preflight
if ((Get-NicStatus (Get-TunName)) -ne 'Up') { Fail ((Get-TunName) + ' TUN not Up: the built-in core has no virtual adapter. Restart the core in ExitLock, then rerun.') }
if (-not (Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue)) { Fail 'the built-in core is not running.' }
$mixedPort = 7897
if ($coreHost.port) { $mixedPort = $coreHost.port }
$listen = Get-NetTCPConnection -LocalPort $mixedPort -State Listen -ErrorAction SilentlyContinue
if (-not $listen) { Fail ('proxy port ' + $mixedPort + ' not listening.') }
Log 'preflight OK'

# 2. backup
$backup = Join-Path $root 'create_exitlock_backup.ps1'
if (Test-Path -LiteralPath $backup) {
    Log 'running backup'
    $global:LASTEXITCODE = 0
    & $backup -BackupRoot $BackupDir
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { Fail 'backup failed' }
    Log 'backup done'
    # Remember the FIRST backup (the real pre-change state) for restore.ps1.
    # Never overwrite it: a re-deploy backs up an already-guarded machine.
    $guardDir = 'C:\Program Files\ExitLock'
    $pointer = Join-Path $guardDir 'backup-path.txt'
    New-Item -ItemType Directory -Path $guardDir -Force | Out-Null
    if (-not (Test-Path -LiteralPath $pointer)) {
        Set-Content -LiteralPath $pointer -Value $BackupDir -Encoding UTF8
        Log ('restore backup recorded: ' + $pointer)
    } else {
        Log ('restore backup kept: ' + (Get-Content -LiteralPath $pointer -Raw).Trim())
    }
    # Older backups go (Select-PrunedBackups): the first and the newest 3 stay.
    try {
        $first = ''
        if (Test-Path -LiteralPath $pointer) { $first = [string](Get-Content -LiteralPath $pointer -Raw -Encoding UTF8) }
        $parent = Split-Path -Parent $BackupDir
        $names = @(Get-ChildItem -LiteralPath $parent -Directory -ErrorAction Stop | ForEach-Object { $_.Name })
        $keep = @((Split-Path -Leaf $BackupDir), $(if ($first.Trim()) { Split-Path -Leaf $first.Trim() } else { '' }))
        foreach ($n in @(Select-PrunedBackups $names $keep 3)) {
            Remove-Item -LiteralPath (Join-Path $parent $n) -Recurse -Force -ErrorAction Stop
            Log ('old backup removed: ' + $n)
        }
    } catch { Log ('WARN: old backups not pruned: ' + $_) }
} else {
    Log 'WARN: create_exitlock_backup.ps1 missing; skipping backup'
}

# 1b. The 204 through the TUN started above: it must pass before the steps below change anything.
if ($egress) {
    $code = Wait-Curl $egress
    # A core that has just started (switched to, or restarted) can fail its first request: up to
    # three more tries, 3 s apart, before this counts as a failure.
    for ($try = 1; $try -le 3 -and $code -notmatch '^(204|200)$'; $try++) {
        Log ('TUN egress test gave ' + $code + '; trying again (' + $try + '/3)')
        Start-Sleep -Seconds 3
        $code = Wait-Curl (Start-Curl '--noproxy "*"' 15)
    }
    if ($code -notmatch '^(204|200)$') { Fail "TUN egress test failed $code" }
    Log ('preflight: TUN egress ' + $code)
}

# 2b. Browser WebRTC: Chrome and Edge never send UDP outside the proxy, Firefox uses relay
#     servers only (the backup above already recorded the previous policies). Takes effect
#     after each browser restarts.
$browsers = Join-Path $root 'browsers.ps1'
if (Test-Path -LiteralPath $browsers) {
    . $browsers
    foreach ($line in (Set-BrowserWebRtc $UserAppData)) { Log $line }
    # The browser lock (browser_proxy.ps1), when it is on: put back, for the port the core uses now
    # (turn off and quit lifted it, and keeps its record for this).
    $lock = Read-BrowserProxyLock
    if ($lock) {
        $lockPort = if ($coreHost.port) { [int]$coreHost.port } else { 7897 }
        if ([int]$lock.port -ne $lockPort) { Write-BrowserProxyLock $lockPort $lock.before }
        foreach ($line in (Set-BrowserProxy $lockPort)) { Log ('browser lock: ' + $line) }
        Copy-Item -LiteralPath $browsers -Destination 'C:\Program Files\ExitLock\browsers.ps1' -Force
    }
} else {
    Log 'WARN: browsers.ps1 missing; browser WebRTC settings not changed'
}

# 3. kill switch
$install = Join-Path $root 'killswitch_install.ps1'
if (-not (Test-Path -LiteralPath $install)) { Fail 'killswitch_install.ps1 missing' }
Log 'running kill switch install'
# The 204 through the TUN is done (above): not again there.
$global:LASTEXITCODE = 0
& $install -EgressChecked -MixedPort $mixedPort -UserSid $UserSid
if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
    Fail 'kill switch install failed; see C:\Program Files\ExitLock\killswitch-install.log'
}
Log 'kill switch installed'

# 3b. Desktop shortcut "ExitLock <restore network>" that runs off.ps1 as admin.
#     Explorer starts it, so it works even if the tray app is gone or boxed in by
#     antivirus. The name is built from char codes: this file is not UTF-8 BOM.
#     WScript.Shell saves through the system's non-Unicode code page, which may have no Chinese
#     characters (it then saves "ExitLock ????.lnk" and fails). So it saves under an ASCII
#     path in the guard dir, and a copy (which takes the Desktop's permissions) gets the name.
try {
    $desk = [Environment]::GetFolderPath('Desktop')
    $lnk = Join-Path $desk ('ExitLock ' + (-join [char[]](0x6062, 0x590D, 0x7F51, 0x7EDC)) + '.lnk')
    $tmp = 'C:\Program Files\ExitLock\restore-network.tmp.lnk'
    $ws = New-Object -ComObject WScript.Shell
    $sc = $ws.CreateShortcut($tmp)
    $sc.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $sc.Arguments = '-NoProfile -ExecutionPolicy Bypass -NoExit -File "C:\Program Files\ExitLock\off.ps1"'
    $sc.WorkingDirectory = 'C:\Program Files\ExitLock'
    $sc.Description = 'ExitLock: turn the kill switch off and restore the network'
    $sc.Save()
    # Byte 0x15 bit 0x20 = SLDF_RUNAS_USER (Run as administrator).
    $bytes = [IO.File]::ReadAllBytes($tmp)
    $bytes[0x15] = $bytes[0x15] -bor 0x20
    [IO.File]::WriteAllBytes($lnk, $bytes)
    Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    Log ('emergency shortcut: ' + $lnk)
} catch {
    Log ('WARN: emergency shortcut not created: ' + $_)
}

# 4. acceptance
$acceptance = Join-Path $root 'acceptance.ps1'
$acc = 0
if ($SkipAcceptance) {
    Log 'acceptance: left to ExitLock, which runs it in the background now'
} elseif (Test-Path -LiteralPath $acceptance) {
    Log 'running acceptance 1-8, 12'
    $global:LASTEXITCODE = 0
    & $acceptance -Mode $Mode
    $acc = $LASTEXITCODE
    Log ('acceptance exit=' + $acc + ' (0=all pass; 1=some fail; skipped 9, 10 and 13 are not failures; see acceptance.log)')
} else {
    Log 'WARN: acceptance.ps1 missing'
}

Log 'ExitLock deploy done'
Log 'off:    C:\Program Files\ExitLock\off.ps1'
Log 'restore:C:\Program Files\ExitLock\restore.ps1'
if ($acc -ne 0) { exit $acc }
exit 0
