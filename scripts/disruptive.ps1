# The disruptive acceptance (admin): 9 a dead exit, 10 the proxy service stopped, and 11 the
# Clash Verge window closed. With ExitLock's own core (core-host.txt, kind=builtin) 13 takes 11's
# place, as that core has no window: its process ended without warning, nothing may go out
# meanwhile and the watchdog has to start it again by itself.
param(
    [ValidateSet('all', '9', '10', '11', '13')][string]$Only = 'all',
    [string]$JumpGroup = '跳板',
    [string]$DeadNode = '死节点',
    [string]$ClashVergeDir = 'C:\Program Files\Clash Verge',
    [string]$LogPath = (Join-Path $PSScriptRoot 'disruptive.log')
)
$ErrorActionPreference = 'Continue'
# ExitLock's own core or another client's (core-host.txt, read by corehost.ps1 next to this
# script); none is Clash Verge.
$script:coreHost = $null
$hostScript = Join-Path $PSScriptRoot 'corehost.ps1'
if (Test-Path -LiteralPath $hostScript) { . $hostScript; $script:coreHost = Read-CoreHost }
$builtin = [bool]($script:coreHost -and $script:coreHost.kind -eq 'builtin')
function Find-ExeDir([string]$exe, [string[]]$candidates) {
    $n = [IO.Path]::GetFileNameWithoutExtension($exe)
    $p = Get-Process -Name $n -ErrorAction SilentlyContinue | Where-Object { $_.Path } | Select-Object -First 1
    if ($p) { return (Split-Path -Parent $p.Path) }
    foreach ($c in $candidates) { if (Test-Path -LiteralPath (Join-Path $c $exe)) { return $c } }
    return ''
}
if (-not (Test-Path -LiteralPath (Join-Path $ClashVergeDir 'clash-verge.exe'))) {
    $d = Find-ExeDir 'clash-verge.exe' @(
        (Join-Path $env:ProgramFiles 'Clash Verge'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Clash Verge'),
        'D:\Clash Verge'
    )
    if ($d) { $ClashVergeDir = $d }
}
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
function Log($m) {
    $line = (Get-Date -Format 'HH:mm:ss') + ' ' + $m
    $line | Out-File $LogPath -Append -Encoding utf8
    Write-Host $line
}
function Test-Admin {
    return ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}
# The core's config text and API: Clash Verge's pipe, or the API (TCP) of ExitLock's own core.
function Get-PipeInfo {
    if ($script:coreHost) {
        $script:cfgText = Get-HostConfigText $script:coreHost
        $api = Get-HostController $script:coreHost
        $script:endpoint = [string]$api.Endpoint
        $script:secret = [string]$api.Secret
        return
    }
    $dir = Join-Path $env:APPDATA 'io.github.clash-verge-rev.clash-verge-rev'
    $cfg = Get-Content (Join-Path $dir 'clash-verge.yaml') -Raw -Encoding UTF8
    $script:cfgText = [string]$cfg
    $script:secret = [regex]::Match($cfg, '(?m)^secret:\s*"?([^"\r\n]+)').Groups[1].Value.Trim()
    $pipes = @([System.IO.Directory]::GetFiles('\\.\pipe\') | Where-Object { $_ -match 'verge-mihomo-' })
    if ($pipes.Count -gt 0) { $script:endpoint = 'pipe:' + ($pipes[0] -replace '^\\\\\.\\pipe\\', '') }
}
# A stream to the API (pipe:<name> or http:<host:port>), or $null.
function Open-Api([string]$Endpoint) {
    if (Get-Command Open-ClashStream -ErrorAction SilentlyContinue) { return (Open-ClashStream $Endpoint 5000) }
    if ($Endpoint -notlike 'pipe:*') { return $null }
    $c = New-Object System.IO.Pipes.NamedPipeClientStream('.', $Endpoint.Substring(5), [System.IO.Pipes.PipeDirection]::InOut)
    try { $c.Connect(5000); return $c } catch { $c.Dispose(); return $null }
}
function Invoke-Pipe([string]$path, [string]$method = 'GET', [string]$body = '') {
    if (-not $script:endpoint) { return [pscustomobject]@{ Status = ''; Body = '' } }
    $c = Open-Api $script:endpoint
    if (-not $c) { return [pscustomobject]@{ Status = ''; Body = '' } }
    $bodyBytes = [Text.Encoding]::UTF8.GetBytes($body)
    $head = "$method $path HTTP/1.1`r`nHost: localhost`r`nAuthorization: Bearer $($script:secret)`r`nConnection: close`r`n"
    if ($bodyBytes.Length -gt 0) { $head += "Content-Type: application/json`r`nContent-Length: $($bodyBytes.Length)`r`n" }
    $head += "`r`n"
    $reqBytes = [Text.Encoding]::UTF8.GetBytes($head)
    $c.Write($reqBytes, 0, $reqBytes.Length)
    if ($bodyBytes.Length -gt 0) { $c.Write($bodyBytes, 0, $bodyBytes.Length) }
    $c.Flush()
    $ms = New-Object System.IO.MemoryStream
    $buf = New-Object byte[] 65536
    while (($n = $c.Read($buf, 0, $buf.Length)) -gt 0) { $ms.Write($buf, 0, $n) }
    $c.Dispose()
    $bytes = $ms.ToArray()
    $headerEnd = -1
    for ($i = 0; $i -le $bytes.Length - 4; $i++) {
        if ($bytes[$i] -eq 13 -and $bytes[$i + 1] -eq 10 -and $bytes[$i + 2] -eq 13 -and $bytes[$i + 3] -eq 10) { $headerEnd = $i; break }
    }
    if ($headerEnd -lt 0) { return [pscustomobject]@{ Status = ''; Body = '' } }
    $header = [Text.Encoding]::ASCII.GetString($bytes, 0, $headerEnd)
    $pos = $headerEnd + 4
    if ($header -notmatch 'Transfer-Encoding:\s*chunked') {
        return [pscustomobject]@{ Status = (($header -split "`r`n")[0]); Body = [Text.Encoding]::UTF8.GetString($bytes, $pos, $bytes.Length - $pos) }
    }
    $out = New-Object System.IO.MemoryStream
    while ($pos -lt $bytes.Length) {
        $lineEnd = -1
        for ($i = $pos; $i -le $bytes.Length - 2; $i++) {
            if ($bytes[$i] -eq 13 -and $bytes[$i + 1] -eq 10) { $lineEnd = $i; break }
        }
        if ($lineEnd -lt 0) { break }
        $lenHex = [Text.Encoding]::ASCII.GetString($bytes, $pos, $lineEnd - $pos).Trim()
        if (-not $lenHex) { break }
        $len = [Convert]::ToInt32($lenHex, 16)
        if ($len -eq 0) { break }
        $start = $lineEnd + 2
        if ($start + $len -gt $bytes.Length) { break }
        $out.Write($bytes, $start, $len)
        $pos = $start + $len + 2
    }
    return [pscustomobject]@{ Status = (($header -split "`r`n")[0]); Body = [Text.Encoding]::UTF8.GetString($out.ToArray()) }
}
function Get-Curl([string]$url) {
    $code = & "$env:SystemRoot\System32\curl.exe" --noproxy '*' -s -o NUL -w '%{http_code}' --max-time 20 $url 2>$null
    return [pscustomobject]@{ Code = [string]$code; Exit = $LASTEXITCODE }
}
function Wait-Egress([string]$url, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $r = Get-Curl $url
        if ($r.Code -match '^(204|200)$') { return $true }
        Start-Sleep -Seconds 2
    }
    return $false
}

function Test-11 {
    Log 'TEST11 start'
    $gui = Get-Process clash-verge -ErrorAction SilentlyContinue
    if ($gui) { $gui | Stop-Process -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 3
    $core = Get-Process verge-mihomo -ErrorAction SilentlyContinue
    $meta = Get-NetAdapter -Name (Get-TunName $tunCfg) -ErrorAction SilentlyContinue
    $metaUp = [bool]($meta -and $meta.Status -eq 'Up')
    $e = Get-Curl 'https://www.google.com/generate_204'
    $pass = (([bool]$core) -or $metaUp) -and ($e.Code -match '^(204|200)$')
    Log ('TEST11 ' + $(if ($pass) { 'PASS' } else { 'FAIL' }) + ' core=' + [bool]$core + ' metaUp=' + $metaUp + ' code=' + $e.Code + ' exit=' + $e.Exit)
    $launched = Get-Date
    Start-Process explorer.exe -ArgumentList (Join-Path $ClashVergeDir 'clash-verge.exe')
    # Clash Verge restarts its core a few seconds after it starts, and until then the old core
    # still answers. Wait for that restart (at most 30 s), so the next test does not run into it.
    $fresh = $false
    for ($k = 0; $k -lt 30 -and -not $fresh; $k++) {
        Start-Sleep -Seconds 1
        foreach ($p in @(Get-Process verge-mihomo, verge-mihomo-alpha -ErrorAction SilentlyContinue)) {
            try { if ($p.StartTime -gt $launched) { $fresh = $true } } catch { }
        }
    }
    if ($fresh) { Start-Sleep -Seconds 3 }
    $ok = Wait-Egress 'https://www.google.com/generate_204' 60
    Log ('TEST11 restored=' + $ok + ' coreRestarted=' + $fresh)
    return $pass
}

# While the exit is dead: the overseas sites must fail, and a domestic site must still load. The
# domestic one gets a few tries (connections the switch closed may still be going away); one
# success is enough. Exit codes are logged to tell a refusal from a timeout.
function Measure-DeadExit {
    $c = Get-Curl 'https://claude.ai'
    $i = Get-Curl 'https://api.ipify.org'
    $b = $null
    $tries = 0
    while ($tries -lt 3) {
        if ($tries -gt 0) { Start-Sleep -Seconds 3 }
        $tries++
        $b = Get-Curl 'https://www.baidu.com'
        if ($b.Code -match '^(200|301|302)$') { break }
    }
    $pass = ($c.Code -notmatch '^(200|301|302|403)$') -and ($i.Code -notmatch '^(200|301|302)$') -and ($b.Code -match '^(200|301|302)$')
    return [pscustomobject]@{
        Pass = $pass
        Text = ('claude=' + $c.Code + '/' + $c.Exit + ' ipify=' + $i.Code + '/' + $i.Exit + ' baidu=' + $b.Code + '/' + $b.Exit + ' baiduTries=' + $tries)
    }
}

# A top-level block of the config, up to the next top-level key: Clash Verge writes rules last; the
# built-in core's config keeps the profile's order, with sniffer, dns and tun after them.
function Get-TopBlock([string]$Text, [string]$Key) {
    $m = [regex]::Match([string]$Text, '(?ms)^' + [regex]::Escape($Key) + ':[^\n]*\n(.*?)(?=^[A-Za-z][A-Za-z0-9_-]*:|\z)')
    if ($m.Success) { return $m.Groups[1].Value }
    return ''
}

# Same parsing as acceptance test 2: MATCH -> exit group -> its residential nodes.
# Mode is chain when the first one has a dialer-proxy, direct otherwise.
function Get-ExitInfo {
    # Servers: every residential in the exit group (any of them may be the one in use).
    $info = [pscustomobject]@{ Mode = ''; Server = ''; Servers = @(); Dialer = '' }
    $cfg = $script:cfgText
    if (-not $cfg) { return $info }
    $rulesBlock = Get-TopBlock $cfg 'rules'
    if (-not $rulesBlock) { return $info }
    $last = (($rulesBlock -split "`n") | Where-Object { $_ -match '\S' } | Select-Object -Last 1)
    $last = ([string]$last -replace '^\s*-\s*', '').Trim()
    if ($last -notmatch '^MATCH,\s*(.+)$') { return $info }
    $target = $Matches[1].Trim().Trim('"')
    $groups = Get-TopBlock $cfg 'proxy-groups'
    # The exact name, so "Res" does not match "Res-2".
    $entry = { param($block, $name) [regex]::Match([string]$block, '(?m)name:\s*["'']?' + [regex]::Escape($name) + '["'']?[ \t]*\r?$[\s\S]*?(?=\n\s*- name:|\z)').Value }
    $g = & $entry $groups $target
    $pb = [regex]::Match($g, 'proxies:\s*([\s\S]*?)(?=\n\s*[a-z-]+:|\z)').Groups[1].Value
    $members = @($pb -split "`n" | Where-Object { $_ -match '^\s*-\s*' } | ForEach-Object { ($_ -replace '^\s*-\s*', '').Trim().Trim('"') })
    $all = Get-TopBlock $cfg 'proxies'
    # Only the residential nodes: the jump group may also be a member (「只用跳板」).
    $groupsIn = @($members | Where-Object { -not (& $entry $all $_) -and (& $entry $groups $_) })
    $members = @($members | Where-Object { & $entry $all $_ })
    if ($members.Count -lt 1) {
        # Deployed with 只用跳板 (no residential yet): the jump group is the only member;
        # test 9 switches it to the dead node like in chain mode.
        if ($groupsIn.Count -eq 1) { $info.Mode = 'jump'; $info.Dialer = $groupsIn[0] }
        return $info
    }
    $e = & $entry $all $members[0]
    if (-not $e) { return $info }
    $info.Mode = if ($e -match '(?m)^\s*dialer-proxy:') { 'chain' } else { 'direct' }
    $info.Server = [regex]::Match($e, '(?m)^\s*server:\s*"?([^"\s]+)').Groups[1].Value
    $info.Dialer = [regex]::Match($e, '(?m)^\s*dialer-proxy:\s*"?([^"\r\n]+?)"?\s*$').Groups[1].Value.Trim()
    $info.Servers = @($members | ForEach-Object { [regex]::Match((& $entry $all $_), '(?m)^\s*server:\s*"?([^"\s]+)').Groups[1].Value } |
        Where-Object { $_ } | Select-Object -Unique)
    return $info
}
function Resolve-ServerIPv4([string]$server) {
    if ($server -match '^\d{1,3}(\.\d{1,3}){3}$') { return @($server) }
    # Under TUN the system resolver returns fake-ip (198.18.x), which is not
    # what the core dials. Ask AliDNS (domestic, DIRECT) like the core's
    # proxy-server-nameserver does.
    $body = & "$env:SystemRoot\System32\curl.exe" --noproxy '*' -s --max-time 10 ('https://223.5.5.5/resolve?name=' + $server + '&type=1') 2>$null
    try { $j = (@($body) -join '') | ConvertFrom-Json } catch { return @() }
    return @($j.Answer | Where-Object { $_.type -eq 1 -and [string]$_.data -match '^\d{1,3}(\.\d{1,3}){3}$' } | ForEach-Object { [string]$_.data })
}

# Direct mode has no jump group, so a dead residential is simulated by blocking the
# residential server addresses (all of the exit group's, whichever is in use). The block is a
# WFP filter in a dynamic session of this process: it beats the kill switch's soft permit for
# the core, works whether Windows Firewall is on or off, and is gone when the session closes,
# even if this script is killed. An old test firewall rule from an interrupted run of an
# older version is removed first.
function Test-9Direct($exit) {
    if (-not (Test-Admin)) { Log 'TEST9 SKIP direct mode needs admin'; return $false }
    Get-NetFirewallRule -Group 'ExitLockTest' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    $ips = @($exit.Servers | ForEach-Object { Resolve-ServerIPv4 $_ } | Select-Object -Unique)
    # Do not log the server or its IP; only how many addresses were blocked.
    Log ('TEST9 mode=direct ips=' + $ips.Count)
    if ($ips.Count -eq 0) { Log 'TEST9 SKIP could not resolve the residential server'; return $false }
    if (-not (Wait-Egress 'https://www.baidu.com' 30)) { Log 'TEST9 FAIL baidu does not load even before the block'; return $false }
    $pass = $false
    $block = $null
    try {
        if (-not ('ExitLockWfp.Guard' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'wfp.cs') }
        $block = [ExitLockWfp.Guard]::BlockRemote([string[]]$ips)
        Log 'TEST9 block filter added'
        Start-Sleep -Seconds 2
        $m = Measure-DeadExit
        $pass = $m.Pass
        Log ('TEST9 ' + $(if ($pass) { 'PASS' } else { 'FAIL' }) + ' ' + $m.Text)
    } catch {
        Log ('TEST9 FAIL could not add the block filter: ' + $_.Exception.Message)
        $pass = $false
    } finally {
        if ($block) { $block.Dispose() }
        Log 'TEST9 block filter removed'
        $ok = Wait-Egress 'https://www.google.com/generate_204' 90
        Log ('TEST9 restored=' + $ok)
    }
    return $pass
}

function Test-9 {
    Log 'TEST9 start'
    $exit = Get-ExitInfo
    if ($exit.Mode -eq 'direct') { return (Test-9Direct $exit) }
    if (-not $script:endpoint) { Log 'TEST9 SKIP the core''s API was not found'; return $false }
    # Accept the residential's dialer-proxy group plus the Chinese (跳板/死节点)
    # and the English example profile (Jump/Dead) names, so a fresh machine
    # needs no extra parameters.
    $r = $null
    $gpath = ''
    foreach ($g in @($JumpGroup, $exit.Dialer, '跳板', 'Jump') | Where-Object { $_ } | Select-Object -Unique) {
        $try = Invoke-Pipe ('/proxies/' + $g)
        if ($try.Status -match '200') { $r = $try; $gpath = '/proxies/' + $g; break }
    }
    if (-not $r) { Log ('TEST9 SKIP jump group not found (tried ' + $JumpGroup + '/跳板/Jump)'); return $false }
    $j = $r.Body | ConvertFrom-Json
    $dead = ''
    foreach ($d in @($DeadNode, '死节点', 'Dead') | Select-Object -Unique) {
        if (@($j.all) -contains $d) { $dead = $d; break }
    }
    if (-not $dead) { Log 'TEST9 SKIP no dead node in the jump group; add a socks5 127.0.0.1:1 node named Dead (see config/guard.example.yaml)'; return $false }
    $now = [string]$j.now
    $restore = $now
    if ($now -eq $dead) {
        $alts = @($j.all | Where-Object { $_ -ne $dead })
        if ($alts.Count -gt 0) { $restore = [string]$alts[0] }
    }
    Log ('TEST9 now_len=' + $now.Length + ' restore_len=' + $restore.Length)
    # A domestic site must load before the switch, or the result below means nothing.
    if (-not (Wait-Egress 'https://www.baidu.com' 30)) { Log 'TEST9 FAIL baidu does not load even before the switch'; return $false }
    $pass = $false
    try {
        $put = Invoke-Pipe $gpath 'PUT' ('{"name":"' + $dead + '"}')
        Log ('TEST9 switch status=' + $put.Status)
        Start-Sleep -Seconds 2
        $m = Measure-DeadExit
        $pass = $m.Pass
        # Still on the dead node afterwards? (A core restart would put the old selection back.)
        $still = ''
        $chk = Invoke-Pipe $gpath
        if ($chk.Status -match '200') { try { $still = [string](([string](($chk.Body | ConvertFrom-Json).now)) -eq $dead) } catch { } }
        Log ('TEST9 ' + $(if ($pass) { 'PASS' } else { 'FAIL' }) + ' ' + $m.Text + ' deadKept=' + $still)
    } finally {
        if ($restore) {
            $put2 = Invoke-Pipe $gpath 'PUT' ('{"name":"' + $restore + '"}')
            Log ('TEST9 restore status=' + $put2.Status)
        }
        $ok = Wait-Egress 'https://www.google.com/generate_204' 90
        Log ('TEST9 restored=' + $ok)
    }
    return $pass
}

function Test-10 {
    Log 'TEST10 start'
    if (-not (Test-Admin)) { Log 'TEST10 SKIP not admin'; return $false }
    $svc = Get-Service clash_verge_service -ErrorAction SilentlyContinue
    if (-not $svc) { Log 'TEST10 SKIP no service'; return $false }
    # The watchdog starts a stopped service again after 90 s; this marker tells it to leave it alone.
    $marker = 'C:\Program Files\ExitLock\service-test.txt'
    try { [System.IO.File]::WriteAllText($marker, (Get-Date).ToString('o')) } catch { Log ('TEST10 marker not written: ' + $_.Exception.Message) }
    Stop-Service -Name $svc.Name -Force -ErrorAction SilentlyContinue
    $down = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Seconds 1
        $m = Get-NetAdapter -Name (Get-TunName $tunCfg) -ErrorAction SilentlyContinue
        if (-not $m -or $m.Status -ne 'Up') { $down = $true; break }
    }
    $e = Get-Curl 'https://www.google.com/generate_204'
    # Blocked: the name does not resolve (6: DNS to the router is blocked too), the connection
    # is refused (7) or times out (28).
    $pass = $down -and ($e.Exit -in 6, 7, 28) -and ($e.Code -notmatch '^(204|200)$')
    Log ('TEST10 ' + $(if ($pass) { 'PASS' } else { 'FAIL' }) + ' metaDown=' + $down + ' code=' + $e.Code + ' exit=' + $e.Exit)
    $started = $false
    for ($a = 1; $a -le 3; $a++) {
        Start-Service -Name $svc.Name -ErrorAction SilentlyContinue
        if (Wait-Egress 'https://www.google.com/generate_204' 90) { $started = $true; break }
        Log ('TEST10 start attempt ' + $a + ' failed')
    }
    Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue
    Log ('TEST10 restored=' + $started)
    return $pass
}

# Why the tests must not run now ('' when they may): only while the kill switch's filters are on.
# With protection off, paused, or let through while Clash Verge is closed, a stopped or ended core
# would let programs out with the real IP. $Now in UTC.
function Get-NotRunReason([string]$GuardDir, [datetime]$Now) {
    if (-not (Test-Path -LiteralPath (Join-Path $GuardDir 'watchdog.ps1'))) { return 'protection is not deployed' }
    if (Test-Path -LiteralPath (Join-Path $GuardDir 'off.flag')) { return 'protection is off' }
    if (Test-Path -LiteralPath (Join-Path $GuardDir 'verge-closed.txt')) { return 'the filters are off while Clash Verge is closed' }
    $pauseFile = Join-Path $GuardDir 'pause-until.txt'
    if (-not (Test-Path -LiteralPath $pauseFile)) { return '' }
    $until = $null
    try { $until = [datetime]::Parse(([IO.File]::ReadAllText($pauseFile)).Trim(), [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() } catch { }
    # A pause that is over or makes no sense ends at the watchdog's next run (a minute at most).
    if ($until -and $until -gt $Now) { return 'protection is paused' }
    return 'a pause is ending; run it again in a minute'
}

# ExitLock's own core: its TUN is up.
function Test-CoreTunUp {
    return [bool](Get-NetAdapter -Name (Get-TunName '') -ErrorAction SilentlyContinue | Where-Object { [string]$_.Status -eq 'Up' })
}

# Test 10 with ExitLock's own core: its task stopped and its process ended. The watchdog's start
# mutex is held meanwhile, so the watchdog does not start the core again during the test.
function Test-10Builtin {
    Log 'TEST10 start (ExitLock core)'
    if (-not (Test-Admin)) { Log 'TEST10 SKIP not admin'; return $false }
    $task = [string]$script:coreHost.task
    $procs = @($script:coreHost.coreproc)
    $mutex = Enter-CoreStartMutex 30000
    if (-not $mutex) { Log 'TEST10 SKIP the core is being started or updated; run it again in a minute'; return $false }
    $pass = $false
    try {
        try { Stop-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue } catch { }
        Get-Process -Name $procs -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        $down = $false
        for ($i = 0; $i -lt 30; $i++) {
            Start-Sleep -Seconds 1
            if (-not (Get-Process -Name $procs -ErrorAction SilentlyContinue) -and -not (Test-CoreTunUp)) { $down = $true; break }
        }
        $e = Get-Curl 'https://www.google.com/generate_204'
        # Blocked as in Test-10: the name does not resolve (6), refused (7) or timed out (28).
        $pass = $down -and ($e.Exit -in 6, 7, 28) -and ($e.Code -notmatch '^(204|200)$')
        Log ('TEST10 ' + $(if ($pass) { 'PASS' } else { 'FAIL' }) + ' coreDown=' + $down + ' code=' + $e.Code + ' exit=' + $e.Exit)
    } finally {
        $started = $false
        for ($a = 1; $a -le 3 -and -not $started; $a++) {
            try { Start-ScheduledTask -TaskName $task -ErrorAction Stop } catch { Log ('TEST10 start attempt ' + $a + ': ' + $_.Exception.Message) }
            if (Wait-Egress 'https://www.google.com/generate_204' 90) { $started = $true } else { Log ('TEST10 start attempt ' + $a + ' failed') }
        }
        $mutex.ReleaseMutex()
        $mutex.Dispose()
        Log ('TEST10 restored=' + $started)
    }
    return $pass
}

# Test 13 (ExitLock's own core, in 11's place): the core's process ended without warning, as in a
# crash. Nothing may go out while it is gone, and the watchdog (every minute) has to start it again
# by itself: this test starts it only when that has not happened within 150 s, and fails then.
function Test-13 {
    Log 'TEST13 start'
    if (-not (Test-Admin)) { Log 'TEST13 SKIP not admin'; return $false }
    $task = [string]$script:coreHost.task
    $procs = @($script:coreHost.coreproc)
    if (-not (Wait-Egress 'https://www.google.com/generate_204' 30)) { Log 'TEST13 FAIL no overseas access even before the core was ended'; return $false }
    $ended = Get-Date
    Get-Process -Name $procs -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    $down = $false
    for ($i = 0; $i -lt 15 -and -not $down; $i++) {
        Start-Sleep -Seconds 1
        $down = -not (Test-CoreTunUp)
    }
    $e = Get-Curl 'https://www.google.com/generate_204'
    $blocked = $down -and ($e.Exit -in 6, 7, 28) -and ($e.Code -notmatch '^(204|200)$')
    $back = $false
    while (((Get-Date) - $ended).TotalSeconds -lt 150) {
        if ((Get-Process -Name $procs -ErrorAction SilentlyContinue) -and (Test-CoreTunUp)) {
            $back = Wait-Egress 'https://www.google.com/generate_204' 60
            break
        }
        Start-Sleep -Seconds 2
    }
    $took = [int]((Get-Date) - $ended).TotalSeconds
    $pass = $blocked -and $back
    Log ('TEST13 ' + $(if ($pass) { 'PASS' } else { 'FAIL' }) + ' coreDown=' + $down + ' code=' + $e.Code + ' exit=' + $e.Exit +
        ' startedAgain=' + $back + ' after=' + $took + 's')
    if ($back) { Log 'TEST13 restored=True'; return $pass }
    # The watchdog did not start it: started here, so the network comes back.
    $mutex = Enter-CoreStartMutex 30000
    try { Start-ScheduledTask -TaskName $task -ErrorAction Stop } catch { Log ('TEST13 start: ' + $_.Exception.Message) }
    finally { if ($mutex) { $mutex.ReleaseMutex(); $mutex.Dispose() } }
    $ok = Wait-Egress 'https://www.google.com/generate_204' 90
    Log ('TEST13 restored=' + $ok)
    return $pass
}

Log 'disruptive start'
$script:endpoint = ''
$script:secret = ''
$script:cfgText = ''
if ($script:coreHost -and -not $builtin) {
    # Another client's core: its service and window are its own.
    Log ('disruptive: not for ' + $script:coreHost.name + '; it supports Clash Verge and ExitLock''s own core')
    exit 1
}
$why = Get-NotRunReason 'C:\Program Files\ExitLock' ([datetime]::UtcNow)
if ($why) {
    Log ('disruptive: not run, ' + $why)
    $skip = if ($builtin) { '13', '9', '10' } else { '11', '9', '10' }
    foreach ($n in $skip) { Log ('TEST' + $n + ' SKIP ' + $why) }
    exit 1
}
Get-PipeInfo
$results = @()
if ($builtin) {
    if ($Only -eq 'all' -or $Only -eq '13' -or $Only -eq '11') { $results += [pscustomobject]@{ Name = '13'; Pass = (Test-13) } }
} elseif ($Only -eq 'all' -or $Only -eq '11') { $results += [pscustomobject]@{ Name = '11'; Pass = (Test-11) } }
if ($Only -eq 'all' -or $Only -eq '9') { $results += [pscustomobject]@{ Name = '9'; Pass = (Test-9) } }
if ($Only -eq 'all' -or $Only -eq '10') { $results += [pscustomobject]@{ Name = '10'; Pass = $(if ($builtin) { Test-10Builtin } else { Test-10 }) } }
foreach ($r in $results) { Log ('RESULT ' + $r.Name + ' ' + $(if ($r.Pass) { 'PASS' } else { 'FAIL' })) }
if (@($results | Where-Object { -not $_.Pass }).Count -gt 0) { exit 1 }
exit 0
