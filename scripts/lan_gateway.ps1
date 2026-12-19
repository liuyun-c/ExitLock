#Requires -RunAsAdministrator
<#
  The LAN gateway's door in Windows Firewall (the tray's LAN gateway): an inbound rule that lets
  devices on the same local network reach the built-in core's LAN port, TCP only, from the local
  subnet only, on private and domain networks only. The port itself asks for the user name and
  password the app wrote into the core's config; this rule only opens the door to it.

  -Port N  puts the rule in place for port N (any older one is replaced)
  -Off     takes the rule away

  The kill switch needs nothing: it lets the core accept connections already. On a network Windows
  calls Public the rule does not apply, so the phone cannot connect; that is logged as a NOTE, and
  the app tells the user where to make the network private. Nothing here changes it.
#>
param(
    [int]$Port = 0,
    [switch]$Off
)
$ErrorActionPreference = 'Stop'
$guard = 'C:\Program Files\ExitLock'
$log = Join-Path $guard 'lan-gateway.log'
$ruleName = 'ExitLockLanGateway'
New-Item -ItemType Directory -Path $guard -Force | Out-Null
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

Log ('LAN gateway: ' + $(if ($Off) { 'off' } else { 'on, port ' + $Port }))
$old = @(Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue)
if ($old.Count) { $old | Remove-NetFirewallRule; Log 'old rule removed' }
if ($Off) { Log 'LAN gateway rule off'; exit 0 }

if (-not $coreHost -or $coreHost.kind -ne 'builtin') { Fail 'the LAN gateway needs the built-in core' }
if ($Port -lt 1024 -or $Port -gt 65535) { Fail ('not a port for the gateway: ' + $Port) }
$exe = Join-Path $BuiltinCoreDir $BuiltinCoreExe
if (-not (Test-Path -LiteralPath $exe)) { Fail ('core missing: ' + $exe) }
New-NetFirewallRule -Name $ruleName -DisplayName 'ExitLock LAN gateway' -Group 'ExitLockLan' -Description 'Lets devices on the local network use the ExitLock core (user name and password required).' `
    -Direction Inbound -Action Allow -Program $exe -Protocol TCP -LocalPort $Port -RemoteAddress LocalSubnet -Profile Private, Domain | Out-Null
Log ('rule in place: TCP ' + $Port + ' from the local subnet, private and domain networks')
try {
    $pub = @(Get-NetConnectionProfile -ErrorAction Stop | Where-Object { [string]$_.NetworkCategory -eq 'Public' })
    foreach ($p in $pub) { Log ('NOTE: Windows treats network "' + $p.Name + '" as Public; devices on it cannot connect until it is set to Private') }
} catch { Log ('network category not read: ' + $_.Exception.Message) }
Log 'LAN gateway rule OK'
exit 0
