#Requires -RunAsAdministrator
<#
  Sets the programs that may go out directly, around the proxy and with the real IP (the
  tray's 直连程序 card): ToDesk, Steam and the like, which stop working while the kill switch
  blocks them. -ListFile names a UTF-8 file with one full .exe path per line (empty: none).

  The list goes to C:\Program Files\ExitLock\direct-apps.txt (admin-only, so no other
  program can add itself). While the kill switch is on, the WFP filters are put in place with
  the new list in one transaction; the watchdog keeps them that way. While it is off, the
  list is only saved and used when it is turned on again.
#>
param(
    [Parameter(Mandatory = $true)][string]$ListFile,
    [string]$ClashVergeDir = 'C:\Program Files\Clash Verge'
)
$ErrorActionPreference = 'Stop'
$guard = 'C:\Program Files\ExitLock'
$log = Join-Path $guard 'direct-apps.log'
New-Item -ItemType Directory -Path $guard -Force | Out-Null
# Clash Verge's TUN adapter is named Meta unless renamed in its settings (tun.device in its
# config); its wintun description says Meta or Mihomo either way. Read-TunDevice gives the
# configured name ('' when none); Get-TunName the adapter, one that is up first ('Meta' when
# there is none, so checks and messages read as before).
function Read-TunDevice([string]$Config) {
    # ExitLock's own core or another client's (corehost.ps1): the adapter it uses.
    if ($script:coreHost -and $script:coreHost.tun) { return [string]$script:coreHost.tun }
    if (-not $Config -or -not (Test-Path -LiteralPath $Config)) { return '' }
    try {
        $t = [IO.File]::ReadAllText($Config)
        $m = [regex]::Match($t, '(?m)^tun:[ \t]*\r?\n(?:[ \t]+.*\r?\n|[ \t]*\r?\n)*?[ \t]+device:[ \t]*["'']?([^"''\r\n#]*?)["'']?[ \t]*(?:#.*)?\r?$')
        if ($m.Success) { return $m.Groups[1].Value.Trim() }
    } catch { }
    return ''
}
function Get-TunName([string]$Config) {
    $want = Read-TunDevice $Config
    $seen = ''
    foreach ($n in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        $d = [string]$n.Description
        if (-not (($want -and $n.Name -eq $want) -or $n.Name -eq 'Meta' -or $d -like 'Meta Tunnel*' -or $d -like 'Mihomo*')) { continue }
        if ([string]$n.OperationalStatus -eq 'Up') { return $n.Name }
        if (-not $seen) { $seen = $n.Name }
    }
    if ($seen) { return $seen }
    if ($want) { return $want }
    return 'Meta'
}
$tunCfg = Join-Path $env:APPDATA 'io.github.clash-verge-rev.clash-verge-rev\clash-verge.yaml'
# ExitLock's own core or another client's (core-host.txt); $null: Clash Verge.
. (Join-Path $PSScriptRoot 'corehost.ps1')
$coreHost = Read-CoreHost
function Log($m) {
    $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    "$ts $m" | Out-File $log -Append -Encoding utf8
    Write-Host $m
}
function Fail($m) {
    Log "FAIL: $m"
    exit 1
}
function Find-ExeDir([string]$exe, [string[]]$candidates) {
    $n = [IO.Path]::GetFileNameWithoutExtension($exe)
    $p = Get-Process -Name $n -ErrorAction SilentlyContinue | Where-Object { $_.Path } | Select-Object -First 1
    if ($p) { return (Split-Path -Parent $p.Path) }
    foreach ($c in $candidates) { if (Test-Path -LiteralPath (Join-Path $c $exe)) { return $c } }
    return ''
}

Log 'direct programs: start'
if (-not (Test-Path -LiteralPath $ListFile)) { Fail ('list file missing: ' + $ListFile) }
$wanted = @(Get-Content -LiteralPath $ListFile -Encoding UTF8 | ForEach-Object { $_.Trim() } | Where-Object { $_ })

# Only programs: an existing .exe outside Windows' own folder (letting svchost.exe or
# powershell.exe out would let nearly everything out), and never the same one twice. Never a
# browser (every site it opens, WebRTC in a page too, would see the real IP), the shared web view,
# or a script host or runtime (it goes online for any script it runs), wherever they are installed:
# the same names the app refuses (DirectApps in Browsers.cs; keep the lists in step).
$browsers = @('chrome.exe', 'msedge.exe', 'firefox.exe', 'iexplore.exe', '360se.exe', '360chrome.exe', '360chromex.exe',
    'qqbrowser.exe', 'sogouexplorer.exe', 'brave.exe', 'vivaldi.exe', 'opera.exe', 'chromium.exe', 'waterfox.exe',
    'librewolf.exe', 'maxthon.exe', '2345explorer.exe', 'liebao.exe', 'ucbrowser.exe', 'quark.exe', 'thorium.exe', 'msedgewebview2.exe')
$scriptHosts = @('java.exe', 'javaw.exe', 'python.exe', 'pythonw.exe', 'py.exe', 'pyw.exe', 'node.exe', 'powershell.exe', 'pwsh.exe',
    'cmd.exe', 'wscript.exe', 'cscript.exe', 'mshta.exe', 'rundll32.exe', 'dotnet.exe', 'deno.exe', 'bun.exe')
# Folders the user's own programs can write to (the user profiles, Temp): allowed, with a warning in the log.
$userRoots = @()
try { $userRoots += [IO.Path]::GetDirectoryName(([Environment]::GetFolderPath('UserProfile')).TrimEnd('\')).TrimEnd('\') + '\' } catch { }
try { $userRoots += ([IO.Path]::GetTempPath()).TrimEnd('\') + '\' } catch { }
$windows = [IO.Path]::GetFullPath($env:SystemRoot).TrimEnd('\') + '\'
# What is set now: one of these that an older version let through (a browser, a script host) is taken
# off the list, with a warning, rather than refusing the whole list, so the list can still be changed.
$had = @()
$hadFile = Join-Path $guard 'direct-apps.txt'
if (Test-Path -LiteralPath $hadFile) {
    $had = @(Get-Content -LiteralPath $hadFile -Encoding UTF8 | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}
$list = New-Object System.Collections.Generic.List[string]
foreach ($w in $wanted) {
    try { $full = [IO.Path]::GetFullPath($w) } catch { Fail ('not a valid path: ' + $w) }
    if (-not $full.EndsWith('.exe', [StringComparison]::OrdinalIgnoreCase)) { Fail ('not a program (.exe): ' + $full) }
    if ($full.StartsWith($windows, [StringComparison]::OrdinalIgnoreCase)) { Fail ('a Windows program cannot be set to go direct: ' + $full) }
    $leaf = ([IO.Path]::GetFileName($full)).ToLowerInvariant()
    if (($browsers -contains $leaf) -or ($scriptHosts -contains $leaf)) {
        $old = $false
        foreach ($h in $had) { if ([string]::Equals($h, $full, [StringComparison]::OrdinalIgnoreCase)) { $old = $true } }
        if ($old) { Log ('WARN: taken off the list (a browser or script host cannot go direct): ' + $full); continue }
    }
    if ($browsers -contains $leaf) { Fail ('a browser cannot be set to go direct (every site it opens would see the real IP): ' + $full) }
    if ($scriptHosts -contains $leaf) { Fail ('a script host or runtime cannot be set to go direct (it goes online for any script it runs): ' + $full) }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { Fail ('file not found: ' + $full) }
    foreach ($r in $userRoots) {
        if ($r.Length -gt 1 -and $full.StartsWith($r, [StringComparison]::OrdinalIgnoreCase)) {
            Log ('WARN: in a folder the user''s own programs can write to, so anything running as the user could replace it: ' + $full)
            break
        }
    }
    $dup = $false
    foreach ($e in $list) { if ([string]::Equals($e, $full, [StringComparison]::OrdinalIgnoreCase)) { $dup = $true } }
    if (-not $dup) { $list.Add($full) }
}
$file = Join-Path $guard 'direct-apps.txt'
[IO.File]::WriteAllText($file, (($list | ForEach-Object { $_ + "`r`n" }) -join ''), (New-Object System.Text.UTF8Encoding($false)))
Log ('list saved: ' + $list.Count + ' program(s)')
foreach ($p in $list) { Log ('  direct ' + $p) }

if (Test-Path -LiteralPath (Join-Path $guard 'off.flag')) {
    Log 'kill switch is off: the list is used when it is turned on again'
    Log 'direct programs: OK'
    exit 0
}

$src = Join-Path $PSScriptRoot 'wfp.cs'
if (-not (Test-Path -LiteralPath $src)) { Fail ('wfp.cs missing: ' + $src) }
try { if (-not ('ExitLockWfp.Guard' -as [type])) { Add-Type -Path $src } } catch { Fail ('cannot compile wfp.cs: ' + $_) }
$before = [ExitLockWfp.Guard]::Read()
if (-not $before.On) {
    Log ('kill switch not in place (' + $before + '): the list is used when it is turned on')
    Log 'direct programs: OK'
    exit 0
}

try {
    # The watchdog must know the list before the filters change, or it would take them back
    # out: this version of wfp.cs and the watchdog go into the guard dir first.
    Copy-Item -LiteralPath $src -Destination (Join-Path $guard 'wfp.cs') -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'killswitch_watchdog.ps1') -Destination (Join-Path $guard 'watchdog.ps1') -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'corehost.ps1') -Destination (Join-Path $guard 'corehost.ps1') -Force

    if (-not (Test-Path -LiteralPath (Join-Path $ClashVergeDir 'clash-verge.exe'))) {
        $d = Find-ExeDir 'clash-verge.exe' @(
            (Join-Path $env:ProgramFiles 'Clash Verge'),
            (Join-Path $env:LOCALAPPDATA 'Programs\Clash Verge'),
            'D:\Clash Verge'
        )
        if ($d) { $ClashVergeDir = $d }
    }
    # The same core programs as killswitch_install.ps1 and the watchdog.
    $paths = @(
        'C:\ProgramData\clash-verge-service\cores\verge-mihomo.exe',
        'C:\ProgramData\clash-verge-service\cores\verge-mihomo-alpha.exe',
        'C:\ProgramData\clash-verge-service\bin\clash-verge-service.exe',
        (Join-Path $ClashVergeDir 'verge-mihomo.exe'),
        (Join-Path $ClashVergeDir 'verge-mihomo-alpha.exe'),
        (Join-Path $ClashVergeDir 'resources\clash-verge-service.exe'),
        (Join-Path $ClashVergeDir 'clash-verge.exe')
    )
    if ($coreHost) { $paths = @($coreHost.allow) }
    $plan = [ExitLockWfp.Guard]::MakePlan([string[]]$paths, (Get-TunName $tunCfg), [string[]]$list.ToArray())
    if ($plan.CorePaths.Count -eq 0) { throw 'no Clash core program found to permit' }
    Log ('plan: ' + $plan)

    # One transaction: the old filters stay until the new ones are all in.
    [ExitLockWfp.Guard]::Apply($plan)
    $diff = [ExitLockWfp.Guard]::Verify($plan)
    if ($diff) { throw ('filters not as planned: ' + $diff) }
    Log ('WFP filters in place: ' + [ExitLockWfp.Guard]::Read())

    # Everything else is still blocked around the TUN.
    $b = [ExitLockWfp.Guard]::ProbeBypass(5000)
    Log ('bypass probe: ' + $b)
    if (-not $b.StartsWith('blocked')) { throw ('a connection around the TUN was not blocked: ' + $b) }
    Log 'direct programs: OK'
} catch {
    Log ('FAIL: ' + $_)
    Log ('now: ' + [ExitLockWfp.Guard]::Read())
    exit 1
}
exit 0
