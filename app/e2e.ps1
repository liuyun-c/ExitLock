<#
.SYNOPSIS
  End-to-end test of the kill switch on a real Windows: install, cut the network, heal, turn off,
  restore; and taking over an install of the old version (ClashGuard 0.12.1).

.DESCRIPTION
  It changes this PC's network filters, scheduled tasks, Program Files and browser policies, and
  cuts the network on purpose. So it runs only on a throwaway GitHub-hosted runner (the e2e job in
  .github\workflows\build.yml runs it as administrator), never on a PC someone uses.

  The core runs a minimal config: its TUN, fake-ip DNS, everything DIRECT. What is tested is the
  kill switch around it, not routing through nodes (test.ps1 checks the profiles).

  The runner's own programs (Runner.Listener, Runner.Worker) are set as direct programs, so the
  job keeps its connection to GitHub while the network is cut for everything else, this script
  included.

    e2e.ps1 -Scenario fresh   -Release <release folder>
    e2e.ps1 -Scenario migrate -Release <release folder> -OldZip <ClashGuard-v0.12.1.zip>

  Exit 0: all passed.
#>
param(
    [Parameter(Mandatory = $true)][ValidateSet('fresh', 'migrate')][string]$Scenario,
    [Parameter(Mandatory = $true)][string]$Release,
    [string]$OldZip = ''
)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    Write-Host 'e2e.ps1 cuts this PC''s network and changes its system settings: it runs only on a GitHub-hosted runner.'
    exit 2
}
$Release = (Resolve-Path -LiteralPath $Release).Path
$scripts = Join-Path $Release 'scripts'
$guard = 'C:\Program Files\ExitLock'
$work = 'C:\e2e'
New-Item -ItemType Directory -Path $work -Force | Out-Null
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$ps51 = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$script:pass = 0
$script:fail = 0

function Check([bool]$Ok, [string]$Name, [string]$Detail = '') {
    if ($Ok) { $script:pass++; Write-Host ('PASS ' + $Name) }
    else { $script:fail++; Write-Host ('FAIL ' + $Name + $(if ($Detail) { ' : ' + $Detail } else { '' })) }
}
function Step([string]$Text) { Write-Host ''; Write-Host ('== ' + $Text) }

# A script in its own Windows PowerShell, as the tray runs them; its output indented. The exit code.
function Invoke-Script([string]$File, [string[]]$Arguments) {
    $ErrorActionPreference = 'Continue'
    Write-Host ('> ' + $File + ' ' + ($Arguments -join ' '))
    & $ps51 -NoProfile -ExecutionPolicy Bypass -File $File @Arguments 2>&1 | ForEach-Object { Write-Host ('    ' + $_) }
    return [int]$LASTEXITCODE
}

# The HTTP code of one request around any proxy setting ('000': it did not connect).
function Get-Code([string]$Url, [int]$Max = 10) {
    $ErrorActionPreference = 'Continue'
    $out = & (Join-Path $env:SystemRoot 'System32\curl.exe') --noproxy '*' -s -o NUL -w '%{http_code}' --max-time $Max $Url 2>$null
    return ([string]$out).Trim()
}

# The HTTP code of one request through the core's proxy port (as a locked browser connects).
function Get-ProxyCode([string]$Url, [int]$Max = 10) {
    $ErrorActionPreference = 'Continue'
    $out = & (Join-Path $env:SystemRoot 'System32\curl.exe') -x 'http://127.0.0.1:7897' -s -o NUL -w '%{http_code}' --max-time $Max $Url 2>$null
    return ([string]$out).Trim()
}

# What headless Chrome loads from a page ('' when Chrome is not installed): its own proxy settings
# are the machine policies, so this shows what a locked browser gets.
$chromeExe = Join-Path ${env:ProgramFiles} 'Google\Chrome\Application\chrome.exe'
function Get-ChromePage([string]$Url) {
    if (-not (Test-Path -LiteralPath $chromeExe)) { return '' }
    $id = [guid]::NewGuid().ToString('N')
    $out = Join-Path $work ('chrome-dom-' + $id + '.txt')
    $profileDir = Join-Path $work ('chrome-' + $id)
    $p = Start-Process -FilePath $chromeExe -PassThru -RedirectStandardOutput $out -ArgumentList @(
        '--headless=new', '--disable-gpu', '--no-first-run', '--no-default-browser-check', ('--user-data-dir=' + $profileDir),
        '--timeout=20000', '--dump-dom', $Url)
    if (-not $p.WaitForExit(60000)) { try { $p.Kill() } catch { } }
    # Chrome's helper processes keep the output file open a while: end them, then read it shared.
    Get-CimInstance Win32_Process -Filter "Name = 'chrome.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -and $_.CommandLine.Contains($profileDir) } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    if (-not (Test-Path -LiteralPath $out)) { return 'no output' }
    $dom = ''
    for ($i = 0; $i -lt 10; $i++) {
        try {
            $fs = [IO.File]::Open($out, 'Open', 'Read', 'ReadWrite, Delete')
            try { $dom = (New-Object IO.StreamReader($fs)).ReadToEnd() } finally { $fs.Dispose() }
            break
        } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $dom) { return 'no output' }
    return $dom
}

function Wait-Until([scriptblock]$Condition, [int]$Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return [bool](& $Condition)
}

function Get-Nic([string]$Name) {
    foreach ($n in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if ($n.Name -eq $Name) { return [string]$n.OperationalStatus }
    }
    return ''
}

function Get-TaskNames([string]$Pattern) {
    return @(Get-ScheduledTask -TaskPath '\' -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -match $Pattern } | ForEach-Object { $_.TaskName } | Sort-Object)
}

function Test-Tcp([string]$Ip, [int]$Port) {
    $c = New-Object Net.Sockets.TcpClient
    try { $t = $c.ConnectAsync($Ip, $Port); return ($t.Wait(5000) -and $c.Connected) }
    catch { return $false }
    finally { $c.Close() }
}

function Test-Dns {
    try { [void](Resolve-DnsName -Name 'example.com' -Server '8.8.8.8' -DnsOnly -QuickTimeout -ErrorAction Stop); return $true }
    catch { return $false }
}

# The minimal core config: the core's TUN, fake-ip DNS through the TUN, everything DIRECT.
function Write-CoreConfig([string]$Tun, [string]$Header) {
    $yaml = @"
$Header
mixed-port: 7897
allow-lan: false
mode: rule
log-level: warning
ipv6: false
external-controller: 127.0.0.1:47897
secret: e2e0123456789abcdef0123456789abc
tun:
  enable: true
  stack: mixed
  device: $Tun
  auto-route: true
  auto-detect-interface: true
  strict-route: true
  dns-hijack:
    - any:53
dns:
  enable: true
  ipv6: false
  enhanced-mode: fake-ip
  fake-ip-range: 198.18.0.1/16
  nameserver:
    - 1.1.1.1
    - 8.8.8.8
rules:
  - MATCH,DIRECT
"@
    # LF line ends, as ExitLock writes it (CoreHost.ComposeBuiltin), whatever git checked out here.
    $yaml = $yaml -replace "`r`n", "`n"
    $cfg = Join-Path $work 'config.yaml'
    $prof = Join-Path $work 'profile.yaml'
    [IO.File]::WriteAllText($cfg, $yaml, (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText($prof, $yaml, (New-Object Text.UTF8Encoding($false)))
    return @($cfg, $prof)
}

# The runner's programs go out directly, so the job keeps its connection while the network is cut
# (provjobd: the hosted runner's own agent, where there is one).
function Write-DirectApps([string]$Dir) {
    $paths = @(Get-Process -Name 'Runner.Listener', 'Runner.Worker', 'provjobd' -ErrorAction SilentlyContinue |
        ForEach-Object { $_.Path } | Where-Object { $_ } | Sort-Object -Unique)
    New-Item -ItemType Directory -Path $Dir -Force | Out-Null
    [IO.File]::WriteAllLines((Join-Path $Dir 'direct-apps.txt'), [string[]]$paths)
    Write-Host ('direct programs (the runner): ' + ($paths -join ', '))
}

$desk = [Environment]::GetFolderPath('Desktop')
$restoreNetwork = -join [char[]](0x6062, 0x590D, 0x7F51, 0x7EDC)

try {
    Add-Type -Path (Join-Path $scripts 'wfp.cs')
    Check ((Get-Code 'https://www.google.com/generate_204') -eq '204') 'the runner is online before anything is installed'

    if ($Scenario -eq 'migrate') {
        Step 'the old version: ClashGuard 0.12.1 with its built-in core, protection on'
        if (-not $OldZip -or -not (Test-Path -LiteralPath $OldZip)) { throw ('-OldZip missing: ' + $OldZip) }
        $oldDir = Join-Path $work 'old'
        Expand-Archive -LiteralPath $OldZip -DestinationPath $oldDir -Force
        $oldExe = Get-ChildItem -LiteralPath $oldDir -Recurse -Filter 'ClashGuard.exe' | Select-Object -First 1
        if (-not $oldExe) { throw 'ClashGuard.exe not found in the old zip' }
        $oldScripts = Join-Path $oldExe.DirectoryName 'scripts'
        $files = Write-CoreConfig 'ClashGuard' '# Generated by ClashGuard 0.12.1 (e2e)'
        Write-DirectApps 'C:\Program Files\ClashGuard'
        $code = Invoke-Script (Join-Path $oldScripts 'core_install.ps1') @('-ConfigFile', $files[0], '-ProfileFile', $files[1], '-UserSid', $sid)
        Check ($code -eq 0) 'old core_install.ps1' ('exit ' + $code)
        $code = Invoke-Script (Join-Path $oldScripts 'deploy.ps1') @('-Core', 'builtin', '-SkipAcceptance', '-UserSid', $sid)
        Check ($code -eq 0) 'old deploy.ps1' ('exit ' + $code)
        $tasks = (Get-TaskNames '^ClashGuard') -join ','
        Check ($tasks -eq 'ClashGuard,ClashGuardCore,ClashGuardRepair') 'old tasks' $tasks
        Check ((Get-Nic 'ClashGuard') -eq 'Up') 'old TUN ClashGuard up'
        $s = [ExitLockWfp.Guard]::Read()
        Check $s.On 'old kill switch on (read with this version: same keys)' ([string]$s)
        Check ((Get-Code 'https://www.google.com/generate_204') -eq '204') 'online through the old core'
        Check (Test-Path -LiteralPath (Join-Path $desk ('ClashGuard ' + $restoreNetwork + '.lnk'))) 'old desktop shortcut'

        Step 'taken over by this version: deploy.ps1'
        $code = Invoke-Script (Join-Path $scripts 'deploy.ps1') @('-Core', 'keep', '-SkipAcceptance', '-UserSid', $sid)
        Check ($code -eq 0) 'deploy.ps1 takes over' ('exit ' + $code)
        $tasks = (Get-TaskNames '^ClashGuard') -join ','
        Check ($tasks -eq '') 'no ClashGuard task left' $tasks
        Check (-not (Test-Path -LiteralPath 'C:\Program Files\ClashGuard') -and -not (Test-Path -LiteralPath 'C:\ProgramData\ClashGuard')) 'old folders renamed'
        foreach ($f in 'off.ps1', 'restore.ps1', 'watchdog.ps1', 'wfp.cs', 'direct-apps.txt', 'backup-path.txt', 'core-host.txt', 'core\exitlock-mihomo.exe') {
            Check (Test-Path -LiteralPath (Join-Path $guard $f)) ('carried over: ' + $f)
        }
        $offText = [IO.File]::ReadAllText((Join-Path $guard 'off.ps1'))
        Check ($offText -match 'ExitLock' -and $offText -notmatch 'Program Files\\ClashGuard') 'off.ps1 is this version''s'
        $cfgText = [IO.File]::ReadAllText('C:\ProgramData\ExitLock\core\config.yaml')
        Check ($cfgText -match '(?m)^\s+device:\s*ExitLock\s*$') 'config: TUN renamed to ExitLock'
        $hostText = [IO.File]::ReadAllText((Join-Path $guard 'core-host.txt'))
        Check ($hostText -match 'exitlock-mihomo' -and $hostText -notmatch '(?i)clashguard') 'core-host.txt: new names' ($hostText -replace '\r?\n', ' ; ')
        Check (-not (Get-Process -Name 'clashguard-mihomo' -ErrorAction SilentlyContinue)) 'old core stopped'
        Check (-not (Test-Path -LiteralPath (Join-Path $desk ('ClashGuard ' + $restoreNetwork + '.lnk')))) 'old desktop shortcut removed'
    } else {
        Step 'fresh install: the built-in core, then protection on'
        $files = Write-CoreConfig 'ExitLock' '# Generated by ExitLock (e2e)'
        $code = Invoke-Script (Join-Path $scripts 'core_install.ps1') @('-ConfigFile', $files[0], '-ProfileFile', $files[1], '-UserSid', $sid)
        Check ($code -eq 0) 'core_install.ps1' ('exit ' + $code)
        Write-DirectApps $guard
        $code = Invoke-Script (Join-Path $scripts 'deploy.ps1') @('-Core', 'builtin', '-SkipAcceptance', '-UserSid', $sid)
        Check ($code -eq 0) 'deploy.ps1' ('exit ' + $code)
    }

    Step 'protected'
    $tasks = (Get-TaskNames '^ExitLock') -join ','
    Check ($tasks -eq 'ExitLock,ExitLockCore,ExitLockQuick,ExitLockRepair') 'tasks' $tasks
    $wake = @((Get-ScheduledTask -TaskName 'ExitLock').Triggers | Where-Object { [string]$_.Subscription -match 'Power-Troubleshooter|NetworkProfile' })
    Check ($wake.Count -eq 2 -and @($wake | Where-Object { [string]$_.Delay -eq 'PT5S' }).Count -eq 2) 'watchdog runs 5 s after a wake or a network change' ([string]$wake.Count)
    Check ((Get-Nic 'ExitLock') -eq 'Up') 'TUN ExitLock up'
    Check ([bool](Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue)) 'core exitlock-mihomo runs'
    $gsvc = Get-CimInstance Win32_Service -Filter "Name='ExitLockGuard'" -ErrorAction SilentlyContinue
    Check ($gsvc -and $gsvc.State -eq 'Running' -and $gsvc.StartMode -eq 'Auto' -and $gsvc.StartName -eq 'LocalSystem' -and
        [string]$gsvc.PathName -eq ('"' + (Join-Path $guard 'guard-service.exe') + '"')) 'guard service runs (LocalSystem, automatic, from the guard dir)' $(if ($gsvc) { $gsvc.State + ' ' + $gsvc.StartMode + ' ' + $gsvc.StartName + ' ' + $gsvc.PathName } else { 'none' })
    if ($Scenario -eq 'migrate') {
        # taken over from a version that ran the core itself: the watchdog moves the task to core_start.ps1
        $code = Invoke-Script (Join-Path $guard 'watchdog.ps1') @()
    }
    $coreArgs = [string]((Get-ScheduledTask -TaskName 'ExitLockCore').Actions | Select-Object -First 1).Arguments
    Check ($coreArgs -match 'core_start\.ps1') 'the core task checks the core before every start' $coreArgs
    $coreHash = (Get-FileHash -LiteralPath (Join-Path $guard 'core\exitlock-mihomo.exe') -Algorithm SHA256).Hash
    $hashFile = Join-Path $guard 'core\exitlock-mihomo.sha256'
    Check ((Test-Path -LiteralPath $hashFile) -and ([IO.File]::ReadAllText($hashFile)).Trim() -eq $coreHash) 'the core''s hash recorded'
    $s = [ExitLockWfp.Guard]::Read()
    Check ($s.On -and $s.DirectFilters -gt 0) 'kill switch on, with the direct programs' ([string]$s)
    . (Join-Path $scripts 'corehost.ps1')
    $h = Read-CoreHost
    $direct = @(Get-Content -LiteralPath (Join-Path $guard 'direct-apps.txt') | Where-Object { $_.Trim() })
    $diff = [ExitLockWfp.Guard]::Verify([ExitLockWfp.Guard]::MakePlan([string[]]@($h.allow), $h.tun, [string[]]$direct))
    Check (-not $diff) 'filters as planned for the core and direct programs' $diff
    Check (Test-Path -LiteralPath (Join-Path $desk ('ExitLock ' + $restoreNetwork + '.lnk'))) 'desktop shortcut ExitLock'
    Check ((Get-Code 'https://www.google.com/generate_204') -eq '204') 'online through the TUN'
    $probe = [ExitLockWfp.Guard]::ProbeBypass(5000)
    Check ($probe.StartsWith('blocked')) 'a connection around the TUN is blocked' $probe

    Step 'the core stops: the network is cut, not leaked'
    # Disabled and stopped: a watchdog run already going would start the core again.
    foreach ($t in 'ExitLock', 'ExitLockRepair', 'ExitLockCore') {
        Disable-ScheduledTask -TaskName $t | Out-Null
        Stop-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue
    }
    Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue | Stop-Process -Force
    Check (Wait-Until { (Get-Nic 'ExitLock') -ne 'Up' } 20) 'TUN gone'
    Check ((Get-Code 'https://www.google.com/generate_204') -eq '000') 'no HTTPS without the core'
    Check ((Get-Code 'http://1.1.1.1/cdn-cgi/trace') -eq '000') 'no plain IP without the core'
    Check (-not (Test-Tcp '8.8.8.8' 443)) 'no TCP without the core'
    Check (-not (Test-Dns)) 'no DNS without the core'
    Check ([ExitLockWfp.Guard]::Read().On) 'filters still on'

    Step 'the core is back: online again'
    foreach ($t in 'ExitLock', 'ExitLockRepair', 'ExitLockCore') { Enable-ScheduledTask -TaskName $t | Out-Null }
    Start-ScheduledTask -TaskName 'ExitLockCore'
    Check (Wait-Until { (Get-Nic 'ExitLock') -eq 'Up' } 40) 'TUN up again'
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 40) 'online again'

    Step 'a core that differs from the one installed is not started: still offline, not leaked'
    foreach ($t in 'ExitLock', 'ExitLockRepair') { Disable-ScheduledTask -TaskName $t | Out-Null; Stop-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue }
    Stop-ScheduledTask -TaskName 'ExitLockCore' -ErrorAction SilentlyContinue
    Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue | Stop-Process -Force
    Check (Wait-Until { (Get-Nic 'ExitLock') -ne 'Up' } 20) 'TUN gone'
    $goodHash = [IO.File]::ReadAllText($hashFile)
    $badFile = Join-Path $guard 'core-hash-bad.txt'
    [IO.File]::WriteAllText($hashFile, ('0' * 64))
    Start-ScheduledTask -TaskName 'ExitLockCore'
    Check (Wait-Until { Test-Path -LiteralPath $badFile } 30) 'refused: core-hash-bad.txt written'
    Check (-not (Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue)) 'the core did not start'
    Check ((Get-Code 'https://www.google.com/generate_204' 5) -eq '000') 'offline (the kill switch holds)'
    [IO.File]::WriteAllText($hashFile, $goodHash)
    foreach ($t in 'ExitLock', 'ExitLockRepair') { Enable-ScheduledTask -TaskName $t | Out-Null }
    Start-ScheduledTask -TaskName 'ExitLockCore'
    Check (Wait-Until { (Get-Nic 'ExitLock') -eq 'Up' } 40) 'the recorded core starts again'
    Check (-not (Test-Path -LiteralPath $badFile)) 'core-hash-bad.txt gone'
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 40) 'online again'

    Step 'the watchdog reads its own tasks as fine (it does not register them again each run)'
    $wlog = Join-Path $guard 'watchdog.log'
    $before = if (Test-Path -LiteralPath $wlog) { (Get-Item -LiteralPath $wlog).Length } else { 0 }
    $code = Invoke-Script (Join-Path $guard 'watchdog.ps1') @()
    $bytes = [IO.File]::ReadAllBytes($wlog)
    $added = if ($bytes.Length -gt $before) { [Text.Encoding]::UTF8.GetString($bytes, [int]$before, $bytes.Length - [int]$before) } else { '' }
    Check (-not ($added -match 'task registered/repaired')) 'no task registered again' $added.Trim()
    Check (-not ($added -match 'guard service')) 'the guard service left as it is' $added.Trim()

    Step 'a core that died is started again within seconds (the guard service runs the watchdog)'
    # The steps above ended the core on purpose; a fresh series, so the watchdog starts it at once.
    Remove-Item -LiteralPath (Join-Path $guard 'core-crash.txt'), (Join-Path $guard 'core-crashing.txt') -Force -ErrorAction SilentlyContinue
    $glog = Join-Path $guard 'guard-service.log'
    # The core's TUN coming up above was a network change: the service may still run the watchdog for it.
    # Once its log has been quiet for 22 s, nothing is due, so a run after the kill is for the kill.
    [void](Wait-Until { ((Get-Date) - (Get-Item -LiteralPath $glog).LastWriteTime).TotalSeconds -ge 22 } 90)
    # Right after the task's own minute run, so the next one is a minute away: a core back sooner is the service.
    $wlogBefore = (Get-Item -LiteralPath $wlog).Length
    [void](Wait-Until { (Get-Item -LiteralPath $wlog).Length -gt $wlogBefore } 75)
    Start-Sleep -Seconds 3
    $glogBefore = (Get-Item -LiteralPath $glog).Length
    $wlogBefore = (Get-Item -LiteralPath $wlog).Length
    $pids = @(Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    $killed = Get-Date
    Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue | Stop-Process -Force
    $gone = Wait-Until { (Get-Nic 'ExitLock') -ne 'Up' } 10
    $code = Get-Code 'https://www.google.com/generate_204' 5
    Check ($code -eq '000') 'offline while the core is down' ('ended ' + ($pids -join ',') + ', TUN gone=' + $gone + ' after ' + [int]((Get-Date) - $killed).TotalSeconds + ' s, code ' + $code)
    $back = Wait-Until { (Get-Nic 'ExitLock') -eq 'Up' -and (Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue | Where-Object { $pids -notcontains $_.Id }) } 60
    $took = [int]((Get-Date) - $killed).TotalSeconds
    Check ($back -and $took -le 40) 'core back within 40 s (before the task''s next minute)' ('after ' + $took + ' s')
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 40) 'online after the core came back'
    $gbytes = if (Test-Path -LiteralPath $glog) { [IO.File]::ReadAllBytes($glog) } else { [byte[]]@() }
    $gadded = if ($gbytes.Length -gt $glogBefore) { [Text.Encoding]::UTF8.GetString($gbytes, [int]$glogBefore, $gbytes.Length - [int]$glogBefore) } else { '' }
    # Either "(core)" after 8 s, or "(network address changed)" a few seconds after the TUN went: both the service.
    $wbytes = [IO.File]::ReadAllBytes($wlog)
    $wadded = if ($wbytes.Length -gt $wlogBefore) { [Text.Encoding]::UTF8.GetString($wbytes, [int]$wlogBefore, $wbytes.Length - [int]$wlogBefore) } else { '' }
    Check ($gadded -match 'watchdog run \((core|network address changed)\)') 'the guard service ran the watchdog' ('service: ' + $gadded.Trim() + ' | watchdog: ' + $wadded.Trim())

    Step 'filters removed by another program are back within seconds (the guard service)'
    $glogBefore = (Get-Item -LiteralPath $glog).Length
    $removed = Get-Date
    [void][ExitLockWfp.Guard]::Remove()
    $on = Wait-Until { [ExitLockWfp.Guard]::Read().On } 30
    $took = [int]((Get-Date) - $removed).TotalSeconds
    Check $on 'filters back within 30 s' ('after ' + $took + ' s; ' + [string][ExitLockWfp.Guard]::Read())
    $gbytes = [IO.File]::ReadAllBytes($glog)
    $gadded = if ($gbytes.Length -gt $glogBefore) { [Text.Encoding]::UTF8.GetString($gbytes, [int]$glogBefore, $gbytes.Length - [int]$glogBefore) } else { '' }
    Check ($gadded -match 'watchdog run \(filters\)') 'the guard service ran the watchdog for the filters' $gadded.Trim()
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 40) 'online with the filters back'
    $probe = [ExitLockWfp.Guard]::ProbeBypass(5000)
    Check ($probe.StartsWith('blocked')) 'a connection around the TUN is blocked again' $probe

    Step 'the guard service keeps a protection ledger the app reads back (the protection report)'
    $ledgers = @(Get-ChildItem -LiteralPath $guard -Filter 'ledger-*.log' -ErrorAction SilentlyContinue)
    $lgText = ($ledgers | Sort-Object Name | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join ''
    Check ($ledgers.Count -ge 1 -and $lgText -match '\|start\|[0-9a-f]{32}') 'a ledger file with the service''s start line' (($ledgers | ForEach-Object { $_.Name }) -join ', ')
    Check ($lgText -match '\|open\|(up|down|-)\|change\|' -and $lgText -match '\|on\|down\|change\|') 'the removed filters and the dead core are in it' $lgText.Trim()
    $lgHtml = Join-Path $env:TEMP 'exitlock-e2e-ledger.html'
    $lgTxt = Join-Path $env:TEMP 'exitlock-e2e-ledger.txt'
    $p = Start-Process -FilePath (Join-Path $Release 'ExitLock.exe') -ArgumentList @('--ledger-report', ('"' + $guard + '"'), '-', ('"' + $lgHtml + '"'), ('"' + $lgTxt + '"')) -Wait -PassThru
    $lgSum = if (Test-Path -LiteralPath $lgTxt) { [IO.File]::ReadAllText($lgTxt) } else { '' }
    Check ($p.ExitCode -eq 0 -and $lgSum -match 'chain=ok' -and $lgSum -match 'openCount=[1-9]') 'the app reads it: the chain is whole, the open stretch counted' ('exit ' + $p.ExitCode + ': ' + $lgSum)

    Step 'a core update keeps the new core only once traffic gets through it'
    $coreExe = Join-Path $guard 'core\exitlock-mihomo.exe'
    $newCore = Join-Path $env:TEMP 'exitlock-e2e-core.exe'
    Copy-Item -LiteralPath $coreExe -Destination $newCore -Force
    $cilog = Join-Path $guard 'core-install.log'
    $ciBefore = if (Test-Path -LiteralPath $cilog) { (Get-Item -LiteralPath $cilog).Length } else { 0 }
    $code = Invoke-Script (Join-Path $scripts 'core_install.ps1') @('-Update', '-CoreSource', $newCore)
    Check ($code -eq 0) 'core_install.ps1 -Update' ('exit ' + $code)
    $cibytes = [IO.File]::ReadAllBytes($cilog)
    $ciAdded = if ($cibytes.Length -gt $ciBefore) { [Text.Encoding]::UTF8.GetString($cibytes, [int]$ciBefore, $cibytes.Length - [int]$ciBefore) } else { '' }
    Check ($ciAdded -match 'traffic through the old core: yes' -and $ciAdded -match 'traffic through the new core: yes' -and $ciAdded -match 'core update OK') 'traffic checked before and after the swap' $ciAdded.Trim()
    Check (-not (Test-Path -LiteralPath ($coreExe + '.old'))) 'no old core left over'
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 40) 'online after the core update'
    Remove-Item -LiteralPath $newCore -Force -ErrorAction SilentlyContinue

    Step 'the browser lock: the browsers only through the core'
    $edgeKey = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge'
    if (-not (Test-Path -LiteralPath $edgeKey)) { New-Item -Path $edgeKey -Force | Out-Null }
    Set-ItemProperty -Path $edgeKey -Name ProxySettings -Value '{"ProxyMode":"system"}' -Type String
    $code = Invoke-Script (Join-Path $scripts 'browser_proxy.ps1') @('-On')
    Check ($code -eq 0) 'browser_proxy.ps1 -On' ('exit ' + $code)
    . (Join-Path $scripts 'browsers.ps1')
    $bad = @(Test-BrowserProxy 7897)
    Check ($bad.Count -eq 0) 'every browser policy points at 127.0.0.1:7897' ($bad -join '; ')
    $lockRec = Read-BrowserProxyLock
    Check ($lockRec -and [int]$lockRec.port -eq 7897 -and [string]$lockRec.before.edge -eq '{"ProxyMode":"system"}') 'the record keeps Edge''s setting from before' ([string]$lockRec.before.edge)
    Check (Test-Path -LiteralPath (Join-Path $guard 'browsers.ps1')) 'the watchdog''s copy of browsers.ps1'
    Check ((Get-ProxyCode 'https://www.google.com/generate_204') -eq '204') 'online through the core''s proxy port'
    $page = Get-ChromePage 'http://example.com/'
    if ($page) { Check ($page -match 'Example Domain') 'Chrome loads a page through the lock' $page.Substring(0, [Math]::Min(200, $page.Length)) }
    else { Write-Host 'SKIP Chrome is not installed here' }
    Remove-ItemProperty -Path 'HKLM:\SOFTWARE\Policies\Google\Chrome' -Name ProxySettings
    Start-ScheduledTask -TaskName 'ExitLock'
    Check (Wait-Until { @(Test-BrowserProxy 7897).Count -eq 0 } 90) 'the watchdog puts a removed policy back' ((@(Test-BrowserProxy 7897)) -join '; ')

    Step 'pause.ps1: the network opens, the sublayer and the boot-time copies stay'
    $code = Invoke-Script (Join-Path $scripts 'pause.ps1') @('-Minutes', '5')
    Check ($code -eq 0) 'pause.ps1 -Minutes 5' ('exit ' + $code)
    $s = [ExitLockWfp.Guard]::Read()
    Check ($s.Opened -and $s.BootFilters -eq $s.Slots -and $s.DirectBootFilters -gt 0) 'persistent filters off, boot-time copies kept' ([string]$s)
    # Boot-time filters apply only before BFE starts: with only them left, nothing is blocked now.
    $probe = [ExitLockWfp.Guard]::ProbeBypass(5000)
    Check (-not $probe.StartsWith('blocked')) 'a connection around the TUN gets out while paused' $probe
    $code = Invoke-Script (Join-Path $scripts 'pause.ps1') @('-Resume')
    Check ($code -eq 0) 'pause.ps1 -Resume' ('exit ' + $code)
    Check ([ExitLockWfp.Guard]::Read().On) 'filters back after the pause'
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 40) 'online after the pause'

    Step 'quick actions: the ExitLockQuick task pauses, resumes and restarts the core (no administrator prompt)'
    $schedQ = New-Object -ComObject Schedule.Service
    $schedQ.Connect()
    $taskQ = $schedQ.GetFolder('\').GetTask('ExitLockQuick')
    $sdQ = [string]$taskQ.GetSecurityDescriptor(4)
    # (the SDDL may name a well-known account by its alias, LA for the built-in Administrator: compare SIDs)
    $acesQ = @((New-Object Security.AccessControl.RawSecurityDescriptor($sdQ)).DiscretionaryAcl | ForEach-Object { $_.SecurityIdentifier.Value })
    Check ($acesQ -contains $sid) 'the user who set ExitLock up may run the task' $sdQ
    Check (@($acesQ | Where-Object { $_ -ne $sid -and $_ -ne 'S-1-5-18' -and $_ -ne 'S-1-5-32-544' }).Count -eq 0) 'nobody else but SYSTEM and administrators' $sdQ
    function Invoke-Quick([string]$What) {
        $nonce = '{0:x8}' -f (Get-Random -Minimum 268435456 -Maximum 2147483647)
        [void]$taskQ.Run($What + ':' + $nonce)
        $res = Join-Path $guard 'quick-result.txt'
        $ok = Wait-Until { try { $l = [IO.File]::ReadAllLines($res); $l.Count -ge 2 -and $l[0] -eq $nonce -and $l[$l.Count - 1] -match '^code=\d+$' } catch { $false } } 120
        if (-not $ok) { return 'none no answer' }
        $l = [IO.File]::ReadAllLines($res)
        return ($l[$l.Count - 1] -replace '^code=', '') + ' ' + (@($l | Select-Object -Skip 1 | Select-Object -SkipLast 1) -join ' / ')
    }
    $r = Invoke-Quick 'pause-5'
    Check ($r -match '^0 ' -and [ExitLockWfp.Guard]::Read().Opened) 'quick pause' $r
    $r = Invoke-Quick 'pause-5'
    Check ($r -match '^10 ') 'a running pause is not stretched' $r
    $r = Invoke-Quick 'resume'
    Check ($r -match '^0 ' -and [ExitLockWfp.Guard]::Read().On) 'quick resume' $r
    $countQ = Join-Path $guard 'quick-count.txt'
    $nowQ = [datetime]::UtcNow
    [IO.File]::WriteAllLines($countQ, [string[]](1..6 | ForEach-Object { $nowQ.AddMinutes(-$_).ToString('o') }))
    $r = Invoke-Quick 'pause-15'
    Check ($r -match '^10 ' -and [ExitLockWfp.Guard]::Read().On) 'a 7th quick pause in a day is refused' $r
    Remove-Item -LiteralPath $countQ -Force -ErrorAction SilentlyContinue
    $r = Invoke-Quick 'core-restart'
    Check ($r -match '^0 ' -and (Get-Nic 'ExitLock') -eq 'Up') 'quick core restart' $r
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 40) 'online after the quick actions'
    $qlog = Join-Path $guard 'quick.log'
    Check ((Test-Path -LiteralPath $qlog) -and @(Select-String -LiteralPath $qlog -Pattern 'request ').Count -ge 5) 'every quick request logged'

    Step 'timezone_fix.ps1: Taipei time, automatic time zone off, set time automatically left alone'
    $tzKey = 'HKLM:\SYSTEM\CurrentControlSet\Services\tzautoupdate'
    $tzHasAuto = Test-Path -LiteralPath $tzKey
    if ($tzHasAuto) { Set-ItemProperty -Path $tzKey -Name 'Start' -Value 3 -Type DWord } # as with Settings' switch on
    $tzWas = ([string]((& tzutil.exe /g) -join '')).Trim()
    $w32 = (Get-Item -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\W32Time').GetValue('Start', $null)
    $code = Invoke-Script (Join-Path $scripts 'timezone_fix.ps1') @()
    Check ($code -eq 0) 'timezone_fix.ps1' ('exit ' + $code)
    $tzNow = ([string]((& tzutil.exe /g) -join '')).Trim()
    Check ($tzNow -eq 'Taipei Standard Time') 'zone is Taipei time' $tzNow
    if ($tzHasAuto) {
        $st = (Get-Item -LiteralPath $tzKey).GetValue('Start', $null)
        Check ($st -eq 4) 'automatic time zone off (tzautoupdate Start=4)' ([string]$st)
    } else { Write-Host 'no tzautoupdate on this Windows: automatic time zone not checked' }
    Check ((Get-Item -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\W32Time').GetValue('Start', $null) -eq $w32) 'time sync (W32Time) left as it was'
    Check (Test-Path -LiteralPath (Join-Path $guard 'timezone-before.json')) 'settings from before recorded'
    $code = Invoke-Script (Join-Path $scripts 'timezone_fix.ps1') @('-AutoOnly')
    Check ($code -eq 0) 'timezone_fix.ps1 -AutoOnly again (the record from before is kept)' ('exit ' + $code)

    Step 'language_fix.ps1: English first in the browsers, kept record, then put back with -Undo'
    $langKeys = @('HKLM:\SOFTWARE\Policies\Google\Chrome', 'HKLM:\SOFTWARE\Policies\Microsoft\Edge', 'HKLM:\SOFTWARE\Policies\BraveSoftware\Brave')
    $langFirst = { param($k)
        if ($k -like '*\Microsoft\Edge') { $v = $null; if (Test-Path -LiteralPath $k) { $v = (Get-Item -LiteralPath $k).GetValue('DefinePreferredLanguages', $null) }; if ($null -eq $v) { return 'absent' }; return [string]$v }
        $f = Join-Path $k 'ForcedLanguages'; if (Test-Path -LiteralPath $f) { $i = Get-Item -LiteralPath $f; ([string]$i.GetValue('1', '')) + ',' + ([string]$i.GetValue('2', '')) } else { 'absent' } }
    $langWas = @($langKeys | ForEach-Object { & $langFirst $_ })
    $code = Invoke-Script (Join-Path $scripts 'language_fix.ps1') @('-AppData', $env:APPDATA)
    Check ($code -eq 0) 'language_fix.ps1' ('exit ' + $code)
    $langNow = @($langKeys | ForEach-Object { & $langFirst $_ })
    Check (@($langNow | Where-Object { $_ -ne 'en-US,en' }).Count -eq 0) 'Chrome and Brave: ForcedLanguages en-US, en; Edge: DefinePreferredLanguages en-US,en' ($langNow -join ' ')
    Check (Test-Path -LiteralPath (Join-Path $guard 'language-before.json')) 'languages from before recorded'
    $code = Invoke-Script (Join-Path $scripts 'language_fix.ps1') @('-AppData', $env:APPDATA)
    Check ($code -eq 0) 'language_fix.ps1 again (the record from before is kept)' ('exit ' + $code)
    $code = Invoke-Script (Join-Path $scripts 'language_fix.ps1') @('-AppData', $env:APPDATA, '-Undo')
    Check ($code -eq 0) 'language_fix.ps1 -Undo' ('exit ' + $code)
    $langBack = @($langKeys | ForEach-Object { & $langFirst $_ })
    Check (($langBack -join ' ') -eq ($langWas -join ' ') -and -not (Test-Path -LiteralPath (Join-Path $guard 'language-before.json'))) 'languages as before, record removed' ($langBack -join ' ')

    Step 'off.ps1: protection off'
    $code = Invoke-Script (Join-Path $guard 'off.ps1') @()
    Check ($code -eq 0) 'off.ps1' ('exit ' + $code)
    $s = [ExitLockWfp.Guard]::Read()
    Check (-not $s.SubLayer -and $s.Filters -eq 0) 'filters removed' ([string]$s)
    Check (-not (Get-Service -Name 'ExitLockGuard' -ErrorAction SilentlyContinue)) 'guard service removed'
    $probe = [ExitLockWfp.Guard]::ProbeBypass(5000)
    Check (-not $probe.StartsWith('blocked')) 'a connection around the TUN gets out now' $probe

    Step 'the browser lock has no direct fallback: core down, protection off, browsers still offline'
    # off.ps1 removed the watchdog's tasks; only the core's own task could start it again.
    Disable-ScheduledTask -TaskName 'ExitLockCore' | Out-Null
    Stop-ScheduledTask -TaskName 'ExitLockCore' -ErrorAction SilentlyContinue
    Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue | Stop-Process -Force
    Check (Wait-Until { (Get-Nic 'ExitLock') -ne 'Up' } 20) 'TUN gone'
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 30) 'this PC is online directly'
    Check ((Get-ProxyCode 'https://www.google.com/generate_204' 5) -eq '000') 'nothing on the core''s proxy port'
    Check (@(Test-BrowserProxy 7897).Count -eq 0) 'the lock still on'
    $page = Get-ChromePage 'http://example.com/'
    if ($page) { Check ($page -notmatch 'Example Domain') 'Chrome loads nothing, rather than go direct' $page.Substring(0, [Math]::Min(200, $page.Length)) }
    else { Write-Host 'SKIP Chrome is not installed here' }
    Enable-ScheduledTask -TaskName 'ExitLockCore' | Out-Null

    Step 'stop_core.ps1 (turn off and quit) lifts the lock and keeps its record'
    $code = Invoke-Script (Join-Path $scripts 'stop_core.ps1') @()
    Check ($code -eq 0) 'stop_core.ps1' ('exit ' + $code)
    Check ([string](Get-Item -LiteralPath $edgeKey).GetValue('ProxySettings', $null) -eq '{"ProxyMode":"system"}') 'Edge has its setting from before'
    Check ($null -eq (Get-Item -LiteralPath 'HKLM:\SOFTWARE\Policies\Google\Chrome').GetValue('ProxySettings', $null)) 'Chrome''s policy removed (none before)'
    Check (-not (Test-Path -LiteralPath $script:FirefoxProxyKey)) 'Firefox''s policy removed (none before)'
    Check (Test-Path -LiteralPath (Join-Path $guard 'browser-proxy.json')) 'the record kept for the next start'
    $page = Get-ChromePage 'http://example.com/'
    if ($page) { Check ($page -match 'Example Domain') 'Chrome online directly again' $page.Substring(0, [Math]::Min(200, $page.Length)) }

    Step 'restore.ps1: back to the pre-install state'
    $code = Invoke-Script (Join-Path $guard 'restore.ps1') @()
    Check ($code -eq 0) 'restore.ps1' ('exit ' + $code)
    $tasks = (Get-TaskNames '^(ExitLock|ClashGuard)') -join ','
    Check ($tasks -eq '') 'no task left' $tasks
    Check (-not (Get-Service -Name 'ExitLockGuard' -ErrorAction SilentlyContinue)) 'no guard service left'
    Check (-not (Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue)) 'core stopped'
    Check (-not (Test-Path -LiteralPath (Join-Path $guard 'core'))) 'core removed'
    Check (-not (Test-Path -LiteralPath (Join-Path $guard 'browser-proxy.json'))) 'the browser lock''s record removed'
    Check ([string](Get-Item -LiteralPath $edgeKey).GetValue('ProxySettings', $null) -eq '{"ProxyMode":"system"}') 'Edge still has its own setting'
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 30) 'online directly'
    $tzNow = ([string]((& tzutil.exe /g) -join '')).Trim()
    Check ($tzNow -eq $tzWas) 'time zone as before' ($tzNow + ' (before: ' + $tzWas + ')')
    if ($tzHasAuto) {
        $st = (Get-Item -LiteralPath $tzKey).GetValue('Start', $null)
        Check ($st -eq 3) 'automatic time zone as before (Start=3)' ([string]$st)
    }
    Check (-not (Test-Path -LiteralPath (Join-Path $guard 'timezone-before.json'))) 'time zone record removed'
} catch {
    $script:fail++
    Write-Host ('FAIL stopped: ' + $_ + ' at ' + $_.InvocationInfo.PositionMessage)
}

Write-Host ''
Write-Host ('e2e ' + $Scenario + ': ' + $script:pass + ' passed, ' + $script:fail + ' failed')
exit $(if ($script:fail -eq 0) { 0 } else { 1 })
