#Requires -RunAsAdministrator
<#
  ExitLock's built-in core: mihomo, run as SYSTEM by the scheduled task ExitLockCore at
  startup, so its TUN works without any other client.

    core_install.ps1 -ConfigFile <config.yaml> -ProfileFile <profile.yaml> -UserSid <sid>
        puts the core in C:\Program Files\ExitLock\core (admin-only), its home with the
        config in C:\ProgramData\ExitLock\core (the signed-in user may change it: ExitLock
        writes the profile there and reloads the core through its API), registers and starts the
        task, waits for the TUN, then records it in core-host.txt (corehost.ps1). Clash Verge,
        if installed, is quit first (window, service, core) and kept from starting at login: its
        TUN would take the traffic from the built-in core's. With protection on, the filters let
        the built-in core out instead of the core before (Update-Filters), so an install of 0.15.0
        or earlier that guarded Clash Verge's core moves over without going direct.
    core_install.ps1 -Update -CoreSource <exe or zip> [-Sha256 <hash>]
        a newer core: checked with -t against the config, swapped in, the task restarted. A zip
        (as downloaded) is copied into the admin-only folder, checked against -Sha256 there and
        unpacked there.
    core_install.ps1 -Restart
        the task stopped and started again; exit 0 once the TUN is up and the proxy port listens.

  mihomo is GPL-3.0 (https://github.com/MetaCubeX/mihomo); its license is copied next to it.
#>
param(
    [string]$ConfigFile = '',
    [string]$ProfileFile = '',
    # Windows on ARM: the arm64 build in core\arm64\ (PowerShell may run emulated there, so both variables).
    [string]$CoreSource = (Join-Path (Split-Path -Parent $PSScriptRoot) $(if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') { 'core\arm64\exitlock-mihomo.exe' } else { 'core\exitlock-mihomo.exe' })),
    [string]$UserSid = '',
    # The signed-in user's AppData\Roaming: Clash Verge's geo databases are copied from there when
    # it has them (the core would download them on its first start otherwise).
    [string]$UserAppData = $env:APPDATA,
    [switch]$Update,
    # -Update: the SHA-256 the new core (or its zip) must have: one of the builds ExitLock was tested with.
    [string]$Sha256 = '',
    [switch]$Restart
)
$ErrorActionPreference = 'Stop'
# An install from when this program was called ClashGuard: taken over before the folders below
# are made (migrate_legacy.ps1; nothing to do returns at once).
if (-not $Update -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'migrate_legacy.ps1'))) {
    $global:LASTEXITCODE = 0
    & (Join-Path $PSScriptRoot 'migrate_legacy.ps1')
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { Write-Host 'FAIL: taking over the ClashGuard install failed'; exit 1 }
}
. (Join-Path $PSScriptRoot 'corehost.ps1')
$guard = 'C:\Program Files\ExitLock'
$log = Join-Path $guard 'core-install.log'
New-Item -ItemType Directory -Path $guard -Force | Out-Null
function Log($m) {
    $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    "$ts $m" | Out-File $log -Append -Encoding utf8
    Write-Host $m
}
function Fail($m) {
    Log "FAIL: $m"
    exit 1
}
$exe = Join-Path $BuiltinCoreDir $BuiltinCoreExe
$homeDir = $BuiltinHome
$config = Join-Path $homeDir 'config.yaml'
$coreName = [IO.Path]::GetFileNameWithoutExtension($BuiltinCoreExe)

function Stop-Core {
    try { Stop-ScheduledTask -TaskName $BuiltinTask -ErrorAction SilentlyContinue } catch { }
    Get-Process -Name $coreName -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 20 -and (Get-Process -Name $coreName -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 250 }
}

# A config the core accepts: mihomo -t (the geo databases must be in its home for GEOSITE rules).
function Test-CoreConfig([string]$Core, [string]$File) {
    # What it writes to stderr is text to read here, not an error that ends this script.
    $ErrorActionPreference = 'Continue'
    $out = (& $Core -t -d $homeDir -f $File 2>&1 | ForEach-Object { [string]$_ }) -join "`n"
    if ($LASTEXITCODE -ne 0 -or $out -notmatch 'test is successful') {
        $lines = @($out -split "`r?`n" | Where-Object { $_ -match 'level=(error|fatal)|error|failed' } | Select-Object -First 3)
        if ($lines.Count -eq 0) { $lines = @($out -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1) }
        return ('config test failed (exit ' + $LASTEXITCODE + '): ' + ($lines -join ' / ').Trim())
    }
    return $null
}

# Its first line of -v ('' when it does not run).
function Get-CoreVersion([string]$Core) {
    $ErrorActionPreference = 'Continue'
    try { return [string](& $Core -v 2>&1 | Select-Object -First 1) } catch { return '' }
}

function Register-CoreTask { Register-BuiltinCoreTask }

# Started: the core runs, its TUN is up and its proxy port listens. '' or what is missing.
function Wait-CoreUp([int]$Port, [int]$Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    $miss = ''
    while ((Get-Date) -lt $deadline) {
        $miss = ''
        if (-not (Get-Process -Name $coreName -ErrorAction SilentlyContinue)) { $miss = 'the core is not running' }
        elseif (-not (Get-NetAdapter -Name $BuiltinTun -ErrorAction SilentlyContinue | Where-Object { [string]$_.Status -eq 'Up' })) { $miss = 'TUN ' + $BuiltinTun + ' not up' }
        elseif (-not (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)) { $miss = 'proxy port ' + $Port + ' not listening' }
        if (-not $miss) { return '' }
        Start-Sleep -Milliseconds 500
    }
    return $miss
}

# Traffic gets out through the core: a 204 from one of two test pages, around any proxy setting (so
# through the TUN, as everything is with the kill switch on). Used by -Update: a new core that comes up
# but carries nothing goes back, but only when the old one did carry traffic (a dead node is no reason).
function Test-Egress([int]$Seconds) {
    $curl = Join-Path $env:SystemRoot 'System32\curl.exe'
    if (-not (Test-Path -LiteralPath $curl)) { return $null }
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        foreach ($u in 'https://www.gstatic.com/generate_204', 'https://www.google.com/generate_204') {
            $code = ([string](& $curl --noproxy '*' -s -o NUL -w '%{http_code}' --max-time 6 $u 2>$null)).Trim()
            if ($code -eq '204') { return $true }
        }
        if ((Get-Date) -lt $deadline) { Start-Sleep -Seconds 2 }
    } while ((Get-Date) -lt $deadline)
    return $false
}

# The core did not come up from its task: what it says when run here, kept in the log, then the
# task started again (the watchdog keeps trying too).
function Write-CoreSays {
    $r = Get-BuiltinCoreSays 8
    if ($r.Up) { Log '  run here, the core brought its TUN up (only its start from the task failed)' }
    elseif ($r.Exited) { Log '  run here, the core quit by itself' }
    $lines = @($r.Lines)
    if ($lines.Count -eq 0) { Log '  core: no error in its output' }
    foreach ($l in $lines) { Log ('  core: ' + $l) }
    Start-ScheduledTask -TaskName $BuiltinTask -ErrorAction SilentlyContinue
}

function Get-ConfigPort([string]$File) {
    $p = 0
    if ([int]::TryParse((Get-YamlTop ([IO.File]::ReadAllText($File)) 'mixed-port'), [ref]$p) -and $p -gt 0) { return $p }
    return 7897
}

# Clash Verge, if installed: its window, service and core stopped (quitting its window leaves the
# core running, and its TUN would take this PC's traffic from the built-in core's), and its start
# at login turned off (verge.yaml, and the Run entry, kept in verge-autostart.txt for restore.ps1).
# Its service starts on demand only (Stop-VergeService): it starts its last core at boot by
# itself, window or not.
$vergeData = Join-Path $UserAppData 'io.github.clash-verge-rev.clash-verge-rev'
$runKey = if ($UserSid) { 'Registry::HKEY_USERS\' + $UserSid + '\Software\Microsoft\Windows\CurrentVersion\Run' } else { 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' }
$autostartFile = Join-Path $guard 'verge-autostart.txt'
$vergeRunName = 'Clash Verge'

function Set-VergeAutoLaunch([string]$Value) {
    $vy = Join-Path $vergeData 'verge.yaml'
    if (-not (Test-Path -LiteralPath $vy)) { return }
    $t = [IO.File]::ReadAllText($vy, [Text.Encoding]::UTF8)
    $n = [regex]::Replace($t, '(?m)^enable_auto_launch:[ \t]*\S+', 'enable_auto_launch: ' + $Value)
    if ($n -ne $t) { [IO.File]::WriteAllText($vy, $n, (New-Object Text.UTF8Encoding($false))); Log ('Clash Verge: enable_auto_launch ' + $Value) }
}

function Stop-Verge {
    $gui = @(Get-Process -Name 'clash-verge' -ErrorAction SilentlyContinue)
    if ($gui.Count -gt 0) { $gui | Stop-Process -Force -ErrorAction SilentlyContinue; Log 'Clash Verge window ended' }
    foreach ($l in (Stop-VergeService)) { Log $l }
    Set-VergeAutoLaunch 'false'
    $run = Get-ItemProperty -LiteralPath $runKey -Name $vergeRunName -ErrorAction SilentlyContinue
    if ($run) {
        [IO.File]::WriteAllText($autostartFile, [string]$run.$vergeRunName, (New-Object Text.UTF8Encoding($false)))
        Remove-ItemProperty -LiteralPath $runKey -Name $vergeRunName -ErrorAction SilentlyContinue
        Log 'Clash Verge start at login turned off (kept in verge-autostart.txt)'
    }
}

# The WFP filters (when protection is on) let this core out instead of the one before.
function Update-Filters($H) {
    $src = Join-Path $guard 'wfp.cs'
    if (-not (Test-Path -LiteralPath $src)) { return }
    if (-not ('ExitLockWfp.Guard' -as [type])) { Add-Type -Path $src }
    $s = [ExitLockWfp.Guard]::Read()
    # (Opened: paused (or, before 0.16.0, Clash Verge quit), the boot-time copies only; the watchdog puts the filters back later.
    #  An older wfp.cs in the guard dir has no Opened: $null.)
    if ((-not $s.SubLayer -and $s.Filters -eq 0) -or $s.Opened) { return }
    $direct = @()
    $directFile = Join-Path $guard 'direct-apps.txt'
    if (Test-Path -LiteralPath $directFile) {
        $direct = @(Get-Content -LiteralPath $directFile -Encoding UTF8 | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    }
    $plan = [ExitLockWfp.Guard]::MakePlan([string[]]@($H.allow), $H.tun, [string[]]$direct)
    [ExitLockWfp.Guard]::Apply($plan)
    Log ('WFP filters now permit ' + (@($H.allow) -join ', '))
}

# An install from before core_start.ps1 (Restart core): copies the launcher next to the core and has the
# task check the core before every start from now on.
function Update-CoreStarter {
    $starter = Join-Path $PSScriptRoot 'core_start.ps1'
    if (Test-Path -LiteralPath $starter) {
        if (-not (Test-Path -LiteralPath $CoreStartScript) -or (Get-CoreFileHash $starter) -ne (Get-CoreFileHash $CoreStartScript)) { Copy-Item -LiteralPath $starter -Destination $CoreStartScript -Force }
        if ((Test-CoreTaskChecked) -eq $false) {
            if ((Test-CoreHash) -eq 'differs') { Fail 'the core differs from the one installed (SHA-256): not started; run the setup wizard again to install it' }
            Register-CoreTask
            Log ('task ' + $BuiltinTask + ' now checks the core before every start')
        }
    }
}

if ($Restart) {
    Log 'core restart start'
    if (-not (Get-ScheduledTask -TaskName $BuiltinTask -ErrorAction SilentlyContinue)) {
        if (-not (Test-Path -LiteralPath $exe) -or -not (Test-Path -LiteralPath $config)) { Fail 'ExitLock core is not installed' }
        # 0.12.0's off.ps1 removed this task along with the watchdog's: registered again.
        Register-CoreTask
        Log ('task ' + $BuiltinTask + ' was missing; registered again')
    }
    Update-CoreStarter
    Stop-Core
    Start-ScheduledTask -TaskName $BuiltinTask
    $miss = Wait-CoreUp (Get-ConfigPort $config) 30
    if ($miss) {
        Log ('the core did not come up: ' + $miss)
        Write-CoreSays
        Fail ('the core did not come up: ' + $miss)
    }
    Log 'core restart OK: TUN up, proxy port listening'
    exit 0
}

if ($Update) {
    Log ('core update start: ' + $CoreSource)
    if (-not (Test-Path -LiteralPath $CoreSource)) { Fail ('new core missing: ' + $CoreSource) }
    if (-not (Test-Path -LiteralPath $exe)) { Fail 'ExitLock core is not installed' }
    # Into the admin-only folder before anything runs it: the source is in the user's data folder.
    # Named .new.exe: PowerShell runs only an .exe as a program (an .exe.new opens as a document).
    $new = [IO.Path]::ChangeExtension($exe, '.new.exe')
    Remove-Item -LiteralPath ($exe + '.new') -Force -ErrorAction SilentlyContinue  # left by 0.12.0's update
    if ($CoreSource.EndsWith('.zip', [StringComparison]::OrdinalIgnoreCase)) {
        if (-not $Sha256) { Fail 'a core zip needs -Sha256' }
        $zipCopy = [IO.Path]::ChangeExtension($exe, '.new.zip')
        $unpack = [IO.Path]::ChangeExtension($exe, '.new-unpack')
        Remove-Item -LiteralPath $unpack -Recurse -Force -ErrorAction SilentlyContinue
        Copy-Item -LiteralPath $CoreSource -Destination $zipCopy -Force
        $got = (Get-FileHash -LiteralPath $zipCopy -Algorithm SHA256).Hash
        if ($got -ne $Sha256) { Remove-Item -LiteralPath $zipCopy -Force; Fail ('the core zip is not a tested build (SHA-256 ' + $got + ')') }
        try {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [IO.Compression.ZipFile]::ExtractToDirectory($zipCopy, $unpack)
            $found = @(Get-ChildItem -LiteralPath $unpack -Recurse -File -Filter '*.exe')
            if ($found.Count -ne 1) { throw ('the zip holds ' + $found.Count + ' programs, not one') }
            Move-Item -LiteralPath $found[0].FullName -Destination $new -Force
        } catch {
            Fail ('cannot unpack the new core: ' + $_)
        } finally {
            Remove-Item -LiteralPath $zipCopy -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $unpack -Recurse -Force -ErrorAction SilentlyContinue
        }
    } else {
        Copy-Item -LiteralPath $CoreSource -Destination $new -Force
    }
    if ($Sha256 -and -not $CoreSource.EndsWith('.zip', [StringComparison]::OrdinalIgnoreCase)) {
        $got = (Get-FileHash -LiteralPath $new -Algorithm SHA256).Hash
        if ($got -ne $Sha256) { Remove-Item -LiteralPath $new -Force; Fail ('the new core is not the one downloaded (SHA-256 ' + $got + ')') }
    }
    $err = Test-CoreConfig $new $config
    if ($err) { Remove-Item -LiteralPath $new -Force; Fail ('the new core does not accept the config: ' + $err) }
    $ver = Get-CoreVersion $new
    $old = $exe + '.old'
    $carried = Test-Egress 8
    Log ('traffic through the old core: ' + $(if ($null -eq $carried) { 'not checked (no curl.exe)' } elseif ($carried) { 'yes' } else { 'no (the new core is kept once it is up)' }))
    Stop-Core
    Copy-Item -LiteralPath $exe -Destination $old -Force
    Move-Item -LiteralPath $new -Destination $exe -Force
    Save-CoreHash
    Start-ScheduledTask -TaskName $BuiltinTask
    $miss = Wait-CoreUp (Get-ConfigPort $config) 30
    if ($miss) {
        Log ('new core did not come up (' + $miss + '): the old one goes back')
        Stop-Core
        Copy-Item -LiteralPath $old -Destination $exe -Force
        Save-CoreHash
        Start-ScheduledTask -TaskName $BuiltinTask
        Fail ('new core did not start: ' + $miss)
    }
    if ($carried) {
        if (Test-Egress 30) { Log 'traffic through the new core: yes' }
        else {
            Log 'new core is up but nothing gets through it (the old one carried traffic): the old one goes back'
            Stop-Core
            Copy-Item -LiteralPath $old -Destination $exe -Force
            Save-CoreHash
            Start-ScheduledTask -TaskName $BuiltinTask
            Fail 'new core carried no traffic'
        }
    }
    Remove-Item -LiteralPath $old -Force -ErrorAction SilentlyContinue
    Log ('core update OK: ' + $ver)
    exit 0
}

Log 'core install start'
if (-not (Test-Path -LiteralPath $CoreSource)) { Fail ('core missing next to ExitLock: ' + $CoreSource) }
if (-not $ConfigFile -or -not (Test-Path -LiteralPath $ConfigFile)) { Fail ('config missing: ' + $ConfigFile) }
Stop-Verge
# (a config test, -t, is not a core that runs: it ends by itself)
$others = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue `
    -Filter "Name='verge-mihomo.exe' OR Name='verge-mihomo-alpha.exe' OR Name='mihomo.exe' OR Name='mihomo-alpha.exe' OR Name='FlClashCore.exe'" |
    Where-Object { Test-RunningCoreCommand ([string]$_.CommandLine) })
foreach ($p in $others) {
    Fail ('another Clash core is running (' + [IO.Path]::GetFileNameWithoutExtension([string]$p.Name) + '): quit that client first, two TUN adapters cannot both route this PC')
}

# 1. Files: the core (admin-only) and its home (the user may change the config).
New-Item -ItemType Directory -Path $BuiltinCoreDir -Force | Out-Null
New-Item -ItemType Directory -Path $homeDir -Force | Out-Null
$acl = @('/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F')
if ($UserSid) { $acl += ('*' + $UserSid + ':(OI)(CI)M') }
& icacls $homeDir @acl | Out-Null
if ($LASTEXITCODE -ne 0) { Fail ('icacls failed on ' + $homeDir) }
Stop-Core
Copy-Item -LiteralPath $CoreSource -Destination $exe -Force
Save-CoreHash
$srcDir = Split-Path -Parent $CoreSource
foreach ($f in 'LICENSE-mihomo.txt', 'mihomo-source.txt') {
    if (Test-Path -LiteralPath (Join-Path $srcDir $f)) { Copy-Item -LiteralPath (Join-Path $srcDir $f) -Destination (Join-Path $BuiltinCoreDir $f) -Force }
}
Log ('core: ' + $exe + ' ' + (Get-CoreVersion $exe))

# 2. Geo databases from Clash Verge, when it has them and the home does not.
$verge = Join-Path $UserAppData 'io.github.clash-verge-rev.clash-verge-rev'
foreach ($f in 'geosite.dat', 'geoip.dat', 'Country.mmdb', 'ASN.mmdb', 'geoip.metadb') {
    $from = Join-Path $verge $f
    $to = Join-Path $homeDir $f
    if ((Test-Path -LiteralPath $from) -and -not (Test-Path -LiteralPath $to)) { Copy-Item -LiteralPath $from -Destination $to; Log ('copied ' + $f + ' from Clash Verge') }
}

# 3. The config, checked before the core gets it.
Copy-Item -LiteralPath $ConfigFile -Destination $config -Force
if ($ProfileFile -and (Test-Path -LiteralPath $ProfileFile)) { Copy-Item -LiteralPath $ProfileFile -Destination (Join-Path $homeDir 'profile.yaml') -Force }
$err = Test-CoreConfig $exe $config
if ($err) { Fail $err }
$port = Get-ConfigPort $config
$busy = @(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue)
if ($busy.Count -gt 0) {
    $owner = (Get-Process -Id $busy[0].OwningProcess -ErrorAction SilentlyContinue).ProcessName
    Fail ('proxy port ' + $port + ' is in use by ' + $owner)
}

# 4. The choice, then the filters (when on) and the task.
$h = New-BuiltinHost $port
Write-CoreHost $h
Log ('core-host.txt: builtin, port ' + $port)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'corehost.ps1') -Destination (Join-Path $guard 'corehost.ps1') -Force
# what the task runs: the core checked against its recorded hash before every start
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'core_start.ps1')) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'core_start.ps1') -Destination $CoreStartScript -Force }
Update-Filters $h
Register-CoreTask
Start-ScheduledTask -TaskName $BuiltinTask
Log 'task ExitLockCore registered and started'
$miss = Wait-CoreUp $port 40
if ($miss) {
    Log ('the core did not come up: ' + $miss)
    Write-CoreSays
    Fail ('the core did not come up: ' + $miss)
}
Log 'core install OK: TUN up, proxy port listening'
exit 0
