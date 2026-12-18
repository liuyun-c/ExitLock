# Only defines functions. deploy.ps1 dot-sources it to set the browsers' WebRTC settings,
# acceptance.ps1 (test 12) to check them.
#
# Chrome, Edge and Brave take a machine policy: WebRTC sends no UDP outside a proxy
# (disable_non_proxied_udp), so a web page never learns an address a STUN server saw. Brave reads
# Chromium's policy names under its own key (HKLM\SOFTWARE\Policies\BraveSoftware\Brave). Other
# Chromium browsers (360, QQ Browser, Sogou, Vivaldi, Opera) are not set: the tray warns about them.
# Firefox has no enterprise policy for WebRTC, so each Firefox profile of the user gets a
# line in user.js, which Firefox reads at every start: WebRTC uses relay (TURN) servers
# only, and a page again sees no address a STUN server reported.
#
# The browsers' own secure DNS (DNS over HTTPS) is turned off the same way (Chrome, Edge and Brave:
# DnsOverHttpsMode=off; Firefox: network.trr.mode=5). Names then go to Windows, so the core's
# fake-ip sees every domain and the domain rules (Claude / ChatGPT / Gemini, saving, domestic
# DIRECT) apply; with a browser's own DoH it would only see addresses. The lookups still leave
# encrypted: the core resolves overseas names over DoH through the exit.
#
# Chrome, Edge and Brave also get QuicAllowed=0 (DWORD): QUIC (HTTP/3) is UDP, and the profile rejects
# overseas UDP, so with QUIC on the browsers first try it, wait for it to fail, and only then fall
# back to TCP, which makes pages slow to open. With the policy they use TCP from the start.
# Firefox is left as it is (no machine policy here; it falls back the same way).
#
# Location (location_off.ps1, the tray's turn-location-off button; restore.ps1 takes it back): Firefox
# gets a second block of its own in user.js, geo.enabled=false, so no site can ask it for the
# location. Its markers differ from the WebRTC block's, so each function leaves the other block alone.

$script:FirefoxBegin = '// ExitLock begin: WebRTC through relay servers only, so a page cannot learn the real IP; DNS through Windows (the proxy)'
$script:FirefoxPref = 'user_pref("media.peerconnection.ice.relay_only", true);'
$script:FirefoxTrrPref = 'user_pref("network.trr.mode", 5);'
$script:FirefoxEnd = '// ExitLock end'
# Must not start with '// ExitLock begin' or '// ExitLock end': Set-FirefoxRelayOnly removes those.
$script:FirefoxGeoBegin = '// ExitLock location begin: sites cannot ask Firefox for the location'
$script:FirefoxGeoPref = 'user_pref("geo.enabled", false);'
$script:FirefoxGeoEnd = '// ExitLock location end'

# English first (language_fix.ps1, the tray's English-first button; restore.ps1 and language_fix.ps1 -Undo
# take it back): Chrome and Brave get the ForcedLanguages list policy (en-US, en), Edge its own
# DefinePreferredLanguages string policy ("en-US,en": Edge does not read ForcedLanguages), and each Firefox
# profile a third block of its own in user.js, intl.accept_languages "en-US, en". Sites then read English
# from the browser's Accept-Language and navigator.languages. Markers differ from the other two blocks.
$script:FirefoxLangBegin = '// ExitLock language begin: sites read English as the first language'
$script:FirefoxLangPref = 'user_pref("intl.accept_languages", "en-US, en");'
$script:FirefoxLangEnd = '// ExitLock language end'
$script:LanguagePolicyKeys = @(
    @{ Key = 'HKLM:\SOFTWARE\Policies\Google\Chrome'; Browser = 'Chrome'; Field = 'chrome'; Name = 'ForcedLanguages' },
    @{ Key = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge'; Browser = 'Edge'; Field = 'edgePreferred'; Name = 'DefinePreferredLanguages' },
    @{ Key = 'HKLM:\SOFTWARE\Policies\BraveSoftware\Brave'; Browser = 'Brave'; Field = 'brave'; Name = 'ForcedLanguages' })
# An earlier version gave Edge the ForcedLanguages list too (which Edge ignores) and recorded it as "edge":
# only put back, from a record that has that field.
$script:LegacyLanguagePolicyKeys = @(
    @{ Key = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge'; Browser = 'Edge'; Field = 'edge'; Name = 'ForcedLanguages' })
$script:EnglishFirst = @('en-US', 'en')

# The folders of every Firefox profile listed in profiles.ini (Path= is relative to the
# Firefox folder when IsRelative=1). Only folders that exist.
function Get-FirefoxProfiles([string]$AppData) {
    if (-not $AppData) { return @() }
    $base = Join-Path $AppData 'Mozilla\Firefox'
    $ini = Join-Path $base 'profiles.ini'
    if (-not (Test-Path -LiteralPath $ini)) { return @() }
    $found = New-Object System.Collections.Generic.List[string]
    $path = $null
    $relative = $true
    # Firefox writes profiles.ini in UTF-8; Windows PowerShell would read it as the ANSI code page.
    $lines = @(Get-Content -LiteralPath $ini -Encoding UTF8 -ErrorAction SilentlyContinue) + '['
    foreach ($line in $lines) {
        if ($line -match '^\s*\[') {
            if ($path) {
                $dir = if ($relative) { Join-Path $base ($path -replace '/', '\') } else { $path -replace '/', '\' }
                if ((Test-Path -LiteralPath $dir -PathType Container) -and -not $found.Contains($dir)) { $found.Add($dir) }
            }
            $path = $null
            $relative = $true
        } elseif ($line -match '^\s*Path\s*=\s*(.+?)\s*$') {
            $path = $Matches[1]
        } elseif ($line -match '^\s*IsRelative\s*=\s*0') {
            $relative = $false
        }
    }
    return @($found)
}

function Test-FirefoxRelayOnly([string]$ProfileDir) {
    $userJs = Join-Path $ProfileDir 'user.js'
    if (-not (Test-Path -LiteralPath $userJs)) { return $false }
    $text = [System.IO.File]::ReadAllText($userJs)
    return $text -match 'user_pref\(\s*"media\.peerconnection\.ice\.relay_only"\s*,\s*true\s*\)'
}

# Puts ExitLock's block at the end of the profile's user.js (replacing an older one), and
# keeps whatever else is in the file.
function Set-FirefoxRelayOnly([string]$ProfileDir) {
    $userJs = Join-Path $ProfileDir 'user.js'
    $old = if (Test-Path -LiteralPath $userJs) { [System.IO.File]::ReadAllText($userJs) } else { '' }
    $kept = New-Object System.Collections.Generic.List[string]
    $inside = $false
    foreach ($line in ($old -split "`r?`n")) {
        # Also the block from when this program was called ClashGuard (0.12 and earlier).
        if ($line.StartsWith('// ExitLock begin') -or $line.StartsWith('// ClashGuard begin')) {
            # (and the empty line put before it, so blocks written in turn do not pile up empty lines)
            if ($kept.Count -gt 0 -and $kept[$kept.Count - 1].Trim() -eq '') { $kept.RemoveAt($kept.Count - 1) }
            $inside = $true
            continue
        }
        if ($inside) { if ($line.StartsWith($script:FirefoxEnd) -or $line.StartsWith('// ClashGuard end')) { $inside = $false }; continue }
        $kept.Add($line)
    }
    while ($kept.Count -gt 0 -and $kept[$kept.Count - 1].Trim() -eq '') { $kept.RemoveAt($kept.Count - 1) }
    if ($kept.Count -gt 0) { $kept.Add('') }
    $kept.Add($script:FirefoxBegin)
    $kept.Add($script:FirefoxPref)
    $kept.Add($script:FirefoxTrrPref)
    $kept.Add($script:FirefoxEnd)
    [System.IO.File]::WriteAllText($userJs, (($kept -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
}

function Test-FirefoxGeoOff([string]$ProfileDir) {
    $userJs = Join-Path $ProfileDir 'user.js'
    if (-not (Test-Path -LiteralPath $userJs)) { return $false }
    $text = [System.IO.File]::ReadAllText($userJs)
    return $text -match 'user_pref\(\s*"geo\.enabled"\s*,\s*false\s*\)'
}

# The lines of user.js without ExitLock's location block (and the empty line put before it);
# Found: whether there was one. Every other line stays, the WebRTC block too.
function Get-FirefoxJsWithoutGeo([string]$UserJs) {
    $old = if (Test-Path -LiteralPath $UserJs) { [System.IO.File]::ReadAllText($UserJs) } else { '' }
    $kept = New-Object System.Collections.Generic.List[string]
    $inside = $false
    $found = $false
    foreach ($line in ($old -split "`r?`n")) {
        if ($line.StartsWith('// ExitLock location begin')) {
            if ($kept.Count -gt 0 -and $kept[$kept.Count - 1].Trim() -eq '') { $kept.RemoveAt($kept.Count - 1) }
            $inside = $true
            $found = $true
            continue
        }
        if ($inside) { if ($line.StartsWith($script:FirefoxGeoEnd)) { $inside = $false }; continue }
        $kept.Add($line)
    }
    while ($kept.Count -gt 0 -and $kept[$kept.Count - 1].Trim() -eq '') { $kept.RemoveAt($kept.Count - 1) }
    return @{ Lines = $kept; Found = $found }
}

# Puts ExitLock's location block at the end of the profile's user.js (replacing an older one), and
# keeps whatever else is in the file. Same encoding as Set-FirefoxRelayOnly: UTF-8 without BOM, CRLF.
function Set-FirefoxGeoOff([string]$ProfileDir) {
    $userJs = Join-Path $ProfileDir 'user.js'
    $kept = (Get-FirefoxJsWithoutGeo $userJs).Lines
    if ($kept.Count -gt 0) { $kept.Add('') }
    $kept.Add($script:FirefoxGeoBegin)
    $kept.Add($script:FirefoxGeoPref)
    $kept.Add($script:FirefoxGeoEnd)
    [System.IO.File]::WriteAllText($userJs, (($kept -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
}

# Takes only ExitLock's location block out of the profile's user.js; a file without one is not touched.
function Remove-FirefoxGeoOff([string]$ProfileDir) {
    $userJs = Join-Path $ProfileDir 'user.js'
    if (-not (Test-Path -LiteralPath $userJs)) { return }
    $r = Get-FirefoxJsWithoutGeo $userJs
    if (-not $r.Found) { return }
    $text = if ($r.Lines.Count -gt 0) { ($r.Lines -join "`r`n") + "`r`n" } else { '' }
    [System.IO.File]::WriteAllText($userJs, $text, (New-Object System.Text.UTF8Encoding($false)))
}

# A ForcedLanguages list policy (values 1, 2...) in order, or $null when the policy is not set.
function Get-ForcedLanguages([string]$Key) {
    $k = Join-Path $Key 'ForcedLanguages'
    if (-not (Test-Path -LiteralPath $k)) { return $null }
    $item = Get-Item -LiteralPath $k
    $list = @()
    for ($i = 1; $i -le 64; $i++) {
        $v = $item.GetValue([string]$i, $null)
        if ($null -eq $v) { break }
        $list += [string]$v
    }
    return ,$list
}

# One browser's language policy ($b: an entry of LanguagePolicyKeys) as a list, or $null when not set:
# the ForcedLanguages list, or a comma-separated string value such as Edge's DefinePreferredLanguages.
function Get-LanguagePolicy($b) {
    if ($b.Name -eq 'ForcedLanguages') { return ,(Get-ForcedLanguages $b.Key) }
    if (-not (Test-Path -LiteralPath $b.Key)) { return $null }
    $v = (Get-Item -LiteralPath $b.Key).GetValue($b.Name, $null)
    if ($null -eq $v) { return $null }
    return ,@(([string]$v).Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

# Writes one browser's language policy as given ($null: the policy goes); other policies stay.
function Set-LanguagePolicy($b, $List) {
    if ($b.Name -eq 'ForcedLanguages') { Set-ForcedLanguages $b.Key $List; return }
    if ($null -eq $List) {
        if (Test-Path -LiteralPath $b.Key) { Remove-ItemProperty -LiteralPath $b.Key -Name $b.Name -ErrorAction SilentlyContinue }
        return
    }
    if (-not (Test-Path -LiteralPath $b.Key)) { New-Item -Path $b.Key -Force | Out-Null }
    Set-ItemProperty -LiteralPath $b.Key -Name $b.Name -Value (@($List) -join ',') -Type String
}

# Writes the ForcedLanguages list policy as given ($null: the policy goes); other policies stay.
function Set-ForcedLanguages([string]$Key, $List) {
    $k = Join-Path $Key 'ForcedLanguages'
    if (Test-Path -LiteralPath $k) { Remove-Item -LiteralPath $k -Recurse -Force }
    if ($null -eq $List) { return }
    if (-not (Test-Path -LiteralPath $Key)) { New-Item -Path $Key -Force | Out-Null }
    New-Item -Path $k -Force | Out-Null
    $i = 1
    foreach ($l in @($List)) {
        Set-ItemProperty -Path $k -Name ([string]$i) -Value ([string]$l) -Type String
        $i++
    }
}

# The lines of user.js without one ExitLock block (from a line starting with $Begin to one starting
# with $End, and the empty line put before it); Found: whether there was one. Every other line stays.
function Get-FirefoxJsWithoutBlock([string]$UserJs, [string]$Begin, [string]$End) {
    $old = if (Test-Path -LiteralPath $UserJs) { [System.IO.File]::ReadAllText($UserJs) } else { '' }
    $kept = New-Object System.Collections.Generic.List[string]
    $inside = $false
    $found = $false
    foreach ($line in ($old -split "`r?`n")) {
        if ($line.StartsWith($Begin)) {
            if ($kept.Count -gt 0 -and $kept[$kept.Count - 1].Trim() -eq '') { $kept.RemoveAt($kept.Count - 1) }
            $inside = $true
            $found = $true
            continue
        }
        if ($inside) { if ($line.StartsWith($End)) { $inside = $false }; continue }
        $kept.Add($line)
    }
    while ($kept.Count -gt 0 -and $kept[$kept.Count - 1].Trim() -eq '') { $kept.RemoveAt($kept.Count - 1) }
    return @{ Lines = $kept; Found = $found }
}

function Test-FirefoxLangEn([string]$ProfileDir) {
    $userJs = Join-Path $ProfileDir 'user.js'
    if (-not (Test-Path -LiteralPath $userJs)) { return $false }
    return ([System.IO.File]::ReadAllText($userJs)).Contains($script:FirefoxLangBegin)
}

# Puts ExitLock's language block at the end of the profile's user.js (replacing an older one); the rest stays.
function Set-FirefoxLangEn([string]$ProfileDir) {
    $userJs = Join-Path $ProfileDir 'user.js'
    $kept = (Get-FirefoxJsWithoutBlock $userJs '// ExitLock language begin' $script:FirefoxLangEnd).Lines
    if ($kept.Count -gt 0) { $kept.Add('') }
    $kept.Add($script:FirefoxLangBegin)
    $kept.Add($script:FirefoxLangPref)
    $kept.Add($script:FirefoxLangEnd)
    [System.IO.File]::WriteAllText($userJs, (($kept -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
}

# Takes only ExitLock's language block out of the profile's user.js; a file without one is not touched.
function Remove-FirefoxLangEn([string]$ProfileDir) {
    $userJs = Join-Path $ProfileDir 'user.js'
    if (-not (Test-Path -LiteralPath $userJs)) { return $false }
    $r = Get-FirefoxJsWithoutBlock $userJs '// ExitLock language begin' $script:FirefoxLangEnd
    if (-not $r.Found) { return $false }
    $text = if ($r.Lines.Count -gt 0) { ($r.Lines -join "`r`n") + "`r`n" } else { '' }
    [System.IO.File]::WriteAllText($userJs, $text, (New-Object System.Text.UTF8Encoding($false)))
    return $true
}

# Puts the languages back as recorded in language-before.json (language_fix.ps1 wrote it before its first
# change): each browser's language policy, and ExitLock's Firefox block out of every profile of
# the AppData folders given. $Log: a scriptblock taking one line. True when everything is back.
function Restore-LanguageBefore([string]$BeforeFile, [string[]]$AppDataDirs, [scriptblock]$Log) {
    $ok = $true
    $before = [IO.File]::ReadAllText($BeforeFile) | ConvertFrom-Json
    foreach ($b in @($script:LanguagePolicyKeys) + @($script:LegacyLanguagePolicyKeys)) {
        if (-not $before.PSObject.Properties[$b.Field]) { continue }
        try {
            $v = $before.($b.Field)
            if ($null -eq $v) {
                Set-LanguagePolicy $b $null
                & $Log ($b.Browser + ' policy ' + $b.Name + ' removed (it was not set before)')
            } else {
                Set-LanguagePolicy $b @($v)
                & $Log ($b.Browser + ' policy ' + $b.Name + '=' + (@($v) -join ',') + ' again')
            }
        } catch { $ok = $false; & $Log ('WARN: ' + $b.Browser + ' policy ' + $b.Name + ' not put back: ' + $_.Exception.Message) }
    }
    $dirs = @()
    if ($before.PSObject.Properties['appData'] -and $before.appData) { $dirs += [string]$before.appData }
    foreach ($a in @($AppDataDirs)) { if ($a) { $dirs += [string]$a } }
    $seen = @{}
    foreach ($a in $dirs) {
        if ($seen.ContainsKey($a.ToLowerInvariant())) { continue }
        $seen[$a.ToLowerInvariant()] = $true
        foreach ($dir in @(Get-FirefoxProfiles $a)) {
            try {
                if (Remove-FirefoxLangEn $dir) { & $Log ('Firefox profile ' + (Split-Path -Leaf $dir) + ': ExitLock language block removed from user.js') }
            } catch { $ok = $false; & $Log ('WARN: Firefox profile ' + (Split-Path -Leaf $dir) + ': ' + $_.Exception.Message) }
        }
    }
    return $ok
}

# Brave is installed: App Paths (machine or user), or brave.exe in its usual folders. The tray's
# Browsers.BraveInstalled looks in the same places. acceptance.ps1 (test 12) counts Brave's policies
# only then, so an install from before Brave was handled still passes until Brave is installed.
function Test-BraveInstalled {
    foreach ($hive in @('HKLM:', 'HKCU:')) {
        if (Test-Path -LiteralPath ($hive + '\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\brave.exe')) { return $true }
    }
    foreach ($base in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:LOCALAPPDATA)) {
        if ($base -and (Test-Path -LiteralPath (Join-Path $base 'BraveSoftware\Brave-Browser\Application\brave.exe'))) { return $true }
    }
    return $false
}

# Sets all four; returns one line per browser for the log. Chrome, Edge and Brave need admin.
# Chrome, Edge and Brave: WebRTC, DnsOverHttpsMode and QuicAllowed policies; Firefox: user.js.
# Brave's policies are set whether or not it is installed, as Chrome's and Edge's are.
function Set-BrowserWebRtc([string]$AppData) {
    $out = @()
    foreach ($p in @(
            @{ Key = 'HKLM:\SOFTWARE\Policies\Google\Chrome'; Name = 'WebRtcIPHandling'; Browser = 'Chrome' },
            @{ Key = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge'; Name = 'WebRtcLocalhostIpHandling'; Browser = 'Edge' },
            @{ Key = 'HKLM:\SOFTWARE\Policies\BraveSoftware\Brave'; Name = 'WebRtcIPHandling'; Browser = 'Brave' })) {
        # Only when missing: New-Item -Force on a key that is there deletes and recreates it, with
        # every other policy in it (DefaultGeolocationSetting from location_off.ps1 too).
        if (-not (Test-Path -LiteralPath $p.Key)) { New-Item -Path $p.Key -Force | Out-Null }
        Set-ItemProperty -Path $p.Key -Name $p.Name -Value 'disable_non_proxied_udp' -Type String
        Set-ItemProperty -Path $p.Key -Name 'DnsOverHttpsMode' -Value 'off' -Type String
        Set-ItemProperty -Path $p.Key -Name 'QuicAllowed' -Value 0 -Type DWord
        $out += ($p.Browser + ' policy ' + $p.Name + '=disable_non_proxied_udp, DnsOverHttpsMode=off, QuicAllowed=0 (restart ' + $p.Browser + ' to apply)')
    }
    $profiles = @(Get-FirefoxProfiles $AppData)
    if ($profiles.Count -eq 0) {
        $out += 'Firefox: no profile found (not installed, or not used by this user)'
    }
    foreach ($dir in $profiles) {
        try {
            Set-FirefoxRelayOnly $dir
            $out += ('Firefox profile ' + (Split-Path -Leaf $dir) + ': user.js relay_only=true, trr.mode=5 (restart Firefox to apply)')
        } catch {
            $out += ('WARN: Firefox profile ' + (Split-Path -Leaf $dir) + ': ' + $_.Exception.Message)
        }
    }
    return $out
}

# Browsers only through the core (browser_proxy.ps1, the tray's lock-the-browsers button; off by
# default). Chrome, Edge and Brave get the machine policy ProxySettings (fixed_servers, the core's
# proxy port on 127.0.0.1), Firefox the machine policy Proxy (manual, locked). Neither falls back to
# a direct connection when the proxy does not answer: with the core down the browsers have no
# network, whatever happened to the TUN, the routes or the filters, so they never connect with the
# real IP. Pages on the LAN (the ranges the kill switch lets out, wfp.cs) and plain host names go
# direct, as before. The record in browser-proxy.json (admin-only guard dir) says the lock is
# wanted, its port, and the values the browsers had before, which Restore-BrowserProxy puts back.
# stop_core.ps1 (turn off and quit) puts them back and keeps the record, so deploy.ps1 sets the
# lock again; restore.ps1 puts them back and removes the record. The watchdog puts a missing or
# changed lock back while protection is on.
$script:ProxyLockFile = 'C:\Program Files\ExitLock\browser-proxy.json'
$script:ProxyChromium = @(
    @{ Key = 'HKLM:\SOFTWARE\Policies\Google\Chrome'; Browser = 'Chrome'; Field = 'chrome' },
    @{ Key = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge'; Browser = 'Edge'; Field = 'edge' },
    @{ Key = 'HKLM:\SOFTWARE\Policies\BraveSoftware\Brave'; Browser = 'Brave'; Field = 'brave' })
$script:FirefoxProxyKey = 'HKLM:\SOFTWARE\Policies\Mozilla\Firefox\Proxy'
$script:ProxyLan = @('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16', '169.254.0.0/16', '100.64.0.0/10')

# The ProxySettings policy value for Chrome, Edge and Brave (JSON, written as is).
function Get-ChromiumProxyValue([int]$Port) {
    $bypass = (@('<local>') + $script:ProxyLan) -join ';'
    return '{"ProxyMode":"fixed_servers","ProxyServer":"127.0.0.1:' + $Port + '","ProxyBypassList":"' + $bypass + '"}'
}

# Firefox's Proxy policy values: name, value, kind.
function Get-FirefoxProxyValues([int]$Port) {
    return @(
        @{ Name = 'Mode'; Value = 'manual'; Kind = 'String' },
        @{ Name = 'Locked'; Value = 1; Kind = 'DWord' },
        @{ Name = 'HTTPProxy'; Value = ('127.0.0.1:' + $Port); Kind = 'String' },
        @{ Name = 'UseHTTPProxyForAllProtocols'; Value = 1; Kind = 'DWord' },
        @{ Name = 'Passthrough'; Value = ((@('<local>') + $script:ProxyLan) -join ', '); Kind = 'String' })
}

# What the browsers have now, recorded before the lock goes on: chrome, edge and brave hold the
# ProxySettings value ($null: not set); firefox the values of the Proxy key ($null: no such key),
# each with its name, value and kind.
function Get-BrowserProxyBefore {
    $before = [ordered]@{ recorded = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') }
    foreach ($b in $script:ProxyChromium) {
        $v = $null
        # (read, not tested first: the watchdog may be writing the key at the same moment)
        try { $v = (Get-Item -LiteralPath $b.Key -ErrorAction Stop).GetValue('ProxySettings', $null) } catch { $v = $null }
        $before[$b.Field] = $v
    }
    $ff = $null
    if (Test-Path -LiteralPath $script:FirefoxProxyKey) {
        $k = Get-Item -LiteralPath $script:FirefoxProxyKey
        $ff = @()
        foreach ($n in $k.GetValueNames()) {
            if (-not $n) { continue }
            $ff += [ordered]@{ Name = $n; Value = $k.GetValue($n, $null, 'DoNotExpandEnvironmentNames'); Kind = [string]$k.GetValueKind($n) }
        }
    }
    $before['firefox'] = $ff
    return $before
}

# The lock's record (browser-proxy.json), or $null when there is none or it cannot be read.
function Read-BrowserProxyLock([string]$Path = $script:ProxyLockFile) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    try { return ([IO.File]::ReadAllText($Path) | ConvertFrom-Json) } catch { return $null }
}

function Write-BrowserProxyLock([int]$Port, $Before, [string]$Path = $script:ProxyLockFile) {
    $rec = [ordered]@{ port = $Port; before = $Before }
    $tmp = $Path + '.tmp'
    [IO.File]::WriteAllText($tmp, ($rec | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
    Move-Item -LiteralPath $tmp -Destination $Path -Force
}

# Puts the lock on; one line per browser for the log.
function Set-BrowserProxy([int]$Port) {
    $out = @()
    $value = Get-ChromiumProxyValue $Port
    foreach ($b in $script:ProxyChromium) {
        # Only when missing: New-Item -Force on a key that is there deletes the other policies in it.
        if (-not (Test-Path -LiteralPath $b.Key)) { New-Item -Path $b.Key -Force | Out-Null }
        Set-ItemProperty -Path $b.Key -Name 'ProxySettings' -Value $value -Type String
        $out += ($b.Browser + ' policy ProxySettings: only through 127.0.0.1:' + $Port + ', no direct fallback (restart ' + $b.Browser + ' to apply)')
    }
    # Firefox's key holds only this policy: whatever else is in it would mix with the lock.
    if (Test-Path -LiteralPath $script:FirefoxProxyKey) { Remove-Item -LiteralPath $script:FirefoxProxyKey -Recurse -Force }
    New-Item -Path $script:FirefoxProxyKey -Force | Out-Null
    foreach ($v in (Get-FirefoxProxyValues $Port)) {
        Set-ItemProperty -Path $script:FirefoxProxyKey -Name $v.Name -Value $v.Value -Type $v.Kind
    }
    $out += ('Firefox policy Proxy: manual, locked, only through 127.0.0.1:' + $Port + ' (restart Firefox to apply)')
    return $out
}

# What differs from the lock on $Port, one line each; none: the lock is in place.
function Test-BrowserProxy([int]$Port) {
    $bad = @()
    $want = Get-ChromiumProxyValue $Port
    foreach ($b in $script:ProxyChromium) {
        $v = $null
        # (read, not tested first: the watchdog may be writing the key at the same moment)
        try { $v = (Get-Item -LiteralPath $b.Key -ErrorAction Stop).GetValue('ProxySettings', $null) } catch { $v = $null }
        if ([string]$v -ne $want) { $bad += ($b.Browser + ' ProxySettings is ' + $(if ($null -eq $v) { 'not set' } else { [string]$v })) }
    }
    $k = $null
    try { $k = Get-Item -LiteralPath $script:FirefoxProxyKey -ErrorAction Stop } catch { }
    if ($null -eq $k) {
        $bad += 'Firefox Proxy policy not set'
    } else {
        $wanted = @(Get-FirefoxProxyValues $Port)
        foreach ($v in $wanted) {
            $now = $k.GetValue($v.Name, $null)
            if ([string]$now -ne [string]$v.Value) { $bad += ('Firefox Proxy ' + $v.Name + ' is ' + $(if ($null -eq $now) { 'not set' } else { [string]$now })) }
        }
        $names = @($wanted | ForEach-Object { $_.Name })
        foreach ($n in $k.GetValueNames()) {
            if ($n -and $names -notcontains $n) { $bad += ('Firefox Proxy has ' + $n + ' too') }
        }
    }
    return $bad
}

# Puts back what the browsers had before the lock ($Before: the record's before); one line per
# browser for the log. A record without a browser's field leaves that browser as it is.
function Restore-BrowserProxy($Before) {
    $out = @()
    foreach ($b in $script:ProxyChromium) {
        if (-not $Before.PSObject.Properties[$b.Field]) { $out += ($b.Browser + ': not in the record, left as it is'); continue }
        $was = $Before.($b.Field)
        if ($null -eq $was) {
            if ((Test-Path -LiteralPath $b.Key) -and $null -ne (Get-Item -LiteralPath $b.Key).GetValue('ProxySettings', $null)) {
                Remove-ItemProperty -Path $b.Key -Name 'ProxySettings'
            }
            $out += ($b.Browser + ' policy ProxySettings removed (it was not set before)')
        } else {
            if (-not (Test-Path -LiteralPath $b.Key)) { New-Item -Path $b.Key -Force | Out-Null }
            Set-ItemProperty -Path $b.Key -Name 'ProxySettings' -Value ([string]$was) -Type String
            $out += ($b.Browser + ' policy ProxySettings as before')
        }
    }
    if ($Before.PSObject.Properties['firefox']) {
        if (Test-Path -LiteralPath $script:FirefoxProxyKey) { Remove-Item -LiteralPath $script:FirefoxProxyKey -Recurse -Force }
        if ($null -eq $Before.firefox) {
            $out += 'Firefox policy Proxy removed (it was not set before)'
        } else {
            New-Item -Path $script:FirefoxProxyKey -Force | Out-Null
            foreach ($v in @($Before.firefox)) {
                $kind = [string]$v.Kind
                if ($kind -notin @('String', 'ExpandString', 'DWord', 'QWord', 'MultiString')) { $kind = 'String' }
                $val = $v.Value
                if ($kind -eq 'MultiString') { $val = [string[]]@($val) }
                Set-ItemProperty -Path $script:FirefoxProxyKey -Name ([string]$v.Name) -Value $val -Type $kind
            }
            $out += 'Firefox policy Proxy as before'
        }
    } else {
        $out += 'Firefox: not in the record, left as it is'
    }
    return $out
}
