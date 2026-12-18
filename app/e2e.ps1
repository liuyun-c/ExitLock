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
    Check ($tasks -eq 'ExitLock,ExitLockCore,ExitLockRepair') 'tasks' $tasks
    $wake = @((Get-ScheduledTask -TaskName 'ExitLock').Triggers | Where-Object { [string]$_.Subscription -match 'Power-Troubleshooter|NetworkProfile' })
    Check ($wake.Count -eq 2 -and @($wake | Where-Object { [string]$_.Delay -eq 'PT5S' }).Count -eq 2) 'watchdog runs 5 s after a wake or a network change' ([string]$wake.Count)
    Check ((Get-Nic 'ExitLock') -eq 'Up') 'TUN ExitLock up'
    Check ([bool](Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue)) 'core exitlock-mihomo runs'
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

    Step 'the watchdog reads its own tasks as fine (it does not register them again each run)'
    $wlog = Join-Path $guard 'watchdog.log'
    $before = if (Test-Path -LiteralPath $wlog) { (Get-Item -LiteralPath $wlog).Length } else { 0 }
    $code = Invoke-Script (Join-Path $guard 'watchdog.ps1') @()
    $bytes = [IO.File]::ReadAllBytes($wlog)
    $added = if ($bytes.Length -gt $before) { [Text.Encoding]::UTF8.GetString($bytes, [int]$before, $bytes.Length - [int]$before) } else { '' }
    Check (-not ($added -match 'task registered/repaired')) 'no task registered again' $added.Trim()

    Step 'a core that died is started again (its task, the watchdog)'
    Get-Process -Name 'exitlock-mihomo' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 3
    Check ((Get-Code 'https://www.google.com/generate_204' 5) -eq '000') 'offline while the core is down'
    Check (Wait-Until { (Get-Nic 'ExitLock') -eq 'Up' } 180) 'core back within 3 minutes'
    Check (Wait-Until { (Get-Code 'https://www.google.com/generate_204') -eq '204' } 40) 'online after the core came back'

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

    Step 'off.ps1: protection off'
    $code = Invoke-Script (Join-Path $guard 'off.ps1') @()
    Check ($code -eq 0) 'off.ps1' ('exit ' + $code)
    $s = [ExitLockWfp.Guard]::Read()
    Check (-not $s.SubLayer -and $s.Filters -eq 0) 'filters removed' ([string]$s)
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
