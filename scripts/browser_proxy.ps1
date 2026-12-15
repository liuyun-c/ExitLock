#Requires -RunAsAdministrator
<#
  Locks the browsers to the built-in core (the tray's browser lock button), or takes the lock off.
    -On   Chrome, Edge and Brave: machine policy ProxySettings, only through 127.0.0.1:<the core's
          proxy port>; Firefox: machine policy Proxy (manual, locked), the same. No direct fallback:
          when the core is down the browsers have no network, so they never connect with the real
          IP, even if the TUN, the routes or the WFP filters fail. LAN pages and plain host names
          go direct (the kill switch lets the LAN out too). Refused while the core does not listen
          on its port (the browsers would be offline at once).
          The first run records what the browsers had before in browser-proxy.json (admin-only
          guard dir); a later run keeps that record. A copy of browsers.ps1 goes next to it for
          the watchdog, which puts the lock back when it goes missing while protection is on.
    -Off  Puts the browsers' settings from the record back and removes the record.
  stop_core.ps1 (turn off and quit) puts the settings back but keeps the record, so turning
  protection on (deploy.ps1) locks the browsers again; restore.ps1 does what -Off does.
  The browsers apply a change after they restart.

    browser_proxy.ps1 -On | -Off [-LogFile <file>]

  Exit codes: 0 done, 1 failed (FAIL line).
#>
param(
    [switch]$On,
    [switch]$Off,
    [string]$LogFile = ''
)
$ErrorActionPreference = 'Stop'
$guard = 'C:\Program Files\ExitLock'
$log = Join-Path $guard 'browsers.log'

function Log([string]$m) {
    Write-Host $m
    $line = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m
    try { $line | Out-File -LiteralPath $log -Append -Encoding utf8 } catch { }
    if ($LogFile) {
        try { ('[' + (Get-Date -Format 'HH:mm:ss') + '] browser lock: ' + $m) | Out-File -LiteralPath $LogFile -Append -Encoding utf8 } catch { }
    }
}
function Fail([string]$m) {
    Log ('FAIL: ' + $m)
    exit 1
}

try {
    if ($On -eq $Off) { Fail 'give -On or -Off' }
    New-Item -ItemType Directory -Path $guard -Force | Out-Null
    $lib = Join-Path $PSScriptRoot 'browsers.ps1'
    if (-not (Test-Path -LiteralPath $lib)) { Fail ('browsers.ps1 missing next to this script: ' + $lib) }
    . $lib

    if ($Off) {
        Log 'browser lock off: start'
        $rec = Read-BrowserProxyLock
        if (-not $rec) {
            if (Test-Path -LiteralPath $script:ProxyLockFile) { Fail ('browser-proxy.json unreadable: ' + $script:ProxyLockFile) }
            Log 'the browsers are not locked; nothing to do'
            exit 0
        }
        foreach ($line in (Restore-BrowserProxy $rec.before)) { Log $line }
        Remove-Item -LiteralPath $script:ProxyLockFile -Force
        Log 'browser lock off: OK (restart the browsers to apply)'
        exit 0
    }

    Log 'browser lock on: start'
    $hostScript = Join-Path $PSScriptRoot 'corehost.ps1'
    if (-not (Test-Path -LiteralPath $hostScript)) { Fail ('corehost.ps1 missing next to this script: ' + $hostScript) }
    . $hostScript
    $h = Read-CoreHost
    if (-not $h -or $h.kind -ne 'builtin') { Fail 'the built-in core is not installed (the lock points the browsers at it)' }
    $port = if ($h.port) { [int]$h.port } else { 7897 }

    # The core must answer on that port now, or the browsers would be offline at once.
    $listen = @(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
        Where-Object { $_.LocalAddress -eq '127.0.0.1' -or $_.LocalAddress -eq '0.0.0.0' })
    if ($listen.Count -eq 0) { Fail ('nothing listens on 127.0.0.1:' + $port + ': start the core first, or the browsers would have no network') }

    # a. What the browsers had before, recorded once (a later run keeps the real "before").
    $rec = Read-BrowserProxyLock
    if ($rec) {
        $before = $rec.before
        Log ('settings from before already recorded, kept (' + $script:ProxyLockFile + ')')
    } else {
        if (Test-Path -LiteralPath $script:ProxyLockFile) { Fail ('browser-proxy.json unreadable: ' + $script:ProxyLockFile) }
        $before = Get-BrowserProxyBefore
        Log ('settings from before recorded: Chrome ' + $(if ($null -eq $before.chrome) { 'none' } else { 'set' }) +
             ', Edge ' + $(if ($null -eq $before.edge) { 'none' } else { 'set' }) + ', Brave ' + $(if ($null -eq $before.brave) { 'none' } else { 'set' }) +
             ', Firefox ' + $(if ($null -eq $before.firefox) { 'none' } else { 'set' }))
    }
    Write-BrowserProxyLock $port $before
    # The watchdog (SYSTEM, from this admin-only folder) takes the functions from here.
    Copy-Item -LiteralPath $lib -Destination (Join-Path $guard 'browsers.ps1') -Force

    # b. The lock, then read back.
    foreach ($line in (Set-BrowserProxy $port)) { Log $line }
    $bad = @(Test-BrowserProxy $port)
    if ($bad.Count -gt 0) { Fail ('not as set: ' + ($bad -join '; ')) }
    Log ('browser lock on: OK, only through 127.0.0.1:' + $port + ' (restart the browsers to apply)')
    exit 0
} catch {
    Log ('FAIL: ' + $_)
    exit 1
}
