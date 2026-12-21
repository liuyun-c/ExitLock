# Regression test for the share-link parser and profile builder.
# Builds ExitLock.exe, turns each case below into a profile with --make-profile,
# then validates it with the built-in core ("exitlock-mihomo -t") when installed.
# All links and keys here are fake (example.com / documentation IP ranges).
#   powershell -NoProfile -ExecutionPolicy Bypass -File app\test.ps1
#   ... -Core <mihomo.exe>   validate with this core instead of the installed built-in one
#                            (CI); the run fails if it is missing. Missing geodata is downloaded by the core.
param([switch]$NoBuild, [string]$Core)
$ErrorActionPreference = 'Stop'
$app = $PSScriptRoot
if (-not $NoBuild) {
    & dotnet build (Join-Path $app 'ExitLock.csproj') -c Release -nologo -v q --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'build failed' }
}
$exe = Join-Path $app 'bin\Release\net48\ExitLock.exe'
$work = Join-Path $app 'bin\test'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $work | Out-Null

$reality = 'zHMiucPX2IoJ1sBsU26BgttCd7fV_aVOz71OD_GNvwM'
$vmess = 'eyJ2IjoiMiIsInBzIjoiVk0tV1MiLCJhZGQiOiJ2bS5leGFtcGxlLmNvbSIsInBvcnQiOiI0NDMiLCJpZCI6IjExMTExMTExLTIyMjItMzMzMy00NDQ0LTU1NTU1NTU1NTU1NSIsImFpZCI6IjAiLCJzY3kiOiJhdXRvIiwibmV0Ijoid3MiLCJ0eXBlIjoibm9uZSIsImhvc3QiOiJ2bS5leGFtcGxlLmNvbSIsInBhdGgiOiIvdiIsInRscyI6InRscyIsInNuaSI6InZtLmV4YW1wbGUuY29tIn0='
$cases = [ordered]@{
    'chain-hy2-vless-reality' = @(
        'mode=chain',
        'jump=hysteria2://p%40ss:word@hy.example.com:443/?sni=hy.example.com&obfs=salamander&obfs-password=ob#HY2%20Tokyo',
        "jump=vless://11111111-2222-3333-4444-555555555555@203.0.113.10:443?encryption=none&flow=xtls-rprx-vision&security=reality&sni=www.microsoft.com&fp=chrome&pbk=$reality&sid=ab12&type=tcp#VLESS-R",
        'residential=192.0.2.5:1080:user1:p:ss"x')
    'chain-trojan-ws-ss-noauth' = @(
        'mode=chain',
        'jump=trojan://pass@tj.example.com:443?sni=tj.example.com&type=ws&path=%2Fws&host=cdn.example.com#TJ',
        'jump=ss://YWVzLTI1Ni1nY206c2VjcmV0@198.51.100.7:8388#SS',
        'residential=192.0.2.5:1080')
    'chain-vmess-ws-tls' = @('mode=chain', "jump=vmess://$vmess", 'residential=socks5://a:b@192.0.2.5:1080')
    'direct-domain' = @('mode=direct', 'residential=socks5://u%40x:pw@res.example.com:1080')
    # v2rayN share links: Base64 user:pass with a remark, and the whole user:pass@host:port in Base64.
    'direct-socks-share-link' = @('mode=direct', 'residential=socks://dXNlcjE6cEBzcw==@192.0.2.5:1080#Res%20A')
    'direct-socks-share-link-b64' = @('mode=direct', 'residential=socks://dTI6cHdAMTkyLjAuMi42OjEwODE=#Res')
    # 只用跳板: no residential yet; Overseas holds the Jump group.
    'jump-only' = @(
        'mode=jump',
        'jump=hysteria2://p%40ss:word@hy.example.com:443/?sni=hy.example.com&obfs=salamander&obfs-password=ob#HY2%20Tokyo',
        "jump=vless://11111111-2222-3333-4444-555555555555@203.0.113.10:443?encryption=none&flow=xtls-rprx-vision&security=reality&sni=www.microsoft.com&fp=chrome&pbk=$reality&sid=ab12&type=tcp#VLESS-R")
    # TUIC v5 (uuid:password, alpn list, congestion control) and AnyTLS.
    'chain-tuic-anytls' = @(
        'mode=chain',
        'jump=tuic://11111111-2222-3333-4444-555555555555:p%40ss@tuic.example.com:443?sni=tuic.example.com&alpn=h3,h2&congestion_control=BBR&udp_relay_mode=quic#TUIC',
        'jump=anytls://any-pass@198.51.100.9:8443?sni=www.example.com&insecure=1#AnyTLS',
        'residential=192.0.2.5:1080:u:p')
    # Transports: raw (Xray's name for tcp), httpupgrade (ws with v2ray-http-upgrade), xhttp (VLESS only).
    'chain-vless-transports' = @(
        'mode=chain',
        'jump=vless://11111111-2222-3333-4444-555555555555@raw.example.com:443?encryption=none&security=tls&sni=raw.example.com&type=raw#RAW',
        'jump=vless://11111111-2222-3333-4444-555555555555@hu.example.com:443?encryption=none&security=tls&sni=hu.example.com&type=httpupgrade&path=%2Fup&host=cdn.example.com#HU',
        'jump=vless://11111111-2222-3333-4444-555555555555@xh.example.com:443?encryption=none&security=tls&sni=xh.example.com&type=xhttp&path=%2Fxh&host=xh.example.com&mode=packet-up#XH',
        'residential=192.0.2.5:1080:u:p')
    # Residential HTTP proxies: http:// (type http) and https:// (type http with tls).
    'chain-http-residential' = @(
        'mode=chain',
        'jump=hysteria2://a@one.example.com:443#H',
        'residential=http://user1:p%40ss@192.0.2.5:8080')
    'direct-https-residential' = @('mode=direct', 'residential=https://u%40x:pw@res.example.com:8443')
    'same-names-get-suffix' = @(
        'mode=chain',
        'jump=hysteria2://a@one.example.com:443#Jump',
        'jump=hysteria2://b@two.example.com:443#Jump',
        'residential=192.0.2.5:1080:u:p')
}
$mustFail = [ordered]@{
    'unsupported-scheme' = @('mode=chain', 'jump=ssr://x@h.example.com:1#t', 'residential=192.0.2.5:1080:a:b')
    'tuic-v4-token' = @('mode=chain', 'jump=tuic://sometoken@h.example.com:443#t', 'residential=192.0.2.5:1080:a:b')
    'anytls-without-password' = @('mode=chain', 'jump=anytls://h.example.com:443#t', 'residential=192.0.2.5:1080:a:b')
    'bad-uuid' = @('mode=chain', 'jump=vless://nope@h.example.com:443?security=reality&pbk=x', 'residential=192.0.2.5:1080:a:b')
    'user-without-pass' = @('mode=direct', 'residential=192.0.2.5:1080:onlyuser')
    'chain-without-jump' = @('mode=chain', 'residential=192.0.2.5:1080:a:b')
    'jump-without-jump' = @('mode=jump')
    'jump-with-residential' = @('mode=jump', 'jump=hysteria2://a@one.example.com:443#H', 'residential=192.0.2.5:1080:a:b')
    'direct-without-residential' = @('mode=direct')
    'trojan-xhttp' = @('mode=chain', 'jump=trojan://pass@tj.example.com:443?sni=tj.example.com&type=xhttp#TJ', 'residential=192.0.2.5:1080:a:b')
    'residential-web-address' = @('mode=direct', 'residential=https://sub.example.com/api/v1/client?token=x')
    'residential-ftp' = @('mode=direct', 'residential=ftp://u:p@192.0.2.5:21')
}

if ($Core) {
    if (-not (Test-Path -LiteralPath $Core)) { throw "core not found: $Core" }
    $core = $Core
} else {
    $core = @("$env:ProgramFiles\ExitLock\core\exitlock-mihomo.exe", (Join-Path (Split-Path $app -Parent) 'core\exitlock-mihomo.exe')) |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
$home2 = Join-Path $work 'core-home'
New-Item -ItemType Directory -Force $home2 | Out-Null
$geoHome = Join-Path $env:ProgramData 'ExitLock\core'
foreach ($f in 'geosite.dat', 'geoip.dat', 'Country.mmdb', 'ASN.mmdb') {
    if (Test-Path (Join-Path $geoHome $f)) { Copy-Item (Join-Path $geoHome $f) $home2 }
}
if (-not $core) { Write-Host 'exitlock-mihomo.exe not found: profiles are generated but not validated by the core' }

function Invoke-Case([string]$name, [string[]]$lines) {
    $in = Join-Path $work "$name.txt"
    $out = Join-Path $work "$name.yaml"
    Set-Content -LiteralPath $in -Value $lines -Encoding UTF8
    # CreateProcess directly: Start-Process (ShellExecute) sometimes stalls here.
    $psi = New-Object System.Diagnostics.ProcessStartInfo($exe, ('--make-profile "' + $in + '" "' + $out + '"'))
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit(30000)) { $p.Kill(); return @{ Code = -1; Out = $out } }
    return @{ Code = $p.ExitCode; Out = $out }
}

$fail = 0
foreach ($k in $cases.Keys) {
    $r = Invoke-Case $k $cases[$k]
    if ($r.Code -ne 0) { Write-Host "FAIL $k : make-profile exit $($r.Code) $(Get-Content ($r.Out + '.error.txt') -Raw -Encoding UTF8 -ErrorAction SilentlyContinue)"; $fail++; continue }
    $text = Get-Content $r.Out -Raw -Encoding UTF8
    if ($text -match '<[A-Z0-9_]+>') { Write-Host "FAIL $k : placeholder left"; $fail++; continue }
    if ($k -like 'chain*' -or $k -like 'same*') {
        if ($text -notmatch 'dialer-proxy: "Jump"') { Write-Host "FAIL $k : no dialer-proxy"; $fail++; continue }
    } elseif ($text -match 'dialer-proxy') { Write-Host "FAIL $k : direct has dialer-proxy"; $fail++; continue }
    if ($k -eq 'jump-only' -and ($text -match 'ResidentialSOCKS5' -or
        $text -notmatch '(?m)^  - name: "Overseas"\r?\n    type: select\r?\n    proxies:\r?\n      - "Jump"\r?\n(?!      - )' -or
        $text -match 'IP-CIDR,[^,]+/32,Jump' -or $text -notmatch '\(jump-only\)')) {
        Write-Host "FAIL $k : residential left, or Overseas is not just the Jump group"; $fail++; continue
    }
    if ($k -eq 'direct-socks-share-link' -and ($text -notmatch 'username: "user1"' -or $text -notmatch 'password: "p@ss"' -or $text -notmatch 'port: 1080')) {
        Write-Host "FAIL $k : the Base64 user:pass or the port behind the remark was not read"; $fail++; continue
    }
    if ($k -eq 'direct-socks-share-link-b64' -and ($text -notmatch 'username: "u2"' -or $text -notmatch 'server: "192\.0\.2\.6"' -or $text -notmatch 'port: 1081')) {
        Write-Host "FAIL $k : the Base64 link was not read"; $fail++; continue
    }
    if ($text -notmatch '(?m)^sniffer:\r?\n  enable: true\r?\n' -or $text -notmatch '(?m)^  proxy-server-nameserver:\r?\n    - https://') {
        Write-Host "FAIL $k : no sniffer block, or the proxy servers' names are not resolved over DoH"; $fail++; continue
    }
    if ($k -eq 'chain-tuic-anytls' -and ($text -notmatch 'type: tuic' -or $text -notmatch 'password: "p@ss"' -or $text -notmatch 'alpn: \["h3", "h2"\]' -or
        $text -notmatch 'congestion-controller: "bbr"' -or $text -notmatch 'udp-relay-mode: "quic"' -or $text -notmatch 'type: anytls' -or
        $text -notmatch 'sni: "www\.example\.com"' -or $text -notmatch '(?s)type: anytls.*?skip-cert-verify: true')) {
        Write-Host "FAIL $k : the TUIC or AnyTLS fields were not read"; $fail++; continue
    }
    if ($k -eq 'chain-vless-transports' -and ($text -notmatch '(?s)name: "RAW".*?network: tcp' -or
        $text -notmatch '(?s)name: "HU".*?network: ws.*?path: "/up".*?Host: "cdn\.example\.com".*?v2ray-http-upgrade: true' -or
        $text -notmatch '(?s)name: "XH".*?network: xhttp.*?xhttp-opts:.*?path: "/xh".*?host: "xh\.example\.com".*?mode: "packet-up"')) {
        Write-Host "FAIL $k : raw, httpupgrade or xhttp was not written as expected"; $fail++; continue
    }
    if ($k -eq 'chain-http-residential' -and ($text -notmatch '(?m)^  - name: "ResidentialSOCKS5"\r?\n    type: http\r?\n    server: "192\.0\.2\.5"' -or
        $text -match '(?s)type: http\r?\n    tls: true' -or $text -notmatch 'password: "p@ss"' -or $text -notmatch 'port: 8080')) {
        Write-Host "FAIL $k : the HTTP residential was not written as type http"; $fail++; continue
    }
    if ($k -eq 'direct-https-residential' -and ($text -notmatch '(?m)^  - name: "ResidentialSOCKS5"\r?\n    type: http\r?\n    tls: true\r?\n' -or
        $text -notmatch 'username: "u@x"' -or $text -notmatch 'DOMAIN,res\.example\.com,DIRECT')) {
        Write-Host "FAIL $k : the HTTPS residential was not written as type http with tls"; $fail++; continue
    }
    if ($k -eq 'same-names-get-suffix' -and ($text -notmatch 'name: "Jump-2"' -or $text -notmatch 'name: "Jump-3"')) {
        Write-Host "FAIL $k : reserved/duplicate names not renamed"; $fail++; continue
    }
    if ($core) {
        $t = & $core -d $home2 -f $r.Out -t 2>&1 | Out-String
        if ($t -notmatch 'test is successful') { Write-Host "FAIL $k : core rejected: $(($t -split "`n" | Select-String 'level=(error|fatal)' | Select-Object -Last 1))"; $fail++; continue }
    }
    Write-Host "PASS $k"
}
foreach ($k in $mustFail.Keys) {
    $r = Invoke-Case $k $mustFail[$k]
    if ($r.Code -eq 0) { Write-Host "FAIL $k : expected an error"; $fail++ } else { Write-Host "PASS $k (rejected: $((Get-Content ($r.Out + '.error.txt') -Raw -Encoding UTF8).Trim()))" }
}

# Node manager ("管理节点", --edit-profile): edits applied to the profiles generated
# above and to testdata\cn-profile.yaml (Chinese group names, unquoted, like an
# AI deploy). Each case checks the masked summary and, when available, the core.
function Invoke-Edit([string]$name, [string]$in, [string[]]$ops) {
    $opsFile = Join-Path $work "$name.ops"
    $out = Join-Path $work "$name.yaml"
    Set-Content -LiteralPath $opsFile -Value $ops -Encoding UTF8
    $psi = New-Object System.Diagnostics.ProcessStartInfo($exe, ('--edit-profile "' + $opsFile + '" "' + $in + '" "' + $out + '"'))
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit(30000)) { $p.Kill(); return @{ Code = -1; Out = $out } }
    return @{ Code = $p.ExitCode; Out = $out }
}
$chainYaml = Join-Path $work 'chain-hy2-vless-reality.yaml'
$directYaml = Join-Path $work 'direct-domain.yaml'
$cnYaml = Join-Path $app 'testdata\cn-profile.yaml'
# A chain profile where one of the user's own rules targets the jump group: switching to direct must refuse.
$customYaml = Join-Path $work 'chain-custom-rule.yaml'
if (Test-Path $chainYaml) {
    [IO.File]::WriteAllText($customYaml, ((Get-Content $chainYaml -Raw -Encoding UTF8) -replace "(?m)^rules:\n", "rules:`n  - DOMAIN-SUFFIX,example.org,Jump`n"), (New-Object Text.UTF8Encoding($false)))
}
# A chain profile whose exit group picks a residential by itself (url-test): adding a second exit must refuse.
$urlTestYaml = Join-Path $work 'chain-urltest-exit.yaml'
if (Test-Path $chainYaml) {
    $t = (Get-Content $chainYaml -Raw -Encoding UTF8) -replace '(name: "?Overseas"?\r?\n\s+type: )select', '$1url-test'
    if ($t -notmatch 'type: url-test') { throw 'could not build the url-test fixture' }
    [IO.File]::WriteAllText($urlTestYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# A profile made before the templates had UDP rules: the generated chain profile without them.
$noUdpYaml = Join-Path $work 'chain-no-udp-rules.yaml'
if (Test-Path $chainYaml) {
    $t = (Get-Content $chainYaml -Raw -Encoding UTF8) -replace '(?m)^  - (AND,\(\(NETWORK,UDP\),\(DST-PORT,123\),\(OR,[^\r\n]*\)\)\),DIRECT|AND,\(\(NETWORK,UDP\),\(GEOSITE,geolocation-!cn\)\),REJECT|AND,\(\(NETWORK,UDP\),\(DST-PORT,3478[^\r\n]*,REJECT|NETWORK,UDP,REJECT)\r?\n', ''
    if ($t -match 'NETWORK,UDP') { throw 'could not build the no-UDP-rules fixture' }
    [IO.File]::WriteAllText($noUdpYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# The same for the direct template.
$noUdpDirectYaml = Join-Path $work 'direct-no-udp-rules.yaml'
if (Test-Path $directYaml) {
    $t = (Get-Content $directYaml -Raw -Encoding UTF8) -replace '(?m)^  - (AND,\(\(NETWORK,UDP\),\(DST-PORT,123\),\(OR,[^\r\n]*\)\)\),DIRECT|AND,\(\(NETWORK,UDP\),\(GEOSITE,geolocation-!cn\)\),REJECT|AND,\(\(NETWORK,UDP\),\(DST-PORT,3478[^\r\n]*,REJECT|NETWORK,UDP,REJECT)\r?\n', ''
    if ($t -match 'NETWORK,UDP') { throw 'could not build the no-UDP-rules fixture (direct)' }
    [IO.File]::WriteAllText($noUdpDirectYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# A profile from before the STUN rule: UDP to STUN ports in China went DIRECT.
$stunOpenYaml = Join-Path $work 'chain-stun-open.yaml'
if (Test-Path $chainYaml) {
    $t = (Get-Content $chainYaml -Raw -Encoding UTF8) -replace '(?m)^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,3478[^\r\n]*,REJECT\r?\n', ''
    if ($t -match 'DST-PORT,3478') { throw 'could not build the STUN-open fixture' }
    [IO.File]::WriteAllText($stunOpenYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# A profile from 0.17.0: the STUN rule sat after the domestic DIRECT rules (bilibili.com ...), so UDP to
# stun.chat.bilibili.com:3478 went DIRECT. The generated profile with the rule moved back down.
$stunLateYaml = Join-Path $work 'chain-stun-late.yaml'
if (Test-Path $chainYaml) {
    $t = Get-Content $chainYaml -Raw -Encoding UTF8
    $m = [regex]::Match($t, '(?m)^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,3478[^\r\n]*\r?\n')
    if (-not $m.Success) { throw 'could not build the STUN-late fixture' }
    $t = $t.Remove($m.Index, $m.Length)
    $geo = [regex]::Match($t, '(?m)^  - AND,\(\(NETWORK,UDP\),\(GEOSITE,geolocation-!cn\)\),REJECT\r?\n')
    if (-not $geo.Success) { throw 'could not build the STUN-late fixture' }
    $t = $t.Insert($geo.Index + $geo.Length, $m.Value)
    if ($t -notmatch '(?m)GEOSITE,geolocation-!cn\)\),REJECT\r?\n  - AND,\(\(NETWORK,UDP\),\(DST-PORT,3478') { throw 'could not build the STUN-late fixture' }
    [IO.File]::WriteAllText($stunLateYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# A profile without the domestic DIRECT domain rules (bilibili/weixin) and without the STUN rule: with strict
# mode on, the STUN rule must not go inside the strict block (its first rule, the domestic IP check, is DIRECT).
$strictNoStunYaml = Join-Path $work 'chain-strict-no-stun.yaml'
if (Test-Path $chainYaml) {
    $t = (Get-Content $chainYaml -Raw -Encoding UTF8) -replace '(?m)^  - DOMAIN-SUFFIX,(bilibili\.com|bilivideo\.com|hdslb\.com|weixin\.qq\.com|wechat\.com|weixin\.com|wx\.qq\.com),DIRECT\r?\n', ''
    $t = [regex]::Replace($t, '(?m)^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,3478[^\r\n]*,REJECT\r?\n', '')
    if ($t -match 'DOMAIN-SUFFIX,bilibili' -or $t -match 'DST-PORT,3478') { throw 'could not build the strict-no-STUN fixture' }
    [IO.File]::WriteAllText($strictNoStunYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# A profile from 0.14 and earlier: any UDP to port 123 went DIRECT.
$wideNtpYaml = Join-Path $work 'chain-wide-ntp.yaml'
if (Test-Path $chainYaml) {
    $t = (Get-Content $chainYaml -Raw -Encoding UTF8) -replace '(?m)^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,123\),\(OR,[^\r\n]*\)\)\),DIRECT\r?$', '  - AND,((NETWORK,UDP),(DST-PORT,123)),DIRECT'
    if ($t -notmatch '(?m)^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,123\)\),DIRECT') { throw 'could not build the wide-NTP fixture' }
    [IO.File]::WriteAllText($wideNtpYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# A profile made before the templates had a sniffer block: the generated chain profile without it.
$noSnifferYaml = Join-Path $work 'chain-no-sniffer.yaml'
if (Test-Path $chainYaml) {
    $t = (Get-Content $chainYaml -Raw -Encoding UTF8) -replace '(?ms)^sniffer:\r?\n.*?\r?\n\r?\n(?=dns:)', ''
    if ($t -match '(?m)^sniffer:') { throw 'could not build the no-sniffer fixture' }
    [IO.File]::WriteAllText($noSnifferYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# The layout an earlier dev build wrote for "use a jump directly": jump nodes listed in the exit group one by one.
# Deployed with 只用跳板 (no residential), and the same without the dead node: not an ExitLock profile then.
$jumpYaml = Join-Path $work 'jump-only.yaml'
$noDeadYaml = Join-Path $work 'jump-only-no-dead.yaml'
if (Test-Path $jumpYaml) {
    $t = (Get-Content $jumpYaml -Raw -Encoding UTF8) -replace '(?m)^      - "Dead"\r?\n', ''
    if ($t -match '      - "Dead"') { throw 'could not build the no-dead-node fixture' }
    [IO.File]::WriteAllText($noDeadYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# A profile made by 0.9: the Claude group, but no ChatGPT and Gemini groups or rules (their sites went through the catch-all rules).
$v090Yaml = Join-Path $work 'chain-090-claude-only.yaml'
if (Test-Path $chainYaml) {
    $t = (Get-Content $chainYaml -Raw -Encoding UTF8) -replace '(?m)^  - name: "(ChatGPT|Gemini)"\r?\n    type: select\r?\n    proxies:\r?\n      - "Overseas"\r?\n      - REJECT\r?\n', ''
    $t = $t -replace '(?m)^  - DOMAIN-SUFFIX,[a-z0-9.-]+,(ChatGPT|Gemini)\r?\n', ''
    if ($t -match 'ChatGPT|Gemini' -or $t -notmatch 'name: "Claude"') { throw 'could not build the 0.9 fixture' }
    [IO.File]::WriteAllText($v090Yaml, $t, (New-Object Text.UTF8Encoding($false)))
}
# A profile made before the templates had the Claude group: Claude's rules straight to the exit group, no AI groups at all.
$noGateYaml = Join-Path $work 'chain-no-claude-group.yaml'
if (Test-Path $v090Yaml) {
    $t = (Get-Content $v090Yaml -Raw -Encoding UTF8) -replace '(?m)^(  #.*\r?\n)*  - name: "Claude"\r?\n    type: select\r?\n    proxies:\r?\n      - "Overseas"\r?\n      - REJECT\r?\n', ''
    $t = $t -replace '(?m)^(  - DOMAIN-SUFFIX,[a-z.]+),Claude(\r?)$', '$1,Overseas$2'
    if ($t -match 'name: "Claude"' -or $t -match ',Claude\r?$') { throw 'could not build the no-Claude-group fixture' }
    [IO.File]::WriteAllText($noGateYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
$legacyYaml = Join-Path $work 'chain-legacy-jump-members.yaml'
if (Test-Path $chainYaml) {
    $t = (Get-Content $chainYaml -Raw -Encoding UTF8) -replace '(      - "ResidentialSOCKS5"\r?\n)', ('$1' + "      - `"HY2 Tokyo`"`n      - `"VLESS-R`"`n")
    if ($t -notmatch '- "ResidentialSOCKS5"\r?\n\s+- "HY2 Tokyo"\r?\n\s+- "VLESS-R"') { throw 'could not build the legacy fixture' }
    [IO.File]::WriteAllText($legacyYaml, $t, (New-Object Text.UTF8Encoding($false)))
}
$edits = [ordered]@{
    'edit-add-jump-and-routes' = @($chainYaml,
        @('add-jump=trojan://pass@tj.example.com:443?sni=tj.example.com#TJ', 'add-route=198.51.100.20', 'add-route=res2.example.com', 'add-route=203.0.113.9:1080:a:b'),
        @('jumps=HY2 Tokyo\(hysteria2\),VLESS-R\(vless\),TJ\(trojan\),Dead\(dead\)$', 'routes=192\.x\.x\.5\(exit\),198\.x\.x\.20,\*\.example\.com,203\.x\.x\.9$'))
    # Several residential addresses at once (the list pasted into 管理节点): commas, semicolons and spaces split them.
    'edit-add-routes-batch' = @($chainYaml,
        @('add-routes=198.51.100.20, 198.51.100.21;res2.example.com  203.0.113.9:1080:a:b'),
        @('routes=192\.x\.x\.5\(exit\),198\.x\.x\.20,198\.x\.x\.21,\*\.example\.com,203\.x\.x\.9$', 'changes=4$'))
    # A pasted list with the exit address again, a repeat and something that is not an address: only the new address is added.
    'edit-add-routes-batch-mixed' = @($chainYaml,
        @('add-routes=192.0.2.5,not-an-address,198.51.100.22,198.51.100.22'),
        @('routes=192\.x\.x\.5\(exit\),198\.x\.x\.22$', 'changes=1$'))
    'edit-duplicate-name-gets-suffix' = @($chainYaml, @('add-jump=hysteria2://x@other.example.com:443#VLESS-R'), @('jumps=.*,VLESS-R-2\(hysteria2\),Dead\(dead\)$'))
    # Another account (password) on a jump's server is a jump of its own; the same account is refused below.
    'edit-same-server-other-account' = @($chainYaml, @('add-jump=hysteria2://other@hy.example.com:443#Again'), @('jumps=.*,Again\(hysteria2\),Dead\(dead\)$', 'changes=1$'))
    'edit-remove-jump' = @($chainYaml, @('remove-jump=VLESS-R'), @('jumps=HY2 Tokyo\(hysteria2\),Dead\(dead\)$'))
    'edit-exit-keeps-old-route' = @($chainYaml, @('exit=203.0.113.50:2080:u2:p2'), @('mode=chain', 'exit=203\.x\.x\.50:2080 user=set', 'routes=192\.x\.x\.5,203\.x\.x\.50\(exit\)$'))
    'edit-direct' = @($directYaml, @('add-route=198.51.100.30', 'exit=198.51.100.31:1080'), @('mode=direct', 'user=none', 'routes=\*\.example\.com,198\.x\.x\.30,198\.x\.x\.31\(exit\)$'))
    'edit-cn-profile' = @($cnYaml,
        @('add-jump=ss://YWVzLTI1Ni1nY206c2VjcmV0@198.51.100.7:8388#SS-new', 'add-route=198.51.100.88', 'exit=203.0.113.60:9000:x:y', 'remove-jump=Gold'),
        @('mode=chain', 'jumps=[^,]+\(vless\),SS-new\(ss\),[^,]+\(dead\)$', 'routes=192\.x\.x\.77,198\.x\.x\.88,203\.x\.x\.60\(exit\)$'))
    # Switching modes keeps the exit and every residential route, and matches the other template's layout.
    'edit-chain-to-direct' = @($chainYaml, @('add-route=198.51.100.20', 'to-direct=1'),
        @('mode=direct', 'jumpGroup=$', 'jumps=$', 'routes=192\.x\.x\.5\(exit\),198\.x\.x\.20$', 'proxies=ResidentialSOCKS5$', 'groups=Overseas,Claude,ChatGPT,Gemini$'))
    'edit-direct-to-chain' = @($directYaml, @('add-route=198.51.100.30', 'to-chain=hysteria2://a@hy.example.com:443#HY2 | trojan://p@tj.example.com:443#TJ'),
        @('mode=chain', 'jumpGroup=Jump$', 'jumps=HY2\(hysteria2\),TJ\(trojan\),Dead\(dead\)$', 'routes=\*\.example\.com\(exit\),198\.x\.x\.30$',
          'proxies=HY2,TJ,ResidentialSOCKS5,Dead$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$'))
    'edit-cn-to-direct-and-back' = @($cnYaml, @('to-direct=1', 'to-chain=ss://YWVzLTI1Ni1nY206c2VjcmV0@198.51.100.7:8388#SS-new', 'add-jump=hysteria2://x@hy2.example.com:443#H2'),
        @('mode=chain', 'jumpGroup=\u8DF3\u677F$', 'jumps=SS-new\(ss\),H2\(hysteria2\),\u6B7B\u8282\u70B9\(dead\)$', 'routes=192\.x\.x\.77\(exit\)$', 'groups=\u8DF3\u677F,\u6D77\u5916\u51FA\u53E3$'))
    # Several residential exits in one select group (one in use at a time), all through the same jump.
    'edit-add-exit' = @($chainYaml, @('add-exit=203.0.113.70:2080:u3:p3', 'add-exit=192.0.2.5:1080:other-user:pw'),
        @('mode=chain', 'exits=ResidentialSOCKS5\(192\.x\.x\.5:1080\),ResidentialSOCKS5-2\(203\.x\.x\.70:2080\),ResidentialSOCKS5-3\(192\.x\.x\.5:1080\)$',
          'routes=192\.x\.x\.5\(exit\),203\.x\.x\.70\(exit\)$', 'proxies=HY2 Tokyo,VLESS-R,ResidentialSOCKS5,ResidentialSOCKS5-2,ResidentialSOCKS5-3,Dead$'))
    'edit-remove-exit-keeps-route' = @($chainYaml, @('add-exit=203.0.113.70:2080:u3:p3', 'remove-exit=ResidentialSOCKS5'),
        @('exitName=ResidentialSOCKS5-2$', 'exits=ResidentialSOCKS5-2\(203\.x\.x\.70:2080\)$', 'routes=192\.x\.x\.5,203\.x\.x\.70\(exit\)$', 'proxies=HY2 Tokyo,VLESS-R,ResidentialSOCKS5-2,Dead$'))
    'edit-replace-exit-by-name' = @($chainYaml, @('add-exit=203.0.113.70:2080:u3:p3', 'replace-exit=ResidentialSOCKS5-2 | 203.0.113.71:3080:u4:p4'),
        @('exits=ResidentialSOCKS5\(192\.x\.x\.5:1080\),ResidentialSOCKS5-2\(203\.x\.x\.71:3080\)$', 'routes=192\.x\.x\.5\(exit\),203\.x\.x\.70,203\.x\.x\.71\(exit\)$'))
    # An HTTPS proxy as another residential exit (type http, tls, the same dialer-proxy as the first).
    'edit-add-https-exit' = @($chainYaml, @('add-exit=https://u5:p5@203.0.113.90:8443'),
        @('mode=chain', 'exits=ResidentialSOCKS5\(192\.x\.x\.5:1080\),ResidentialSOCKS5-2\(203\.x\.x\.90:8443\)$', 'routes=192\.x\.x\.5\(exit\),203\.x\.x\.90\(exit\)$'))
    'edit-direct-add-exit' = @($directYaml, @('add-exit=198.51.100.40:1080'),
        @('mode=direct', 'exits=ResidentialSOCKS5\(\*\.example\.com:1080\),ResidentialSOCKS5-2\(198\.x\.x\.40:1080\)$', 'routes=\*\.example\.com\(exit\),198\.x\.x\.40\(exit\)$'))
    # Mode switches carry every exit: direct drops all their dialers, chain gives all of them one.
    'edit-multi-exit-direct-and-back' = @($chainYaml, @('add-exit=203.0.113.70:2080:u3:p3', 'to-direct=1', 'to-chain=hysteria2://a@hy.example.com:443#HY2'),
        @('mode=chain', 'jumps=HY2\(hysteria2\),Dead\(dead\)$', 'routes=192\.x\.x\.5\(exit\),203\.x\.x\.70\(exit\)$',
          'proxies=HY2,ResidentialSOCKS5,ResidentialSOCKS5-2,Dead$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$'))
    'edit-cn-add-exit' = @($cnYaml, @('add-exit=203.0.113.80:7000:a:b'),
        @('mode=chain', 'exits=[^(,]+\(192\.x\.x\.77:8476\),[^(,]+-2\(203\.x\.x\.80:7000\)$', 'routes=192\.x\.x\.77\(exit\),203\.x\.x\.80\(exit\)$'))
    # Only the jump: the jump group itself is a member of the exit group (this machine -> jump -> site, no residential).
    'edit-jump-only' = @($chainYaml, @('jump-only=1'),
        @('mode=chain', 'exits=ResidentialSOCKS5\(192\.x\.x\.5:1080\)$', 'exitMembers=ResidentialSOCKS5,Jump jumpOnly=yes$',
          'jumps=HY2 Tokyo\(hysteria2\),VLESS-R\(vless\),Dead\(dead\)$', 'routes=192\.x\.x\.5\(exit\)$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$'))
    'edit-jump-only-then-add-exit' = @($chainYaml, @('jump-only=1', 'add-exit=203.0.113.70:2080:u3:p3'),
        @('exitMembers=ResidentialSOCKS5,ResidentialSOCKS5-2,Jump jumpOnly=yes$'))
    'edit-jump-only-add-remove-jump' = @($chainYaml, @('jump-only=1', 'add-jump=trojan://pass@tj.example.com:443?sni=tj.example.com#TJ', 'remove-jump=HY2 Tokyo'),
        @('exitMembers=ResidentialSOCKS5,Jump jumpOnly=yes$', 'jumps=VLESS-R\(vless\),TJ\(trojan\),Dead\(dead\)$'))
    'edit-jump-only-to-direct' = @($chainYaml, @('jump-only=1', 'to-direct=1'),
        @('mode=direct', 'exitMembers=ResidentialSOCKS5 jumpOnly=no$', 'groups=Overseas,Claude,ChatGPT,Gemini$'))
    'edit-jump-only-off' = @($chainYaml, @('jump-only=1', 'jump-only=0'), @('exitMembers=ResidentialSOCKS5 jumpOnly=no$'))
    'edit-remove-exit-jump-group' = @($chainYaml, @('jump-only=1', 'remove-exit=Jump'), @('exitMembers=ResidentialSOCKS5 jumpOnly=no$'))
    'edit-cn-jump-only' = @($cnYaml, @('jump-only=1'),
        @('mode=chain', 'exits=[^(,]+\(192\.x\.x\.77:8476\)$', 'exitMembers=[^,]+,[^,]+ jumpOnly=yes$', 'routes=192\.x\.x\.77\(exit\)$'))
    # Deployed with 只用跳板: read without a residential, then a residential added (through the jump, used after the save).
    'edit-jumpdeploy-read' = @($jumpYaml, @('check'),
        @('mode=jump', 'exits=$', 'exitMembers=Jump jumpOnly=yes$', 'jumpGroup=Jump$', 'jumps=HY2 Tokyo\(hysteria2\),VLESS-R\(vless\),Dead\(dead\)$',
          'routes=$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$', 'udpGuard=ok$', 'changes=0$'))
    'edit-jumpdeploy-add-exit' = @($jumpYaml, @('add-exit=192.0.2.5:1080:user1:pw'),
        @('mode=chain', 'exitName=ResidentialSOCKS5$', 'exits=ResidentialSOCKS5\(192\.x\.x\.5:1080\)$', 'exitMembers=ResidentialSOCKS5,Jump jumpOnly=yes$',
          'routes=192\.x\.x\.5\(exit\)$', 'proxies=HY2 Tokyo,VLESS-R,ResidentialSOCKS5,Dead$'))
    'edit-jumpdeploy-add-two-exits' = @($jumpYaml, @('add-exit=192.0.2.5:1080:user1:pw', 'add-exit=203.0.113.70:2080'),
        @('exits=ResidentialSOCKS5\(192\.x\.x\.5:1080\),ResidentialSOCKS5-2\(203\.x\.x\.70:2080\)$', 'exitMembers=ResidentialSOCKS5,ResidentialSOCKS5-2,Jump jumpOnly=yes$'))
    'edit-jumpdeploy-add-remove-exit' = @($jumpYaml, @('add-exit=192.0.2.5:1080:user1:pw', 'remove-exit=ResidentialSOCKS5'),
        @('mode=jump', 'exitMembers=Jump jumpOnly=yes$', 'routes=192\.x\.x\.5$', 'proxies=HY2 Tokyo,VLESS-R,Dead$'))
    'edit-jumpdeploy-add-exit-to-direct' = @($jumpYaml, @('add-exit=192.0.2.5:1080:user1:pw', 'to-direct=1'),
        @('mode=direct', 'exitMembers=ResidentialSOCKS5 jumpOnly=no$', 'proxies=ResidentialSOCKS5$', 'groups=Overseas,Claude,ChatGPT,Gemini$'))
    'edit-jumpdeploy-add-exit-only-off' = @($jumpYaml, @('add-exit=192.0.2.5:1080:user1:pw', 'jump-only=0'),
        @('mode=chain', 'exitMembers=ResidentialSOCKS5 jumpOnly=no$'))
    'edit-jumpdeploy-jumps-routes' = @($jumpYaml, @('add-jump=trojan://pass@tj.example.com:443?sni=tj.example.com#TJ', 'remove-jump=HY2 Tokyo', 'add-route=203.0.113.9'),
        @('mode=jump', 'jumps=VLESS-R\(vless\),TJ\(trojan\),Dead\(dead\)$', 'routes=203\.x\.x\.9$'))
    'edit-cn-jumpdeploy-via-remove-exit' = @($cnYaml, @('jump-only=1', ('remove-exit=' + [regex]::Unescape('\u4F4F\u5B85SOCKS5')), 'add-exit=203.0.113.80:7000:a:b'),
        @('mode=chain', 'exits=\u4F4F\u5B85\(203\.x\.x\.80:7000\)$', 'exitMembers=\u4F4F\u5B85,\u8DF3\u677F jumpOnly=yes$', 'routes=192\.x\.x\.77,203\.x\.x\.80\(exit\)$'))
    'edit-jump-only-remove-last-exit' = @($chainYaml, @('jump-only=1', 'remove-exit=ResidentialSOCKS5'), @('mode=jump', 'exitMembers=Jump jumpOnly=yes$'))
    # The earlier dev build's layout: still read, converted by jump-only=1, cleaned up by to-direct.
    'edit-legacy-read' = @($legacyYaml, @('check'), @('exitMembers=ResidentialSOCKS5,HY2 Tokyo,VLESS-R jumpOnly=no legacy=HY2 Tokyo,VLESS-R$'))
    'edit-legacy-convert' = @($legacyYaml, @('jump-only=1'), @('exitMembers=ResidentialSOCKS5,Jump jumpOnly=yes$', 'changes=2$'))
    'edit-legacy-remove-jump' = @($legacyYaml, @('remove-jump=HY2 Tokyo'),
        @('exitMembers=ResidentialSOCKS5,VLESS-R jumpOnly=no legacy=VLESS-R$', 'jumps=VLESS-R\(vless\),Dead\(dead\)$'))
    'edit-legacy-to-direct' = @($legacyYaml, @('to-direct=1'), @('mode=direct', 'exitMembers=ResidentialSOCKS5 jumpOnly=no$'))
    # UDP rules: the templates have them; older profiles get them from the node manager.
    'edit-template-has-udp-rules' = @($chainYaml, @('check'), @('udpGuard=ok$'))
    'edit-direct-template-has-udp-rules' = @($directYaml, @('check'), @('udpGuard=ok$'))
    'edit-cn-udp-missing' = @($cnYaml, @('check'), @('udpGuard=missing$', 'changes=0$'))
    'edit-cn-udp-guard' = @($cnYaml, @('udp-guard=1'), @('udpGuard=ok$', 'changes=1$'))
    'edit-udp-guard-then-to-direct' = @($noUdpYaml, @('udp-guard=1', 'to-direct=1'), @('mode=direct', 'udpGuard=ok$', 'changes=2$'))
    # NTP: only the usual time servers on port 123 (templates); a 0.14 profile gets it from the node manager.
    'edit-template-ntp-narrow' = @($chainYaml, @('check'), @('ntp=ok$'))
    'edit-direct-template-ntp-narrow' = @($directYaml, @('check'), @('ntp=ok$'))
    'edit-wide-ntp-found' = @($wideNtpYaml, @('check'), @('ntp=wide$', 'changes=0$'))
    'edit-template-stun-blocked' = @($chainYaml, @('check'), @('stun=ok$'))
    'edit-direct-template-stun-blocked' = @($directYaml, @('check'), @('stun=ok$'))
    'edit-stun-open-found' = @($stunOpenYaml, @('check'), @('stun=open$', 'changes=0$'))
    # 0.17.0's layout: the STUN rule is there, but behind the domestic DIRECT rules (bilibili.com ...).
    'edit-stun-late-found' = @($stunLateYaml, @('check'), @('stun=open$', 'changes=0$'))
    'edit-cn-udp-guard-blocks-stun' = @($cnYaml, @('udp-guard=1'), @('stun=ok$', 'changes=1$'))
    # Strict mode: nothing direct past the overseas rule; with saving its rules stay first.
    'edit-strict-on' = @($chainYaml, @('strict=1'), @('strict=on$', 'changes=1$', 'udpGuard=ok$'))
    'edit-direct-strict-on' = @($directYaml, @('strict=1'), @('strict=on$', 'changes=1$'))
    'edit-cn-strict-on' = @($cnYaml, @('strict=1'), @('strict=on$', 'changes=1$'))
    'edit-strict-saver' = @($chainYaml, @('strict=1', 'saver=1'), @('strict=on$', 'saver=on$', 'changes=2$'))
    'edit-strict-to-direct' = @($chainYaml, @('strict=1', 'to-direct=1'), @('mode=direct', 'strict=on$'))
    'edit-template-strict-off' = @($chainYaml, @('check'), @('strict=off$'))
    # Sniffing: the templates have it; older profiles get it from the node manager.
    'edit-template-has-sniffer' = @($chainYaml, @('check'), @('sniffer=ok$'))
    'edit-direct-template-has-sniffer' = @($directYaml, @('check'), @('sniffer=ok$'))
    'edit-cn-sniffer-missing' = @($cnYaml, @('check'), @('sniffer=missing$', 'changes=0$'))
    'edit-cn-sniffer' = @($cnYaml, @('sniffer=1'), @('sniffer=ok$', 'changes=1$'))
    'edit-sniffer-then-to-direct' = @($noSnifferYaml, @('sniffer=1', 'to-direct=1'), @('mode=direct', 'sniffer=ok$', 'changes=2$'))
    # 跳板自动切换: a fallback group of the jumps, a member of the (still select) jump group before the dead node.
    'edit-auto-jump' = @($chainYaml, @('auto-jump=1'),
        @('mode=chain', 'auto=JumpAuto\(fallback:HY2 Tokyo,VLESS-R\)$', 'jumps=HY2 Tokyo\(hysteria2\),VLESS-R\(vless\),JumpAuto\(fallback\),Dead\(dead\)$',
          'groups=Jump,JumpAuto,Overseas,Claude,ChatGPT,Gemini$', 'proxies=HY2 Tokyo,VLESS-R,ResidentialSOCKS5,Dead$', 'changes=1$'))
    'edit-auto-jump-add-jump' = @($chainYaml, @('auto-jump=1', 'add-jump=trojan://pass@tj.example.com:443?sni=tj.example.com#TJ'),
        @('auto=JumpAuto\(fallback:HY2 Tokyo,VLESS-R,TJ\)$', 'jumps=HY2 Tokyo\(hysteria2\),VLESS-R\(vless\),TJ\(trojan\),JumpAuto\(fallback\),Dead\(dead\)$'))
    'edit-auto-jump-remove-jump' = @($chainYaml, @('auto-jump=1', 'remove-jump=VLESS-R'),
        @('auto=JumpAuto\(fallback:HY2 Tokyo\)$', 'jumps=HY2 Tokyo\(hysteria2\),JumpAuto\(fallback\),Dead\(dead\)$', 'proxies=HY2 Tokyo,ResidentialSOCKS5,Dead$'))
    'edit-auto-jump-remove-as-jump' = @($chainYaml, @('auto-jump=1', 'remove-jump=JumpAuto'), @('auto=$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$', 'changes=0$'))
    'edit-auto-jump-to-direct' = @($chainYaml, @('auto-jump=1', 'to-direct=1'),
        @('mode=direct', 'auto=$', 'jumps=$', 'proxies=ResidentialSOCKS5$', 'groups=Overseas,Claude,ChatGPT,Gemini$'))
    'edit-auto-jump-with-jump-only' = @($chainYaml, @('jump-only=1', 'auto-jump=1'),
        @('exitMembers=ResidentialSOCKS5,Jump jumpOnly=yes$', 'auto=JumpAuto\(fallback:HY2 Tokyo,VLESS-R\)$'))
    'edit-cn-auto-jump' = @($cnYaml, @('auto-jump=1'), @('mode=chain', 'auto=\u81EA\u52A8\u8DF3\u677F\(fallback:[^,]+,[^,]+\)$', 'changes=1$'))
    'edit-auto-jump-on-off' = @($chainYaml, @('auto-jump=1', 'add-jump=trojan://pass@tj.example.com:443?sni=tj.example.com#TJ', 'auto-jump=0'),
        @('auto=$', 'jumps=HY2 Tokyo\(hysteria2\),VLESS-R\(vless\),TJ\(trojan\),Dead\(dead\)$', 'changes=1$'))
    # The jump order (what \u81EA\u52A8\u5207\u6362 tries first): dragged in the list, written to both groups; moved back, no change.
    'edit-move-jump' = @($chainYaml, @('auto-jump=1', 'move-jump=VLESS-R:0'),
        @('auto=JumpAuto\(fallback:VLESS-R,HY2 Tokyo\)$', 'jumps=VLESS-R\(vless\),HY2 Tokyo\(hysteria2\),JumpAuto\(fallback\),Dead\(dead\)$', 'proxies=HY2 Tokyo,VLESS-R,ResidentialSOCKS5,Dead$', 'changes=2$'))
    'edit-move-jump-back' = @($chainYaml, @('move-jump=VLESS-R:0', 'move-jump=VLESS-R:5'),
        @('jumps=HY2 Tokyo\(hysteria2\),VLESS-R\(vless\),Dead\(dead\)$', 'changes=0$'))
    'edit-move-jump-twice' = @($chainYaml, @('add-jump=trojan://pass@tj.example.com:443?sni=tj.example.com#TJ', 'move-jump=TJ:0', 'move-jump=VLESS-R:0'),
        @('jumps=VLESS-R\(vless\),TJ\(trojan\),HY2 Tokyo\(hysteria2\),Dead\(dead\)$', 'changes=2$'))
    'edit-cn-move-jump' = @($cnYaml, @('auto-jump=1', 'move-jump=Gold:1'), @('mode=chain', 'auto=\u81EA\u52A8\u8DF3\u677F\(fallback:\u9648-REALITY,Gold\)$', 'changes=2$'))
    # \u7701\u6D41: video and download sites through the jump only (chained); off again leaves nothing; \u76F4\u8FDE takes it away.
    'edit-saver-on' = @($chainYaml, @('saver=1'), @('mode=chain', 'saver=on$', 'changes=1$'))
    'edit-saver-off-again' = @($chainYaml, @('saver=1', 'saver=0'), @('saver=off$', 'changes=0$'))
    'edit-saver-to-direct' = @($chainYaml, @('saver=1', 'to-direct=1'), @('mode=direct', 'saver=off$', 'proxies=ResidentialSOCKS5$'))
    'edit-saver-jump-only' = @($chainYaml, @('jump-only=1', 'saver=1'), @('saver=on$', 'exitMembers=ResidentialSOCKS5,Jump jumpOnly=yes$'))
    'edit-cn-saver' = @($cnYaml, @('saver=1'), @('mode=chain', 'saver=on$', 'changes=1$'))
    # AI \u95F8\u95E8: the templates have a group per service; older profiles get them from the node manager.
    'edit-template-has-claude-group' = @($chainYaml, @('check'), @('claudeGroup=Claude$', 'aiGroups=claude:Claude,chatgpt:ChatGPT,gemini:Gemini$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$'))
    'edit-direct-template-has-claude-group' = @($directYaml, @('check'), @('claudeGroup=Claude$', 'aiGroups=claude:Claude,chatgpt:ChatGPT,gemini:Gemini$', 'groups=Overseas,Claude,ChatGPT,Gemini$'))
    'edit-claude-group-missing' = @($noGateYaml, @('check'), @('claudeGroup= missing$', 'aiGroups=claude:missing,chatgpt:norules,gemini:norules$', 'changes=0$'))
    'edit-claude-gate' = @($noGateYaml, @('claude-gate=1'), @('claudeGroup=Claude$', 'aiGroups=claude:Claude,chatgpt:ChatGPT,gemini:Gemini$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$', 'changes=1$'))
    'edit-claude-gate-to-direct' = @($noGateYaml, @('claude-gate=1', 'to-direct=1'), @('mode=direct', 'claudeGroup=Claude$', 'groups=Overseas,Claude,ChatGPT,Gemini$'))
    'edit-090-ai-missing' = @($v090Yaml, @('check'), @('claudeGroup=Claude$', 'aiGroups=claude:Claude,chatgpt:norules,gemini:norules$', 'groups=Jump,Overseas,Claude$', 'changes=0$'))
    'edit-090-ai-gate' = @($v090Yaml, @('ai-gate=1'), @('aiGroups=claude:Claude,chatgpt:ChatGPT,gemini:Gemini$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$', 'changes=1$'))
    'edit-090-ai-gate-auto-jump' = @($v090Yaml, @('auto-jump=1', 'ai-gate=1'), @('aiGroups=claude:Claude,chatgpt:ChatGPT,gemini:Gemini$', 'groups=Jump,JumpAuto,Overseas,Claude,ChatGPT,Gemini$', 'changes=2$'))
    'edit-cn-no-claude-rules' = @($cnYaml, @('check'), @('claudeGroup=$', 'aiGroups=claude:,chatgpt:,gemini:$'))
    # One exit per AI service: a gate group's first member becomes one residential exit (and back); deleting that exit unbinds it.
    'edit-bind-ai' = @($chainYaml, @('add-exit=203.0.113.70:2080:u3:p3', 'bind-ai=claude:ResidentialSOCKS5-2', 'bind-ai=gemini:ResidentialSOCKS5'),
        @('aiBound=claude:ResidentialSOCKS5-2,gemini:ResidentialSOCKS5$', 'aiGroups=claude:Claude,chatgpt:ChatGPT,gemini:Gemini$', 'groups=Jump,Overseas,Claude,ChatGPT,Gemini$', 'changes=3$'))
    'edit-bind-ai-back' = @($chainYaml, @('add-exit=203.0.113.70:2080:u3:p3', 'bind-ai=claude:ResidentialSOCKS5-2', 'bind-ai=claude:-'),
        @('aiBound=$', 'aiGroups=claude:Claude,chatgpt:ChatGPT,gemini:Gemini$', 'changes=3$'))
    'edit-bind-ai-remove-exit' = @($chainYaml, @('add-exit=203.0.113.70:2080:u3:p3', 'bind-ai=chatgpt:ResidentialSOCKS5-2', 'remove-exit=ResidentialSOCKS5-2'),
        @('aiBound=$', 'aiGroups=claude:Claude,chatgpt:ChatGPT,gemini:Gemini$', 'exitMembers=ResidentialSOCKS5 jumpOnly=no$'))
    # Subscription addresses through the jump group only (not the residential): a block ExitLock owns, one rule per
    # distinct host (an IP address as IP-CIDR /32), replaced and not added to, gone with no subscription; none without
    # a jump group or with only the jump; never a LAN, IPv6, single-label, AI service or exit check host.
    'edit-subs-one' = @($chainYaml, @('subs=https://sub.example.com/api?token=x'), @('mode=chain', 'subRoutes=\*\.example\.com$', 'routes=192\.x\.x\.5\(exit\)$', 'changes=1$'))
    'edit-subs-two' = @($chainYaml, @('subs=https://sub.example.com/api?token=x https://203.0.113.40:8443/link https://SUB.example.com/other'),
        @('subRoutes=\*\.example\.com,203\.x\.x\.40$', 'routes=192\.x\.x\.5\(exit\)$', 'changes=1$'))
    'edit-subs-resave' = @($chainYaml, @('subs=https://sub.example.com/a https://sub2.example.net/b', 'subs=https://sub.example.com/a https://sub2.example.net/b', 'subs=https://sub2.example.net/b'),
        @('subRoutes=\*\.example\.net$', 'changes=1$'))
    'edit-subs-none' = @($chainYaml, @('subs=https://sub.example.com/a', 'subs='), @('subRoutes=$', 'changes=0$'))
    'edit-subs-direct' = @($directYaml, @('subs=https://sub.example.com/a'), @('mode=direct', 'subRoutes=$', 'changes=0$'))
    'edit-subs-jumpdeploy' = @($jumpYaml, @('subs=https://sub.example.com/a'), @('mode=jump', 'subRoutes=$', 'changes=0$'))
    'edit-subs-jump-only-option' = @($chainYaml, @('jump-only=1', 'subs=https://sub.example.com/a'), @('exitMembers=ResidentialSOCKS5,Jump jumpOnly=yes$', 'subRoutes=\*\.example\.com$'))
    'edit-subs-skipped-hosts' = @($chainYaml, @('subs=https://192.168.1.10/s https://claude.ai/s https://localhost/s https://[2001:db8::1]/s https://1.1.1.1/s'), @('subRoutes=$', 'changes=0$'))
    'edit-subs-to-direct' = @($chainYaml, @('subs=https://sub.example.com/a', 'to-direct=1'), @('mode=direct', 'subRoutes=$', 'proxies=ResidentialSOCKS5$', 'changes=1$'))
    'edit-subs-saver' = @($chainYaml, @('saver=1', 'subs=https://sub.example.com/a', 'saver=0'), @('saver=off$', 'subRoutes=\*\.example\.com$', 'changes=3$'))
    'edit-subs-cn' = @($cnYaml, @('subs=https://sub.example.com/a https://198.51.100.60/s'), @('mode=chain', 'subRoutes=\*\.example\.com,198\.x\.x\.60$', 'routes=192\.x\.x\.77\(exit\)$'))
}
$editMustFail = [ordered]@{
    'edit-last-jump' = @($chainYaml, @('remove-jump=VLESS-R', 'remove-jump=HY2 Tokyo'))
    'edit-dead-node' = @($chainYaml, @('remove-jump=Dead'))
    'edit-exit-route' = @($chainYaml, @('remove-route=192.0.2.5'))
    'edit-lan-route' = @($chainYaml, @('add-route=192.168.1.5'))
    'edit-same-account' = @($chainYaml, @('add-jump=hysteria2://p%40ss:word@hy.example.com:443#Again'))
    'edit-same-account-vless' = @($chainYaml, @('add-jump=vless://11111111-2222-3333-4444-555555555555@203.0.113.10:443?encryption=none&security=tls&sni=a.example.com#Again'))
    'edit-direct-jump' = @($directYaml, @('add-jump=hysteria2://x@h.example.com:443#H'))
    'edit-direct-to-direct' = @($directYaml, @('to-direct=1'))
    'edit-chain-to-chain' = @($chainYaml, @('to-chain=hysteria2://x@h.example.com:443#H'))
    'edit-to-direct-custom-rule' = @($customYaml, @('to-direct=1'))
    'edit-remove-last-exit' = @($chainYaml, @('remove-exit=ResidentialSOCKS5'))
    'edit-add-same-exit' = @($chainYaml, @('add-exit=192.0.2.5:1080:user1:another-password'))
    'edit-add-exit-url-test' = @($urlTestYaml, @('add-exit=203.0.113.70:2080:u3:p3'))
    'edit-bind-ai-unknown-exit' = @($chainYaml, @('bind-ai=claude:Nope'))
    'edit-bind-ai-not-an-exit' = @($chainYaml, @('bind-ai=claude:Jump'))
    'edit-exit-route-of-second' = @($chainYaml, @('add-exit=203.0.113.70:2080:u3:p3', 'remove-route=203.0.113.70'))
    'edit-jump-only-twice' = @($chainYaml, @('jump-only=1', 'jump-only=1'))
    'edit-jump-only-direct' = @($directYaml, @('jump-only=1'))
    'edit-jump-only-url-test' = @($urlTestYaml, @('jump-only=1'))
    'edit-jump-only-off-none' = @($chainYaml, @('jump-only=0'))
    'edit-replace-jump-group' = @($chainYaml, @('jump-only=1', 'replace-exit=Jump | 203.0.113.71:3080:u4:p4'))
    'edit-udp-guard-twice' = @($chainYaml, @('udp-guard=1'))
    'edit-stun-guard-twice' = @($chainYaml, @('stun-guard=1'))
    'edit-sniffer-twice' = @($chainYaml, @('sniffer=1'))
    'edit-saver-direct' = @($directYaml, @('saver=1'))
    'edit-saver-twice' = @($chainYaml, @('saver=1', 'saver=1'))
    'edit-saver-off-none' = @($chainYaml, @('saver=0'))
    'edit-claude-gate-twice' = @($chainYaml, @('claude-gate=1'))
    'edit-ai-gate-twice' = @($v090Yaml, @('ai-gate=1', 'ai-gate=1'))
    'edit-ai-gate-not-ours' = @($cnYaml, @('ai-gate=1'))
    'edit-jumpdeploy-only-off' = @($jumpYaml, @('jump-only=0'))
    'edit-jumpdeploy-to-direct' = @($jumpYaml, @('to-direct=1'))
    'edit-jumpdeploy-replace-exit' = @($jumpYaml, @('exit=192.0.2.5:1080:a:b'))
    'edit-jumpdeploy-last-jump' = @($jumpYaml, @('remove-jump=HY2 Tokyo', 'remove-jump=VLESS-R'))
    'edit-group-without-dead-node' = @($noDeadYaml, @('check'))
    'edit-auto-jump-twice' = @($chainYaml, @('auto-jump=1', 'auto-jump=1'))
    'edit-auto-jump-one-jump' = @($chainYaml, @('remove-jump=VLESS-R', 'auto-jump=1'))
    'edit-auto-jump-direct' = @($directYaml, @('auto-jump=1'))
    'edit-auto-jump-off-none' = @($chainYaml, @('auto-jump=0'))
}
foreach ($k in $edits.Keys) {
    $c = $edits[$k]
    $r = Invoke-Edit $k $c[0] $c[1]
    if ($r.Code -ne 0) { Write-Host "FAIL $k : edit exit $($r.Code) $(Get-Content ($r.Out + '.error.txt') -Raw -Encoding UTF8 -ErrorAction SilentlyContinue)"; $fail++; continue }
    $sum = Get-Content ($r.Out + '.summary.txt') -Encoding UTF8
    $miss = @($c[2] | Where-Object { -not ($sum -match $_) })
    if ($miss.Count -gt 0) { Write-Host "FAIL $k : summary does not match $($miss -join ' | ')"; Write-Host ($sum -join "`n"); $fail++; continue }
    if ($core) {
        $t = & $core -d $home2 -f $r.Out -t 2>&1 | Out-String
        if ($t -notmatch 'test is successful') { Write-Host "FAIL $k : core rejected: $(($t -split "`n" | Select-String 'level=(error|fatal)' | Select-Object -Last 1))"; $fail++; continue }
    }
    Write-Host "PASS $k"
}
$r = Invoke-Edit 'edit-noop' $cnYaml @('check')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($cnYaml))) {
    Write-Host 'FAIL edit-noop : output differs from input without any edit'; $fail++
} else { Write-Host 'PASS edit-noop (byte-identical)' }
$r = Invoke-Edit 'edit-auto-jump-undo' $cnYaml @('auto-jump=1', 'auto-jump=0')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($cnYaml))) {
    Write-Host 'FAIL edit-auto-jump-undo : adding automatic jump switching and taking it out changed the file'; $fail++
} else { Write-Host 'PASS edit-auto-jump-undo (byte-identical)' }
$r = Invoke-Edit 'edit-jump-only-undo' $cnYaml @('jump-only=1', 'jump-only=0')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($cnYaml))) {
    Write-Host 'FAIL edit-jump-only-undo : adding only-the-jump and taking it out changed the file'; $fail++
} else { Write-Host 'PASS edit-jump-only-undo (byte-identical)' }
# Adding the UDP rules to a profile without them gives exactly what the templates generate (chain and direct).
$r = Invoke-Edit 'edit-udp-guard-matches-template' $noUdpYaml @('udp-guard=1')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($chainYaml))) {
    Write-Host 'FAIL edit-udp-guard-matches-template : the added UDP rules differ from the template''s'; $fail++
} else { Write-Host 'PASS edit-udp-guard-matches-template (byte-identical to the generated profile)' }
$r = Invoke-Edit 'edit-direct-udp-guard-matches-template' $noUdpDirectYaml @('udp-guard=1')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($directYaml))) {
    Write-Host 'FAIL edit-direct-udp-guard-matches-template : the added UDP rules differ from the direct template''s'; $fail++
} else { Write-Host 'PASS edit-direct-udp-guard-matches-template (byte-identical to the generated profile)' }
# Strict mode on and off again: no change at all; on: right after the overseas rule, the overseas exit last.
$r = Invoke-Edit 'edit-strict-on-off' $chainYaml @('strict=1', 'strict=0')
if ($r.Code -ne 0 -or (Get-Content ($r.Out + '.summary.txt') -Raw -Encoding UTF8) -notmatch '(?m)^changes=0\r?$' -or
    [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($chainYaml))) {
    Write-Host 'FAIL edit-strict-on-off : turning strict mode on and off left a change'; $fail++
} else { Write-Host 'PASS edit-strict-on-off (byte-identical to the generated profile)' }
$r = Invoke-Edit 'edit-strict-order' $chainYaml @('strict=1')
if ($r.Code -ne 0 -or (Get-Content $r.Out -Raw -Encoding UTF8) -notmatch '(?m)^  - GEOSITE,geolocation-!cn,Overseas\r?\n  # ExitLock strict[^\r\n]*\r?\n  - DOMAIN,myip\.ipip\.net,DIRECT\r?\n  - NETWORK,TCP,Overseas\r?\n  - AND,\(\(NETWORK,UDP\),\(PROCESS-NAME,ExitLock\.exe\),\(OR,[^\r\n]*\)\)\),DIRECT\r?\n  - NETWORK,UDP,REJECT\r?\n  - RULE-SET,loyalsoldier-direct,DIRECT') {
    Write-Host 'FAIL edit-strict-order : the strict rules are not right after the overseas rule'; $fail++
} else { Write-Host 'PASS edit-strict-order' }
# Strict mode as earlier versions wrote it (TCP last, after the STUN rule that needs the process):
# still read as on, and turned off whole.
$strictNew = [IO.File]::ReadAllText($r.Out, [Text.Encoding]::UTF8)
$strictOld = [regex]::Replace($strictNew, '(?m)^(  - NETWORK,TCP,Overseas\r?\n)(  - AND,[^\r\n]*\r?\n  - NETWORK,UDP,REJECT\r?\n)', '$2$1')
$legacyYaml = Join-Path $work 'strict-earlier.yaml'
[IO.File]::WriteAllText($legacyYaml, $strictOld, (New-Object Text.UTF8Encoding($false)))
$r = Invoke-Edit 'edit-strict-legacy-off' $legacyYaml @('strict=0')
$legacyOut = if ($r.Code -eq 0) { [IO.File]::ReadAllText($r.Out, [Text.Encoding]::UTF8) } else { '' }
if ($strictOld -eq $strictNew -or $r.Code -ne 0 -or ($legacyOut -replace '(?m)^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,3478[^\r\n]*', '') -match 'ExitLock strict|PROCESS-NAME|NETWORK,TCP,') {
    Write-Host "FAIL edit-strict-legacy-off : code=$($r.Code) swapped=$($strictOld -ne $strictNew)"; $fail++
} else { Write-Host 'PASS edit-strict-legacy-off (the old order is still strict mode, and goes whole)' }
# Narrowing the NTP rule of a 0.14 profile gives exactly what the template generates.
$r = Invoke-Edit 'edit-narrow-ntp-matches-template' $wideNtpYaml @('narrow-ntp=1')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($chainYaml))) {
    Write-Host 'FAIL edit-narrow-ntp-matches-template : the narrowed NTP rule differs from the template''s'; $fail++
} else { Write-Host 'PASS edit-narrow-ntp-matches-template (byte-identical to the generated profile)' }
# Adding the STUN rule to a profile without it gives exactly what the template generates.
$r = Invoke-Edit 'edit-stun-guard-matches-template' $stunOpenYaml @('stun-guard=1')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($chainYaml))) {
    Write-Host 'FAIL edit-stun-guard-matches-template : the added STUN rule differs from the template''s'; $fail++
} else { Write-Host 'PASS edit-stun-guard-matches-template (byte-identical to the generated profile)' }
# A profile from 0.17.0 (the STUN rule behind the domestic DIRECT rules: bilibili.com hosts a STUN server
# in China): moved ahead of them, byte-identical to the generated profile.
$r = Invoke-Edit 'edit-stun-late-moved-matches-template' $stunLateYaml @('stun-guard=1')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($chainYaml))) {
    Write-Host 'FAIL edit-stun-late-moved-matches-template : the moved STUN rule differs from the template''s'; $fail++
} else { Write-Host 'PASS edit-stun-late-moved-matches-template (byte-identical to the generated profile)' }
# Both templates and the jump-only profile: the STUN rule right before the domestic DIRECT rules (bilibili.com
# first), after the LAN ranges and the residential's own route, with no DIRECT rule ahead of it but those.
foreach ($y in $chainYaml, $directYaml, $jumpYaml) {
    $name = [IO.Path]::GetFileName($y)
    $lines = @((Get-Content $y -Raw -Encoding UTF8) -replace "`r`n", "`n" -split "`n")
    $s = [Array]::IndexOf($lines, @($lines | Where-Object { $_ -match '^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,3478' })[0])
    $b = [Array]::IndexOf($lines, @($lines | Where-Object { $_ -match '^  - DOMAIN-SUFFIX,bilibili\.com,DIRECT' })[0])
    $lan = [Array]::IndexOf($lines, @($lines | Where-Object { $_ -match '^  - IP-CIDR,100\.64\.0\.0/10,DIRECT,no-resolve' })[0])
    $prev = if ($s -gt 0) { $lines[$s - 1] } else { '' }
    $prevOk = $prev -match '^  - (IP-CIDR,192\.0\.2\.5/32,(Jump|DIRECT),no-resolve|DOMAIN,res\.example\.com,DIRECT|IP-CIDR,100\.64\.0\.0/10,DIRECT,no-resolve)$'
    $bad = @()
    if ($s -gt 0) {
        $bad = @($lines[0..($s - 1)] | Where-Object { $_ -match ',DIRECT(,|$)' -and $_ -notmatch '^  - IP-CIDR,(10\.|172\.(1[6-9]|2\d|3[01])\.|192\.168\.|127\.|169\.254\.|100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.)' -and $_ -notmatch '^  - (IP-CIDR,192\.0\.2\.5/32,DIRECT,no-resolve|DOMAIN,res\.example\.com,DIRECT)$' })
    }
    if ($s -gt $lan -and $lan -gt 0 -and $b -eq ($s + 1) -and $prevOk -and $bad.Count -eq 0) {
        Write-Host "PASS stun-before-domestic-direct ($name)"
    } else { Write-Host "FAIL stun-before-domestic-direct : $name s=$s lan=$lan b=$b prev=$prev ahead=$($bad -join '|')"; $fail++ }
}
# With strict mode on and no domestic DIRECT domain rules ahead of it, the STUN rule goes after the strict block,
# not inside it (the block is read only while its mark is followed by its own rules).
$r = Invoke-Edit 'edit-stun-strict-block-intact' $strictNoStunYaml @('strict=1', 'stun-guard=1')
if ($r.Code -ne 0 -or (Get-Content ($r.Out + '.summary.txt') -Raw -Encoding UTF8) -notmatch '(?m)^strict=on\r?$' -or
    (Get-Content $r.Out -Raw -Encoding UTF8) -notmatch '(?m)^  # ExitLock strict[^\r\n]*\r?\n  - DOMAIN,myip\.ipip\.net,DIRECT\r?\n  - NETWORK,TCP,Overseas\r?\n  - AND,\(\(NETWORK,UDP\),\(PROCESS-NAME,ExitLock\.exe\),\(OR,[^\r\n]*\)\)\),DIRECT\r?\n  - NETWORK,UDP,REJECT\r?\n  - AND,\(\(NETWORK,UDP\),\(DST-PORT,3478[^\r\n]*\r?\n  - RULE-SET,loyalsoldier-direct,DIRECT') {
    Write-Host 'FAIL edit-stun-strict-block-intact : the STUN rule went into the strict block, or strict is off'; $fail++
} else { Write-Host 'PASS edit-stun-strict-block-intact' }
# Strict mode on and off again on the direct and the cn profile: no change at all either.
foreach ($case in @(@('edit-direct-strict-on-off', $directYaml), @('edit-cn-strict-on-off', $cnYaml))) {
    $r = Invoke-Edit $case[0] $case[1] @('strict=1', 'strict=0')
    if ($r.Code -ne 0 -or (Get-Content ($r.Out + '.summary.txt') -Raw -Encoding UTF8) -notmatch '(?m)^changes=0\r?$' -or
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($case[1]))) {
        Write-Host "FAIL $($case[0]) : turning strict mode on and off left a change"; $fail++
    } else { Write-Host "PASS $($case[0]) (byte-identical to the generated profile)" }
}
# A profile with its own DIRECT keyword rule and no geolocation-!cn rule: the STUN rule goes ahead of that rule.
$r = Invoke-Edit 'edit-cn-stun-ahead-of-direct' $cnYaml @('udp-guard=1')
if ($r.Code -ne 0 -or (Get-Content $r.Out -Raw -Encoding UTF8) -notmatch '(?m)^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,3478[^\r\n]*\r?\n  - DOMAIN-KEYWORD,mirrorakam,DIRECT') {
    Write-Host 'FAIL edit-cn-stun-ahead-of-direct : the STUN rule is not ahead of the DIRECT keyword rule'; $fail++
} else { Write-Host 'PASS edit-cn-stun-ahead-of-direct' }
# Adding the sniffer block to a profile without it gives exactly what the template generates.
$r = Invoke-Edit 'edit-sniffer-matches-template' $noSnifferYaml @('sniffer=1')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($chainYaml))) {
    Write-Host 'FAIL edit-sniffer-matches-template : the added sniffer block differs from the template''s'; $fail++
} else { Write-Host 'PASS edit-sniffer-matches-template (byte-identical to the generated profile)' }
# Adding the ChatGPT and Gemini groups to a 0.9 profile gives exactly what the template generates.
$r = Invoke-Edit 'edit-ai-gate-matches-template' $v090Yaml @('ai-gate=1')
if ($r.Code -ne 0 -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($chainYaml))) {
    Write-Host 'FAIL edit-ai-gate-matches-template : the added AI groups and rules differ from the template''s'; $fail++
} else { Write-Host 'PASS edit-ai-gate-matches-template (byte-identical to the generated profile)' }
# The subscription rules: right after the AI services' rules, in the order given; the same subscriptions again
# leave the file as it is; none left takes the block out again (back to the generated profile, byte for byte).
$subsTwo = Join-Path $work 'edit-subs-two.yaml'
$subsBlock = '(?m)^  - DOMAIN-SUFFIX,bard\.google\.com,Gemini\r?\n  # ExitLock subscriptions: [^\r\n]*\r?\n  - DOMAIN,sub\.example\.com,Jump # ExitLock subscription\r?\n' +
    '  - IP-CIDR,203\.0\.113\.40/32,Jump,no-resolve # ExitLock subscription\r?\n  - IP-CIDR,10\.0\.0\.0/8,DIRECT,no-resolve\r?$'
if ((Test-Path $subsTwo) -and (Get-Content $subsTwo -Raw -Encoding UTF8) -match $subsBlock -and [regex]::Matches((Get-Content $subsTwo -Raw -Encoding UTF8), 'ExitLock subscription').Count -eq 3) {
    Write-Host 'PASS edit-subs-block (after the AI rules, one rule per host)'
} else { Write-Host 'FAIL edit-subs-block : the subscription rules are not right after the AI rules, or not once each'; $fail++ }
$r = Invoke-Edit 'edit-subs-again' $subsTwo @('subs=https://sub.example.com/api?token=y https://203.0.113.40:8443/link')
$sum = if ($r.Code -eq 0) { Get-Content ($r.Out + '.summary.txt') -Raw -Encoding UTF8 } else { '' }
if ($r.Code -ne 0 -or $sum -notmatch '(?m)^changes=0\r?$' -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($subsTwo))) {
    Write-Host 'FAIL edit-subs-again : the same subscriptions again changed the file'; $fail++
} else { Write-Host 'PASS edit-subs-again (byte-identical, no change)' }
$r = Invoke-Edit 'edit-subs-removed' $subsTwo @('subs=')
$sum = if ($r.Code -eq 0) { Get-Content ($r.Out + '.summary.txt') -Raw -Encoding UTF8 } else { '' }
if ($r.Code -ne 0 -or $sum -notmatch '(?m)^changes=1\r?$' -or $sum -notmatch '(?m)^subRoutes=\r?$' -or
    [Convert]::ToBase64String([IO.File]::ReadAllBytes($r.Out)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($chainYaml))) {
    Write-Host 'FAIL edit-subs-removed : with no subscription left the rules did not go, or more changed'; $fail++
} else { Write-Host 'PASS edit-subs-removed (byte-identical to the generated profile)' }
foreach ($k in 'edit-subs-none', 'edit-subs-to-direct') {
    $o = Join-Path $work "$k.yaml"
    if ((Test-Path $o) -and (Get-Content $o -Raw -Encoding UTF8) -notmatch 'ExitLock subscription') { Write-Host "PASS $k leaves no subscription rule" } else { Write-Host "FAIL $k : a subscription rule is left"; $fail++ }
}
# A profile without a geolocation-!cn rule: NTP, then the UDP REJECT, right above MATCH.
$r = Invoke-Edit 'edit-cn-udp-guard-order' $cnYaml @('udp-guard=1')
if ($r.Code -ne 0 -or (Get-Content $r.Out -Raw -Encoding UTF8) -notmatch '(?m)^  - AND,\(\(NETWORK,UDP\),\(DST-PORT,123\),\(OR,[^\r\n]*\)\)\),DIRECT\r?\n  - NETWORK,UDP,REJECT\r?\n  - MATCH,') {
    Write-Host 'FAIL edit-cn-udp-guard-order : NTP and the UDP REJECT are not right above MATCH'; $fail++
} else { Write-Host 'PASS edit-cn-udp-guard-order' }
foreach ($k in $editMustFail.Keys) {
    $c = $editMustFail[$k]
    $r = Invoke-Edit $k $c[0] $c[1]
    if ($r.Code -eq 0) { Write-Host "FAIL $k : expected an error"; $fail++ } else { Write-Host "PASS $k (rejected: $((Get-Content ($r.Out + '.error.txt') -Raw -Encoding UTF8).Trim()))" }
}

# Exit IP change alert: the first IP is only recorded, a new one needs a second sighting,
# an odd answer that goes back is no change, and a switch in the node manager is no alert.
$watchIn = Join-Path $work 'exit-watch.txt'
$watchOut = Join-Path $work 'exit-watch.out.txt'
Set-Content -LiteralPath $watchIn -Encoding UTF8 -Value @(
    '203.0.113.1 US 0', '203.0.113.1 US 0', '203.0.113.2 US 0', '203.0.113.1 US 0', '203.0.113.2 US 0',
    '203.0.113.2 US 0', '203.0.113.3 JP 1', '203.0.113.4 JP 0', '203.0.113.5 JP 0', '203.0.113.5 JP 0')
$psi = New-Object System.Diagnostics.ProcessStartInfo($exe, ('--exit-watch "' + $watchIn + '" "' + $watchOut + '"'))
$psi.UseShellExecute = $false
$p = [System.Diagnostics.Process]::Start($psi)
if (-not $p.WaitForExit(30000)) { $p.Kill() }
$want = 'Recorded|None|Unconfirmed|Reverted|Unconfirmed|Changed 203.0.113.1->203.0.113.2|ChangedExpected 203.0.113.2->203.0.113.3|' +
        'Unconfirmed|Unconfirmed|Changed 203.0.113.3->203.0.113.5|last=203.0.113.5 JP'
$got = if (Test-Path -LiteralPath $watchOut) { ((Get-Content -LiteralPath $watchOut -Encoding UTF8) | Where-Object { $_ }) -join '|' } else { '(no output)' }
if ($got -eq $want) { Write-Host 'PASS exit-watch (record, confirm, revert, expected switch)' } else { Write-Host "FAIL exit-watch : $got"; $fail++ }

# STUN parsers (UDP / WebRTC checks), the tray's and scripts\stun.ps1's, against the
# sample responses of RFC 5769 (2.2 IPv4, 2.3 IPv6). No network.
$stunOut = Join-Path $work 'stun-selftest.txt'
$psi = New-Object System.Diagnostics.ProcessStartInfo($exe, ('--stun-selftest "' + $stunOut + '"'))
$psi.UseShellExecute = $false
$p = [System.Diagnostics.Process]::Start($psi)
if (-not $p.WaitForExit(30000)) { $p.Kill() }
$got = if (Test-Path -LiteralPath $stunOut) { (Get-Content -LiteralPath $stunOut -Raw -Encoding UTF8).Trim() } else { '(no output)' }
if ($p.ExitCode -eq 0 -and $got -like 'PASS *') { Write-Host "PASS stun-selftest ($got)" } else { Write-Host "FAIL stun-selftest : $got"; $fail++ }
. (Join-Path (Split-Path $app -Parent) 'scripts\stun.ps1')
function ConvertFrom-Hex([string]$s) {
    $b = New-Object byte[] ($s.Length / 2)
    for ($i = 0; $i -lt $b.Length; $i++) { $b[$i] = [Convert]::ToByte($s.Substring($i * 2, 2), 16) }
    return , $b
}
$txn = ConvertFrom-Hex 'b7e7a701bc34d686fa87dfae'
$head = '2112a442b7e7a701bc34d686fa87dfae' + '8022000b' + '7465737420766563746f7220'
$tail = '00080014' + ('0' * 40) + '80280004' + '00000000'
$v4 = Read-StunMapped (ConvertFrom-Hex ('0101003c' + $head + '00200008' + '0001a147e112a643' + $tail)) $txn
$v6 = Read-StunMapped (ConvertFrom-Hex ('01010048' + $head + '00200014' + '0002a1470113a9faa5d3f179bc25f4b5bed2b9d9' + $tail)) $txn
$other = Read-StunMapped (ConvertFrom-Hex ('0101003c' + $head + '00200008' + '0001a147e112a643' + $tail)) (ConvertFrom-Hex ('00' * 12))
$req = New-StunRequest $txn
if ($v4 -eq '192.0.2.1' -and $v6 -eq '2001:db8:1234:5678:11:2233:4455:6677' -and $other -eq '' -and $req.Length -eq 20 -and $req[1] -eq 1) {
    Write-Host "PASS stun.ps1 parser (v4=$v4 v6=$v6)"
} else { Write-Host "FAIL stun.ps1 parser : v4=$v4 v6=$v6 otherTxn=$other reqLen=$($req.Length)"; $fail++ }
# Invoke-StunBatch (acceptance test 12), on this PC's loopback: a server that answers (192.0.2.1 as the
# mapped address), a closed port (refused) and one that never answers (timeout), all within one wait.
$batchCase = Join-Path $work 'stun-batch.ps1'
$body = @'
param([string]$Stun)
. $Stun
$answer = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
$silent = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
$closed = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
$closedPort = $closed.Client.LocalEndPoint.Port
$closed.Close()
$ps = [powershell]::Create().AddScript({
    param($u)
    $from = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
    $req = $u.Receive([ref]$from)
    $r = New-Object byte[] 32
    $r[0] = 1; $r[1] = 1; $r[3] = 12; $r[4] = 0x21; $r[5] = 0x12; $r[6] = 0xA4; $r[7] = 0x42
    [Array]::Copy($req, 8, $r, 8, 12)
    $r[21] = 0x20; $r[23] = 8; $r[25] = 1
    $xp = 54321 -bxor 0x2112; $r[26] = [byte]($xp -shr 8); $r[27] = [byte]($xp -band 0xFF)
    $r[28] = 192 -bxor 0x21; $r[29] = 0 -bxor 0x12; $r[30] = 2 -bxor 0xA4; $r[31] = 1 -bxor 0x42
    [void]$u.Send($r, $r.Length, $from)
}).AddArgument($answer)
$h = $ps.BeginInvoke()
$sw = [Diagnostics.Stopwatch]::StartNew()
$res = Invoke-StunBatch @(
    @{ Server = '127.0.0.1:' + $answer.Client.LocalEndPoint.Port; Via = 'a' },
    @{ Address = [System.Net.IPAddress]::Loopback; Port = $closedPort; Via = 'r' },
    @{ Address = [System.Net.IPAddress]::Loopback; Port = $silent.Client.LocalEndPoint.Port; Via = 's' }) 1500
$ms = $sw.ElapsedMilliseconds
[void]$ps.EndInvoke($h)
$answer.Close(); $silent.Close()
Write-Host ('BATCH ' + (($res | ForEach-Object { $_.Via + '=' + $(if ($_.Mapped) { $_.Mapped } else { $_.Error }) }) -join ' ') + ' oneWait=' + ($ms -lt 2400))
'@
[IO.File]::WriteAllText($batchCase, $body, (New-Object Text.UTF8Encoding($true)))
# (the closed port's "refused" is an ICMP reply, which Windows rate-limits while the other tests
# run: tried up to three times)
for ($try = 1; $try -le 3; $try++) {
    $o = (& (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $batchCase -Stun (Join-Path (Split-Path $app -Parent) 'scripts\stun.ps1') 2>&1 | Out-String)
    $got = $(if ($o -match 'BATCH (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
    if ($got -eq 'a=192.0.2.1 r=refused s=timeout oneWait=True') { break }
}
if ($got -eq 'a=192.0.2.1 r=refused s=timeout oneWait=True') { Write-Host 'PASS stun.ps1 queries at once (answer, refused, timeout)' } else { Write-Host "FAIL stun.ps1 batch : $got"; $fail++ }

# The kill switch (scripts\wfp.cs) as the scripts see it: Windows PowerShell 5.1 compiles it
# with Add-Type, whose compiler knows C# 5 only (the app builds the same file as C# 7.3, so a
# newer construct would pass the build and break every script). The keys are pinned: installed
# filters are found by them, so a changed key would strand them on an upgrade. Changes nothing.
$wfpCheck = Join-Path $work 'wfp-check.ps1'
Set-Content -LiteralPath $wfpCheck -Encoding ASCII -Value @'
param([string]$Src)
$ErrorActionPreference = 'Stop'
Add-Type -Path $Src
'sublayer=' + [ExitLockWfp.Guard]::SubLayerKey
'block/out4=' + [ExitLockWfp.Guard]::KeyOf('block/out4')
'block/in6#boot=' + [ExitLockWfp.Guard]::KeyOf('block/in6#boot')
'slots=' + [ExitLockWfp.Guard]::AllSlots.Length
'direct=' + [ExitLockWfp.Guard]::DirectSlots.Length
'direct/out4=' + [ExitLockWfp.Guard]::KeyOf('direct/out4')
# A plan without direct programs keeps the Id earlier versions stored (else every upgrade would
# reinstall the filters); a direct program changes it.
$p = New-Object ExitLockWfp.Plan
$p.CorePaths.Add('C:\cg\verge-mihomo.exe')
'id=' + $p.Id
$p.DirectPaths.Add('D:\Steam\steam.exe')
'id+direct=' + $p.Id
'@
$ps51 = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$got = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $wfpCheck -Src (Join-Path (Split-Path $app -Parent) 'scripts\wfp.cs') 2>&1 | Out-String).Trim() -replace '\s+', ' '
$want = 'sublayer=be495091-5a5e-3c7f-bb22-55f8a9bf1a1a block/out4=27e48b5b-c1df-3810-909f-d78073c43569 block/in6#boot=34f48f0d-109e-3839-b783-8885c2e7a540 slots=22' +
        ' direct=4 direct/out4=9b4c50b1-f48c-3742-9275-27f13ee42507 id=9eaea461112ec76f id+direct=add0e8d0950f61a2'
if ($got -eq $want) { Write-Host 'PASS wfp.cs compiles as C# 5, keys and plan Id unchanged' } else { Write-Host "FAIL wfp.cs : $got"; $fail++ }

# Every script parses in Windows PowerShell 5.1. It reads a file without a BOM in the system's code
# page, so the scripts that run on users' PCs (scripts\) are ASCII unless they have one: on a Chinese
# Windows a Chinese character there could swallow the character after it.
$userPs1 = @(Get-ChildItem -LiteralPath (Join-Path (Split-Path $app -Parent) 'scripts') -Filter *.ps1)
$allPs1 = $userPs1 + @(Get-ChildItem -LiteralPath $app -Filter *.ps1 | Where-Object { $_.Name -ne 'test-linux.ps1' })
# (and app\release.ps1, which the maintainer runs on their own, maybe Chinese, Windows)
$notAscii = @(($userPs1 + @(Get-Item -LiteralPath (Join-Path $app 'release.ps1'))) | Where-Object {
    $b = [IO.File]::ReadAllBytes($_.FullName)
    -not ($b.Length -ge 3 -and $b[0] -eq 0xEF -and $b[1] -eq 0xBB -and $b[2] -eq 0xBF) -and @($b | Where-Object { $_ -gt 0x7F }).Count -gt 0
} | ForEach-Object { $_.Name })
$parseCase = Join-Path $work 'parse-check.ps1'
Set-Content -LiteralPath $parseCase -Encoding ASCII -Value @'
param([string[]]$Files)
foreach ($f in $Files) {
    $t = $null; $e = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($f, [ref]$t, [ref]$e)
    if ($e.Count) { [IO.Path]::GetFileName($f) + ': ' + $e[0].Message }
}
'@
$parseErr = @(& $ps51 -NoProfile -ExecutionPolicy Bypass -File $parseCase -Files ([string[]]@($allPs1 | ForEach-Object { $_.FullName })) 2>&1 | ForEach-Object { [string]$_ })
if ($allPs1.Count -gt 20 -and $notAscii.Count -eq 0 -and $parseErr.Count -eq 0) { Write-Host ('PASS scripts parse in PowerShell 5.1 (' + $allPs1.Count + ')') }
else { Write-Host ('FAIL scripts parse : not ASCII without a BOM: ' + ($notAscii -join ', ') + ' ; ' + ($parseErr -join ' ; ')); $fail++ }

# Firefox's WebRTC setting (scripts\browsers.ps1): profiles.ini with a relative, an absolute and a
# missing profile; user.js keeps the user's own lines, and a second run changes nothing.
$ffCheck = Join-Path $work 'ff-check.ps1'
Set-Content -LiteralPath $ffCheck -Encoding ASCII -Value @'
param([string]$Src, [string]$Dir)
$ErrorActionPreference = 'Stop'
. $Src
$appData = Join-Path $Dir 'AppData'
$ff = Join-Path $appData 'Mozilla\Firefox'
$rel = Join-Path $ff 'Profiles\abc.default-release'
$abs = Join-Path $Dir 'Elsewhere\xyz.work'
New-Item -ItemType Directory -Force -Path $rel, $abs | Out-Null
# UTF-8 without BOM, as Firefox writes it (the absolute path here has the repo's Chinese folder name)
[System.IO.File]::WriteAllLines((Join-Path $ff 'profiles.ini'), [string[]]@(
    '[Install308046B0AF4A39CB]', 'Default=Profiles/abc.default-release', '',
    '[Profile0]', 'Name=default-release', 'IsRelative=1', 'Path=Profiles/abc.default-release', 'Default=1', '',
    '[Profile1]', 'Name=work', 'IsRelative=0', ('Path=' + $abs), '',
    '[Profile2]', 'Name=gone', 'IsRelative=1', 'Path=Profiles/gone.default', '',
    '[General]', 'StartWithLastProfile=1', 'Version=2'), (New-Object System.Text.UTF8Encoding($false)))
Set-Content -LiteralPath (Join-Path $rel 'user.js') -Encoding ASCII -Value 'user_pref("browser.startup.page", 3);'
$profiles = @(Get-FirefoxProfiles $appData)
'profiles=' + $profiles.Count
'before=' + (Test-FirefoxRelayOnly $rel)
Set-FirefoxRelayOnly $rel
$once = [System.IO.File]::ReadAllText((Join-Path $rel 'user.js'))
Set-FirefoxRelayOnly $rel
# The block as 0.12 and earlier wrote it, when the program was called ClashGuard: replaced, not kept beside.
[System.IO.File]::WriteAllText((Join-Path $abs 'user.js'), "user_pref(`"a.b`", 1);`r`n`r`n// ClashGuard begin: WebRTC through relay servers only`r`nuser_pref(`"media.peerconnection.ice.relay_only`", true);`r`n// ClashGuard end`r`n")
Set-FirefoxRelayOnly $abs
$absJs = [System.IO.File]::ReadAllText((Join-Path $abs 'user.js'))
$twice = [System.IO.File]::ReadAllText((Join-Path $rel 'user.js'))
'after=' + (Test-FirefoxRelayOnly $rel) + ',' + (Test-FirefoxRelayOnly $abs)
'same=' + ($once -eq $twice)
'kept=' + ([regex]::Matches($twice, 'browser\.startup\.page').Count)
'relay=' + ([regex]::Matches($twice, 'relay_only').Count)
'trr=' + ([regex]::Matches($twice, 'network\.trr\.mode", 5').Count)
'legacy=' + ([regex]::Matches($absJs, 'ClashGuard').Count) + ',' + ([regex]::Matches($absJs, 'relay_only').Count) + ',' + ([regex]::Matches($absJs, 'a\.b').Count)
'@
$ffDir = Join-Path $work 'ff'
if (Test-Path -LiteralPath $ffDir) { Remove-Item -LiteralPath $ffDir -Recurse -Force }
$got = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $ffCheck -Src (Join-Path (Split-Path $app -Parent) 'scripts\browsers.ps1') -Dir $ffDir 2>&1 | Out-String).Trim() -replace '\s+', ' '
$want = 'profiles=2 before=False after=True,True same=True kept=1 relay=1 trr=1 legacy=0,1,1'
if ($got -eq $want) { Write-Host 'PASS browsers.ps1 Firefox user.js' } else { Write-Host "FAIL browsers.ps1 : $got"; $fail++ }

# Firefox's location block (scripts\browsers.ps1, written by location_off.ps1, taken out by restore.ps1):
# it keeps the user's own lines and the WebRTC block, a second run changes nothing, Set-FirefoxRelayOnly
# keeps it, the two written in turn do not pile up empty lines, and Remove-FirefoxGeoOff takes out only it.
$geoCheck = Join-Path $work 'ff-geo-check.ps1'
Set-Content -LiteralPath $geoCheck -Encoding ASCII -Value @'
param([string]$Src, [string]$Dir)
$ErrorActionPreference = 'Stop'
. $Src
$p = Join-Path $Dir 'geo.default'
$fresh = Join-Path $Dir 'fresh.default'
New-Item -ItemType Directory -Force -Path $p, $fresh | Out-Null
$js = Join-Path $p 'user.js'
function Read-Js { [System.IO.File]::ReadAllText($js) }
function Count([string]$t, [string]$re) { [regex]::Matches($t, $re).Count }
Set-Content -LiteralPath $js -Encoding ASCII -Value @('user_pref("browser.startup.page", 3);', 'user_pref("geo.provider.use_gpsd", false);')
Set-FirefoxRelayOnly $p
$relayOnly = Read-Js
'before=' + (Test-FirefoxGeoOff $p)
Set-FirefoxGeoOff $p
$once = Read-Js
Set-FirefoxGeoOff $p
'same=' + ($once -eq (Read-Js))
Set-FirefoxRelayOnly $p
$t = Read-Js
'relayAfter=' + (Test-FirefoxGeoOff $p) + ',' + (Count $t 'ExitLock location begin') + ',' + (Count $t 'relay_only')
Set-FirefoxGeoOff $p
Set-FirefoxRelayOnly $p
Set-FirefoxGeoOff $p
'cycle=' + ($once -eq (Read-Js))
$t = Read-Js
'kept=' + (Count $t 'browser\.startup\.page') + ',' + (Count $t 'use_gpsd') + ',' + (Count $t 'geo\.enabled') + ',' + (Count $t 'relay_only') + ',' + (Count $t 'trr\.mode')
Remove-FirefoxGeoOff $p
$t = Read-Js
'removed=' + (Test-FirefoxGeoOff $p) + ',' + (Count $t 'ExitLock location') + ',' + (Count $t 'relay_only') + ',' + (Count $t 'browser\.startup\.page') + ',' + (Count $t 'use_gpsd') + ',' + ($t -eq $relayOnly)
Remove-FirefoxGeoOff $p
'removeAgain=' + ($t -eq (Read-Js))
Remove-FirefoxGeoOff (Join-Path $Dir 'none.default')
'missing=' + (Test-Path -LiteralPath (Join-Path $Dir 'none.default\user.js'))
# A profile without user.js yet; the setting is found with other spacing too.
Set-FirefoxGeoOff $fresh
$f = Join-Path $fresh 'user.js'
$ft = [System.IO.File]::ReadAllText($f)
'fresh=' + (Test-FirefoxGeoOff $fresh) + ',' + $ft.StartsWith('// ExitLock location begin') + ',' + $ft.EndsWith("`r`n")
[System.IO.File]::WriteAllText($f, "user_pref( `"geo.enabled`" ,false ) ;`r`n")
'spaces=' + (Test-FirefoxGeoOff $fresh)
'@
$geoDir = Join-Path $work 'ff-geo'
if (Test-Path -LiteralPath $geoDir) { Remove-Item -LiteralPath $geoDir -Recurse -Force }
$got = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $geoCheck -Src (Join-Path (Split-Path $app -Parent) 'scripts\browsers.ps1') -Dir $geoDir 2>&1 | Out-String).Trim() -replace '\s+', ' '
$want = 'before=False same=True relayAfter=True,1,1 cycle=True kept=1,1,1,1,1 removed=False,0,1,1,1,True removeAgain=True missing=False fresh=True,True,True spaces=True'
if ($got -eq $want) { Write-Host 'PASS browsers.ps1 Firefox location block' } else { Write-Host "FAIL browsers.ps1 location : $got"; $fail++ }

# Turning location off (scripts\location_off.ps1) records the settings from before it changes any, keeps a record
# that is there, turns Windows' location off with the switch Settings shows (not the policy that greys
# it out), and restore.ps1 puts the browsers back from that record but leaves Windows' switch alone.
$lo = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\location_off.ps1'))
$ro = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\restore.ps1'), [Text.Encoding]::UTF8)
$iRecord = $lo.IndexOf('WriteAllText($beforeFile')
$iChange = $lo.IndexOf('Set-ItemProperty')
$loOk = $iRecord -gt 0 -and $iChange -gt $iRecord -and $lo -match 'if \(Test-Path -LiteralPath \$beforeFile\)' -and
    $lo -match "ConsentStore\\location'" -and $lo -match "-Value 'Deny' -Type String" -and $lo -notmatch 'LocationAndSensors' -and
    $lo -match 'DefaultGeolocationSetting' -and $lo -match 'Set-FirefoxGeoOff' -and $lo -match "Join-Path \`$PSScriptRoot 'browsers\.ps1'"
$roOk = $ro -match 'location-before\.json' -and $ro -match 'Remove-FirefoxGeoOff' -and $ro -notmatch 'ConsentStore'
if ($loOk -and $roOk) { Write-Host 'PASS location_off.ps1 records first; restore.ps1 puts the browsers back' } else { Write-Host "FAIL location_off.ps1 / restore.ps1 : record=$iRecord change=$iChange lo=$loOk ro=$roOk"; $fail++ }

# English first (scripts\browsers.ps1, written by language_fix.ps1 on the tray's button, taken back by -Undo and
# restore.ps1): the ForcedLanguages list round trip (here on test keys under HKCU), the Firefox block kept apart
# from the location and WebRTC blocks, and Restore-LanguageBefore putting back exactly what was recorded.
$langCheck = Join-Path $work 'lang-check.ps1'
Set-Content -LiteralPath $langCheck -Encoding ASCII -Value @'
param([string]$Src, [string]$Dir)
$ErrorActionPreference = 'Stop'
. $Src
$root = 'HKCU:\Software\ExitLockLangTest'
if (Test-Path $root) { Remove-Item $root -Recurse -Force }
$script:LanguagePolicyKeys = @(
    @{ Key = "$root\Chrome"; Browser = 'Chrome'; Field = 'chrome'; Name = 'ForcedLanguages' },
    @{ Key = "$root\Edge"; Browser = 'Edge'; Field = 'edgePreferred'; Name = 'DefinePreferredLanguages' })
$script:LegacyLanguagePolicyKeys = @(@{ Key = "$root\Edge"; Browser = 'Edge'; Field = 'edge'; Name = 'ForcedLanguages' })
$ch = $script:LanguagePolicyKeys[0]; $ed = $script:LanguagePolicyKeys[1]
New-Item -Path "$root\Chrome" -Force | Out-Null
Set-ItemProperty -Path "$root\Chrome" -Name 'Other' -Value 1 -Type DWord
Set-LanguagePolicy $ed @('zh-CN', 'zh')
'absent=' + ($null -eq (Get-LanguagePolicy $ch)) + ',' + ((Get-LanguagePolicy $ed) -join '+') + ',' + (Get-Item "$root\Edge").GetValue('DefinePreferredLanguages')
# an older version's Edge list (ForcedLanguages, which Edge ignores), recorded as absent: removed on the way back
Set-ForcedLanguages "$root\Edge" $script:EnglishFirst
$before = [ordered]@{ appData = (Join-Path $Dir 'app'); edge = $null }
foreach ($b in $script:LanguagePolicyKeys) { $before[$b.Field] = (Get-LanguagePolicy $b) }
$bf = Join-Path $Dir 'language-before.json'
New-Item -ItemType Directory -Force -Path $Dir | Out-Null
[IO.File]::WriteAllText($bf, ($before | ConvertTo-Json))
foreach ($b in $script:LanguagePolicyKeys) { Set-LanguagePolicy $b $script:EnglishFirst }
'set=' + ((Get-LanguagePolicy $ch) -join '+') + ',' + (Get-Item "$root\Edge").GetValue('DefinePreferredLanguages') + ',' + (Get-Item "$root\Chrome").GetValue('Other')
# Firefox: a profile with the user's own line, the location block and the WebRTC block
$ff = Join-Path $Dir 'app\Mozilla\Firefox'
$p = Join-Path $ff 'Profiles\a.default'
New-Item -ItemType Directory -Force -Path $p | Out-Null
[IO.File]::WriteAllText((Join-Path $ff 'profiles.ini'), "[Profile0]`r`nName=a`r`nIsRelative=1`r`nPath=Profiles/a.default`r`n")
$js = Join-Path $p 'user.js'
Set-Content -LiteralPath $js -Encoding ASCII -Value @('user_pref("browser.startup.page", 3);')
Set-FirefoxGeoOff $p
Set-FirefoxRelayOnly $p
$orig = [IO.File]::ReadAllText($js)
Set-FirefoxLangEn $p
$once = [IO.File]::ReadAllText($js)
Set-FirefoxLangEn $p
Set-FirefoxRelayOnly $p
Set-FirefoxGeoOff $p
$t = [IO.File]::ReadAllText($js)
'ff=' + (Test-FirefoxLangEn $p) + ',' + ([regex]::Matches($t, 'ExitLock language begin').Count) + ',' + ([regex]::Matches($t, 'accept_languages').Count) + ',' + (Test-FirefoxGeoOff $p) + ',' + (Test-FirefoxRelayOnly $p)
$ok = Restore-LanguageBefore $bf @() { param($m) }
$t = [IO.File]::ReadAllText($js)
'back=' + $ok + ',' + ($null -eq (Get-LanguagePolicy $ch)) + ',' + ((Get-LanguagePolicy $ed) -join '+') + ',' + (Get-Item "$root\Chrome").GetValue('Other') + ',' + ($null -eq (Get-ForcedLanguages "$root\Edge")) + ',' +
    (Test-FirefoxLangEn $p) + ',' + (Test-FirefoxGeoOff $p) + ',' + (Test-FirefoxRelayOnly $p) + ',' + ([regex]::Matches($t, 'browser\.startup\.page').Count)
'removeAgain=' + (Remove-FirefoxLangEn $p)
Remove-Item $root -Recurse -Force
'@
$langDir = Join-Path $work 'lang'
if (Test-Path -LiteralPath $langDir) { Remove-Item -LiteralPath $langDir -Recurse -Force }
$got = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $langCheck -Src (Join-Path (Split-Path $app -Parent) 'scripts\browsers.ps1') -Dir $langDir 2>&1 | Out-String).Trim() -replace '\s+', ' '
$want = 'absent=True,zh-CN+zh,zh-CN,zh set=en-US+en,en-US,en,1 ff=True,1,1,True,True back=True,True,zh-CN+zh,1,True,False,True,True,1 removeAgain=False'
if ($got -eq $want) { Write-Host 'PASS browsers.ps1 English first: policy list, Edge string policy, Firefox block, put back as recorded' } else { Write-Host "FAIL browsers.ps1 English first : $got"; $fail++ }

# language_fix.ps1 records before its first change and keeps a record that is there; -Undo puts back from it;
# restore.ps1 does the same before its location step (which keeps the copy of browsers.ps1 while the language
# record is there); and the tray runs it only from the language button's dialog, never by itself.
$lf = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\language_fix.ps1'))
$lfRecord = $lf.IndexOf('WriteAllText($beforeFile'); $lfChange = $lf.IndexOf('Set-LanguagePolicy $b $script:EnglishFirst')
$lfOk = $lfRecord -gt 0 -and $lfChange -gt $lfRecord -and $lf -match 'if \(Test-Path -LiteralPath \$beforeFile\)' -and $lf -match 'if \(\$Undo\) \{[\s\S]{0,400}Restore-LanguageBefore' -and
    $lf -match "Copy-Item -LiteralPath \`$lib -Destination \(Join-Path \`$guard 'browsers\.ps1'\)"
$roLang = $ro.IndexOf('language-before.json'); $roLoc = $ro.IndexOf("location-before.json'")
$lfRo = $roLang -gt 0 -and $roLoc -gt $roLang -and $ro -match 'Restore-LanguageBefore \$langFile' -and $ro -match "-not \(Test-Path -LiteralPath \`$langFile\)\) \{ Remove-Item -LiteralPath \`$locCopy"
$appSrc = (Get-ChildItem -LiteralPath $app -Filter *.cs | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n"
$lfCalls = [regex]::Matches($appSrc, 'ScriptAction\.LanguageEnglish\(').Count
$rowsLang = [IO.File]::ReadAllText((Join-Path $app 'StatusForm.Rows.cs'))
$lfTray = $lfCalls -eq 2 -and $rowsLang -match 'void FixLanguage\(\)[\s\S]{0,4000}Dialog\.Show[\s\S]{0,1500}LanguageEnglish\(appData, true\)[\s\S]{0,2500}Dialog\.Show[\s\S]{0,2500}LanguageEnglish\(appData, false\)'
if ($lfOk -and $lfRo -and $lfTray) { Write-Host 'PASS language_fix.ps1 records first, only on the button; -Undo and restore.ps1 put it back' } else { Write-Host "FAIL language_fix.ps1 : script=$lfOk restore=$lfRo tray=$lfTray calls=$lfCalls"; $fail++ }

# Taipei time kept (scripts\timezone_fix.ps1): it records the zone and Windows' automatic time zone before it
# changes either, keeps a record that is there, turns automatic time zone off with the value Settings writes
# (tzautoupdate Start=4) and leaves the clock's sync (W32Time) alone; restore.ps1 puts both back from that record,
# the zone only while it is still Taipei time.
$tzPath = Join-Path (Split-Path $app -Parent) 'scripts\timezone_fix.ps1'
$tz = [IO.File]::ReadAllText($tzPath)
$iTzRecord = $tz.IndexOf('WriteAllText($beforeFile')
$iTzChange = $tz.IndexOf("Set-ItemProperty -Path `$autoKey -Name 'Start' -Value 4")
$iTzZone = $tz.IndexOf('& $tzutil /s $taipei')
$tzOk = $tz.StartsWith('#Requires -RunAsAdministrator') -and $iTzRecord -gt 0 -and $iTzChange -gt $iTzRecord -and $iTzZone -gt $iTzChange -and
    $tz -match 'if \(Test-Path -LiteralPath \$beforeFile\)' -and $tz -match "Services\\tzautoupdate'" -and $tz -notmatch 'Services\\W32Time' -and
    $tz -match 'if \(-not \$AutoOnly\)' -and @([IO.File]::ReadAllBytes($tzPath) | Where-Object { $_ -gt 0x7F }).Count -eq 0 -and
    [IO.File]::ReadAllText((Join-Path $app 'Runner.cs')).Contains('RepoScript("timezone_fix.ps1")')
$roTz = $ro -match 'timezone-before\.json' -and $ro -match '\$tzBefore\.autoStart' -and $ro -match '\$tzNow -eq ''Taipei Standard Time'''
if ($tzOk -and $roTz) { Write-Host 'PASS timezone_fix.ps1 records first and turns automatic time zone off; restore.ps1 puts it back' } else { Write-Host "FAIL timezone_fix.ps1 / restore.ps1 : record=$iTzRecord change=$iTzChange zone=$iTzZone tz=$tzOk ro=$roTz"; $fail++ }

# The browser lock (scripts\browsers.ps1, set by browser_proxy.ps1, lifted by stop_core.ps1, put back by
# deploy.ps1 and the watchdog, removed by restore.ps1), on test keys under HKCU: the policy value is the
# exact JSON with the LAN ranges, the record keeps what was there before, Set-BrowserProxy keeps a key's
# other policies, Test-BrowserProxy finds a missing or extra value, and Restore-BrowserProxy (from the
# record read back as JSON) puts each browser back as it was, removing what was not there.
$lockCheck = Join-Path $work 'browser-lock-check.ps1'
Set-Content -LiteralPath $lockCheck -Encoding ASCII -Value @'
param([string]$Src, [string]$Dir)
$ErrorActionPreference = 'Stop'
. $Src
$root = 'HKCU:\Software\ExitLockTest\BrowserLock'
if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
$script:ProxyChromium = @(
    @{ Key = "$root\Chrome"; Browser = 'Chrome'; Field = 'chrome' },
    @{ Key = "$root\Edge"; Browser = 'Edge'; Field = 'edge' },
    @{ Key = "$root\Brave"; Browser = 'Brave'; Field = 'brave' })
$script:FirefoxProxyKey = "$root\Firefox\Proxy"
New-Item -Path "$root\Edge" -Force | Out-Null
Set-ItemProperty -Path "$root\Edge" -Name ProxySettings -Value '{"ProxyMode":"system"}' -Type String
Set-ItemProperty -Path "$root\Edge" -Name QuicAllowed -Value 0 -Type DWord
New-Item -Path $script:FirefoxProxyKey -Force | Out-Null
Set-ItemProperty -Path $script:FirefoxProxyKey -Name Mode -Value 'system' -Type String
'value=' + ((Get-ChromiumProxyValue 7897) -eq '{"ProxyMode":"fixed_servers","ProxyServer":"127.0.0.1:7897","ProxyBypassList":"<local>;10.0.0.0/8;172.16.0.0/12;192.168.0.0/16;169.254.0.0/16;100.64.0.0/10"}')
'empty=' + @(Test-BrowserProxy 7897).Count + ',' + ($null -eq (Read-BrowserProxyLock (Join-Path $Dir 'none.json')))
$rec = Join-Path $Dir 'browser-proxy.json'
New-Item -ItemType Directory -Force -Path $Dir | Out-Null
Write-BrowserProxyLock 7897 (Get-BrowserProxyBefore) $rec
$null = Set-BrowserProxy 7897
'set=' + @(Test-BrowserProxy 7897).Count + ',' + @(Test-BrowserProxy 7890).Count + ',' + ((Get-Item "$root\Edge").GetValue('QuicAllowed') -eq 0)
Remove-ItemProperty -Path "$root\Chrome" -Name ProxySettings
Set-ItemProperty -Path $script:FirefoxProxyKey -Name AutoConfigURL -Value 'http://x/' -Type String
'broken=' + @(Test-BrowserProxy 7897).Count
$null = Set-BrowserProxy 7897
'again=' + @(Test-BrowserProxy 7897).Count
$r = Read-BrowserProxyLock $rec
'record=' + $r.port + ',' + ($null -eq $r.before.chrome) + ',' + $r.before.edge + ',' + @($r.before.firefox).Count
$null = Restore-BrowserProxy $r.before
$ff = Get-Item -LiteralPath $script:FirefoxProxyKey
'restored=' + ($null -eq (Get-Item "$root\Chrome").GetValue('ProxySettings', $null)) + ',' + (Get-Item "$root\Edge").GetValue('ProxySettings') + ',' +
    ((Get-Item "$root\Edge").GetValue('QuicAllowed') -eq 0) + ',' + ($null -eq (Get-Item "$root\Brave").GetValue('ProxySettings', $null)) + ',' +
    $ff.GetValue('Mode') + ',' + @($ff.GetValueNames()).Count
Remove-Item -LiteralPath $script:FirefoxProxyKey -Recurse -Force
$noneObj = ([pscustomobject]@{ firefox = $null })
$null = Restore-BrowserProxy $noneObj
'noFirefox=' + (Test-Path -LiteralPath $script:FirefoxProxyKey)
Remove-Item -LiteralPath $root -Recurse -Force
'@
$lockDir = Join-Path $work 'browser-lock'
if (Test-Path -LiteralPath $lockDir) { Remove-Item -LiteralPath $lockDir -Recurse -Force }
$got = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $lockCheck -Src (Join-Path (Split-Path $app -Parent) 'scripts\browsers.ps1') -Dir $lockDir 2>&1 | Out-String).Trim() -replace '\s+', ' '
$want = 'value=True empty=8,True set=0,4,True broken=2 again=0 record=7897,True,{"ProxyMode":"system"},1 restored=True,{"ProxyMode":"system"},True,True,system,1 noFirefox=False'
if ($got -eq $want) { Write-Host 'PASS browsers.ps1 browser lock' } else { Write-Host "FAIL browsers.ps1 browser lock : $got"; $fail++ }

# The browser lock's hooks: browser_proxy.ps1 refuses without the core listening and records before it
# changes anything; stop_core.ps1 lifts it (keeping the record) once the core is stopped; deploy.ps1 and
# the watchdog put it back; restore.ps1 removes it; the watchdog's copy of browsers.ps1 is a helper.
$scr = Join-Path (Split-Path $app -Parent) 'scripts'
$bp = [IO.File]::ReadAllText((Join-Path $scr 'browser_proxy.ps1'))
$sc = [IO.File]::ReadAllText((Join-Path $scr 'stop_core.ps1'), [Text.Encoding]::UTF8)
$dp = [IO.File]::ReadAllText((Join-Path $scr 'deploy.ps1'), [Text.Encoding]::UTF8)
$wd = [IO.File]::ReadAllText((Join-Path $scr 'killswitch_watchdog.ps1'), [Text.Encoding]::UTF8)
$rs = [IO.File]::ReadAllText((Join-Path $scr 'restore.ps1'), [Text.Encoding]::UTF8)
$ki = [IO.File]::ReadAllText((Join-Path $scr 'killswitch_install.ps1'), [Text.Encoding]::UTF8)
$iListen = $bp.IndexOf('Get-NetTCPConnection')
$iWrite = $bp.IndexOf('Write-BrowserProxyLock $port')
$iSet = $bp.IndexOf('Set-BrowserProxy $port')
$bpOk = $iListen -gt 0 -and $iWrite -gt $iListen -and $iSet -gt $iWrite -and $bp -match 'Test-BrowserProxy \$port'
$iLift = $sc.IndexOf('Clear-BrowserLock }')
$iStop = $sc.IndexOf('Stop-ScheduledTask')
$scOk = $iStop -gt 0 -and $iLift -gt $iStop -and $sc -match 'Restore-BrowserProxy' -and $sc -notmatch 'Remove-Item[^\r\n]*browser-proxy'
$dpOk = $dp -match 'Read-BrowserProxyLock' -and $dp -match 'Set-BrowserProxy'
$wdOk = $wd -match 'Test-BrowserProxy' -and $wd -match 'Set-BrowserProxy' -and $wd.IndexOf('Stop-IfOff', $wd.IndexOf('Test-BrowserProxy')) -gt 0
$rsOk = $rs -match 'browser-proxy\.json' -and $rs -match 'Restore-BrowserProxy'
$kiOk = $ki -match "'browsers\.ps1', 'browsers\.ps1'"
if ($bpOk -and $scOk -and $dpOk -and $wdOk -and $rsOk -and $kiOk) { Write-Host 'PASS browser lock hooks' } else { Write-Host "FAIL browser lock hooks : on=$bpOk stop=$scOk deploy=$dpOk watchdog=$wdOk restore=$rsOk install=$kiOk"; $fail++ }

function Invoke-Exe([string]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo($exe, $arguments)
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit(60000)) { $p.Kill(); return -1 }
    return $p.ExitCode
}

# 0.9's pure pieces: the Connections page's classes and Claude domains.
$logicOut = Join-Path $work 'logic-selftest.txt'
$code = Invoke-Exe ('--logic-selftest "' + $logicOut + '"')
$got = if (Test-Path -LiteralPath $logicOut) { (Get-Content -LiteralPath $logicOut -Raw -Encoding UTF8).Trim() } else { '(no output)' }
if ($code -eq 0 -and $got -like 'PASS *') { Write-Host "PASS logic-selftest ($got)" } else { Write-Host "FAIL logic-selftest : $got"; $fail++ }

# Release signatures: the app's own checks, then sign-release.ps1 (what the maintainer runs)
# against the app's check, with a throwaway key.
$signOut = Join-Path $work 'sign-selftest.txt'
$code = Invoke-Exe ('--sign-selftest "' + $signOut + '"')
$got = if (Test-Path -LiteralPath $signOut) { (Get-Content -LiteralPath $signOut -Raw -Encoding UTF8).Trim() } else { '(no output)' }
if ($code -eq 0 -and $got -like 'PASS *') { Write-Host "PASS sign-selftest ($got)" } else { Write-Host "FAIL sign-selftest : $got"; $fail++ }

$signDir = Join-Path $work 'sign'
New-Item -ItemType Directory -Force -Path $signDir | Out-Null
$key = Join-Path $signDir 'test-key.xml'
$zip = Join-Path $signDir 'ExitLock-v1.2.3.zip'
[IO.File]::WriteAllBytes($zip, [byte[]](1..200))
$signer = Join-Path $app 'sign-release.ps1'
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $signer -NewKey -KeyFile $key *> $null
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $signer -Zip $zip -KeyFile $key -AnyKey *> $null
$signed = $LASTEXITCODE
$good = Invoke-Exe ('--verify-release "' + $zip + '" "' + $zip + '.sig" "' + $key + '"')
$builtIn = Invoke-Exe ('--verify-release "' + $zip + '" "' + $zip + '.sig"')
$renamed = Join-Path $signDir 'ExitLock-v9.9.9.zip'
Copy-Item -LiteralPath $zip -Destination $renamed
$otherName = Invoke-Exe ('--verify-release "' + $renamed + '" "' + $zip + '.sig" "' + $key + '"')
[IO.File]::WriteAllBytes($zip, [byte[]](2..201))
$tampered = Invoke-Exe ('--verify-release "' + $zip + '" "' + $zip + '.sig" "' + $key + '"')
$got = "signed=$signed good=$good builtIn=$builtIn otherName=$otherName tampered=$tampered"
if ($got -eq 'signed=0 good=0 builtIn=1 otherName=1 tampered=1') { Write-Host 'PASS sign-release.ps1 signatures verify in the app' } else { Write-Host "FAIL sign-release.ps1 : $got"; $fail++ }

# CI signs with the key from the secret EXITLOCK_SIGNING_KEY (sign-release.ps1 -KeyFromEnv): the
# signature verifies, nothing of the key is printed (neither when it works nor when the key is bad),
# and nothing is written but the .sig.
$envZip = Join-Path $signDir 'ExitLock-v1.2.4.zip'
[IO.File]::WriteAllBytes($envZip, [byte[]](3..202))
$keyText = [IO.File]::ReadAllText($key)
$modulus = [regex]::Match($keyText, '<Modulus>([^<]{40})').Groups[1].Value
$secretPart = [regex]::Match($keyText, '<D>([^<]{40})').Groups[1].Value
$saved = $env:EXITLOCK_SIGNING_KEY
$savedEap = $ErrorActionPreference
try {
    # the failing runs write to stderr on purpose: collect it, don't stop on it
    $ErrorActionPreference = 'Continue'
    $env:EXITLOCK_SIGNING_KEY = $keyText
    $out1 = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $signer -Zip $envZip -KeyFromEnv -AnyKey 2>&1 | Out-String)
    $envSigned = $LASTEXITCODE
    $envGood = Invoke-Exe ('--verify-release "' + $envZip + '" "' + $envZip + '.sig" "' + $key + '"')
    # a broken key: its text must not show up in the error either
    $env:EXITLOCK_SIGNING_KEY = $keyText.Replace('<D>', '<D>!!')
    $out2 = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $signer -Zip $envZip -KeyFromEnv -AnyKey 2>&1 | Out-String)
    $badCode = $LASTEXITCODE
    $env:EXITLOCK_SIGNING_KEY = ''
    $out3 = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $signer -Zip $envZip -KeyFromEnv -AnyKey 2>&1 | Out-String)
    $emptyCode = $LASTEXITCODE
} finally { $env:EXITLOCK_SIGNING_KEY = $saved; $ErrorActionPreference = $savedEap }
$leak = @($out1, $out2, $out3 | Where-Object { $_.Contains($modulus) -or $_.Contains($secretPart) -or $_.Contains('<RSAKeyValue>') }).Count
$extra = @(Get-ChildItem -LiteralPath $signDir -File | Where-Object { $_.Name -notmatch '^(test-key\.xml|ExitLock-v\d+\.\d+\.\d+\.zip(\.sig)?)$' }).Count
$got = "signed=$envSigned good=$envGood bad=$([int]($badCode -ne 0)) empty=$([int]($emptyCode -ne 0)) leak=$leak extra=$extra"
if ($got -eq 'signed=0 good=0 bad=1 empty=1 leak=0 extra=0') { Write-Host 'PASS sign-release.ps1 -KeyFromEnv signs, and prints nothing of the key' } else { Write-Host "FAIL sign-release.ps1 -KeyFromEnv : $got"; $fail++ }

# The workflow: the secret is read in one place only, the release job's signing step, which runs
# for tags after build and e2e, and hands it to sign-release.ps1 -KeyFromEnv.
$wf = [IO.File]::ReadAllText((Join-Path (Split-Path -Parent $app) '.github\workflows\build.yml')).Replace("`r`n", "`n")
$secretRefs = [regex]::Matches($wf, 'secrets\.').Count
$wfOk = ($secretRefs -eq 1) -and
        ($wf -match '(?m)^\s+EXITLOCK_SIGNING_KEY: \$\{\{ secrets\.EXITLOCK_SIGNING_KEY \}\}\s*$') -and
        ($wf -match '(?ms)^  release:\s*\n\s+if: startsWith\(github\.ref, ''refs/tags/v''\)\s*\n\s+needs: \[build, e2e\]') -and
        ($wf -match 'sign-release\.ps1 -Tag \$env:TAG -KeyFromEnv') -and
        (@($wf -split "`n" | Where-Object { $_ -match '(?i)\b(echo|Write-Host|Write-Output|Out-File|Set-Content|Add-Content)\b' -and $_ -match '\$env:EXITLOCK_SIGNING_KEY' }).Count -eq 0)
if ($wfOk) { Write-Host 'PASS build.yml signs tags with the secret in one step only' } else { Write-Host "FAIL build.yml release signing (secrets.=$secretRefs)"; $fail++ }

# The core update installs only tested cores (CoreUpdate.Tested, zip name and SHA-256): the core the
# release bundles, app\fetch-core.ps1's pinned version and hash for each CPU, must be one of them, and
# the newest for its CPU (so the core update never offers an older core than the release brings).
$fc = [IO.File]::ReadAllText((Join-Path $app 'fetch-core.ps1'))
$cu = [IO.File]::ReadAllText((Join-Path $app 'CoreUpdate.cs'))
$fcVer = [regex]::Match($fc, "(?m)^\`$Version = '(v\d+\.\d+\.\d+)'").Groups[1].Value
$coreBad = @()
foreach ($arch in 'amd64', 'arm64') {
    $prefix = $(if ($arch -eq 'arm64') { 'mihomo-windows-arm64-' } else { 'mihomo-windows-amd64-compatible-' })
    $hash = [regex]::Match($fc, "(?m)^\s+$arch = '([0-9a-f]{64})'").Groups[1].Value
    $entry = '{ "' + $prefix + $fcVer + '.zip", "' + $hash + '" }'
    $newer = @([regex]::Matches($cu, '\{ "' + [regex]::Escape($prefix) + '(v\d+\.\d+\.\d+)\.zip", "[0-9a-f]{64}" \}') |
        Where-Object { $fcVer -and ([version]($_.Groups[1].Value.TrimStart('v')) -gt [version]($fcVer.TrimStart('v'))) })
    if (-not $fcVer -or -not $hash -or -not $cu.Contains($entry) -or $newer.Count -gt 0) { $coreBad += $arch }
}
if ($coreBad.Count -eq 0) { Write-Host "PASS the core update's tested cores hold fetch-core.ps1's $fcVer" }
else { Write-Host ("FAIL CoreUpdate.Tested and fetch-core.ps1 ($fcVer) disagree for " + ($coreBad -join ', ')); $fail++ }

# The self-hosted jump (scripts\vps_jump.sh) installs the same mihomo version on the VPS as the release
# bundles, for x86-64 and ARM64 (its hashes are checked for real by build.yml's vps-jump job), and the
# release folder carries the script and Renci.SshNet.dll (SSH for VpsJump.cs).
$vj = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\vps_jump.sh'))
$vjVer = [regex]::Match($vj, '(?m)^VERSION=(v\d+\.\d+\.\d+)$').Groups[1].Value
$vjOk = $fcVer -and $vjVer -eq $fcVer -and $vj -match '(?m)^SHA_AMD64=[0-9a-f]{64}$' -and $vj -match '(?m)^SHA_ARM64=[0-9a-f]{64}$' -and
    $vj.StartsWith('#!/bin/sh') -and -not ($vj -match '[^\x00-\x7F]')
$bp = [IO.File]::ReadAllText((Join-Path $app 'build.ps1'))
$vjOk = $vjOk -and $bp.Contains("'vps_jump.sh'") -and $bp.Contains("'Renci.SshNet.dll'")
if ($vjOk) { Write-Host "PASS vps_jump.sh pins fetch-core.ps1's $fcVer, and the release carries it with Renci.SshNet.dll" }
else { Write-Host "FAIL vps_jump.sh ($vjVer) and fetch-core.ps1 ($fcVer), or build.ps1, disagree"; $fail++ }

# The look-back site (scripts\lookback-worker.js, run under Node by build.yml's lookback-worker job) ships with
# the release and still carries the placeholder ExitLock replaces with the user's key.
$lw = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\lookback-worker.js'))
if ($lw.Contains('const TOKEN = "__EXITLOCK_TOKEN__";') -and $bp.Contains("'lookback-worker.js'")) { Write-Host "PASS lookback-worker.js carries the key placeholder and ships with the release" }
else { Write-Host "FAIL lookback-worker.js lost its key placeholder, or build.ps1 does not ship it"; $fail++ }

# The LAN gateway's firewall rule (scripts\lan_gateway.ps1): inbound, TCP, only from the local subnet and only on
# private and domain networks, for the built-in core alone; restore.ps1 takes it away with the rest.
$lg = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\lan_gateway.ps1'))
$rs = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\restore.ps1'), [Text.Encoding]::UTF8)
if ($lg.Contains('-Direction Inbound') -and $lg.Contains('-Protocol TCP') -and $lg.Contains('-RemoteAddress LocalSubnet') -and $lg.Contains('-Profile Private, Domain') -and
    $lg.Contains('-Program $exe') -and -not $lg.Contains('-Profile Any') -and $rs.Contains("Get-NetFirewallRule -Name 'ExitLockLanGateway'") -and $lg.Contains("'ExitLockLanGateway'")) {
    Write-Host "PASS lan_gateway.ps1 opens the core's LAN port to the local subnet on private networks only, and restore removes it"
}
else { Write-Host "FAIL lan_gateway.ps1 firewall rule is wider than the local subnet and private networks, or restore.ps1 leaves it"; $fail++ }

# Program folder permissions: a release-like folder that Authenticated Users may change. The app's
# check and harden_appdir.ps1 must agree; the fix runs without admin rights here (we own the folder).
$aclDir = Join-Path $work 'ExitLock-acl'
New-Item -ItemType Directory -Force -Path (Join-Path $aclDir 'scripts'), (Join-Path $aclDir 'docs'), (Join-Path $aclDir 'core') | Out-Null
Set-Content -LiteralPath (Join-Path $aclDir 'ExitLock.exe') -Value 'x'
Set-Content -LiteralPath (Join-Path $aclDir 'scripts\deploy.ps1') -Value 'x'
$me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
& icacls.exe $aclDir /inheritance:r /grant:r "*${me}:(OI)(CI)F" '*S-1-5-11:(OI)(CI)M' /T /Q | Out-Null
$harden = Join-Path (Split-Path $app -Parent) 'scripts\harden_appdir.ps1'
$aclOut = Join-Path $work 'folder-acl.txt'
function Get-FolderAcl { $null = Invoke-Exe ('--folder-acl "' + $aclDir + '" "' + $aclOut + '"'); return ((Get-Content -LiteralPath $aclOut -Raw -Encoding UTF8) -replace '\s+', ' ').Trim() }
$appBefore = Get-FolderAcl
$checkOut = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $harden -Dir $aclDir -UserSid $me -CheckOnly 2>&1 | Out-String)
$checkCode = $LASTEXITCODE
New-Item -ItemType Directory -Force -Path (Join-Path $aclDir 'other') | Out-Null
$appRefuse = Get-FolderAcl
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $harden -Dir $aclDir -UserSid $me *> $null
$refuseCode = $LASTEXITCODE
Remove-Item -LiteralPath (Join-Path $aclDir 'other') -Force
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $harden -Dir $aclDir -UserSid $me *> $null
$fixCode = $LASTEXITCODE
$appAfter = Get-FolderAcl
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $harden -Dir $aclDir -UserSid $me -CheckOnly *> $null
$recheckCode = $LASTEXITCODE
$inherited = @((Get-Acl -LiteralPath (Join-Path $aclDir 'scripts\deploy.ps1')).Access | Where-Object { -not $_.IsInherited }).Count
# (the app's reason is in Chinese; this file has no BOM, so only look for the folder's name in it)
$appRefuse = $appRefuse -replace 'refuse=.+other.*$', 'refuse=<names other>'
$got = "before=[$appBefore] check=$checkCode named=$($checkOut -match 'Authenticated Users') refuse=[$appRefuse] refused=$refuseCode fixed=$fixCode after=[$appAfter] recheck=$recheckCode explicit=$inherited"
$want = 'before=[writers=NT AUTHORITY\Authenticated Users refuse=] check=3 named=True refuse=[writers=NT AUTHORITY\Authenticated Users refuse=<names other>] refused=2 fixed=0 after=[writers= refuse=] recheck=0 explicit=0'
if ($got -eq $want) { Write-Host 'PASS harden_appdir.ps1 and the app agree on the program folder' } else { Write-Host "FAIL program folder : $got"; $fail++ }

# Pause: the watchdog's Stop-IfPaused, cut out of the script and run against a scratch guard dir.
# A pause still to come keeps the filters off (the run stops); one that is over, unreadable or more
# than a day ahead is removed and the run goes on to put the filters back.
$wd = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\killswitch_watchdog.ps1'), [Text.Encoding]::UTF8)
$fn = [regex]::Match($wd, '(?s)\$pauseFile = .*?\r?\n\}\r?\n').Value
$pauseDir = Join-Path $work 'pause'
New-Item -ItemType Directory -Force -Path $pauseDir | Out-Null
$pauseCases = [ordered]@{
    future = [datetime]::UtcNow.AddMinutes(10).ToString('o')
    past   = [datetime]::UtcNow.AddMinutes(-2).ToString('o')
    junk   = 'not a time'
    far    = [datetime]::UtcNow.AddDays(3).ToString('o')
    none   = $null
}
$pauseGot = @()
foreach ($k in $pauseCases.Keys) {
    $pf = Join-Path $pauseDir 'pause-until.txt'
    Remove-Item -LiteralPath $pf -Force -ErrorAction SilentlyContinue
    if ($pauseCases[$k]) { [IO.File]::WriteAllText($pf, $pauseCases[$k]) }
    $case = Join-Path $pauseDir "case-$k.ps1"
    $body = "`$guard = '" + $pauseDir + "'`nfunction Log(`$m) { Write-Host ('LOG ' + `$m) }`n" + $fn +
            "Stop-IfPaused`nWrite-Host ('GOON pauseOver=' + `$script:pauseOver + ' file=' + (Test-Path -LiteralPath `$pauseFile))`n"
    [IO.File]::WriteAllText($case, $body, (New-Object Text.UTF8Encoding($true))) # BOM: the path may hold non-ASCII
    $o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $case 2>&1 | Out-String)
    $pauseGot += $k + ':' + $(if ($o -match 'GOON pauseOver=(\w+) file=(\w+)') { 'on/' + $Matches[1] + '/' + $Matches[2] } elseif ($o -match 'LOG paused until') { 'paused' } else { 'error' })
}
$got = $pauseGot -join ' '
$want = 'future:paused past:on/True/False junk:on/True/False far:on/True/False none:on/False/False'
if ($got -eq $want) { Write-Host 'PASS watchdog pause handling' } else { Write-Host "FAIL watchdog pause : $got"; $fail++ }

# The built-in core ended (killed, crashed): started again at once, unless
# core_install.ps1 or deploy.ps1 runs; the start goes through the same mutex as the TUN restarts.
$fn = [regex]::Match($wd, '(?s)function Get-CoreTaskStep.*?\r?\n\}\r?\n').Value
$taskCase = Join-Path $work 'core-task-step.ps1'
[IO.File]::WriteAllText($taskCase, $fn + "`r`nWrite-Host ('TASK ' + (Get-CoreTaskStep 'Running' `$false) + ' ' + (Get-CoreTaskStep 'Stopped' `$false) + ' ' + (Get-CoreTaskStep 'Stopped' `$true))", (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $taskCase 2>&1 | Out-String)
$got = $(if ($o -match 'TASK (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$repair = [regex]::Match($wd, '(?s)function Repair-CoreTask \{.*?\r?\n\}\r?\n').Value
$branch = ($wd -match 'if \(\$coreHost\.task\) \{ \$status = \[string\]\(Repair-CoreTask') -and
    ($repair -match '(?s)Get-CoreTaskStep \$status \(\$status -eq ''Stopped'' -and \(Test-CoreInstalling\)\).{0,1200}Get-CoreCrashStep \$count \$last \$now.{0,900}Enter-CoreStart.{0,1800}Start-ScheduledTask -TaskName \$coreHost\.task') -and
    ($wd -match "Where-Object \{ \[string\]\`$_\.CommandLine -match '\(core_install\|deploy\)\\\.ps1' \}")
if ($got -eq 'clear start setup' -and $branch) { Write-Host 'PASS watchdog starts an ended built-in core at once' } else { Write-Host "FAIL watchdog core task : $got branch=$branch"; $fail++ }

# A built-in core that keeps ending: started again at once the first 3 times in a row, then every 5
# minutes (the watchdog's Get-CoreCrashStep); what it says logged once per series and core-crashing.txt
# written for the app, removed once it keeps running; also while paused (before Stop-IfPaused).
$fn = [regex]::Match($wd, '(?s)function Get-CoreCrashStep.*?\r?\n\}\r?\n').Value
$crashCase = Join-Path $work 'core-crash-step.ps1'
$body = $fn + @'
$now = [datetime]::UtcNow
$cases = [ordered]@{
    first   = @(0, $null)
    second  = @(1, $now.AddSeconds(-50))
    third   = @(2, $now.AddSeconds(-50))
    fourth  = @(3, $now.AddMinutes(-1))
    four4m  = @(3, $now.AddMinutes(-4))
    four5m  = @(3, $now.AddMinutes(-5))
    many1m  = @(12, $now.AddMinutes(-1))
    nolast  = @(5, $null)
    future  = @(5, $now.AddMinutes(3))
}
$out = foreach ($k in $cases.Keys) { $c = $cases[$k]; $k + ':' + (Get-CoreCrashStep $c[0] $c[1] $now) }
Write-Host ('STEPS ' + ($out -join ' '))
'@
[IO.File]::WriteAllText($crashCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $crashCase 2>&1 | Out-String)
$got = $(if ($o -match 'STEPS (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'first:start second:start third:start fourth:wait four4m:wait four5m:start many1m:wait nolast:start future:start'
$wired = ($repair -match "(?s)Get-BuiltinCoreSays 8.{0,1200}\`$st\['said'\] = '1'") -and ($repair -match "(?s)core-crashing\.txt.{0,3000}WriteAllText\(\`$flagFile") -and
    ($repair -match "(?s)if \(\`$status -eq 'Running'\) \{.{0,300}Remove-Item -LiteralPath \`$crashFile, \`$flagFile") -and
    ($wd -match '(?s)Stop-IfOff\r?\n[^\r\n]*\r?\n\s*if \(\$coreHost\.task -and \(Test-PauseActive\)\) \{ \[void\]\(Repair-CoreTask\) \}\r?\n\s*Stop-IfPaused')
if ($got -eq $want -and $wired) { Write-Host 'PASS watchdog backs off from a built-in core that keeps ending' } else { Write-Host "FAIL watchdog core crash loop wired=$wired : $got"; $fail++ }

# One watchdog run at a time (both tasks start at boot; pause.ps1 runs it as the administrator):
# a machine-wide mutex an administrator can open even when SYSTEM made it, the core start and the
# blocked log through the same helper, and a FAIL line that says where.
$fn = [regex]::Match($wd, '(?s)function New-SharedMutex.*?\r?\n\}\r?\n').Value
$mxCase = Join-Path $work 'shared-mutex.ps1'
[IO.File]::WriteAllText($mxCase, $fn + "`r`n`$m = New-SharedMutex ('Global\ExitLockTest' + `$PID)`r`n`$r = @(`$m.GetAccessControl().GetAccessRules(`$true, `$false, [Security.Principal.SecurityIdentifier]) | Where-Object { [string]`$_.MutexRights -eq 'FullControl' } | ForEach-Object { `$_.IdentityReference.Value } | Sort-Object)`r`nWrite-Host ('MUTEX ' + (`$r -join ','))", (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $mxCase 2>&1 | Out-String)
$got = $(if ($o -match 'MUTEX (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$uses = ($wd -match '(?s)\ntry \{.{0,600}New-SharedMutex ''Global\\ExitLockWatchdog''.{0,120}WaitOne\(120000\).{0,200}Stop-IfOff') -and
    ($wd -match "New-SharedMutex 'Global\\ExitLockCoreStart'") -and ($wd -match "New-SharedMutex 'Global\\ExitLockBlockedLog'") -and
    ($wd -notmatch "Mutex\(\`$false, 'Global\\") -and ($wd -match '(?s)ScriptLineNumber.{0,200}Log \("FAIL: " \+ \$_ \+ \$at\)')
if ($got -eq 'S-1-5-18,S-1-5-32-544' -and $uses) { Write-Host 'PASS watchdog runs one at a time' } else { Write-Host "FAIL watchdog run mutex : $got uses=$uses"; $fail++ }

# 破坏性验收 (scripts\disruptive.ps1) of the built-in core. It does not run without the built-in core,
# nor while the filters are off (protection off, paused, let through while Clash Verge was closed
# before 0.16.0, not deployed): a stopped core would let programs out with the real IP. The exit is
# found when rules are not the config's last block (the built-in core's sniffer, dns and tun follow
# them) and when they are.
# Test 10 holds the watchdog's core-start mutex while the core is down; test 13 leaves the start to
# the watchdog and starts the core itself only after 150 s.
$dis = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\disruptive.ps1'), [Text.Encoding]::UTF8)
$chText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\corehost.ps1'), [Text.Encoding]::UTF8)
$fns = foreach ($n in 'Get-NotRunReason', 'Get-TopBlock', 'Get-ExitInfo') { [regex]::Match($dis, '(?s)function ' + $n + '\b.*?\r?\n\}\r?\n').Value }
$disCase = Join-Path $work 'disruptive-cases.ps1'
$disBody = ($fns -join "`r`n") + "`r`n`$G = '" + (Join-Path $work 'guard-disruptive') + "'`r`n" + @'
New-Item -ItemType Directory -Force $G | Out-Null
$now = [datetime]::UtcNow
$why = @()
$why += 'none=' + (Get-NotRunReason $G $now)
[IO.File]::WriteAllText((Join-Path $G 'watchdog.ps1'), '#')
$why += 'on=' + (Get-NotRunReason $G $now)
$pf = Join-Path $G 'pause-until.txt'
[IO.File]::WriteAllText($pf, $now.AddMinutes(5).ToString('o'))
$why += 'paused=' + (Get-NotRunReason $G $now)
[IO.File]::WriteAllText($pf, $now.AddMinutes(-5).ToString('o'))
$why += 'over=' + (Get-NotRunReason $G $now)
[IO.File]::WriteAllText($pf, 'junk')
$why += 'junk=' + (Get-NotRunReason $G $now)
[IO.File]::Delete($pf)
[IO.File]::WriteAllText((Join-Path $G 'verge-closed.txt'), '#')
$why += 'closed=' + (Get-NotRunReason $G $now)
[IO.File]::Delete((Join-Path $G 'verge-closed.txt'))
[IO.File]::WriteAllText((Join-Path $G 'off.flag'), '#')
$why += 'off=' + (Get-NotRunReason $G $now)
Write-Host ('WHY ' + ($why -join '|'))
$script:cfgText = "mixed-port: 7897`r`nproxies:`r`n  - name: Hop`r`n    type: socks5`r`n    server: 192.0.2.9`r`n    port: 1080`r`n  - name: Dead`r`n    type: socks5`r`n    server: 127.0.0.1`r`n    port: 1`r`n" +
    "  - name: Res`r`n    type: http`r`n    server: 192.0.2.5`r`n    port: 1080`r`n    dialer-proxy: Jump`r`nproxy-groups:`r`n  - name: Jump`r`n    type: select`r`n    proxies:`r`n      - Hop`r`n      - Dead`r`n" +
    "  - name: Overseas`r`n    type: select`r`n    proxies:`r`n      - Res`r`nrules:`r`n  - DOMAIN-SUFFIX,claude.ai,Overseas`r`n  - MATCH,Overseas`r`nsniffer:`r`n  enable: true`r`ndns:`r`n  enable: true`r`ntun:`r`n  enable: true`r`n  device: ExitLock`r`n"
$a = Get-ExitInfo
$script:cfgText = "proxies:`n- name: Res`n  type: socks5`n  server: 192.0.2.5`n  port: 1080`nproxy-groups:`n- name: Overseas`n  type: select`n  proxies:`n  - Res`nrules:`n- MATCH,Overseas`n"
$b = Get-ExitInfo
Write-Host ('EXIT ' + $a.Mode + '/' + $a.Dialer + '/' + @($a.Servers).Count + ' ' + $b.Mode + '/' + $b.Dialer + '/' + @($b.Servers).Count)
'@
[IO.File]::WriteAllText($disCase, $disBody, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $disCase 2>&1 | Out-String)
$got = $(if ($o -match 'WHY (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() }) + ' ; ' + $(if ($o -match 'EXIT (.+)') { $Matches[1].Trim() } else { 'no exit' })
$want = 'none=protection is not deployed|on=|paused=protection is paused|over=a pause is ending; run it again in a minute|junk=a pause is ending; run it again in a minute|' +
        'closed=the filters are off while Clash Verge is closed|off=protection is off ; chain/Jump/1 direct//1'
$t13 = [regex]::Match($dis, '(?s)function Test-13\b.*?\r?\n\}\r?\n').Value
$t10 = [regex]::Match($dis, '(?s)function Test-10Builtin\b.*?\r?\n\}\r?\n').Value
$main = $dis.Substring($dis.IndexOf("Log 'disruptive start'"))
$order = @(
    ($t10 -match '(?s)Enter-CoreStartMutex 30000.{0,300}try \{.{0,200}Stop-ScheduledTask.*\} finally \{.*Start-ScheduledTask.*ReleaseMutex'),
    ($t13.IndexOf('Start-ScheduledTask') -gt $t13.IndexOf('TotalSeconds -lt 150') -and $t13.IndexOf('Enter-CoreStartMutex') -gt $t13.IndexOf('TotalSeconds -lt 150')),
    ($main.IndexOf('Get-NotRunReason') -gt 0 -and $main.IndexOf('Get-NotRunReason') -lt $main.IndexOf('Get-PipeInfo')),
    ($main.IndexOf('if (-not $builtin)') -gt 0 -and $main.IndexOf('if (-not $builtin)') -lt $main.IndexOf('Get-NotRunReason') -and
     $main -match "Name = '13'; Pass = \(Test-13\)" -and $dis -notmatch 'Test-11|clash_verge_service'),
    ($chText -match "(?s)function Enter-CoreStartMutex.{0,400}'S-1-5-18', 'S-1-5-32-544'.{0,400}Mutex\(\`$false, 'Global\\ExitLockCoreStart'")
) -join ''
if ($got -eq $want -and $order -eq 'TrueTrueTrueTrueTrue') { Write-Host 'PASS disruptive acceptance: built-in core, not while the filters are off, exit parsing' }
else { Write-Host "FAIL disruptive acceptance : $got order=$order"; $fail++ }

# Protection off leaves the built-in core's task (0.12.0's off.ps1 removed it with the watchdog's, and
# the core then stayed stopped, also after a restart); Restart core and Turn protection on register it again if missing.
$offText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\killswitch_off.ps1'), [Text.Encoding]::UTF8)
$depText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\deploy.ps1'), [Text.Encoding]::UTF8)
$ciText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\core_install.ps1'), [Text.Encoding]::UTF8)
$keepTask = ($offText -match "\`$_\.TaskName -match '\^ExitLock' -and \`$_\.TaskName -ne 'ExitLockCore'") -and
    ($ciText -match '(?s)if \(\$Restart\) \{.{0,600}Register-CoreTask.{0,200}Stop-Core') -and
    ($depText -match "(?s)-not \(Get-ScheduledTask -TaskName \`$coreHost\.task.{0,600}core_install\.ps1'\) -Restart")
if ($keepTask) { Write-Host 'PASS protection off keeps the built-in core task' } else { Write-Host 'FAIL protection off and the built-in core task'; $fail++ }

# The quick actions (no administrator prompt): only these requests, a pause of an hour at most, 6 a day, never over a
# running one; the task may be run by SYSTEM, administrators and the one user, and changed by no one else.
$qText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\quick.ps1'), [Text.Encoding]::UTF8)
$quickOk = ($qText -match [regex]::Escape("'^(pause-(5|15|30|60)|resume|core-restart):([0-9a-f]{8})$'")) -and
    ($qText -match '\$MaxMinutes = 60\r?\n\$MaxPerDay = 6') -and ($qText -match "a pause runs already: changing it needs the administrator prompt") -and
    ($qText -match "Test-Path -LiteralPath \(Join-Path \`$guard 'off\.flag'\)\) \{ Done 1") -and
    ($chText -match [regex]::Escape("'D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;' + `$UserSid + ')'")) -and
    ($chText -match [regex]::Escape("if (`$UserSid -notmatch '^S-1-5-21-\d+-\d+-\d+-\d+$') { return `$false }"))
if ($quickOk) { Write-Host 'PASS quick actions: checked requests, capped pauses, the task for one user' } else { Write-Host 'FAIL quick actions checks'; $fail++ }
# The built-in core running without its TUN: the watchdog's Get-NoTunStep, cut out of the script.
# Started again once two runs 50 s apart agree, then after 2, 4, 8, 16 and at most 30 minutes.
$fn = [regex]::Match($wd, '(?s)function Get-NoTunStep.*?\r?\n\}\r?\n').Value
$noTunCase = Join-Path $work 'notun-step.ps1'
$body = $fn + @'
$now = [datetime]::UtcNow
$long = $now.AddHours(-1)
$cases = [ordered]@{
    first    = @($null, 0, $null)
    future   = @($now.AddMinutes(5), 0, $null)
    recent   = @($now.AddSeconds(-30), 0, $null)
    lasting  = @($now.AddSeconds(-61), 0, $null)
    one1m    = @($long, 1, $now.AddMinutes(-1))
    one3m    = @($long, 1, $now.AddMinutes(-3))
    three7m  = @($long, 3, $now.AddMinutes(-7))
    three9m  = @($long, 3, $now.AddMinutes(-9))
    nine29m  = @($long, 9, $now.AddMinutes(-29))
    nine31m  = @($long, 9, $now.AddMinutes(-31))
    lastnext = @($long, 2, $now.AddMinutes(5))
}
$out = foreach ($k in $cases.Keys) { $c = $cases[$k]; $k + ':' + (Get-NoTunStep $c[0] $c[1] $c[2] $now) }
Write-Host ('STEPS ' + ($out -join ' '))
'@
[IO.File]::WriteAllText($noTunCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $noTunCase 2>&1 | Out-String)
$got = $(if ($o -match 'STEPS (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'first:note future:note recent:wait lasting:start one1m:wait one3m:start three7m:wait three9m:start nine29m:wait nine31m:start lastnext:start'
if ($got -eq $want) { Write-Host 'PASS watchdog built-in core without its TUN' } else { Write-Host "FAIL watchdog core without TUN : $got"; $fail++ }

# What the built-in core said, as kept in the logs: errors and TUN warnings only, no connection
# lines, web addresses and public IPv4 addresses masked (corehost.ps1 Select-CoreSays).
$saysCase = Join-Path $work 'core-says.ps1'
$body = '. ''' + (Join-Path (Split-Path $app -Parent) 'scripts\corehost.ps1') + "'`n" + @'
$lines = @(
    'time="2026-12-10T13:31:30+08:00" level=info msg="Start initial configuration in progress"',
    'time="2026-12-10T13:31:38+08:00" level=warning msg="Start Tun interface timeout: set ipv4 options: Element not found. [retrying 1/3]"',
    'time="2026-12-10T13:31:44+08:00" level=error msg="Start TUN listening error: configure tun interface: set ipv4 options: Element not found."',
    'time="2026-12-10T13:31:45+08:00" level=warning msg="[TCP] dial Overseas (match RuleSet/x) 198.18.0.1:5000 --> www.example.com:443 error: timeout"',
    'time="2026-12-10T13:31:46+08:00" level=error msg="[Provider] sub pull error: Get \"https://sub.example.com/api?token=abc\": dial tcp 203.0.113.9:443: i/o timeout"',
    'time="2026-12-10T13:31:47+08:00" level=warning msg="proxy port in use"',
    'time="2026-12-10T13:31:48+08:00" level=error msg="listen 127.0.0.1:7897 and 192.168.1.2 and 198.18.0.1: in use"'
)
Write-Host ('SAYS ' + ((Select-CoreSays $lines) -join ' || '))
'@
[IO.File]::WriteAllText($saysCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $saysCase 2>&1 | Out-String)
$got = $(if ($o -match 'SAYS (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'level=warning msg="Start Tun interface timeout: set ipv4 options: Element not found. [retrying 1/3]" || ' +
        'level=error msg="Start TUN listening error: configure tun interface: set ipv4 options: Element not found." || ' +
        'level=error msg="[Provider] sub pull error: Get \"<url> dial tcp x.x.x.x:443: i/o timeout" || ' +
        'level=error msg="listen 127.0.0.1:7897 and 192.168.1.2 and 198.18.0.1: in use"'
if ($got -eq $want) { Write-Host 'PASS built-in core output kept for the log' } else { Write-Host "FAIL core output : $got"; $fail++ }

# The watchdog task also runs 5 s after a wake from sleep or a network connecting (corehost.ps1
# New-WatchdogTriggers); a failure to make those is noted, and tried again only a day later.
$wakeCase = Join-Path $work 'wake-triggers.ps1'
$body = '. ''' + (Join-Path (Split-Path $app -Parent) 'scripts\corehost.ps1') + "'`n" + '$WakeTriggerMark = ''' + (Join-Path $work 'wake-mark.txt') + "'`n" + @'
$a = @(New-WatchdogTriggers 1 -Wake)
$ev = @($a | Where-Object { $_.CimClass.CimClassName -eq 'MSFT_TaskEventTrigger' })
$b = @(New-WatchdogTriggers 5)
$r = @()
$r += 'all' + $a.Count + ' events' + $ev.Count + ' delay' + @($ev | Where-Object { $_.Delay -eq 'PT5S' }).Count
$r += 'wake' + @($ev | Where-Object { $_.Subscription -match 'Power-Troubleshooter' -and $_.Subscription -match 'EventID=1\]' }).Count
$r += 'net' + @($ev | Where-Object { $_.Subscription -match 'NetworkProfile/Operational' -and $_.Subscription -match 'EventID=10000' }).Count
$r += 'plain' + $b.Count + ' failed' + $script:WakeTriggersFailed
$r += 'retry0:' + (Test-WakeTriggerRetry)
$script:WakeTriggersFailed = $true; Set-WakeTriggerMark
$r += 'retry1:' + (Test-WakeTriggerRetry)
[IO.File]::WriteAllText($WakeTriggerMark, [datetime]::UtcNow.AddHours(-25).ToString('o'))
$r += 'retry2:' + (Test-WakeTriggerRetry)
$script:WakeTriggersFailed = $false; Set-WakeTriggerMark
$r += 'cleared:' + (-not (Test-Path -LiteralPath $WakeTriggerMark))
Write-Host ('WAKE ' + ($r -join ' '))
'@
[IO.File]::WriteAllText($wakeCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $wakeCase 2>&1 | Out-String)
$got = $(if ($o -match 'WAKE (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'all4 events2 delay2 wake1 net1 plain2 failedFalse retry0:True retry1:False retry2:True cleared:True'
$wakeUse = ($wd -match 'Test-TaskNeedsRepair \$t\.Name -Wake:\$t\.Wake') -and ($wd -match 'New-WatchdogTriggers \$t\.Every -Wake:\$t\.Wake') -and
    ($ki -match "-TaskName 'ExitLock' .{0,60}New-WatchdogTriggers 1 -Wake")
if ($got -eq $want -and $wakeUse) { Write-Host 'PASS watchdog runs on a wake from sleep and a network change' } else { Write-Host "FAIL wake triggers : $got (used: $wakeUse)"; $fail++ }

# Since 0.16.0 the watchdog never takes the filters off by itself (0.15.0's direct access while Clash
# Verge was quit is gone): only pause.ps1 and off.ps1 do. That setting's files are cleared, and
# filters left off for it go back; with no core-host.txt the built-in core's defaults are used.
$noOpen = (([regex]::Matches($wd, 'Guard\]::(Remove|Open)\(\)')).Count -eq 0) -and
    ($wd -match "(?s)foreach \(\`$f in 'verge-closed\.txt'.{0,300}Remove-Item") -and
    ($wd -match '(?s)\$coreHost = Read-CoreHost\r?\nif \(-not \$coreHost\) \{ \$coreHost = New-BuiltinHost \}') -and
    ($wd -notmatch 'Get-VergeStep|Get-ServiceStep|clash_verge_service|ClashVergeDir')
if ($noOpen) { Write-Host 'PASS watchdog keeps the filters whatever runs (no direct access on a quit client)' } else { Write-Host 'FAIL watchdog still opens the filters by itself'; $fail++ }

# Clash Verge's core beside the built-in core (step 2a): stopped at most twice within 10 minutes,
# then left 15 minutes after the last time (the watchdog's Get-ConflictStep); the app is told.
$fn = [regex]::Match($wd, '(?s)function Get-ConflictStep.*?\r?\n\}\r?\n').Value
$cfCase = Join-Path $work 'conflict-step.ps1'
$body = $fn + @'
$now = [datetime]::UtcNow
$cases = [ordered]@{
    none     = @()
    one      = @($now.AddMinutes(-1))
    twonow   = @($now.AddMinutes(-5), $now.AddMinutes(-2))
    two14    = @($now.AddMinutes(-20), $now.AddMinutes(-14))
    two16    = @($now.AddMinutes(-20), $now.AddMinutes(-16))
    twofar   = @($now.AddMinutes(-30), $now.AddMinutes(-2))
    three    = @($now.AddMinutes(-40), $now.AddMinutes(-9), $now.AddMinutes(-3))
    unsorted = @($now.AddMinutes(-3), $now.AddMinutes(-40), $now.AddMinutes(-9))
    future   = @($now.AddMinutes(5), $now.AddMinutes(6))
}
$out = foreach ($k in $cases.Keys) { $k + ':' + (Get-ConflictStep ([datetime[]]$cases[$k]) $now) }
Write-Host ('STEPS ' + ($out -join ' '))
'@
[IO.File]::WriteAllText($cfCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $cfCase 2>&1 | Out-String)
$got = $(if ($o -match 'STEPS (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'none:restart one:restart twonow:wait two14:wait two16:restart twofar:restart three:wait unsorted:wait future:restart'
$wired = ($wd -match '(?s)\(Test-VergeCore\) -and \(Test-ConflictRestart\)\) \{.{0,200}Enter-CoreStart') -and
    ($wd -match "(?s)function Test-ConflictRestart \{.{0,200}verge-core-conflict\.txt.{0,600}Get-ConflictStep") -and
    ([IO.File]::ReadAllText((Join-Path $app 'Probe.cs')) -match 'verge-core-conflict\.txt')
if ($got -eq $want -and $wired) { Write-Host 'PASS watchdog backs off from Clash Verge''s core beside the built-in one' } else { Write-Host "FAIL watchdog core clash backoff wired=$wired : $got"; $fail++ }

# wfp.cs compiled once (corehost.ps1 Import-WfpGuard): the first run builds wfp-<hash>.dll and
# deletes DLLs of other versions, the next loads it (same keys as from the source); the last
# filters in place are saved and read back as the same plan (Save-GoodPlan, Read-GoodPlan), and an
# unchanged plan is not written again. The watchdog, the install and pause.ps1 use it.
$dllDir = Join-Path ([IO.Path]::GetTempPath()) ('exitlock-wfpdll-' + $PID)
Remove-Item -LiteralPath $dllDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $dllDir | Out-Null
$dllCase = Join-Path $work 'wfp-dll.ps1'
$body = @'
param([string]$Scripts, [string]$Dir)
$ErrorActionPreference = 'Stop'
. (Join-Path $Scripts 'corehost.ps1')
$src = Join-Path $Dir 'wfp.cs'
if (-not (Test-Path -LiteralPath $src)) { Copy-Item -LiteralPath (Join-Path $Scripts 'wfp.cs') -Destination $src }
$old = Join-Path $Dir 'wfp-000000000000.dll'
if (-not (Test-Path -LiteralPath (Get-WfpDllPath $src $Dir))) { [IO.File]::WriteAllText($old, 'old') }
$how = Import-WfpGuard $src $Dir
$dll = Get-WfpDllPath $src $Dir
$p = New-Object ExitLockWfp.Plan
$p.TunV4 = '198.18.0.9'
$p.CorePaths.Add('C:\cg\verge-mihomo.exe')
$p.DirectPaths.Add('D:\Steam\steam.exe')
$pf = Join-Path $Dir 'plan-good.txt'
Remove-Item -LiteralPath $pf -Force -ErrorAction SilentlyContinue
Save-GoodPlan $p $pf
$t1 = (Get-Item -LiteralPath $pf).LastWriteTimeUtc
Start-Sleep -Milliseconds 100
Save-GoodPlan $p $pf
$r = Read-GoodPlan $pf
Write-Host ('WFPDLL how=' + $how + ' name=' + ((Split-Path -Leaf $dll) -match '^wfp-[0-9a-f]{12}\.dll$') + ' from=' + ([IO.Path]::GetFileName([ExitLockWfp.Guard].Assembly.Location) -eq (Split-Path -Leaf $dll)) +
    ' old=' + (Test-Path -LiteralPath $old) + ' key=' + [ExitLockWfp.Guard]::SubLayerKey + ' plan=' + ($r.Id -eq $p.Id) + ' rewritten=' + ((Get-Item -LiteralPath $pf).LastWriteTimeUtc -ne $t1) +
    ' none=' + ($null -eq (Read-GoodPlan (Join-Path $Dir 'none.txt'))))
'@
[IO.File]::WriteAllText($dllCase, $body, (New-Object Text.UTF8Encoding($true)))
$dllGot = @()
foreach ($run in 1, 2) {
    $o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $dllCase -Scripts (Join-Path (Split-Path $app -Parent) 'scripts') -Dir $dllDir 2>&1 | Out-String)
    $dllGot += $(if ($o -match 'WFPDLL (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
}
Remove-Item -LiteralPath $dllDir -Recurse -Force -ErrorAction SilentlyContinue
$got = $dllGot -join ' | '
$rest = ' name=True from=True old=False key=be495091-5a5e-3c7f-bb22-55f8a9bf1a1a plan=True rewritten=False none=True'
$want = 'how=built' + $rest + ' | how=dll' + $rest
$ksText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\killswitch_install.ps1'), [Text.Encoding]::UTF8)
$psText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\pause.ps1'), [Text.Encoding]::UTF8)
$wired = ($wd -match 'Import-WfpGuard \(Join-Path \$PSScriptRoot ''wfp\.cs''\) \$guard') -and ($wd -notmatch '(?m)^\s+if \(-not \(''ExitLockWfp\.Guard'' -as \[type\]\)\) \{ Add-Type') -and
    ($ksText -match 'Import-WfpGuard \$src \$guard') -and ($psText -match 'Import-WfpGuard \(Join-Path \$guard ''wfp\.cs''\) \$guard') -and
    ($wd -match 'Save-GoodPlan \$plan') -and ($ksText -match 'Save-GoodPlan \$plan')
if ($got -eq $want -and $wired) { Write-Host 'PASS wfp.cs compiled once to a DLL in the guard dir; last plan kept' } else { Write-Host "FAIL wfp.cs DLL wired=$wired : $got"; $fail++ }

# The guard service (scripts\guard_service.cs, corehost.ps1 Build-GuardService): compiled as C# 5 with
# wfp.cs into a service exe; a source that does not compile gives the compiler's error, not an exe.
# Its decisions: the watchdog's task at once when the filters are off outside a pause, after 8 s when
# the core is gone, then further apart (15, 30, 60, 120 s); never within 5 s of the last run, a wake
# or a network change after 20 s; nothing while protection is off. Wired into the install, the
# watchdog's self-heal (step 3b), pause.ps1 -Helpers, the app's helper check, off.ps1, restore.ps1
# and the app's own --wfp-remove.
$gsDir = Join-Path ([IO.Path]::GetTempPath()) ('exitlock-guardsvc-' + $PID)
Remove-Item -LiteralPath $gsDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path (Join-Path $gsDir 'bad') | Out-Null
$gsCase = Join-Path $work 'guard-service.ps1'
$body = @'
param([string]$Scripts, [string]$Dir)
$ErrorActionPreference = 'Stop'
. (Join-Path $Scripts 'corehost.ps1')
foreach ($f in 'guard_service.cs', 'wfp.cs') { Copy-Item -LiteralPath (Join-Path $Scripts $f) -Destination (Join-Path $Dir $f) }
Copy-Item -LiteralPath (Join-Path $Scripts 'wfp.cs') -Destination (Join-Path $Dir 'bad\wfp.cs')
[IO.File]::WriteAllText((Join-Path $Dir 'bad\guard_service.cs'), 'namespace X { class Y { void Z( } }')
$src = Join-Path $Dir 'guard_service.cs'
$exe = Join-Path $Dir 'guard-service.exe'
$err = Build-GuardService $src $exe
$badErr = Build-GuardService (Join-Path $Dir 'bad\guard_service.cs') (Join-Path $Dir 'bad\guard-service.exe')
$hash = Get-GuardServiceSourceHash $src
Add-Type -AssemblyName System.ServiceProcess
$asm = [Reflection.Assembly]::LoadFrom($exe)
$entry = $asm.EntryPoint.DeclaringType.FullName
$isSvc = [ExitLockService.GuardService].IsSubclassOf([System.ServiceProcess.ServiceBase])
$now = New-Object DateTime(2026, 12, 18, 12, 0, 0, [DateTimeKind]::Utc)
function L([bool]$Off, [bool]$Paused, [bool]$Builtin, [bool]$CoreUp, [bool]$Known, [bool]$On) {
    $l = New-Object ExitLockService.Look
    $l.Off = $Off; $l.Paused = $Paused; $l.Builtin = $Builtin; $l.CoreUp = $CoreUp; $l.FiltersKnown = $Known; $l.FiltersOn = $On
    return $l
}
function W($Look, [double]$Gone) { $w = [ExitLockService.Logic]::Wrong($Look, $Gone); if ($w) { $w } else { '-' } }
$wrong = @(
    (W $null 0),
    (W (L $true $false $true $false $true $false) 60),
    (W (L $false $false $true $true $true $false) 0),
    (W (L $false $true $true $true $true $false) 0),
    (W (L $false $false $true $false $true $true) 7),
    (W (L $false $false $true $false $true $true) 8),
    (W (L $false $true $true $false $true $false) 8),
    (W (L $false $false $false $false $true $true) 60),
    (W (L $false $false $true $true $false $false) 0)
) -join ','
$waits = @(0, 1, 2, 3, 4, 5, 40 | ForEach-Object { [ExitLockService.Logic]::WaitBefore($_) }) -join ','
function D([string]$W, [bool]$Asked, [double]$Ago, [int]$Streak) {
    $last = $(if ($Ago -lt -1e8) { [DateTime]::MinValue } else { $now.AddSeconds(-$Ago) })
    if ([ExitLockService.Logic]::Due($W, $Asked, $now, $last, $Streak)) { '1' } else { '0' }
}
$due = @(
    (D 'filters' $false -1e9 0), (D 'filters' $false 3 0), (D 'filters' $false 10 1), (D 'filters' $false 16 1),
    (D 'core' $false 100 4), (D 'core' $false 130 4), (D '' $true 10 0), (D '' $true 21 0), (D '' $false -1e9 0), (D 'core' $false -3600 3)
) -join ''
$pause = @(
    [ExitLockService.Logic]::PauseActive($now.AddMinutes(10).ToString('o'), $now),
    [ExitLockService.Logic]::PauseActive($now.AddMinutes(-1).ToString('o'), $now),
    [ExitLockService.Logic]::PauseActive($now.AddHours(25).ToString('o'), $now),
    [ExitLockService.Logic]::PauseActive('soon', $now),
    [ExitLockService.Logic]::PauseActive($null, $now)
) -join ','
$hostRead = ([ExitLockService.Logic]::IsBuiltin([string[]]@('# made by core_install.ps1', 'kind = builtin'))) -and -not ([ExitLockService.Logic]::IsBuiltin([string[]]@('kind=client'))) -and -not ([ExitLockService.Logic]::IsBuiltin($null))
$procs = ([ExitLockService.Logic]::CoreProcs([string[]]@('coreproc=exitlock-mihomo', 'coreproc = other', 'coreproc=a b'))) -join '+'
$none = ([ExitLockService.Logic]::CoreProcs($null)) -join '+'
# the protection ledger: state and core per look, when a line is due, which files go, a small ledger for the app to read
function S($Look) { [ExitLockService.Logic]::LedgerState($Look) + '/' + [ExitLockService.Logic]::LedgerCore($Look) }
$lgStates = @((S $null), (S (L $true $false $true $true $true $true)), (S (L $false $true $true $true $true $false)), (S (L $false $false $true $true $false $false)),
    (S (L $false $false $true $true $true $true)), (S (L $false $false $true $false $true $false)), (S (L $false $false $false $false $true $true))) -join ','
$lgDue = @(
    [ExitLockService.Logic]::LedgerDue('on', 'up', 'on', 'up', $now, $now.AddSeconds(-599)),
    [ExitLockService.Logic]::LedgerDue('on', 'up', 'on', 'up', $now, $now.AddSeconds(-600)),
    [ExitLockService.Logic]::LedgerDue('open', '-', 'on', 'up', $now, $now.AddSeconds(-2)),
    [ExitLockService.Logic]::LedgerDue('on', 'down', 'on', 'up', $now, $now.AddSeconds(-2)),
    [ExitLockService.Logic]::LedgerDue('on', 'up', 'on', 'up', $now, $now.AddSeconds(30))
) -join ','
$lgExp = @([ExitLockService.Logic]::LedgerExpired('ledger-2026-09.log', $now), [ExitLockService.Logic]::LedgerExpired('ledger-2026-10.log', $now),
    [ExitLockService.Logic]::LedgerExpired('guard-service.log', $now)) -join ','
$lgDir = Join-Path $Dir 'ledger'
New-Item -ItemType Directory -Force -Path $lgDir | Out-Null
$prev = [ExitLockService.Logic]::Genesis
$lgLines = New-Object System.Collections.Generic.List[string]
foreach ($e in @(@(0, 'on', 'up', 'start'), @(5, 'open', '-', 'change'), @(8, 'on', 'up', 'change'), @(18, 'on', 'up', 'stop'))) {
    $line = [ExitLockService.Logic]::LedgerLine($prev, $now.AddMinutes($e[0]), $e[1], $e[2], $e[3])
    $prev = [ExitLockService.Logic]::HashOf($line)
    $lgLines.Add($line)
}
$lgFile = [ExitLockService.Logic]::LedgerFile($now)
[IO.File]::WriteAllText((Join-Path $lgDir $lgFile), (($lgLines -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
$lgHash = ([ExitLockService.Logic]::HashOf('a|b') -eq $null) -and ($prev -match '^[0-9a-f]{32}$')
Write-Host ('GUARDSVC built=' + ($err -eq '' -and (Test-Path -LiteralPath $exe)) + ' bad=' + ($badErr -ne '' -and -not (Test-Path -LiteralPath (Join-Path $Dir 'bad\guard-service.exe'))) +
    ' hash=' + ($hash -match '^[0-9a-f]{128}$') + ' entry=' + $entry + ' service=' + $isSvc + ' name=' + [ExitLockService.Logic]::Name +
    ' wrong=' + $wrong + ' waits=' + $waits + ' due=' + $due + ' pause=' + $pause + ' host=' + $hostRead + ' procs=' + $procs + ' none=' + $none + ' ledger=' + $lgStates + ' lgdue=' + $lgDue + ' lgexp=' + $lgExp + ' lgfile=' + $lgFile + ' lghash=' + $lgHash)
'@
[IO.File]::WriteAllText($gsCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $gsCase -Scripts (Join-Path (Split-Path $app -Parent) 'scripts') -Dir $gsDir 2>&1 | Out-String)
$got = $(if ($o -match 'GUARDSVC (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
# the app reads the ledger the service wrote (ExitLock.exe --ledger-report, Ledger.cs), and finds a line changed by hand
$lgDir = Join-Path $gsDir 'ledger'
$lgNow = [DateTime]::Parse('2026-12-18T12:30:00Z', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AdjustToUniversal).ToLocalTime().ToString('s', [Globalization.CultureInfo]::InvariantCulture)
$lgHtml = Join-Path $work 'ledger-report.html'
$lgTxt = Join-Path $work 'ledger-report.txt'
$lgOk = $false; $lgSum = ''
if (Test-Path -LiteralPath (Join-Path $lgDir 'ledger-2026-12.log')) {
    $c1 = Invoke-Exe ('--ledger-report "' + $lgDir + '" ' + $lgNow + ' "' + $lgHtml + '" "' + $lgTxt + '"')
    $lgSum = [IO.File]::ReadAllText($lgTxt)
    $lgPage = [IO.File]::ReadAllText($lgHtml, [Text.Encoding]::UTF8)
    $lgF = Join-Path $lgDir 'ledger-2026-12.log'
    $lgT = [IO.File]::ReadAllText($lgF)
    [IO.File]::WriteAllText($lgF, $lgT.Replace('|open|-|change|', '|on|up|change|'), (New-Object Text.UTF8Encoding($false)))
    $c2 = Invoke-Exe ('--ledger-report "' + $lgDir + '" ' + $lgNow + ' "' + $lgHtml + '" "' + $lgTxt + '"')
    $lgSum2 = [IO.File]::ReadAllText($lgTxt)
    $lgOk = $c1 -eq 0 -and $lgSum -match '^lines=4 chain=ok on=15 coredown=0 open=3 openCount=1 openLongest=3 paused=0 off=0 unknown=0 ' -and
        $lgPage -match '<table>' -and $c2 -ne 0 -and $lgSum2 -match '^lines=4 chain=broken@1 '
    if (-not $lgOk) { $lgSum = "codes=$c1/$c2 first=[$lgSum] edited=[$lgSum2]" }
}
if ($lgOk) { Write-Host 'PASS protection ledger: the app reads the service''s lines and finds a line changed by hand' } else { Write-Host "FAIL protection ledger report: $lgSum"; $fail++ }
Remove-Item -LiteralPath $gsDir -Recurse -Force -ErrorAction SilentlyContinue
$want = 'built=True bad=True hash=True entry=ExitLockService.GuardService service=True name=ExitLockGuard' +
    ' wrong=-,-,filters,-,-,core,core,-,- waits=0,15,30,60,120,120,120 due=1001010101 pause=True,False,False,False,False' +
    ' host=True procs=exitlock-mihomo+other none=exitlock-mihomo' +
    ' ledger=unknown/-,off/-,paused/up,unknown/up,on/up,open/down,on/-' +
    ' lgdue=False,True,True,True,True lgexp=True,False,False lgfile=ledger-2026-12.log lghash=True'
$sd = Split-Path $app -Parent
$gsText = @{}
foreach ($f in 'scripts\killswitch_install.ps1', 'scripts\killswitch_watchdog.ps1', 'scripts\pause.ps1', 'scripts\killswitch_off.ps1', 'scripts\restore.ps1', 'app\Probe.cs', 'app\Program.cs') {
    $gsText[$f] = [IO.File]::ReadAllText((Join-Path $sd $f), [Text.Encoding]::UTF8)
}
$gsWired = ($gsText['scripts\killswitch_install.ps1'] -match "@\('guard_service\.cs', 'guard_service\.cs'\)") -and
    ($gsText['scripts\killswitch_install.ps1'] -match '(?s)Register-QuickTask.{0,600}Install-GuardService \$guard.{0,300}WARN: guard service not set up') -and
    ($gsText['scripts\killswitch_watchdog.ps1'] -match '(?s)task registered/repaired.{0,900}Install-GuardService \$guard.{0,600}# 4\. What the filters stopped') -and
    ($gsText['scripts\pause.ps1'] -match "@\('guard_service\.cs', 'guard_service\.cs'\)") -and
    ($gsText['scripts\killswitch_off.ps1'] -match '(?s)function Stop-Watchdog.{0,1800}sc\.exe delete ExitLockGuard') -and
    ($gsText['scripts\restore.ps1'] -match "sc\.exe delete ExitLockGuard") -and ($gsText['scripts\restore.ps1'] -match "'guard-service\.exe'") -and
    ($gsText['app\Probe.cs'] -match '\{ "guard_service\.cs", "guard_service\.cs" \}') -and
    ($gsText['app\Program.cs'] -match '"delete ExitLockGuard"')
if ($got -eq $want -and $gsWired) { Write-Host 'PASS guard service: compiles to a service exe, its decisions, wired in' } else { Write-Host "FAIL guard service wired=$gsWired : $got"; $fail++ }

# A redeploy that fails keeps protection that worked before (the plan before Apply, put back);
# only with nothing before does it turn protection off. The helpers (off.ps1 first of all) are in
# the guard dir before the filters go in, and the post-block checks are tried again.
$kiRedeploy = ($ksText -match '(?s)helper scripts copied.*?\$before = \[ExitLockWfp\.Guard\]::Read\(\).{0,200}Read-GoodPlan.*?Guard\]::Apply\(\$plan\)') -and
    ($ksText -match '(?s)\} catch \{\s+Log \("FAIL: " \+ \$_\).{0,600}Guard\]::Apply\(\$prevPlan\).{0,600}protection is ON with the filters from before.{0,400}killswitch_off\.ps1') -and
    ($ksText -match '(?s)\$c2 = Wait-Curl \$p2.{0,300}for \(\$try = 1; \$try -le 2.{0,700}\$c1 = Wait-Curl \$p1.{0,200}\}\r?\n\s+if \(\$c1 -notmatch')
if ($kiRedeploy) { Write-Host 'PASS a failed redeploy keeps the protection from before' } else { Write-Host 'FAIL killswitch_install redeploy fallback / helper order / retries'; $fail++ }

# Old protection-on backups go (deploy.ps1 Select-PrunedBackups): the first one (backup-path.txt)
# and the newest 3 stay, and nothing but deploy-<time> folders is touched. The backup is the
# system's settings only (create_exitlock_backup.ps1 state.json), no profile or node passwords.
$depText2 = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\deploy.ps1'), [Text.Encoding]::UTF8)
$bkText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\create_exitlock_backup.ps1'), [Text.Encoding]::UTF8)
$fn = [regex]::Match($depText2, '(?s)function Select-PrunedBackups.*?\r?\n\}\r?\n').Value
$pruneCase = Join-Path $work 'prune-backups.ps1'
$body = $fn + @'
$names = @('deploy-20261201-090000', 'deploy-20261203-090000', 'latest', 'deploy-20261202-090000', 'deploy-20261205-090000', 'deploy-20261204-090000', 'deploy-x', 'deploy-20261206-090000')
$a = @(Select-PrunedBackups $names @('deploy-20261206-090000', 'deploy-20261201-090000') 3) -join ','
$b = @(Select-PrunedBackups $names @('deploy-20261206-090000', '') 3) -join ','
$c = @(Select-PrunedBackups @('deploy-20261201-090000', 'deploy-20261202-090000') @('') 3) -join ','
$d = @(Select-PrunedBackups $names @('DEPLOY-20261202-090000') 3) -join ','
Write-Host ('PRUNE ' + $a + ' | ' + $b + ' | ' + $c + ' | ' + $d)
'@
[IO.File]::WriteAllText($pruneCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $pruneCase 2>&1 | Out-String)
$got = $(if ($o -match 'PRUNE (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'deploy-20261202-090000,deploy-20261203-090000 | deploy-20261201-090000,deploy-20261202-090000,deploy-20261203-090000 |  | deploy-20261201-090000,deploy-20261203-090000'
$pruneWired = ($depText2 -match '(?s)Log ''backup done''.{0,1500}Select-PrunedBackups \$names \$keep 3') -and
    ($bkText -match "Out-File \(Join-Path \`$dest 'state\.json'\)") -and ($bkText -notmatch 'Copy-Item|clash-verge|v2rayN|guiConfigs')
if ($got -eq $want -and $pruneWired) { Write-Host 'PASS old deploy backups pruned (first and newest 3 kept); the backup holds no profile' } else { Write-Host "FAIL backup pruning wired=$pruneWired : $got"; $fail++ }

# Without a guard dir copy of wfp.cs, restore.ps1 still takes the filters off (next to it, the DLL,
# then the release's scripts folder the app passes); with none, it stops before the helpers go.
# The app counts filters without off.ps1 as set up, and turns them off with this version's script.
$rsText2 = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\restore.ps1'), [Text.Encoding]::UTF8)
$probeText = [IO.File]::ReadAllText((Join-Path $app 'Probe.cs'), [Text.Encoding]::UTF8)
$runnerText = [IO.File]::ReadAllText((Join-Path $app 'Runner.cs'), [Text.Encoding]::UTF8)
$rescue = ($rsText2 -match '(?s)foreach \(\$c in @\(\(Join-Path \$guardDir ''wfp\.cs''\), \(Join-Path \$PSScriptRoot ''wfp\.cs''\),.{0,300}''wfp-\*\.dll''.{0,400}Join-Path \$ScriptsDir ''wfp\.cs''') -and
    ($rsText2 -match '(?s)\} else \{\s+Fail \(''wfp\.cs not found.{0,300}helper scripts stay.{0,400}# 4\. The helpers and the choice of core go') -and
    ($runnerText -match '-ScriptsDir " \+ Quote\(Paths\.ScriptsDir\)') -and ($runnerText -match 'File\.Exists\(Paths\.OffScript\) \|\| RepoScript\("killswitch_off\.ps1"\) == null') -and
    ($probeText -match 'if \(!s\.Deployed && s\.Wfp != null && s\.Wfp\.Known && s\.Wfp\.SubLayer\) s\.Deployed = true;')
if ($rescue) { Write-Host 'PASS filters without helpers: counted as set up, turned off and restored with the release''s scripts' } else { Write-Host 'FAIL restore wfp.cs fallback / Deployed by sublayer / off script fallback'; $fail++ }

# The app says it: Clash Verge's core beside the built-in one, an install that still has to move to
# the built-in core, and a network that wants a web sign-in where the proxy is down (all in both
# languages).
$appSays = ($probeText -match '(?s)static string CoreConflictText\(LocalState l\).{0,300}return \(crash != null \? crash \+ "\\n" : ""\) \+ L\.T\("Clash Verge [^"]+",\s+"Clash Verge''s core is fighting the built-in core') -and
    ($probeText -match '(?s)if \(l\.NeedsBuiltin\).{0,1500}v\.Headline = L\.T\("[^"]+", "Move to the built-in core"\)') -and
    (([regex]::Matches($probeText, '"\\n" \+ CaptivePortalHint\(\)')).Count -eq 2) -and ($probeText -match '(?s)static string CaptivePortalHint\(\)\s+\{\s+return L\.T\(')
if ($appSays) { Write-Host 'PASS app shows the core clash, the move to the built-in core and the web sign-in hint' } else { Write-Host 'FAIL app: core clash / move / captive portal texts'; $fail++ }

# Acceptance test 8 also sends DNS to the router around the TUN (must get no answer) and checks
# the local network (ping, else ARP); what cannot be told for sure is INFO, not a failure.
$acc8 = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\acceptance.ps1'), [Text.Encoding]::UTF8)
$t8Sub = ($acc8 -match '(?s)PhysicalV4\(\[ref\]\$phys\).{0,1800}New-Object Net\.IPEndPoint\(\$gw, 53\).{0,400}\$dnsOk = \$false') -and
    ($acc8 -match '(?s)Ping\)\.Send\(\$gw, 1000\).{0,400}Get-NetNeighbor.{0,600}\$lanOk = \$false') -and
    ($acc8 -match 'Log \(''INFO test 8: '' \+ \$infoLine\)') -and ($acc8 -match '\$t8 = \$wfpOk -and \$bypassOk -and \$taskOk -and \$repairOk -and \$dnsOk -and \$lanOk\r?\nAdd-Result 8 ')
if ($t8Sub) { Write-Host 'PASS acceptance test 8 checks DNS to the router and the local network' } else { Write-Host 'FAIL acceptance test 8 DNS/LAN sub-checks'; $fail++ }

# 关闭保护并退出 (stop_core.ps1): a system proxy or PAC on this PC is cleared, any other left alone.
$qv = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\stop_core.ps1'), [Text.Encoding]::UTF8)
$fn = [regex]::Match($qv, '(?s)function Test-Loopback.*?\r?\n\}\r?\n').Value
$quitCase = Join-Path $work 'stop-core.ps1'
$body = $fn + @'
$addr = [ordered]@{
    plain = '127.0.0.1:7897'; scheme = 'http=127.0.0.1:7897;https=127.0.0.1:7897'; pac = 'http://127.0.0.1:33331/commands/pac'
    local = 'localhost:7890'; v6 = '[::1]:7897'; corp = 'proxy.corp.example:8080'; lan = '10.0.0.1:8080'; like = '1127.0.0.1:80'; empty = ''
}
$loop = foreach ($k in $addr.Keys) { $k + '=' + (Test-Loopback $addr[$k]) }
Write-Host ('STEPS ' + ($loop -join ' '))
'@
[IO.File]::WriteAllText($quitCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $quitCase 2>&1 | Out-String)
$got = $(if ($o -match 'STEPS (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'plain=True scheme=True pac=True local=True v6=True corp=False lan=False like=False empty=False'
if ($got -eq $want) { Write-Host 'PASS stop_core proxy handling' } else { Write-Host "FAIL stop_core : $got"; $fail++ }
# Protection goes off first, and the core is left running when that fails; then its task is stopped
# (it stays registered for the next start-up) and its process ended.
$order = $qv -match '(?s)& \$OffScript.{0,400}exit 1\s*\}.*Stop-ScheduledTask -TaskName \$coreHost\.task.{0,400}Stop-Process -Id \$p\.Id'
$noUnreg = $qv -notmatch '(?i)Unregister-ScheduledTask|clash-verge|verge-mihomo'
if ($order -and $noUnreg) { Write-Host 'PASS stop_core turns protection off first and keeps the core task' } else { Write-Host "FAIL stop_core order=$order noUnreg=$noUnreg"; $fail++ }
# 开启保护 from the tray: the acceptance is left to the tray, and only then.
$dep = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\deploy.ps1'), [Text.Encoding]::UTF8)
if ($dep -match '\[switch\]\$SkipAcceptance' -and $dep -match '(?s)if \(\$SkipAcceptance\) \{.{0,200}\} elseif \(Test-Path -LiteralPath \$acceptance\)') { Write-Host 'PASS deploy skips the acceptance only when asked' } else { Write-Host 'FAIL deploy -SkipAcceptance'; $fail++ }
# Only the built-in core: deploy refuses an install that still guards the core of 0.15.0 or earlier.
if ($dep -match "(?s)\`$coreHost = Read-CoreHost\r?\nif \(-not \`$coreHost -or \`$coreHost\.kind -ne 'builtin'\) \{ Fail" -and $dep -notmatch 'cutover|ClashVergeDir|v2rayN') { Write-Host 'PASS deploy needs the built-in core' } else { Write-Host 'FAIL deploy still handles other cores'; $fail++ }

# The built-in core installed (core_install.ps1): Clash Verge's core outlives its window, so Clash Verge
# is quit (its service before its core: the service starts an ended core again) ahead of the check for
# another core, and its start at login turned off; restore.ps1 brings that back.
$ci = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\core_install.ps1'), [Text.Encoding]::UTF8)
$stopFn = [regex]::Match($ci, '(?s)function Stop-Verge.*?\r?\n\}\r?\n').Value
# Clash Verge's service starts its last core at boot by itself: beside the built-in core it starts on
# demand only (corehost.ps1 Stop-VergeService), and restore.ps1 and the watchdog agree.
$chText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\corehost.ps1'), [Text.Encoding]::UTF8)
$svcFn = [regex]::Match($chText, '(?s)function Stop-VergeService.*?\r?\n\}\r?\n').Value
$wdText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\killswitch_watchdog.ps1'), [Text.Encoding]::UTF8)
$rsText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\restore.ps1'), [Text.Encoding]::UTF8)
$ciOrder = ($stopFn -match '(?s)Stop-VergeService.*Set-VergeAutoLaunch ''false''.*Remove-ItemProperty') -and
    ($svcFn -match '(?s)\[int\]\$p\.Start -eq 2.*VergeServiceStartFile.*start= demand.*Stop-Service.*\$cores = @\(Get-VergeCores\).*Stop-Process') -and
    ($ci -notmatch '\$Remove|\$Client|Find-ClientCore|Restore-Verge') -and
    ($wdText -match '(?s)# 2a\..{0,700}Test-VergeCore.{0,300}Stop-VergeService.{0,500}Restart-BuiltinCore.{0,900}# 2b\.') -and
    ($rsText -match '(?s)Restore-VergeServiceStart.{0,500}Get-SignedInUser.{0,300}Restore-VergeAutostart \$sid \$ad.{0,300}if \(\$svcBack\).{0,300}Start-Service.{0,500}if \(\$hadAutostart\).{0,900}Start-Process explorer\.exe') -and
    ($ci -match '(?s)Stop-Verge\r?\n# \(a config test.{0,300}Get-CimInstance Win32_Process.{0,300}Test-RunningCoreCommand.{0,300}Fail \(''another Clash core is running') -and
    ($ci -match '(?s)if \(\$Restart\) \{.{0,900}Wait-CoreUp.{0,120}Write-CoreSays.{0,200}exit 0')
$fn = [regex]::Match($ci, '(?s)function Set-VergeAutoLaunch.*?\r?\n\}\r?\n').Value
$launchCase = Join-Path $work 'verge-launch.ps1'
$vd = Join-Path $work 'verge-data'
New-Item -ItemType Directory -Path $vd -Force | Out-Null
$body = 'function Log($m) { }' + "`r`n" + '$vergeData = ''' + $vd + '''' + "`r`n" + $fn + @'
$vy = Join-Path $vergeData 'verge.yaml'
[IO.File]::WriteAllText($vy, "enable_tun_mode: true`nenable_auto_launch: true`nenable_silent_start: false`n")
Set-VergeAutoLaunch 'false'
$a = [IO.File]::ReadAllText($vy) -replace "`n", '/'
Set-VergeAutoLaunch 'true'
$b = [IO.File]::ReadAllText($vy) -replace "`n", '/'
[IO.File]::WriteAllText($vy, "enable_tun_mode: true`n")
Set-VergeAutoLaunch 'false'
$c = [IO.File]::ReadAllText($vy) -replace "`n", '/'
Write-Host ('LAUNCH ' + $a + ' | ' + $b + ' | ' + $c)
'@
[IO.File]::WriteAllText($launchCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $launchCase 2>&1 | Out-String)
$got = $(if ($o -match 'LAUNCH (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'enable_tun_mode: true/enable_auto_launch: false/enable_silent_start: false/ | enable_tun_mode: true/enable_auto_launch: true/enable_silent_start: false/ | enable_tun_mode: true/'
if ($ciOrder -and $got -eq $want) { Write-Host 'PASS core_install quits Clash Verge and turns its start at login off' } else { Write-Host "FAIL core_install Clash Verge order=$ciOrder : $got"; $fail++ }

# Clash Verge's start at login back (corehost.ps1 Restore-VergeAutostart, for restore.ps1):
# only when verge-autostart.txt is there; a Run key that cannot be written keeps the file and is a WARN,
# and enable_auto_launch is still set. A SID with no hive here: no real Run key is touched.
$fn = [regex]::Match($chText, '(?s)function Restore-VergeAutostart.*?\r?\n\}\r?\n').Value
$raCase = Join-Path $work 'verge-autostart.ps1'
$rad = Join-Path $work 'ra-data'
New-Item -ItemType Directory -Path (Join-Path $rad 'io.github.clash-verge-rev.clash-verge-rev') -Force | Out-Null
$body = '$VergeAutostartFile = ''' + (Join-Path $work 'ra-autostart.txt') + '''' + "`r`n" + '$rad = ''' + $rad + '''' + "`r`n" + $fn + @'
$vy = Join-Path $rad 'io.github.clash-verge-rev.clash-verge-rev\verge.yaml'
[IO.File]::WriteAllText($vy, "enable_auto_launch: false`n")
$none = @(Restore-VergeAutostart 'S-1-5-21-1-2-3-999999' $rad).Count
$y1 = ([IO.File]::ReadAllText($vy)).Trim()
[IO.File]::WriteAllText($VergeAutostartFile, '"C:\Program Files\Clash Verge\clash-verge.exe"')
$l = @(Restore-VergeAutostart 'S-1-5-21-1-2-3-999999' $rad)
$warn = @($l | Where-Object { $_ -like 'WARN: Clash Verge start at login not restored*' }).Count
Write-Host ('RA ' + $none + ' ' + $y1 + ' | ' + $warn + ' ' + (Test-Path -LiteralPath $VergeAutostartFile) + ' ' + ([IO.File]::ReadAllText($vy)).Trim())
'@
[IO.File]::WriteAllText($raCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $raCase 2>&1 | Out-String)
$got = $(if ($o -match 'RA (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
if ($got -eq '0 enable_auto_launch: false | 1 True enable_auto_launch: true') { Write-Host 'PASS Clash Verge start at login restored only when it was on' } else { Write-Host "FAIL Restore-VergeAutostart : $got"; $fail++ }
# Core update: the new core is tried (-t, -v) before it replaces the old one, so its temporary name
# must end in .exe (PowerShell opens an .exe.new as a document instead of running it), and what a file
# that is no core writes to stderr is a failed test, not an error that ends the script.
$upd = [regex]::Match($ci, '(?s)if \(\$Update\) \{.*?\r?\n\}\r?\n').Value
$newName = $(if ($upd -match '\$new = \[IO\.Path\]::ChangeExtension\(\$exe, ''(\.[a-z.]+)''\)') { [IO.Path]::ChangeExtension('C:\x\exitlock-mihomo.exe', $Matches[1]) } else { '' })
$tolerant = ($ci -match '(?s)function Test-CoreConfig\(\[string\]\$Core, \[string\]\$File\) \{.{0,200}\$ErrorActionPreference = ''Continue''.{0,40}& \$Core -t') -and ($ci -match '(?s)function Get-CoreVersion\(\[string\]\$Core\) \{.{0,10}\$ErrorActionPreference = ''Continue''') -and ($ci -notmatch '& \$(exe|new) -v')
if ($newName -like '*.exe' -and $tolerant -and $upd -match 'Test-CoreConfig \$new \$config' -and $upd -match 'Get-CoreVersion \$new') { Write-Host 'PASS core update runs the new core under an .exe name' } else { Write-Host "FAIL core update temp name '$newName' tolerant=$tolerant"; $fail++ }
# Turning protection on tries the TUN 204 again a few times (a core just started can fail its first request).
if ($depText -match '(?s)\$code = Wait-Curl \$egress.{0,300}for \(\$try = 1; \$try -le 3.{0,300}Start-Curl.{0,100}\}\r?\n\s+if \(\$code -notmatch ''\^\(204\|200\)\$''\) \{ Fail "TUN egress test failed') { Write-Host 'PASS deploy tries the TUN egress again' } else { Write-Host 'FAIL deploy TUN egress retry'; $fail++ }
# A config test of Clash Verge's core (verge-mihomo -t, as this script runs) is not a core beside the
# built-in one: the watchdog must not stop it (and restart the built-in core). Same for core_install.
$fn = [regex]::Match($chText, '(?s)function Test-RunningCoreCommand.*?\r?\n\}\r?\n').Value
$rcOk = $false
if ($fn) {
    . ([scriptblock]::Create($fn))
    $rcOk = (-not (Test-RunningCoreCommand '"D:\Clash Verge\verge-mihomo.exe" -d "C:\x" -f "C:\y.yaml" -t')) -and
            (-not (Test-RunningCoreCommand 'verge-mihomo.exe -t -d C:\x')) -and
            (Test-RunningCoreCommand '"C:\Program Files\Clash Verge\verge-mihomo.exe" -d "C:\ProgramData\clash-verge-service" -f "C:\a-t.yaml"') -and
            (Test-RunningCoreCommand '')
}
$rcUse = ($chText -match '(?s)function Test-VergeCore \{\s+return \(@\(Get-VergeCores\)\.Count -gt 0\)') -and
         ($chText -match '(?s)function Stop-VergeService.{0,1500}\$cores = @\(Get-VergeCores\)') -and
         ($ciText -match '(?s)Stop-Verge\r?\n.{0,200}Get-CimInstance Win32_Process.{0,300}Test-RunningCoreCommand')
if ($rcOk -and $rcUse) { Write-Host 'PASS a core config test is not taken for a running core' } else { Write-Host "FAIL running core command : fn=$rcOk use=$rcUse"; $fail++ }

# Faster 开启保护: the 204 checks (2 s or more each through the proxy chain) run in the background.
# The helpers are the same in each script, and work: a missing adapter is '', and a refused proxy
# gives 000 (no network needed).
$ki = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\killswitch_install.ps1'), [Text.Encoding]::UTF8)
function Get-Fn([string]$Text, [string]$Name) { [regex]::Match($Text, '(?s)function ' + $Name + '\b.*?\r?\n\}\r?\n').Value }
$same = $true
foreach ($n in 'Get-NicStatus', 'Start-Curl', 'Wait-Curl') {
    $a = Get-Fn $dep $n
    if (-not $a -or $a -ne (Get-Fn $ki $n)) { $same = $false }
}
$helperCase = Join-Path $work 'deploy-helpers.ps1'
$body = (Get-Fn $dep 'Get-NicStatus') + (Get-Fn $dep 'Start-Curl') + (Get-Fn $dep 'Wait-Curl') + @'
$first = @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces())[0]
$nic = (Get-NicStatus 'ExitLock-no-such-adapter') -eq '' -and (Get-NicStatus $first.Name) -eq [string]$first.OperationalStatus
$p1 = Start-Curl '-x http://127.0.0.1:1' 5
$p2 = Start-Curl '-x http://127.0.0.1:1' 5
Write-Host ('HELPERS nic=' + $nic + ' curl=' + (Wait-Curl $p1) + ',' + (Wait-Curl $p2))
'@
[IO.File]::WriteAllText($helperCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $helperCase 2>&1 | Out-String)
$got = $(if ($o -match 'HELPERS (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
if ($same -and $got -eq 'nic=True curl=000,000') { Write-Host 'PASS deploy helpers (adapter status, background 204)' } else { Write-Host "FAIL deploy helpers same=$same : $got"; $fail++ }
# The built-in core's TUN by name: the same helper in every script that looks for it (core-host.txt's
# tun, else ExitLock), and no adapter name hard-coded.
$tunScripts = 'deploy', 'stop_core', 'killswitch_install', 'acceptance', 'disruptive', 'direct_apps', 'killswitch_watchdog'
$tunSame = $true
$tunRef = Get-Fn $dep 'Get-TunName'
foreach ($n in $tunScripts) {
    $t = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) ('scripts\' + $n + '.ps1')), [Text.Encoding]::UTF8)
    if ($n -ne 'stop_core' -and (-not (Get-Fn $t 'Get-TunName') -or (Get-Fn $t 'Get-TunName') -ne $tunRef)) { $tunSame = $false; Write-Host "  TUN helper differs in $n" }
    if ($t -match '-Name ''Meta''|NicStatus ''Meta''|InterfaceAlias ''Meta''|\$paths, ''Meta''|Read-TunDevice|clash-verge\.yaml') { $tunSame = $false; Write-Host "  Clash Verge's TUN left in $n" }
}
$tunCase = Join-Path $work 'tun-helper.ps1'
$body = $tunRef + @'
$a = Get-TunName
$script:coreHost = @{ tun = 'Other' }
$b = Get-TunName
Write-Host ('TUN ' + $a + ' ' + $b)
'@
[IO.File]::WriteAllText($tunCase, $body, (New-Object Text.UTF8Encoding($true)))
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $tunCase 2>&1 | Out-String)
$got = $(if ($o -match 'TUN (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
if ($tunSame -and $got -eq 'ExitLock Other') { Write-Host 'PASS TUN adapter by name (same helper everywhere)' } else { Write-Host "FAIL TUN helper same=$tunSame : $got"; $fail++ }
# The black box (blocked.log): the watchdog's Format-Blocked on made-up drops, in Windows PowerShell
# 5.1 as the SYSTEM task runs it, read back the way the Records page reads it. Per program: the
# first drop's time and address, how many, the last drop's time; '?' when WFP gave no program.
$wdText = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\killswitch_watchdog.ps1'))
$blkCase = Join-Path $work 'blocked-case.ps1'
$blkLog = Join-Path $work 'blocked.log'
$blkOut = Join-Path $work 'blocked-parsed.txt'
Remove-Item -LiteralPath $blkLog, $blkOut -Force -ErrorAction SilentlyContinue
$body = "param([string]`$Src, [string]`$Out)`n" + (Get-Fn $wdText 'Format-Blocked') + @'
$ErrorActionPreference = 'Stop'
Add-Type -Path $Src
function D($t, $app, $ip, $port, $proto, $path) {
    $d = New-Object ExitLockWfp.Drop
    $d.Time = [datetime]::SpecifyKind([datetime]::ParseExact($t, 'yyyy-MM-dd HH:mm:ss', $null), 'Utc')
    $d.App = $app; $d.Remote = $ip; $d.Port = $port; $d.Protocol = $proto
    if ($path) { $d.AppPath = $path }
    $d
}
$cr = '\device\harddiskvolume3\program files\google\chrome\application\chrome.exe'
$drops = @((D '2026-12-08 14:02:05' 'chrome.exe' '142.250.72.14' 443 'TCP' $cr), (D '2026-12-08 14:01:59' 'chrome.exe' '142.250.72.15' 443 'TCP' $cr),
           (D '2026-12-08 14:02:30' '' '203.0.113.9' 123 'UDP' ''), (D '2026-12-08 14:03:00' 'chrome.exe' '142.250.72.14' 443 'TCP' $cr))
[IO.File]::WriteAllLines($Out, [string[]](Format-Blocked $drops), (New-Object Text.UTF8Encoding($false)))
'@
Set-Content -LiteralPath $blkCase -Encoding ASCII -Value $body
$err = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $blkCase -Src (Join-Path (Split-Path $app -Parent) 'scripts\wfp.cs') -Out $blkLog 2>&1 | Out-String).Trim()
# a line from an older watchdog, without the path
if (Test-Path -LiteralPath $blkLog) { [IO.File]::AppendAllText($blkLog, "2026-12-07T10:00:00Z`tsteam.exe`t2`t198.51.100.7:27015/UDP`t2026-12-07T10:00:05Z`r`n") }
$code = Invoke-Exe ('--parse-blocked "' + $blkLog + '" "' + $blkOut + '"')
$got = if (Test-Path -LiteralPath $blkOut) { (Get-Content -LiteralPath $blkOut -Encoding UTF8) -join ' | ' } else { '(no output) ' + $err }
$want = 'steam.exe 2 2026-12-07T10:00:00 2026-12-07T10:00:05 198.51.100.7:27015/UDP | ' +
        'chrome.exe 3 2026-12-08T14:01:59 2026-12-08T14:03:00 142.250.72.15:443/TCP \device\harddiskvolume3\program files\google\chrome\application\chrome.exe | ? 1 2026-12-08T14:02:30 2026-12-08T14:02:30 203.0.113.9:123/UDP'
if ($code -eq 0 -and $got -eq $want) { Write-Host 'PASS blocked.log (watchdog Format-Blocked, read back by Records)' } else { Write-Host "FAIL blocked.log : $got"; $fail++ }
# The order that keeps it safe: deploy has its 204 before it changes the browsers or the filters,
# and tells the kill switch install so; the install starts both post-block checks before it waits.
$depOrder = $dep -match '(?s)\$egress = Start-Curl.*?0a\. The program folder.*?Wait-Curl \$egress.*?2b\. Browser WebRTC.*?& \$install -EgressChecked'
$kiOrder = $ki -match '(?s)if \(-not \$EgressChecked\) \{ \$egress = Start-Curl.*?Wait-Curl \$egress.*?Guard\]::Apply\(\$plan\).*?\$p1 = Start-Curl.{0,80}\$p2 = Start-Curl.*?\$c1 = Wait-Curl \$p1'
if ($depOrder -and $kiOrder) { Write-Host 'PASS turning on checks the egress before any change, and in parallel after' } else { Write-Host "FAIL egress order deploy=$depOrder install=$kiOrder"; $fail++ }

# 0.11/0.12: core-host.txt, the built-in core's config (checked by the core) and subscriptions (their
# nodes added as jumps, the profile checked by the core; the wizard's first profile from a subscription too).
$coreOut = Join-Path $work 'core-selftest'
New-Item -ItemType Directory -Force $coreOut | Out-Null
$code = Invoke-Exe ('--core-selftest "' + (Join-Path $work 'chain-hy2-vless-reality.yaml') + '" "' + (Join-Path $app 'testdata') + '" "' + $coreOut + '"')
$got = if (Test-Path -LiteralPath (Join-Path $coreOut 'result.txt')) { (Get-Content -LiteralPath (Join-Path $coreOut 'result.txt') -Raw -Encoding UTF8).Trim() } else { '(no output)' }
if ($code -eq 0 -and $got -like 'PASS *') { Write-Host "PASS core-selftest ($got)" } else { Write-Host "FAIL core-selftest : $got"; $fail++ }
foreach ($f in 'builtin.yaml', 'builtin-http.yaml', 'subscription-profile.yaml', 'subscription-synced.yaml', 'wizard-subscription.yaml') {
    $p = Join-Path $coreOut $f
    if (-not $core -or -not (Test-Path -LiteralPath $p)) { continue }
    $t = & $core -d $home2 -f $p -t 2>&1 | Out-String
    if ($t -match 'test is successful') { Write-Host "PASS core accepts $f" } else { Write-Host "FAIL core rejected $f : $(($t -split "`n" | Select-String 'level=(error|fatal)' | Select-Object -Last 1))"; $fail++ }
}
# acceptance.ps1 on the built-in core's config: the blocks it reads end at the next top-level key (dns
# and tun follow the rules there), and the quoted secret opens the core's
# API. A copy of the core runs here with only its API and a proxy port (no TUN): it answers, and its log
# shows a request sent through it, as tests 3-6 read it; the secret with its quotes is refused.
$acc = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\acceptance.ps1'), [Text.Encoding]::UTF8)
$accFns = ''
foreach ($n in 'Get-TopBlock', 'Get-Secret', 'Open-ClashApi', 'Start-ClashLogStream', 'Read-ClashLogStream', 'Get-ConnEvidence') {
    $accFns += [regex]::Match($acc, '(?s)function ' + $n + '\b.*?\r?\n\}\r?\n').Value
}
$apiCore = ''
if ($core) { $apiCore = Join-Path $work 'api-mihomo.exe'; Copy-Item -LiteralPath $core -Destination $apiCore -Force }
$apiCase = Join-Path $work 'acceptance-builtin.ps1'
$body = "param([string]`$Scripts, [string]`$Composed, [string]`$Core, [string]`$Work)`r`n. (Join-Path `$Scripts 'corehost.ps1')`r`n" + $accFns + @'
function Get-Last([string]$Block) { return (((($Block -split "`n") | Where-Object { $_ -match '\S' } | Select-Object -Last 1)) -replace '^\s*-\s*', '').Trim() }
$t = [IO.File]::ReadAllText($Composed)
$last = Get-Last (Get-TopBlock $t 'rules')
$groups = Get-TopBlock $t 'proxy-groups'
$proxies = Get-TopBlock $t 'proxies'
$verge = "mode: rule`nproxies:`n- name: A`n  type: socks5`nproxy-groups:`n- name: G`n  type: select`n  proxies:`n  - A`nrules:`n- DOMAIN,a.example,DIRECT`n- MATCH,G`n"
$out = 'last=' + ($last -replace '^MATCH,.+$', 'MATCH') + ' blocks=' + (($groups -match '- name:') -and ($groups -notmatch '(?m)^rules:') -and ($proxies -match '- name:') -and ($proxies -notmatch '(?m)^proxy-groups:')) +
       ' verge=' + (Get-Last (Get-TopBlock $verge 'rules')) + ' secret=' + (Get-Secret $t) + ' dq=' + (Get-Secret "secret: `"abc`"`n") + ' bare=' + (Get-Secret "secret: abc`r`n") + ' none=' + (Get-Secret "mode: rule`n") + '|'
if ($Core) {
    $free = { $l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0); $l.Start(); $p = $l.LocalEndpoint.Port; $l.Stop(); $p }
    $ctl = & $free; $mixed = & $free
    $cfg = Join-Path $Work 'api-core.yaml'
    [IO.File]::WriteAllText($cfg, "mixed-port: $mixed`nexternal-controller: 127.0.0.1:$ctl`nsecret: '0123456789abcdef'`nmode: rule`nlog-level: info`nrules:`n  - MATCH,DIRECT`n")
    $p = Start-Process -FilePath $Core -ArgumentList @('-d', ('"' + $Work + '"'), '-f', ('"' + $cfg + '"')) -WindowStyle Hidden -PassThru
    try {
        $ep = 'http:127.0.0.1:' + $ctl
        for ($i = 0; $i -lt 40; $i++) { $c = Open-ClashStream $ep 250; if ($c) { $c.Dispose(); break }; Start-Sleep -Milliseconds 250 }
        $lc = Start-ClashLogStream $ep (Get-Secret ([IO.File]::ReadAllText($cfg)))
        Start-Sleep -Milliseconds 500
        & "$env:SystemRoot\System32\curl.exe" -s -o NUL --max-time 5 --proxy ('http://127.0.0.1:' + $mixed) ('http://127.0.0.1:' + $ctl + '/version')
        $text = Read-ClashLogStream $lc 2
        $lc.Dispose()
        $ev = @(Get-ConnEvidence $text '127.0.0.1')
        $bad = Start-ClashLogStream $ep "'0123456789abcdef'"
        $badText = Read-ClashLogStream $bad 1
        $bad.Dispose()
        $out += ' api=' + ([regex]::Match($text, '^HTTP/1\.1 (\d+)').Groups[1].Value) + ' log=' + $(if ($ev.Count) { $ev[0].Rule + '->' + $ev[0].Chain } else { 'n/a' }) +
                ' quoted=' + ([regex]::Match($badText, '^HTTP/1\.1 (\d+)').Groups[1].Value)
    } finally { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
}
Write-Host ('ACC ' + $out)
'@
[IO.File]::WriteAllText($apiCase, $body, (New-Object Text.UTF8Encoding($true)))
$apiWork = Join-Path $work 'api-core'
New-Item -ItemType Directory -Force $apiWork | Out-Null
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $apiCase -Scripts (Join-Path (Split-Path $app -Parent) 'scripts') -Composed (Join-Path $coreOut 'builtin.yaml') -Core $apiCore -Work $apiWork 2>&1 | Out-String)
$got = $(if ($o -match 'ACC (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'last=MATCH blocks=True verge=MATCH,G secret=0123456789abcdef0123456789abcdef dq=abc bare=abc none=|' + $(if ($apiCore) { ' api=200 log=Match->DIRECT quoted=401' } else { '' })
if ($got -eq $want) { Write-Host ('PASS acceptance reads the built-in core''s config and API' + $(if ($apiCore) { '' } else { ' (no core here: API not run)' })) } else { Write-Host "FAIL acceptance on the built-in core : $got"; $fail++ }
# scripts\corehost.ps1 in Windows PowerShell 5.1: core-host.txt round trip (a client's of 0.15.0 too,
# so the move can tell it), unknown kinds, the built-in host and controllers read from a config.
$chCase = Join-Path $work 'corehost-case.ps1'
$body = @'
param([string]$Scripts, [string]$Work)
$ErrorActionPreference = 'Stop'
. (Join-Path $Scripts 'corehost.ps1')
New-Item -ItemType Directory -Force $Work | Out-Null
$out = @()
$h = New-CoreHost
$h.kind = 'client'; $h.name = 'Mihomo Party'; $h.port = 7890; $h.tun = 'Mihomo'
$h.allow = @('C:\A\mihomo.exe', 'C:\A\Mihomo Party.exe'); $h.coreproc = @('mihomo'); $h.guiproc = @('Mihomo Party')
$h.controller = 'pipe:MihomoParty\mihomo'; $h.config = (Join-Path $Work 'cfg.yaml')
$f = Join-Path $Work 'core-host.txt'
Write-CoreHost $h $f
$r = Read-CoreHost $f
$out += 'rt=' + ($r.kind -eq 'client' -and $r.name -eq 'Mihomo Party' -and $r.port -eq 7890 -and @($r.allow).Count -eq 2 -and $r.allow[1] -eq 'C:\A\Mihomo Party.exe' -and $r.controller -eq 'pipe:MihomoParty\mihomo')
[IO.File]::WriteAllLines($f, @('kind=verge', 'name=x'))
$out += 'badkind=' + ($null -eq (Read-CoreHost $f))
$out += 'missing=' + ($null -eq (Read-CoreHost (Join-Path $Work 'none.txt')))
$b = New-BuiltinHost 7897
$out += 'builtin=' + ((Split-Path $b.allow[0] -Leaf) + '|' + $b.coreproc[0] + '|' + $b.tun + '|' + $b.task + '|' + $b.port)
[IO.File]::WriteAllText($h.config, "mixed-port: 7890`nsecret: 'abc'`nexternal-controller: 0.0.0.0:9090`ntun:`n  enable: true`n  device: Mihomo`n")
$h.controller = ''
$c = Get-HostController $h
$out += 'ctl=' + $c.Endpoint + ' secret=' + $c.Secret + ' tun=' + (Get-YamlTunDevice (Get-HostConfigText $h)) + ' port=' + (Get-YamlTop (Get-HostConfigText $h) 'mixed-port')
[IO.File]::WriteAllText($h.config, "external-controller-pipe: \\.\pipe\verge-mihomo-x`nexternal-controller: ''`n")
$out += 'ctlpipe=' + (Get-HostController $h).Endpoint
$out += 'noclient=' + (-not (Get-Command Find-ClientCore -ErrorAction SilentlyContinue))
Write-Host ('COREHOST ' + ($out -join ' ; '))
'@
Set-Content -LiteralPath $chCase -Encoding ASCII -Value $body
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $chCase -Scripts (Join-Path (Split-Path $app -Parent) 'scripts') -Work (Join-Path $work 'corehost') 2>&1 | Out-String)
$got = $(if ($o -match 'COREHOST (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'rt=True ; badkind=True ; missing=True ; builtin=exitlock-mihomo.exe|exitlock-mihomo|ExitLock|ExitLockCore|7897 ; ctl=http:127.0.0.1:9090 secret=abc tun=Mihomo port=7890 ; ctlpipe=pipe:verge-mihomo-x ; noclient=True'
if ($got -eq $want) { Write-Host 'PASS corehost.ps1 (core-host.txt, controllers)' } else { Write-Host "FAIL corehost.ps1 : $got"; $fail++ }
# Every script that reads core-host.txt finds corehost.ps1 where it runs: in the repo / release scripts
# folder, and in the guard folder (the install and the scripts that put helpers there copy it).
$hostScripts = 'deploy', 'core_install', 'killswitch_install', 'direct_apps'
$copies = $true
foreach ($n in $hostScripts) {
    $t = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) ('scripts\' + $n + '.ps1')))
    if ($t -notmatch 'corehost\.ps1') { $copies = $false; Write-Host "  $n does not load corehost.ps1" }
}
$ki2 = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\killswitch_install.ps1'))
if ($copies -and $ki2 -match "corehost\.ps1") { Write-Host 'PASS scripts load corehost.ps1' } else { Write-Host 'FAIL scripts and corehost.ps1'; $fail++ }

# Web requests look a host up each time: a core started again can give the host a new fake IP, and
# the 2-minute address cache of a web request kept the checks on the old one (seen in a VM).
$pg = [IO.File]::ReadAllText((Join-Path $app 'Program.cs'))
$pgMain = $pg.IndexOf('static int Main('); $pgDns = $pg.IndexOf('ServicePointManager.DnsRefreshTimeout = 0;'); $pgSelf = $pg.IndexOf('"--selftest"')
if ($pgMain -ge 0 -and $pgDns -gt $pgMain -and $pgDns -lt $pgSelf) { Write-Host 'PASS web requests look the host up each time' } else { Write-Host "FAIL DnsRefreshTimeout : main=$pgMain dns=$pgDns selftest=$pgSelf"; $fail++ }

# Every string the user sees goes through L.T("<Chinese>", "<English>"). A C# string or char literal
# with Chinese in it must sit inside L.T( or L.N( (the Chinese half), App.Log( (the log is for the
# maintainer), or a call that only reads text (Regex.Match, Contains, StartsWith, TrimEnd, MeasureText);
# comments do not count. Whole files and lines below are the known exceptions, each with its reason.
# (CJK punctuation, CJK ideographs, full-width forms; built from code points: this file stays ASCII)
$cjk = New-Object Text.RegularExpressions.Regex(('[{0}-{1}{2}-{3}{4}-{5}]' -f [char]0x3000, [char]0x303F, [char]0x4E00, [char]0x9FFF, [char]0xFF00, [char]0xFFEF))
$csTok = New-Object Text.RegularExpressions.Regex((@'
@"(?:[^"]|"")*"|"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)+'|//[^\n]*|/\*[\s\S]*?\*/|[A-Za-z_][\w.]*\s*\(|\(|\)
'@).Trim())
$readsText = New-Object Text.RegularExpressions.Regex('^(L\.T|L\.N|App\.Log|Regex\.Match|Regex\.IsMatch|(.+\.)?(Contains|StartsWith|TrimEnd|MeasureText))$')
$cjkSkip = @(
    'Diagnostics.cs',            # the diagnostics bundle: written in Chinese for whoever helps
    'Preview.cs',                # sample data for the previews and screenshots
    'Program.cs',                # the self-tests' Chinese sample text
    'Wrap.cs',                   # line breaking: the punctuation no line starts or ends with
    'ProfileEditor.cs', 'ProfileEditor.Parsing.cs', 'ProfileBuilder.cs', # node and group names in the Clash profile
    'Legacy.cs'                  # ClashGuard's names on disk
)
$cjkAllow = @{
    'Subscription.cs'     = @('string\[\] names = \{')                 # the subscription preview's made-up nodes
    'Runner.cs'           = @('TEST \d+ PASS')                         # the runner preview's sample log
    'StatusForm.cs'       = @('\.match\(/')                            # reads IPSuper's own (Chinese) page
    'Probe.cs'            = @('FirewallSource')                        # a marker for the diagnostics, never shown
    'TrayApp.cs'          = @('FirewallSource ==')
    'Shell.cs'            = @('EmergencyShortcutName = "')             # the desktop shortcut's file name
    'FriendPack.cs'       = @('\\r\\n" \+')                          # the note in the friend's zip, in both languages
    'CoreHost.cs'         = @('written by ExitLock from profile\.yaml') # a comment line in the composed YAML
    'Widgets.cs'          = @('new Pill\("')                           # measures a Chinese character's height
    'History.cs'          = @('string\[\] w = \{', 'd\.Month \+ "', 'History\.Duration\(d\.Running\)', '" \+ cuts\.Count \+ "', '\+ d\.Leaks \+ "') # Chinese branch of if (L.English)
    'StatusForm.Pages.cs' = @('L\.English \?', 'Language"', 'L\.Chinese, "', 'ExitLock needs a restart', 'Restart", "') # the language picker, in both languages
}
$cjkBad = New-Object System.Collections.Generic.List[string]
foreach ($cs in @(Get-ChildItem -LiteralPath $app -Filter *.cs)) {
    if ($cjkSkip -contains $cs.Name) { continue }
    $text = [IO.File]::ReadAllText($cs.FullName, [Text.Encoding]::UTF8)
    if (-not $cjk.IsMatch($text)) { continue }
    $csLines = $text -split "`n"
    $calls = New-Object System.Collections.Generic.List[string]
    foreach ($m in $csTok.Matches($text)) {
        $v = $m.Value
        $c = $v.Substring(0, 1)
        if ($c -eq '/') { continue }
        if ($c -eq ')') { if ($calls.Count -gt 0) { $calls.RemoveAt($calls.Count - 1) }; continue }
        if ($c -eq '(') { $calls.Add(''); continue }
        if ($c -eq '"' -or $c -eq '@' -or $c -eq "'") {
            if (-not $cjk.IsMatch($v)) { continue }
            $inside = $false
            foreach ($n in $calls) { if ($n -and $readsText.IsMatch($n)) { $inside = $true; break } }
            if ($inside) { continue }
            $ln = $text.Substring(0, $m.Index).Split("`n").Count
            $src = $csLines[$ln - 1]
            $allowed = $false
            if ($cjkAllow.ContainsKey($cs.Name)) { foreach ($re in $cjkAllow[$cs.Name]) { if ($src -match $re) { $allowed = $true; break } } }
            if (-not $allowed) { $cjkBad.Add($cs.Name + ':' + $ln) }
            continue
        }
        $calls.Add(($v -replace '\s*\($', ''))
    }
}
if ($cjkBad.Count -eq 0) { Write-Host 'PASS Chinese strings go through L.T' } else { Write-Host ('FAIL Chinese string outside L.T( (add the English with L.T): ' + (($cjkBad | Select-Object -Unique) -join ', ')); $fail++ }

# The update (apply.ps1, written by Updater.cs) waits for the single-instance mutex Program.cs holds.
$pgm = [IO.File]::ReadAllText((Join-Path $app 'Program.cs'))
$upd = [IO.File]::ReadAllText((Join-Path $app 'Updater.cs'))
$mutexOk = $pgm.Contains('new Mutex(true, @"Local\ExitLockTray"') -and $upd.Contains('InstanceMutex = @"Local\ExitLockTray"') -and
    $upd.Contains('[System.Threading.Mutex]::OpenExisting(') -and $upd -match 'code -lt 8\) \{ Write-UpdateLog'
if ($mutexOk) { Write-Host 'PASS the update waits for the tray mutex and logs robocopy' } else { Write-Host 'FAIL update: mutex name or robocopy result'; $fail++ }

# The update's apply.ps1 (Updater.ApplyScript) run for real on scratch folders, with a copy of cmd.exe
# standing in for ExitLock.exe (its start arguments set its exit code): a good update keeps the new
# files and leaves one backup (without data\); so does a new version that writes its version into
# data\update-started.txt and keeps running (as the tray does once it is up); a new version that quits
# with an error, one that neither comes up nor exits (ended after 3 s here), and a copy that fails on a
# locked file are rolled back to the backup, and update.log says so the way the app reads it.
$trayRunning = $false
try { $mx = [Threading.Mutex]::OpenExisting('Local\ExitLockTray'); $mx.Dispose(); $trayRunning = $true } catch { }
if ($trayRunning) {
    Write-Host 'SKIP apply.ps1 rollback run (ExitLock is running on this PC; the script would wait for it)'
} else {
    $applyRoot = Join-Path $work 'apply'
    $cmdExe = Join-Path $env:SystemRoot 'System32\cmd.exe'
    $gone = Start-Process -FilePath $cmdExe -ArgumentList '/c exit' -WindowStyle Hidden -PassThru
    $gone.WaitForExit()
    $applyGot = @()
    foreach ($case in 'ok', 'crash', 'locked', 'started', 'hang', 'selftest', 'watch') {
        $d = Join-Path $applyRoot $case
        $src = Join-Path $d 'new\ExitLock'
        $dst = Join-Path $d 'ExitLock'
        $data = Join-Path $dst 'data'
        New-Item -ItemType Directory -Force -Path (Join-Path $src 'scripts'), (Join-Path $dst 'scripts'), (Join-Path $data 'update-backup\v0.0.1') | Out-Null
        Copy-Item -LiteralPath $cmdExe -Destination (Join-Path $src 'ExitLock.exe')
        Copy-Item -LiteralPath $cmdExe -Destination (Join-Path $dst 'ExitLock.exe')
        Set-Content -LiteralPath (Join-Path $src 'version.txt') -Value 'new' -Encoding ASCII
        Set-Content -LiteralPath (Join-Path $dst 'version.txt') -Value 'old version' -Encoding ASCII
        Set-Content -LiteralPath (Join-Path $src 'scripts\deploy.ps1') -Value '# new' -Encoding ASCII
        Set-Content -LiteralPath (Join-Path $dst 'scripts\deploy.ps1') -Value '# old version' -Encoding ASCII
        Set-Content -LiteralPath (Join-Path $data 'settings.txt') -Value 'mine' -Encoding ASCII
        $ps = Join-Path $d 'apply.ps1'
        $exitArgs = $(if ($case -eq 'crash') { '/c exit 3' } elseif ($case -eq 'started') { '/c echo 1.2.4>data\update-started.txt& ping -n 8 127.0.0.1 >nul' }
                      elseif ($case -eq 'hang') { '/c ping -n 10 127.0.0.1 >nul' }
                      elseif ($case -eq 'watch') { '/c echo 1.2.4>data\update-started.txt& ping -n 4 127.0.0.1 >nul& exit 7' } else { '/c exit 0' })
        # the self-test (cmd /c exit N stands in for --logic-selftest): passes for 'started', fails for 'selftest'
        $check = $(if ($case -eq 'selftest') { '/c exit 5' } elseif ($case -eq 'started') { '/c exit 0' } else { '-' })
        $secs = ' ' + $(if ($case -eq 'hang') { '3' } else { '60' }) + ' "' + $check + '" ' + $(if ($case -eq 'watch') { '30' } else { '600' })
        $code = Invoke-Exe ('--apply-script "' + $ps + '" "' + $src + '" "' + $dst + '" "' + $data + '" 1.2.3 v1.2.4 ' + $gone.Id + ' "' + $exitArgs + '"' + $secs)
        $lock = $null
        # read-only sharing: the backup can read it, the copy of the new version cannot replace it
        if ($case -eq 'locked') { $lock = [IO.File]::Open((Join-Path $dst 'version.txt'), 'Open', 'Read', 'Read') }
        try { & $ps51 -NoProfile -ExecutionPolicy Bypass -File $ps *> $null } finally { if ($lock) { $lock.Dispose() } }
        $log = Join-Path $data 'update.log'
        $last = $(if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log | Where-Object { $_ -match ': (OK|FAILED|ROLLED BACK)' }) | Select-Object -Last 1 } else { '' })
        $up = $(if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log | Where-Object { $_ -match ': started$' }).Count } else { 0 })
        $bak = Join-Path $data 'update-backup\v1.2.3'
        $resOut = Join-Path $d 'result.txt'
        $null = Invoke-Exe ('--update-result "' + $log + '" "' + $resOut + '"')
        $applyGot += $case + ': gen=' + $code +
            ' line=' + ($last -replace '^\S+ \S+ ', '') + ' up=' + $up +
            ' now=' + (Get-Content -LiteralPath (Join-Path $dst 'version.txt')) + '/' + (Get-Content -LiteralPath (Join-Path $dst 'scripts\deploy.ps1')) +
            ' backup=' + $(if (Test-Path -LiteralPath (Join-Path $bak 'version.txt')) { Get-Content -LiteralPath (Join-Path $bak 'version.txt') } else { 'missing' }) +
            ' exe=' + (Test-Path -LiteralPath (Join-Path $bak 'ExitLock.exe')) +
            ' bakdata=' + (Test-Path -LiteralPath (Join-Path $bak 'data')) +
            ' oldbak=' + (Test-Path -LiteralPath (Join-Path $data 'update-backup\v0.0.1')) +
            ' mine=' + (Get-Content -LiteralPath (Join-Path $data 'settings.txt')) +
            ' result=' + $(if (Test-Path -LiteralPath $resOut) { (Get-Content -LiteralPath $resOut -Raw).Trim() } else { 'none' })
    }
    $got = ($applyGot -join ' | ') -replace 'robocopy \d+', 'robocopy N'
    $common = ' backup=old version exe=True bakdata=False oldbak=False mine=mine'
    $want = 'ok: gen=0 line=update 1.2.3 -> v1.2.4: OK (robocopy N) up=0 now=new/# new' + $common +
            ' result=ok=True rolledBack=False to= from=1.2.3 target=v1.2.4 detail=robocopy N named=True | ' +
            'crash: gen=0 line=update 1.2.3 -> v1.2.4: ROLLED BACK to v1.2.3 (exited with code 3 within 60 s) up=0 now=old version/# old version' + $common +
            ' result=ok=False rolledBack=True to=v1.2.3 from=1.2.3 target=v1.2.4 detail=exited with code 3 within 60 s named=True | ' +
            'locked: gen=0 line=update 1.2.3 -> v1.2.4: ROLLED BACK to v1.2.3 (robocopy N) up=0 now=old version/# old version' + $common +
            ' result=ok=False rolledBack=True to=v1.2.3 from=1.2.3 target=v1.2.4 detail=robocopy N named=True | ' +
            'started: gen=0 line=update 1.2.3 -> v1.2.4: OK (robocopy N) up=1 now=new/# new' + $common +
            ' result=ok=True rolledBack=False to= from=1.2.3 target=v1.2.4 detail=robocopy N named=True | ' +
            'hang: gen=0 line=update 1.2.3 -> v1.2.4: ROLLED BACK to v1.2.3 (did not finish starting within 3 s) up=0 now=old version/# old version' + $common +
            ' result=ok=False rolledBack=True to=v1.2.3 from=1.2.3 target=v1.2.4 detail=did not finish starting within 3 s named=True | ' +
            'selftest: gen=0 line=update 1.2.3 -> v1.2.4: ROLLED BACK to v1.2.3 (self-test failed: exit 5) up=0 now=old version/# old version' + $common +
            ' result=ok=False rolledBack=True to=v1.2.3 from=1.2.3 target=v1.2.4 detail=self-test failed: exit 5 named=True | ' +
            'watch: gen=0 line=update 1.2.3 -> v1.2.4: ROLLED BACK to v1.2.3 (quit with code 7 within 30 s of starting) up=1 now=old version/# old version' + $common +
            ' result=ok=False rolledBack=True to=v1.2.3 from=1.2.3 target=v1.2.4 detail=quit with code 7 within 30 s of starting named=True'
    if ($got -eq $want) { Write-Host 'PASS apply.ps1 backs up, and rolls back a failed update' } else { Write-Host "FAIL apply.ps1 rollback : $got"; $fail++ }
}

# app\release.ps1 (the maintainer's one-command release): its pure pieces, cut out of the script and run
# in Windows PowerShell 5.1, and the version in ExitLock.csproj makes a tag CI and sign-release.ps1 take.
$relText = [IO.File]::ReadAllText((Join-Path $app 'release.ps1'))
$relFns = ''
foreach ($n in 'Get-CsprojVersion', 'Test-ReleaseTag', 'Get-GitHubRepo', 'Get-RunState', 'Find-ReleaseAsset', 'Test-NewerVersion') {
    $relFns += [regex]::Match($relText, '(?s)function ' + $n + '\b.*?\r?\n\}\r?\n').Value
}
$relCase = Join-Path $work 'release-case.ps1'
$body = "param([string]`$Csproj)`r`n" + $relFns + @'
$out = @()
$out += 'csproj=' + (Get-CsprojVersion '<Project><PropertyGroup><Version>0.13.2</Version><FileVersion>9.9.9</FileVersion></PropertyGroup><PackageReference Include="x" Version="1.0.4370.26" /></Project>')
$out += 'two=' + $(try { $null = Get-CsprojVersion '<Version>1.0.0</Version><Version>1.0.1</Version>'; 'no' } catch { 'throws' })
$out += 'bad=' + $(try { $null = Get-CsprojVersion '<Version>1.0</Version>'; 'no' } catch { 'throws' })
$out += 'none=' + $(try { $null = Get-CsprojVersion '<Project />'; 'no' } catch { 'throws' })
$out += 'tag=' + (Test-ReleaseTag 'v0.13.2') + '/' + (Test-ReleaseTag '0.13.2') + '/' + (Test-ReleaseTag 'v0.13.2-rc1')
$out += 'repo=' + (Get-GitHubRepo 'https://github.com/liuyun-c/exitlock') + '|' + (Get-GitHubRepo 'git@github.com:liuyun-c/ExitLock.git') + '|' +
        (Get-GitHubRepo 'https://github.com/o/r.git/') + '|' + ($null -eq (Get-GitHubRepo 'https://gitlab.com/o/r'))
$runs = @($null, [pscustomobject]@{ status = 'in_progress'; conclusion = $null }, [pscustomobject]@{ status = 'completed'; conclusion = 'success' },
          [pscustomobject]@{ status = 'completed'; conclusion = 'cancelled' })
$out += 'run=' + (@($runs | ForEach-Object { Get-RunState $_ }) -join ',')
$rel = ConvertFrom-Json '{"assets":[{"name":"ExitLock-v0.13.2.zip","state":"uploaded","size":5},{"name":"ExitLock-v0.13.2.zip.sig","state":"starter","size":0}]}'
$out += 'asset=' + (Find-ReleaseAsset $rel 'ExitLock-v0.13.2.zip').size + '|' + ($null -eq (Find-ReleaseAsset $rel 'ExitLock-v0.13.2.zip.sig')) + '|' +
        ($null -eq (Find-ReleaseAsset (ConvertFrom-Json '{"assets":[]}') 'x')) + '|' + ($null -eq (Find-ReleaseAsset $null 'x'))
$out += 'newer=' + (Test-NewerVersion '0.13.2' 'v0.13.1') + '/' + (Test-NewerVersion '0.13.2' 'v0.13.2') + '/' + (Test-NewerVersion '0.10.0' 'v0.9.9') + '/' + (Test-NewerVersion '0.1.0' '')
$out += 'real=' + (Test-ReleaseTag ('v' + (Get-CsprojVersion ([IO.File]::ReadAllText($Csproj)))))
Write-Host ('REL ' + ($out -join ' ; '))
'@
Set-Content -LiteralPath $relCase -Encoding ASCII -Value $body
$o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $relCase -Csproj (Join-Path $app 'ExitLock.csproj') 2>&1 | Out-String)
$got = $(if ($o -match 'REL (.+)') { $Matches[1].Trim() } else { 'error: ' + $o.Trim() })
$want = 'csproj=0.13.2 ; two=throws ; bad=throws ; none=throws ; tag=True/False/False ; repo=liuyun-c/exitlock|liuyun-c/ExitLock|o/r|True ; run=none,running,success,failed ; ' +
        'asset=5|True|True|True ; newer=True/False/True/True ; real=True'
if ($got -eq $want) { Write-Host 'PASS release.ps1 version, tag, repo and CI state' } else { Write-Host "FAIL release.ps1 : $got"; $fail++ }
# The tag goes out only after every check, and the dry run stops before it.
$relDry = $relText.IndexOf('if ($DryRun) {'); $relTag = $relText.IndexOf("Invoke-Git @('tag', `$t"); $relCi = $relText.IndexOf("Wait-CiRun `$head 'main'")
$relPub = $relText.IndexOf("'-F', 'draft=false'"); $relSign = $relText.IndexOf('& $psExe @signArgs')
if ($relCi -gt 0 -and $relCi -lt $relDry -and $relDry -lt $relTag -and $relTag -lt $relSign -and $relSign -lt $relPub) { Write-Host 'PASS release.ps1 checks, then tags, signs and publishes' }
else { Write-Host "FAIL release.ps1 order : ci=$relCi dry=$relDry tag=$relTag sign=$relSign publish=$relPub"; $fail++ }

# Fixing the browser settings (scripts\browsers_fix.ps1) runs the install's own browser step.
$bf = [IO.File]::ReadAllText((Join-Path (Split-Path $app -Parent) 'scripts\browsers_fix.ps1'))
$bfOk = $bf -match "Join-Path \`$PSScriptRoot 'browsers\.ps1'" -and $bf -match 'Set-BrowserWebRtc \$AppData' -and $bf -match 'Test-FirefoxRelayOnly' -and
    [IO.File]::ReadAllText((Join-Path $app 'Runner.cs')).Contains('RepoScript("browsers_fix.ps1")')
if ($bfOk) { Write-Host 'PASS browsers_fix.ps1 uses Set-BrowserWebRtc' } else { Write-Host 'FAIL browsers_fix.ps1'; $fail++ }

# Finish it all after an update (scripts\post_update.ps1): one elevated run of the two existing steps,
# each in its own powershell.exe, the watchdog first, both run when one fails; the app starts it with only
# the steps that are due and applies the profile itself afterwards (AfterUpdate.ApplyProfile, no admin).
$puPath = Join-Path (Split-Path $app -Parent) 'scripts\post_update.ps1'
$pu = [IO.File]::ReadAllText($puPath)
$puRunner = [IO.File]::ReadAllText((Join-Path $app 'Runner.cs'))
$puTray = [IO.File]::ReadAllText((Join-Path $app 'TrayApp.cs'))
$puHelp = $pu.IndexOf("Invoke-Step -Name 'watchdog' -Script 'pause.ps1' -StepArgs `$(if (`$UserSid) { @('-Helpers', '-UserSid', `$UserSid) } else { @('-Helpers') })")
$puBrow = $pu.IndexOf("Invoke-Step -Name 'browsers' -Script 'browsers_fix.ps1' -StepArgs @('-AppData', `$AppData)")
$puStatic = $pu.StartsWith('#Requires -RunAsAdministrator') -and $puHelp -gt 0 -and $puBrow -gt $puHelp -and
    @([IO.File]::ReadAllBytes($puPath) | Where-Object { $_ -gt 0x7F }).Count -eq 0 -and
    $pu.Contains('& $ps -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $path @StepArgs 2>&1') -and
    $puRunner.Contains('RepoScript("post_update.ps1")') -and $puRunner.Contains('(helpers ? "-Helpers " : "") + (browsers ? "-Browsers " : "") + (timeZone ? "-TimeZone " : "") + "-AppData "') -and
    $pu.Contains("Invoke-Step -Name 'time zone' -Script 'timezone_fix.ps1' -StepArgs @('-AutoOnly')") -and
    $puTray.Contains('RunAction(ScriptAction.FinishUpdate(n.Helpers, n.Browsers, n.TimeZone,') -and $puTray.Contains('AfterUpdate.ApplyProfile(')
# Run here (without its #Requires line) next to stand-ins for the two steps: their arguments, a step's
# stderr, a failed first step that does not stop the second, and the exit codes.
$puDir = Join-Path $work 'post-update'
New-Item -ItemType Directory -Force -Path $puDir | Out-Null
$puCopy = Join-Path $puDir 'post_update.ps1'
Set-Content -LiteralPath $puCopy -Encoding ASCII -Value ($pu -replace '(?m)^#Requires -RunAsAdministrator\r?\n', '')
Set-Content -LiteralPath (Join-Path $puDir 'pause.ps1') -Encoding ASCII -Value @'
param([switch]$Helpers)
Write-Host ('stub pause helpers=' + $Helpers)
exit [int]$env:EXITLOCK_TEST_PAUSE_EXIT
'@
Set-Content -LiteralPath (Join-Path $puDir 'browsers_fix.ps1') -Encoding ASCII -Value @'
param([string]$AppData = 'none', [string]$LogFile = '')
Write-Host ('stub browsers appdata=[' + $AppData + ']')
[Console]::Error.WriteLine('stub browsers: a line on stderr')
exit 0
'@
Set-Content -LiteralPath (Join-Path $puDir 'timezone_fix.ps1') -Encoding ASCII -Value @'
param([switch]$AutoOnly, [string]$LogFile = '')
Write-Host ('stub timezone autoonly=' + $AutoOnly)
exit 0
'@
function Invoke-PostUpdate([string[]]$PuArgs, [int]$PauseExit) {
    $env:EXITLOCK_TEST_PAUSE_EXIT = [string]$PauseExit
    $o = (& $ps51 -NoProfile -ExecutionPolicy Bypass -File $puCopy @PuArgs 2>&1 | ForEach-Object { [string]$_ }) -join "`n"
    $c = $LASTEXITCODE
    Remove-Item Env:\EXITLOCK_TEST_PAUSE_EXIT -ErrorAction SilentlyContinue
    return @{ Out = $o; Code = $c }
}
$puAll = Invoke-PostUpdate @('-Helpers', '-Browsers', '-AppData', 'C:\Users\A B\AppData\Roaming') 0
$puFirstFails = Invoke-PostUpdate @('-Helpers', '-Browsers', '-AppData', 'C:\x') 1
$puBrowsersOnly = Invoke-PostUpdate @('-Browsers', '-AppData', 'C:\x') 1
$puNone = Invoke-PostUpdate @() 0
$puTz = Invoke-PostUpdate @('-TimeZone', '-AppData', 'C:\x') 0
$puRun = $puAll.Code -eq 0 -and $puAll.Out.Contains('stub pause helpers=True') -and $puAll.Out.Contains('stub browsers appdata=[C:\Users\A B\AppData\Roaming]') -and
    $puAll.Out.Contains('stub browsers: a line on stderr') -and $puAll.Out.IndexOf('post-update: watchdog OK') -lt $puAll.Out.IndexOf('post-update: browsers OK') -and
    $puAll.Out.Contains('post-update OK') -and
    $puFirstFails.Code -eq 1 -and $puFirstFails.Out.Contains('FAIL: watchdog (exit code 1)') -and $puFirstFails.Out.Contains('post-update: browsers OK') -and
    $puFirstFails.Out.Contains('FAIL: not done: watchdog') -and
    $puBrowsersOnly.Code -eq 0 -and -not $puBrowsersOnly.Out.Contains('stub pause') -and -not $puAll.Out.Contains('stub timezone') -and $puNone.Code -eq 2 -and
    $puTz.Code -eq 0 -and $puTz.Out.Contains('stub timezone autoonly=True') -and -not $puTz.Out.Contains('stub browsers')
if ($puStatic -and $puRun) { Write-Host 'PASS post_update.ps1 runs the watchdog update and the browser fix in one elevated run' }
else { Write-Host ("FAIL post_update.ps1 : static=$puStatic run=$puRun all=" + $puAll.Code + ' firstFails=' + $puFirstFails.Code + ' browsersOnly=' + $puBrowsersOnly.Code + ' none=' + $puNone.Code); $fail++ }

# The built-in core in the setup wizard with one administrator prompt (scripts\setup_builtin.ps1):
# core_install.ps1, then a wait for the wizard's word in a file (the core's checks run unelevated in the
# wizard), then deploy.ps1, each with the arguments the tray gives it on its own. The go file is in a
# folder the user may write to: only its one word (go, cancel, rules) is read, and only a word written in time counts.
$sbPath = Join-Path (Split-Path $app -Parent) 'scripts\setup_builtin.ps1'
$sb = [IO.File]::ReadAllText($sbPath)
$sbRunner = [IO.File]::ReadAllText((Join-Path $app 'Runner.cs'))
$sbWizard = [IO.File]::ReadAllText((Join-Path $app 'WizardForm.Express.cs')) + [IO.File]::ReadAllText((Join-Path $app 'WizardForm.cs'))
$sbCore = $sb.IndexOf("Invoke-Child 'core_install.ps1' `$coreArgs")
$sbWait = $sb.IndexOf("Write-Word `$StageFile ('installed '")
$sbDeploy = $sb.LastIndexOf("Invoke-Child 'deploy.ps1' `$deployArgs")
# -Move (the tray's move to the built-in core): core_install.ps1, then deploy.ps1 at once, with no wizard.
$sbMove = $sb.IndexOf('if ($Move) {')
$sbMoveOk = $sbMove -gt $sbCore -and $sbMove -lt $sbWait -and $sb.IndexOf("Invoke-Child 'deploy.ps1' `$deployArgs", $sbMove) -lt $sbWait -and
    $sb.Contains("if (-not `$Move -and (-not `$StageFile -or -not `$GoFile))") -and $sbRunner.Contains('Args = "-Move -ConfigFile " + Quote(configFile)')
$sbWords = @([regex]::Matches($sb, '\$w\.Word -eq ''(\w+)''') | ForEach-Object { $_.Groups[1].Value })
$sbStatic = $sb.StartsWith('#Requires -RunAsAdministrator') -and $sbCore -gt 0 -and $sbWait -gt $sbCore -and $sbDeploy -gt $sbWait -and $sbMoveOk -and
    @([IO.File]::ReadAllBytes($sbPath) | Where-Object { $_ -gt 0x7F }).Count -eq 0 -and
    ($sbWords -join ',') -eq 'cancel,go,rules' -and [regex]::Matches($sb, '\$w\.Word').Count -eq 3 -and
    $sb -notmatch 'Invoke-Expression|\biex\b|Start-Process|Get-Content|Remove-Item|\.Delete\(|\. \$' -and
    $sb.Contains('& $ps -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $path @ChildArgs 2>&1') -and
    $sbRunner.Contains('RepoScript("setup_builtin.ps1")') -and $sbRunner.Contains('" -Mode " + mode + " -Core builtin -StageFile " + Quote(stageFile) + " -GoFile " + Quote(goFile)') -and
    $sbRunner.Contains('public const int SetupNotProtected = 20;') -and
    $sbWizard.Contains('Run(ScriptAction.SetupBuiltin(cfg, path, ModeArg, stage, go), SetupDone)') -and $sbWizard.Contains('SetupBuiltin(cfg, path, note, clean);') -and
    $sbWizard.Contains('File.WriteAllText(_setupGo, "go", ') -and $sbWizard.Contains('File.WriteAllText(_setupGo, "cancel", ') -and $sbWizard.Contains('SetupCancel();') -and
    $sbWizard.Contains('File.WriteAllText(_setupGo, "rules", ') -and $sbWizard.Contains('(s, e) => SetupStop()')
# Run here (without its #Requires line) next to stand-ins for the two scripts, started as the tray would,
# with a stand-in for the wizard that writes its word once the stage file says installed.
$sbDir = Join-Path $work 'setup-builtin'
$sbData = Join-Path $sbDir 'data dir'
New-Item -ItemType Directory -Force -Path $sbData | Out-Null
$sbCopy = Join-Path $sbDir 'setup_builtin.ps1'
$sbStage = Join-Path $sbData 'setup-stage.txt'
$sbGo = Join-Path $sbData 'setup-go.txt'
Set-Content -LiteralPath $sbCopy -Encoding ASCII -Value ($sb -replace '(?m)^#Requires -RunAsAdministrator\r?\n', '')
Set-Content -LiteralPath (Join-Path $sbDir 'core_install.ps1') -Encoding ASCII -Value @'
param([string]$ConfigFile = 'none', [string]$ProfileFile = 'none', [string]$CoreSource = 'none', [string]$UserSid = 'none', [string]$UserAppData = 'none')
Write-Host ('stub core config=[' + $ConfigFile + '] profile=[' + $ProfileFile + '] source=[' + $CoreSource + '] sid=[' + $UserSid + '] appdata=[' + $UserAppData + ']')
[Console]::Error.WriteLine('stub core: a line on stderr')
if ($env:EXITLOCK_TEST_GO_EARLY) {
    # a word in the go file while the core installs: <word>|<file>
    $w = $env:EXITLOCK_TEST_GO_EARLY.Split('|')
    [IO.File]::WriteAllText($w[1], $w[0])
    Start-Sleep -Milliseconds 300
}
exit [int]$env:EXITLOCK_TEST_CORE_EXIT
'@
Set-Content -LiteralPath (Join-Path $sbDir 'deploy.ps1') -Encoding ASCII -Value @'
param([string]$Mode = 'none', [string]$Core = 'none', [string]$UserAppData = 'none', [string]$UserSid = 'none', [switch]$SkipAcceptance)
Write-Host ('stub deploy mode=[' + $Mode + '] core=[' + $Core + '] appdata=[' + $UserAppData + '] sid=[' + $UserSid + '] skip=' + $SkipAcceptance)
Write-Host 'TEST 1 PASS stub acceptance line'
exit [int]$env:EXITLOCK_TEST_DEPLOY_EXIT
'@
# $Wizard: the word the stand-in wizard writes once the stage says installed ('' for none);
# $GoEarly: the word the stand-in core writes while it installs ('' for none); $Download: -DownloadSeconds (0: the default).
function Invoke-SetupBuiltin([int]$CoreExit, [int]$DeployExit, [string]$GoEarly, [string]$Wizard, [int]$Wait, [int]$Download = 0) {
    $env:EXITLOCK_TEST_CORE_EXIT = [string]$CoreExit
    $env:EXITLOCK_TEST_DEPLOY_EXIT = [string]$DeployExit
    if ($GoEarly) { $env:EXITLOCK_TEST_GO_EARLY = $GoEarly + '|' + $sbGo } else { Remove-Item Env:\EXITLOCK_TEST_GO_EARLY -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $sbStage, $sbGo -Force -ErrorAction SilentlyContinue
    $a = @('-ConfigFile', 'C:\D x\guard-core-pending.yaml', '-ProfileFile', 'C:\D x\guard-pending.yaml', '-UserSid', 'S-1-5-21-1',
           '-UserAppData', 'C:\Users\A B\AppData\Roaming', '-Mode', 'chain', '-Core', 'builtin', '-StageFile', $sbStage, '-GoFile', $sbGo, '-WaitSeconds', [string]$Wait)
    if ($Download -gt 0) { $a += @('-DownloadSeconds', [string]$Download) }
    $job = Start-Job -ScriptBlock {
        param($Ps, $File, $Joined)
        $argv = @($Joined -split "`n")
        $o = (& $Ps -NoProfile -ExecutionPolicy Bypass -File $File @argv 2>&1 | ForEach-Object { [string]$_ }) -join "`n"
        New-Object PSObject -Property @{ Out = $o; Code = $LASTEXITCODE }
    } -ArgumentList $ps51, $sbCopy, ($a -join "`n")
    $saw = ''
    if ($Wizard) {
        $until = (Get-Date).AddSeconds(90)
        while ((Get-Date) -lt $until -and @('Completed', 'Failed', 'Stopped') -notcontains [string]$job.State) {
            $t = ''
            try { if (Test-Path -LiteralPath $sbStage) { $t = [IO.File]::ReadAllText($sbStage) } } catch { }
            if ($t -like 'installed *') {
                $saw = $t
                Start-Sleep -Milliseconds 200
                [IO.File]::WriteAllText($sbGo, $Wizard)
                break
            }
            Start-Sleep -Milliseconds 250
        }
    }
    [void](Wait-Job -Job $job -Timeout 120)
    $r = @(Receive-Job -Job $job -ErrorAction SilentlyContinue) | Select-Object -Last 1
    Remove-Job -Job $job -Force
    Remove-Item Env:\EXITLOCK_TEST_CORE_EXIT, Env:\EXITLOCK_TEST_DEPLOY_EXIT, Env:\EXITLOCK_TEST_GO_EARLY -ErrorAction SilentlyContinue
    $left = (Test-Path -LiteralPath $sbStage) -or (Test-Path -LiteralPath $sbGo)
    if ($null -eq $r) { return @{ Out = ''; Code = -99; Saw = $saw; Left = $left } }
    return @{ Out = [string]$r.Out; Code = $r.Code; Saw = $saw; Left = $left }
}
$sbFail = Invoke-SetupBuiltin 3 0 '' '' 600            # the install fails: its exit code, no deploy
$sbGoRun = Invoke-SetupBuiltin 0 5 '' 'go' 600         # installed, the wizard's go: deploy with its arguments, its exit code
$sbCancel = Invoke-SetupBuiltin 0 0 'cancel' '' 600    # the wizard closed during the install: 20 once installed
$sbLate = Invoke-SetupBuiltin 0 0 '' 'cancel' 600      # closed while waiting: 20
$sbStale = Invoke-SetupBuiltin 0 0 'go' '' 4           # a go written before the install ended does not count: 20 after the wait
$sbRules = Invoke-SetupBuiltin 0 0 '' 'rules' 4 8       # only the rule sets missing: the longer limit, then 20
$sbRun = $sbFail.Code -eq 3 -and $sbFail.Out.Contains('stub core') -and -not $sbFail.Out.Contains('stub deploy') -and
    $sbGoRun.Code -eq 5 -and $sbGoRun.Saw -like 'installed *' -and
    $sbGoRun.Out.Contains('stub core config=[C:\D x\guard-core-pending.yaml] profile=[C:\D x\guard-pending.yaml] source=[none] sid=[S-1-5-21-1] appdata=[C:\Users\A B\AppData\Roaming]') -and
    $sbGoRun.Out.Contains('stub core: a line on stderr') -and
    $sbGoRun.Out.Contains('stub deploy mode=[chain] core=[builtin] appdata=[C:\Users\A B\AppData\Roaming] sid=[S-1-5-21-1] skip=False') -and
    $sbGoRun.Out.IndexOf('stub core') -lt $sbGoRun.Out.IndexOf('stub deploy') -and
    $sbGoRun.Out.Contains('TEST 1 PASS stub acceptance line') -and
    $sbCancel.Code -eq 20 -and -not $sbCancel.Out.Contains('stub deploy') -and $sbCancel.Out.Contains('the setup wizard was closed') -and
    $sbLate.Code -eq 20 -and -not $sbLate.Out.Contains('stub deploy') -and
    $sbStale.Code -eq 20 -and -not $sbStale.Out.Contains('stub deploy') -and $sbStale.Out.Contains('not ready within 4 s') -and
    $sbRules.Code -eq 20 -and -not $sbRules.Out.Contains('stub deploy') -and $sbRules.Out.Contains('only the rule sets are still downloading') -and $sbRules.Out.Contains('not ready within 8 s')
if ($sbStatic -and $sbRun) { Write-Host 'PASS setup_builtin.ps1 installs the core, waits for the wizard, then turns protection on in one elevated run' }
else { Write-Host ("FAIL setup_builtin.ps1 : static=$sbStatic run=$sbRun fail=" + $sbFail.Code + ' go=' + $sbGoRun.Code + ' cancel=' + $sbCancel.Code + ' late=' + $sbLate.Code + ' stale=' + $sbStale.Code + ' rules=' + $sbRules.Code + "`n" + $sbGoRun.Out); $fail++ }

# QUIC off in Chrome and Edge (QuicAllowed=0, DWORD): set with the WebRTC policies, read back by the
# fix, checked by acceptance test 12, recorded by the backup and put back (or removed) by restore.ps1.
$qScr = Join-Path (Split-Path $app -Parent) 'scripts'
$qBl = [IO.File]::ReadAllText((Join-Path $qScr 'browsers.ps1'))
$qAcc = [IO.File]::ReadAllText((Join-Path $qScr 'acceptance.ps1'))
$qBk = [IO.File]::ReadAllText((Join-Path $qScr 'create_exitlock_backup.ps1'))
$qRs = [IO.File]::ReadAllText((Join-Path $qScr 'restore.ps1'))
$qOk = $qBl.Contains("-Name 'QuicAllowed' -Value 0 -Type DWord") -and $bf.Contains("Get-RegValue `$p.Key 'QuicAllowed'") -and
    $qAcc -match '-and \$quicOk' -and $qBk.Contains('quicAllowed   = [ordered]@{') -and $qRs.Contains("PSObject.Properties['quicAllowed']") -and
    [IO.File]::ReadAllText((Join-Path $app 'Browsers.cs')).Contains('"QuicAllowed"') -and [IO.File]::ReadAllText((Join-Path $app 'StatusForm.Rows.cs')).Contains('bool allSet = policyOk && quicOk;')
if ($qOk) { Write-Host 'PASS QuicAllowed set, read back, checked, backed up and restored' } else { Write-Host 'FAIL QuicAllowed in the browser scripts or the overview'; $fail++ }

# The wizard sets up the built-in core only (no choice of core); its first page checks that the core is
# there (core\arm64\ on Windows on ARM too), and the express setup turns protection on with it.
$wz = [IO.File]::ReadAllText((Join-Path $app 'WizardForm.cs'))
$wx = [IO.File]::ReadAllText((Join-Path $app 'WizardForm.Express.cs'))
$wzOk = ($wz -notmatch 'enum Core\b|_rcVerge|_rcClient|Core\.Verge|Core\.Client') -and
    ($wz -match 'CoreHost\.InstalledCore\(\) \?\? CoreHost\.BundledCore\(\)') -and ($wz -match 'core\\\\arm64\\\\exitlock-mihomo\.exe') -and
    ($wx -match 'ScriptAction\.On\(ModeArg, false, "builtin"\)')
if ($wzOk) { Write-Host 'PASS the wizard sets up the built-in core only' } else { Write-Host 'FAIL wizard still offers other cores'; $fail++ }

if ($fail -gt 0) { Write-Host "$fail failed"; exit 1 }
Write-Host 'all passed'
exit 0
