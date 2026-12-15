param(
    [string]$BackupRoot = (Join-Path $env:USERPROFILE ('exitlock-backup\' + (Get-Date -Format 'yyyyMMdd-HHmmss')))
)
# What deploy.ps1 changes outside ExitLock's own folders, as it is before each turn-on (state.json in
# the backup folder): the system proxy, the firewall profiles, the browsers' WebRTC and QUIC policies,
# and the network adapters. restore.ps1 puts the browsers' QUIC policy back from the first backup
# (backup-path.txt names it); the rest is kept for reference and the diagnostics.
$ErrorActionPreference = 'Stop'

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$dest = $BackupRoot
New-Item -ItemType Directory -Path $dest -Force | Out-Null

# Chrome's, Edge's or Brave's QuicAllowed policy (DWORD) as it is now: the number, or $null when not set.
function Get-QuicAllowed([string]$Key) {
    if (-not (Test-Path -LiteralPath $Key)) { return $null }
    $v = (Get-Item -LiteralPath $Key).GetValue('QuicAllowed', $null)
    if ($null -eq $v) { return $null }
    return [int]$v
}

$state = [ordered]@{
    timestamp     = $stamp
    systemProxy   = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' |
        Select-Object ProxyEnable, ProxyServer, AutoConfigURL
    firewall      = Get-NetFirewallProfile |
        Select-Object Name, Enabled, DefaultInboundAction, DefaultOutboundAction
    chromePolicy  = Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Google\Chrome' -ErrorAction SilentlyContinue |
        Select-Object WebRtcIPHandling
    edgePolicy    = Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' -ErrorAction SilentlyContinue |
        Select-Object WebRtcLocalhostIpHandling
    # Always written, null included (not set): restore.ps1 then tells 'not set before' from a backup
    # made before this record existed. deploy.ps1 sets QuicAllowed=0 after this backup.
    quicAllowed   = [ordered]@{
        chrome = (Get-QuicAllowed 'HKLM:\SOFTWARE\Policies\Google\Chrome')
        edge   = (Get-QuicAllowed 'HKLM:\SOFTWARE\Policies\Microsoft\Edge')
        brave  = (Get-QuicAllowed 'HKLM:\SOFTWARE\Policies\BraveSoftware\Brave')
    }
    adapters      = Get-NetAdapter |
        Select-Object Name, InterfaceDescription, Status, ifIndex
}
$state | ConvertTo-Json -Depth 6 | Out-File (Join-Path $dest 'state.json') -Encoding utf8

Write-Output "BACKUP=$dest"
