#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Back to the state before ExitLock: the browsers' proxy (the browser lock), location and QUIC
  settings, Windows' time zone settings, the watchdog and its tasks, the WFP filters, the helper
  scripts and the built-in core (its profile stays in
  C:\ProgramData\ExitLock\core). Clash Verge's start at login and its service come back as they were
  if installing the built-in core turned them off (core_install.ps1).
#>
param(
    [string]$BackupRoot = (Join-Path $env:USERPROFILE 'exitlock-backup\latest'),
    # The signed-in user's AppData\Roaming, for Firefox's profiles (optional: see the location step).
    [string]$UserAppData = '',
    # The release's scripts folder (the app passes it): its wfp.cs removes the WFP filters when the
    # guard dir has neither wfp.cs nor its DLL any more.
    [string]$ScriptsDir = ''
)
$ErrorActionPreference = 'Stop'
$log = 'C:\Program Files\ExitLock\restore.log'
# The built-in core (core-host.txt, read by corehost.ps1 next to this script); its defaults when the
# file is gone.
$coreHost = $null
$hostScript = Join-Path $PSScriptRoot 'corehost.ps1'
if (Test-Path -LiteralPath $hostScript) { . $hostScript; $coreHost = Read-CoreHost; if (-not $coreHost) { $coreHost = New-BuiltinHost } }
function Log($m) {
    $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    "$ts $m" | Out-File $log -Append -Encoding utf8
    Write-Host $m
}
function Fail($m) {
    Log "FAIL: $m"
    exit 1
}
# Default 'latest' does not exist after deploy.ps1; use the first backup that
# deploy.ps1 recorded (the real pre-change state).
if (-not $PSBoundParameters.ContainsKey('BackupRoot') -and -not (Test-Path -LiteralPath $BackupRoot)) {
    $pointer = 'C:\Program Files\ExitLock\backup-path.txt'
    if (Test-Path -LiteralPath $pointer) {
        $p = (Get-Content -LiteralPath $pointer -Raw -Encoding UTF8).Trim()
        if ($p -and (Test-Path -LiteralPath $p)) { $BackupRoot = $p }
    }
}

New-Item -ItemType Directory -Path (Split-Path $log) -Force | Out-Null
Log 'restore start'
$backupRoot = $BackupRoot
$guardDir = 'C:\Program Files\ExitLock'
$origFile = Join-Path $guardDir 'firewall-original.json'
$allowFile = Join-Path $guardDir 'firewall-allow-original.json'

# 0a. The browser lock (browser_proxy.ps1): the browsers' proxy settings from before it go back
#     (browser-proxy.json records them), so they are online directly once the core is gone. Before
#     the location step, which may remove the guard dir's copy of browsers.ps1. Only warnings here.
$lockFile = Join-Path $guardDir 'browser-proxy.json'
if (Test-Path -LiteralPath $lockFile) {
    try {
        $lockLib = ''
        foreach ($c in @((Join-Path $PSScriptRoot 'browsers.ps1'), (Join-Path $guardDir 'browsers.ps1'), $(if ($ScriptsDir) { Join-Path $ScriptsDir 'browsers.ps1' } else { '' }))) {
            if ($c -and (Test-Path -LiteralPath $c)) { $lockLib = $c; break }
        }
        if (-not $lockLib) { throw 'browsers.ps1 missing' }
        . $lockLib
        $lockRec = Read-BrowserProxyLock $lockFile
        if (-not $lockRec) { throw 'browser-proxy.json unreadable' }
        foreach ($line in (Restore-BrowserProxy $lockRec.before)) { Log ('browser lock: ' + $line) }
        Remove-Item -LiteralPath $lockFile -Force
        Log 'browser lock off; browser-proxy.json removed'
    } catch {
        Log ('WARN: browser lock not taken off, browser-proxy.json kept: ' + $_.Exception.Message)
    }
}

# 0a. Language (language_fix.ps1, the tray's English-first button): each browser's ForcedLanguages
#     policy goes back to the one recorded before it, and ExitLock's Firefox language block comes out.
#     Before the location step, which may remove the guard dir's copy of browsers.ps1. Only warnings.
$langFile = Join-Path $guardDir 'language-before.json'
if (Test-Path -LiteralPath $langFile) {
    $langLib = Join-Path $PSScriptRoot 'browsers.ps1'
    $langOk = $false
    if (Test-Path -LiteralPath $langLib) {
        try {
            . $langLib
            $langDirs = @($UserAppData)
            if (Get-Command Get-SignedInUser -ErrorAction SilentlyContinue) {
                $u = Get-SignedInUser
                if ($u -and $u.AppData) { $langDirs += [string]$u.AppData }
            }
            if ($env:APPDATA) { $langDirs += $env:APPDATA }
            $langOk = Restore-LanguageBefore $langFile $langDirs { param($m) Log $m }
        } catch { Log ('WARN: language settings not put back: ' + $_.Exception.Message) }
    } else {
        Log 'WARN: language settings not put back: browsers.ps1 missing next to this script'
    }
    if ($langOk) {
        Remove-Item -LiteralPath $langFile -Force -ErrorAction SilentlyContinue
        # the location step below removes the copy of browsers.ps1 when it has a record; else it goes here
        if (-not (Test-Path -LiteralPath (Join-Path $guardDir 'location-before.json'))) { Remove-Item -LiteralPath (Join-Path $guardDir 'browsers.ps1') -Force -ErrorAction SilentlyContinue }
        Log 'language settings from before put back; language-before.json removed'
    } else {
        Log 'WARN: language-before.json kept, so a later restore can try again'
    }
}

# 0. Location (location_off.ps1, the tray's turn-location-off button): the browsers go back to the
#    settings recorded before it, Chrome's, Edge's and Brave's policy and Firefox's user.js. A record
#    from before Brave was handled has no brave field: Brave's policy is then left as it is. Windows' own
#    location switch stays as it is (the user turns it back on in Settings > Privacy > Location).
#    Only warnings here: the network comes first. The record goes once everything is back.
$locFile = Join-Path $guardDir 'location-before.json'
if (Test-Path -LiteralPath $locFile) {
    $locOk = $true
    $locBefore = $null
    try { $locBefore = [IO.File]::ReadAllText($locFile) | ConvertFrom-Json } catch { $locOk = $false; Log ('WARN: location-before.json unreadable: ' + $_.Exception.Message) }
    if ($locBefore) {
        $locBrowsers = @(
            @{ Key = 'HKLM:\SOFTWARE\Policies\Google\Chrome'; Browser = 'Chrome'; Value = $locBefore.chrome },
            @{ Key = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge'; Browser = 'Edge'; Value = $locBefore.edge })
        if ($locBefore.PSObject.Properties['brave']) {
            $locBrowsers += @{ Key = 'HKLM:\SOFTWARE\Policies\BraveSoftware\Brave'; Browser = 'Brave'; Value = $locBefore.brave }
        }
        foreach ($b in $locBrowsers) {
            try {
                if ($null -eq $b.Value) {
                    if ((Test-Path -LiteralPath $b.Key) -and $null -ne (Get-Item -LiteralPath $b.Key).GetValue('DefaultGeolocationSetting', $null)) {
                        Remove-ItemProperty -Path $b.Key -Name 'DefaultGeolocationSetting'
                    }
                    Log ($b.Browser + ' policy DefaultGeolocationSetting removed (it was not set before)')
                } else {
                    if (-not (Test-Path -LiteralPath $b.Key)) { New-Item -Path $b.Key -Force | Out-Null }
                    Set-ItemProperty -Path $b.Key -Name 'DefaultGeolocationSetting' -Value ([int]$b.Value) -Type DWord
                    Log ($b.Browser + ' policy DefaultGeolocationSetting=' + [int]$b.Value + ' again')
                }
            } catch { $locOk = $false; Log ('WARN: ' + $b.Browser + ' policy DefaultGeolocationSetting not put back: ' + $_.Exception.Message) }
        }
        # Firefox: the user whose profiles location_off.ps1 changed (recorded), and the signed-in
        # user's (this may run with an administrator's credentials).
        $locLib = Join-Path $PSScriptRoot 'browsers.ps1'
        if (Test-Path -LiteralPath $locLib) {
            try {
                . $locLib
                $locDirs = @()
                foreach ($a in @([string]$locBefore.appData, $UserAppData)) { if ($a) { $locDirs += $a } }
                if (Get-Command Get-SignedInUser -ErrorAction SilentlyContinue) {
                    $u = Get-SignedInUser
                    if ($u -and $u.AppData) { $locDirs += [string]$u.AppData }
                }
                if ($env:APPDATA) { $locDirs += $env:APPDATA }
                $locSeen = @{}
                foreach ($a in $locDirs) {
                    if ($locSeen.ContainsKey($a.ToLowerInvariant())) { continue }
                    $locSeen[$a.ToLowerInvariant()] = $true
                    foreach ($dir in @(Get-FirefoxProfiles $a)) {
                        try {
                            if (-not (Get-FirefoxJsWithoutGeo (Join-Path $dir 'user.js')).Found) { continue }
                            Remove-FirefoxGeoOff $dir
                            Log ('Firefox profile ' + (Split-Path -Leaf $dir) + ': ExitLock location block removed from user.js')
                        } catch { $locOk = $false; Log ('WARN: Firefox profile ' + (Split-Path -Leaf $dir) + ': ' + $_.Exception.Message) }
                    }
                }
            } catch { $locOk = $false; Log ('WARN: Firefox location settings not put back: ' + $_.Exception.Message) }
        } else {
            $locOk = $false
            Log ('WARN: Firefox location settings not put back: browsers.ps1 missing next to this script')
        }
    }
    Log 'Windows location access left as it is (Settings > Privacy > Location turns it back on)'
    if ($locOk) {
        Remove-Item -LiteralPath $locFile -Force -ErrorAction SilentlyContinue
        $locCopy = Join-Path $guardDir 'browsers.ps1'
        # kept while the language record is (a later restore needs its functions)
        if ((Test-Path -LiteralPath $locCopy) -and -not (Test-Path -LiteralPath $langFile)) { Remove-Item -LiteralPath $locCopy -Force -ErrorAction SilentlyContinue }
        Log 'location settings from before put back; location-before.json removed'
    } else {
        Log 'WARN: location-before.json kept, so a later restore can try again'
    }
}

# 0c. Time zone (timezone_fix.ps1: the tray's time zone button, and its one-click finish after an
#     update): Windows' "Set time zone automatically" goes back to what it was (tzautoupdate's
#     Start), and the zone too, but only while it is still the Taipei time ExitLock set: a zone the
#     user picked since then stays. Only warnings here, as for the location above. The record goes
#     once both are back.
$tzFile = Join-Path $guardDir 'timezone-before.json'
if (Test-Path -LiteralPath $tzFile) {
    $tzOk = $true
    $tzBefore = $null
    try { $tzBefore = [IO.File]::ReadAllText($tzFile) | ConvertFrom-Json } catch { $tzOk = $false; Log ('WARN: timezone-before.json unreadable: ' + $_.Exception.Message) }
    if ($tzBefore) {
        $tzKey = 'HKLM:\SYSTEM\CurrentControlSet\Services\tzautoupdate'
        try {
            if ($null -ne $tzBefore.autoStart -and (Test-Path -LiteralPath $tzKey)) {
                Set-ItemProperty -Path $tzKey -Name 'Start' -Value ([int]$tzBefore.autoStart) -Type DWord
                Log ('set time zone automatically as before (tzautoupdate Start=' + [int]$tzBefore.autoStart + ')')
            }
        } catch { $tzOk = $false; Log ('WARN: set time zone automatically not put back: ' + $_.Exception.Message) }
        try {
            $tzutil = Join-Path $env:SystemRoot 'System32\tzutil.exe'
            $tzNow = ([string]((& $tzutil /g) -join '')).Trim()
            $tzWas = [string]$tzBefore.zone
            if ($tzWas -and $tzNow -eq 'Taipei Standard Time' -and $tzWas -ne $tzNow) {
                & $tzutil /s $tzWas
                if ($LASTEXITCODE -ne 0) { throw ('tzutil /s exit ' + $LASTEXITCODE) }
                Log ('time zone ' + $tzWas + ' again')
            } else {
                Log ('time zone left as it is: ' + $tzNow)
            }
        } catch { $tzOk = $false; Log ('WARN: time zone not put back: ' + $_.Exception.Message) }
    }
    if ($tzOk) {
        Remove-Item -LiteralPath $tzFile -Force -ErrorAction SilentlyContinue
        Log 'time zone settings from before put back; timezone-before.json removed'
    } else {
        Log 'WARN: timezone-before.json kept, so a later restore can try again'
    }
}

# 0b. QuicAllowed (Chrome, Edge and Brave; ExitLock sets 0 so pages do not wait for QUIC, whose UDP the
#     profile rejects, before they use TCP). Unlike the WebRTC policies (step 8 keeps them: they
#     guard against a leak of the real IP), QUIC off is only for speed under ExitLock's rules, so
#     the browsers go back to what they had before ExitLock. The first backup's state.json records
#     that (quicAllowed: the value, or null when it was not set). location-before.json says nothing
#     about QUIC. A backup made before that record existed says nothing either: then the value is
#     removed only when it is ExitLock's 0. A 0 the user had set before looks the same, but that is
#     rare, and leaving ExitLock's 0 behind on every such restore would be the worse error.
#     A record from before Brave was handled has no brave field: Brave then counts as a backup
#     without the record. Only warnings here, as for the location above.
$quicBefore = $null
$quicStateFile = Join-Path $backupRoot 'state.json'
if (Test-Path -LiteralPath $quicStateFile) {
    try {
        $quicState = [IO.File]::ReadAllText($quicStateFile) | ConvertFrom-Json
        if ($quicState.PSObject.Properties['quicAllowed']) { $quicBefore = $quicState.quicAllowed }
    } catch { Log ('WARN: state.json unreadable (QuicAllowed is removed only when it is 0): ' + $_.Exception.Message) }
}
foreach ($q in @(
        @{ Key = 'HKLM:\SOFTWARE\Policies\Google\Chrome'; Browser = 'Chrome'; Field = 'chrome' },
        @{ Key = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge'; Browser = 'Edge'; Field = 'edge' },
        @{ Key = 'HKLM:\SOFTWARE\Policies\BraveSoftware\Brave'; Browser = 'Brave'; Field = 'brave' })) {
    try {
        $now = $null
        if (Test-Path -LiteralPath $q.Key) { $now = (Get-Item -LiteralPath $q.Key).GetValue('QuicAllowed', $null) }
        if ($null -ne $quicBefore -and $quicBefore.PSObject.Properties[$q.Field]) {
            $was = $quicBefore.($q.Field)
            if ($null -ne $was) {
                if ($null -eq $now -or [int]$now -ne [int]$was) {
                    if (-not (Test-Path -LiteralPath $q.Key)) { New-Item -Path $q.Key -Force | Out-Null }
                    Set-ItemProperty -Path $q.Key -Name 'QuicAllowed' -Value ([int]$was) -Type DWord
                }
                Log ($q.Browser + ' policy QuicAllowed=' + [int]$was + ' as before')
            } elseif ($null -ne $now) {
                Remove-ItemProperty -Path $q.Key -Name 'QuicAllowed'
                Log ($q.Browser + ' policy QuicAllowed removed (it was not set before)')
            }
        } elseif ($null -ne $now -and [string]$now -eq '0') {
            Remove-ItemProperty -Path $q.Key -Name 'QuicAllowed'
            Log ($q.Browser + ' policy QuicAllowed=0 removed (the backup has no record from before; 0 is what ExitLock sets)')
        }
    } catch { Log ('WARN: ' + $q.Browser + ' policy QuicAllowed not put back: ' + $_.Exception.Message) }
}

# 1. Stand down the watchdog (flag + process + tasks), but keep the allow rules
#    until the firewall profiles are restored and egress is verified.
New-Item -ItemType File -Path (Join-Path $guardDir 'off.flag') -Force | Out-Null
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -match 'ExitLock\\watchdog\.ps1' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -match '^ExitLock' } | ForEach-Object {
    Stop-ScheduledTask -TaskName $_.TaskName -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $_.TaskName -Confirm:$false -ErrorAction SilentlyContinue
}
$guardSvc = Get-Service -Name 'ExitLockGuard' -ErrorAction SilentlyContinue
if ($guardSvc) {
    Stop-Service -Name 'ExitLockGuard' -Force -ErrorAction SilentlyContinue
    try { $guardSvc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20)) } catch { }
    & sc.exe delete ExitLockGuard | Out-Null
    Log 'guard service stopped and removed'
}
Log 'watchdog stopped'

# 2. Stop the built-in core (its task went above).
if ($coreHost -and $coreHost.coreproc) { Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue }

# 3. Remove the WFP kill switch (ExitLock 0.5 and later), with the first of: wfp.cs in the
#    admin-only guard dir (this script runs elevated), next to this script, its DLL in the guard
#    dir (wfp-<hash>.dll), or the release's scripts\wfp.cs. With none of them, the filters could
#    still be in place: nothing more is removed (off.ps1 and the rest stay to rescue the network),
#    unless this is a kill switch of 0.4 or earlier, which never had any.
$wfpSrc = ''
foreach ($c in @((Join-Path $guardDir 'wfp.cs'), (Join-Path $PSScriptRoot 'wfp.cs'),
                 [string](@(Get-ChildItem -LiteralPath $guardDir -Filter 'wfp-*.dll' -ErrorAction SilentlyContinue | Where-Object { $_.Name -notmatch '\.tmp\.dll$' } |
                     Sort-Object LastWriteTime -Descending | ForEach-Object { $_.FullName }) | Select-Object -First 1),
                 $(if ($ScriptsDir) { Join-Path $ScriptsDir 'wfp.cs' } else { '' }))) {
    if ($c -and (Test-Path -LiteralPath $c)) { $wfpSrc = $c; break }
}
if ($wfpSrc) {
    try {
        if (-not ('ExitLockWfp.Guard' -as [type])) {
            if ($wfpSrc -like '*.dll') { [void][Reflection.Assembly]::LoadFrom($wfpSrc) } else { Add-Type -Path $wfpSrc }
        }
        Log ('WFP code from ' + $wfpSrc)
        $n = [ExitLockWfp.Guard]::Remove()
        $ws = [ExitLockWfp.Guard]::Read()
        Log ('WFP filters removed: ' + $n + '; now ' + $ws)
        # The watchdog turned the engine's drop event collection on (for 记录): back off.
        $neOn = Join-Path $guardDir 'netevents-on.txt'
        if (Test-Path -LiteralPath $neOn) {
            try { [ExitLockWfp.Guard]::SetNetEvents($false); Remove-Item -LiteralPath $neOn -Force; Log 'WFP drop event collection turned off again' }
            catch { Log ('WFP drop event collection left on: ' + $_.Exception.Message) }
        }
    } catch { Fail ('could not remove the WFP filters: ' + $_) }
    if (-not $ws.Known -or $ws.SubLayer -or $ws.Filters -gt 0 -or $ws.BootFilters -gt 0) { Fail ('WFP filters still present: ' + $ws) }
} elseif ((Test-Path -LiteralPath $origFile) -or (Test-Path -LiteralPath $allowFile) -or (@(Get-NetFirewallRule -Group 'ClashGuard' -ErrorAction SilentlyContinue).Count -gt 0)) {
    Log 'no wfp.cs: the old Windows Firewall kill switch (0.4 and earlier) has no WFP filters'
} else {
    Fail ('wfp.cs not found (guard dir, wfp-*.dll, ' + $(if ($ScriptsDir) { $ScriptsDir } else { 'no release scripts folder given' }) +
        '): the WFP filters could not be removed, so the helper scripts stay. Run restore.ps1 from the release''s scripts folder, or off.ps1')
}

# 4. The helpers and the choice of core go; ExitLock's core program too (its profile stays).
foreach ($f in 'off.ps1', 'watchdog.ps1', 'install.ps1', 'wfp.cs', 'direct-apps.txt', 'pause-until.txt', 'core-host.txt', 'corehost.ps1', 'core_start.ps1', 'core-hash-bad.txt', 'quick.ps1', 'quick-result.txt', 'quick-count.txt', 'plan-good.txt', 'verge-seen.txt', 'verge-uninstalled.txt', 'verge-core-conflict.txt', 'core-crash.txt', 'core-crashing.txt', 'guard_service.cs', 'guard-service.exe', 'guard-service.hash', 'guard-service-failed.txt') {
    $p = Join-Path $guardDir $f
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue }
}
Get-ChildItem -LiteralPath $guardDir -Filter 'wfp-*.dll' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
Log 'helpers and core-host.txt removed'
# Clash Verge, if installing the built-in core turned off its service's start at boot and its start
# at login (core_install.ps1): both come back as they were, and it starts again now (through
# Explorer: as the signed-in user, not elevated), as before ExitLock.
$svcBack = $false
if (Get-Command Restore-VergeServiceStart -ErrorAction SilentlyContinue) { $m = Restore-VergeServiceStart; if ($m) { Log $m; $svcBack = $m -notmatch '^WARN' } }
$hadAutostart = $false
if (Get-Command Restore-VergeAutostart -ErrorAction SilentlyContinue) {
    $hadAutostart = Test-Path -LiteralPath $VergeAutostartFile
    $u = Get-SignedInUser
    $sid = if ($u) { $u.Sid } else { '' }
    $ad = if ($u -and $u.AppData) { $u.AppData } else { $env:APPDATA }
    foreach ($l in (Restore-VergeAutostart $sid $ad)) { Log $l }
}
$svc = if ($svcBack) { Get-Service -Name 'clash_verge_service' -ErrorAction SilentlyContinue } else { $null }
if ($svc -and [string]$svc.Status -eq 'Stopped' -and [string]$svc.StartType -match '^Auto') {
    try { Start-Service -Name 'clash_verge_service' -ErrorAction Stop; Log 'Clash Verge service started' }
    catch { Log ('WARN: Clash Verge service not started: ' + $_.Exception.Message) }
}
if ($hadAutostart) {
    $vexe = ''
    foreach ($k in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Clash Verge', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Clash Verge') {
        try {
            $d = ([string](Get-ItemProperty -LiteralPath $k -ErrorAction Stop).InstallLocation).Trim().Trim('"')
            if ($d -and (Test-Path -LiteralPath (Join-Path $d 'clash-verge.exe'))) { $vexe = Join-Path $d 'clash-verge.exe'; break }
        } catch { }
    }
    if ($vexe -and -not (Get-Process -Name 'clash-verge' -ErrorAction SilentlyContinue)) {
        Start-Process explorer.exe -ArgumentList $vexe
        Log 'Clash Verge started'
    }
}
# The LAN gateway's inbound rule for the core (lan_gateway.ps1), if it was turned on.
Get-NetFirewallRule -Name 'ExitLockLanGateway' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $guardDir 'core') -Recurse -Force -ErrorAction SilentlyContinue
Log 'ExitLock core removed; its profile stays in C:\ProgramData\ExitLock\core'
Log 'restore OK'
exit 0
