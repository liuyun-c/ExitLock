<#
.SYNOPSIS
  Turn off and quit (the tray's quit dialog): turns ExitLock's protection off, then stops the
  built-in core, so its proxy no longer carries this PC's traffic and every program goes online
  directly.

.DESCRIPTION
  1. Runs off.ps1 (the guard dir's copy). If that fails, the core is left running (exit 1).
  2. Stops the core's task (ExitLockCore) and ends the core process. The task stays registered:
     Windows starts the core again at the next start-up, and turning protection on starts it now.
  3. A system proxy or PAC pointing at this PC (127.0.0.1) is cleared, and the browser lock
     (browser_proxy.ps1) lifted: the browsers get their own proxy settings back until protection
     is on again (deploy.ps1 locks them again).
  Exit 0: direct. 1: protection was not turned off. 4: protection is off, but the core's virtual
  adapter is still up (traffic still goes through the proxy).

  -DryRun (no administrator needed) changes nothing: it says what each step would do.
#>
param(
    [string]$OffScript = 'C:\Program Files\ExitLock\off.ps1',
    # The signed-in user's SID (the tray passes it: an elevated run may see an administrator's):
    # the system proxy is that user's.
    [string]$UserSid = '',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
# The built-in core (core-host.txt, corehost.ps1 in the guard dir or next to this script).
$coreHost = $null
foreach ($d in (Split-Path -Parent $OffScript), $PSScriptRoot) {
    $hostScript = Join-Path $d 'corehost.ps1'
    if (Test-Path -LiteralPath $hostScript) { . $hostScript; $coreHost = Read-CoreHost; if (-not $coreHost) { $coreHost = New-BuiltinHost }; break }
}
if (-not $coreHost) { $coreHost = [pscustomobject]@{ name = 'ExitLock'; task = 'ExitLockCore'; coreproc = 'exitlock-mihomo'; tun = 'ExitLock' } }
function Log($m) { Write-Host ((Get-Date -Format 'HH:mm:ss') + ' ' + $m) }

# A proxy server or PAC address on this PC (127.x, localhost, ::1): the core's.
function Test-Loopback([string]$Value) {
    return $Value -match '(?i)(^|[=;/\s])(127\.\d{1,3}\.\d{1,3}\.\d{1,3}|localhost|\[::1\])(:\d+)?($|[;/\s])'
}

function Wait-Until([scriptblock]$Done, [int]$Seconds) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ($true) {
        if (& $Done) { return $true }
        if ((Get-Date) -ge $end) { return $false }
        Start-Sleep -Milliseconds 500
    }
}

function Test-TunUp {
    # corehost.ps1's quick check (no CIM module to load while the user waits), Get-NetAdapter without it
    if (Get-Command Test-AdapterUp -ErrorAction SilentlyContinue) { return (Test-AdapterUp ([string]$coreHost.tun)) }
    $a = Get-NetAdapter -Name ([string]$coreHost.tun) -ErrorAction SilentlyContinue
    return [bool]($a -and $a.Status -eq 'Up')
}

$native = @'
using System;
using System.Runtime.InteropServices;
namespace ExitLockStop {
public static class Net {
    [DllImport("wininet.dll", SetLastError = true)] static extern bool InternetSetOption(IntPtr h, int option, IntPtr buffer, int length);
    /// Tells running programs that the proxy settings changed.
    public static void ProxyChanged() {
        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); // INTERNET_OPTION_SETTINGS_CHANGED
        InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); // INTERNET_OPTION_REFRESH
    }
}
}
'@

function Clear-LoopbackProxy {
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
    if ($UserSid -and (Test-Path -LiteralPath ('Registry::HKEY_USERS\' + $UserSid))) {
        $key = 'Registry::HKEY_USERS\' + $UserSid + '\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
    }
    $is = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
    if (-not $is) { Log 'system proxy: settings not found'; return }
    $found = @()
    $proxyOn = $is.ProxyEnable -eq 1 -and (Test-Loopback ([string]$is.ProxyServer))
    $pac = [string]$is.AutoConfigURL
    if ($proxyOn) { $found += ('proxy ' + $is.ProxyServer) }
    if ($pac -and (Test-Loopback $pac)) { $found += ('PAC ' + $pac) } else { $pac = '' }
    if ($found.Count -eq 0) { Log 'system proxy: not set to this PC'; return }
    if ($DryRun) { Log ('system proxy points at this PC, would clear: ' + ($found -join ', ')); return }
    if ($proxyOn) { Set-ItemProperty -LiteralPath $key -Name ProxyEnable -Value 0 }
    if ($pac) { Remove-ItemProperty -LiteralPath $key -Name AutoConfigURL -ErrorAction SilentlyContinue }
    try { [ExitLockStop.Net]::ProxyChanged() } catch { }
    Log ('system proxy pointed at this PC, cleared: ' + ($found -join ', '))
}

# The browser lock lifted (browsers.ps1 next to this script, or the guard dir's copy).
function Clear-BrowserLock {
    $lockFile = Join-Path (Split-Path -Parent $OffScript) 'browser-proxy.json'
    if (-not (Test-Path -LiteralPath $lockFile)) { Log 'browser lock: not on'; return }
    $lib = ''
    foreach ($d in $PSScriptRoot, (Split-Path -Parent $OffScript)) {
        $c = Join-Path $d 'browsers.ps1'
        if (Test-Path -LiteralPath $c) { $lib = $c; break }
    }
    if (-not $lib) { Log 'WARN: browser lock not lifted: browsers.ps1 missing'; return }
    . $lib
    $rec = Read-BrowserProxyLock $lockFile
    if (-not $rec) { Log 'WARN: browser lock not lifted: browser-proxy.json unreadable'; return }
    if ($DryRun) { Log 'browser lock on: would put the browsers'' own proxy settings back (the lock comes back with protection)'; return }
    foreach ($line in (Restore-BrowserProxy $rec.before)) { Log ('browser lock: ' + $line) }
    Log 'browser lock lifted until protection is on again (restart the browsers to apply)'
}

try {
    Add-Type -TypeDefinition $native -Language CSharp
} catch {
    if ($_.Exception.Message -notmatch 'already exists') { Log ('WARN: proxy helper not loaded: ' + $_.Exception.Message) }
}

Log ('turn off and stop the core start' + $(if ($DryRun) { ' (dry run: nothing changes)' } else { '' }))

# 1. Protection off first: with the filters on and the proxy gone, nothing would get online.
if ($DryRun) {
    Log ('would run ' + $OffScript + $(if (Test-Path -LiteralPath $OffScript) { '' } else { ' (missing)' }))
} else {
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $admin) { Log 'FAIL: needs administrator rights'; exit 1 }
    if (-not (Test-Path -LiteralPath $OffScript)) { Log ('FAIL: ' + $OffScript + ' missing; the core left running'); exit 1 }
    $global:LASTEXITCODE = 0
    try {
        & $OffScript
    } catch {
        Log ('FAIL: turning protection off stopped: ' + $_.Exception.Message + '; the core left running')
        exit 1
    }
    if ($LASTEXITCODE -ne 0) { Log ('FAIL: protection was not turned off (exit ' + $LASTEXITCODE + '); the core left running'); exit 1 }
}

# 2. The core: its task stopped (it stays registered for the next start-up), then the process.
if ($DryRun) {
    Log ('would stop the task ' + $coreHost.task + ' and end ' + $coreHost.coreproc)
} else {
    if ($coreHost.task) { try { Stop-ScheduledTask -TaskName $coreHost.task -ErrorAction Stop; Log ('task ' + $coreHost.task + ' stopped') } catch { Log ('WARN: task not stopped: ' + $_.Exception.Message) } }
    foreach ($p in @(Get-Process -Name $coreHost.coreproc -ErrorAction SilentlyContinue)) {
        try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; Log ('ended ' + $p.ProcessName + ' (' + $p.Id + ')') } catch { Log ('WARN: ' + $p.ProcessName + ' not ended: ' + $_.Exception.Message) }
    }
}

# 3. Nothing on this PC proxies now: a system proxy pointing here would leave browsers offline.
try { Clear-LoopbackProxy } catch { Log ('WARN: system proxy not checked: ' + $_.Exception.Message) }

# 3b. The browser lock (browser_proxy.ps1) points the browsers at the core, with no direct fallback:
#     their settings from before go back, so they are online directly too. The record stays, so
#     turning protection on (deploy.ps1) locks them again.
try { Clear-BrowserLock } catch { Log ('WARN: browser lock not lifted: ' + $_.Exception.Message) }

if ($DryRun) {
    Log ('virtual adapter (' + $coreHost.tun + '): ' + $(if (Test-TunUp) { 'up' } else { 'not up' }))
    Log 'dry run done'
    exit 0
}

# 4. Direct now?
if (-not (Wait-Until { -not (Test-TunUp) } 10)) {
    Log ('FAIL: protection is off, but the virtual adapter ' + $coreHost.tun + ' is still up, so traffic still goes through the core')
    exit 4
}
$code = ''
try { $code = & "$env:SystemRoot\System32\curl.exe" --noproxy '*' -s -o NUL -w '%{http_code}' --max-time 8 http://www.baidu.com } catch { }
if ($code -match '^[23]\d\d$') { Log ('direct check: http=' + $code) }
else { Log ('WARN: direct check got no answer yet (http=' + $code + '); give the network a few seconds') }
Log 'turn off and stop the core OK: protection off, the core stopped, this PC goes online directly'
exit 0
