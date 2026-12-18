<#
  Run by the scheduled task ExitLockCore (SYSTEM) in place of the built-in core itself, from the
  admin-only guard dir. Before every start, the core's SHA-256 against the one core_install.ps1
  recorded when it installed or updated the core (core\exitlock-mihomo.sha256). A core that differs,
  or no record, is not started: core-hash-bad.txt tells the app, and the kill switch keeps blocking
  meanwhile (nothing goes out around the TUN). The file stays open, read-only to others, until the
  core runs, so it cannot be swapped between the check and the start; then this waits for the core
  and ends with its exit code (the task starts it again within a minute when it stops).
  On its own, without corehost.ps1: it runs at every start of the core and has to be quick.
#>
$ErrorActionPreference = 'Stop'
$dir = 'C:\Program Files\ExitLock'
$exe = Join-Path $dir 'core\exitlock-mihomo.exe'
$hashFile = Join-Path $dir 'core\exitlock-mihomo.sha256'
$badFile = Join-Path $dir 'core-hash-bad.txt'
$homeDir = 'C:\ProgramData\ExitLock\core'

$want = ''
try { $want = ([IO.File]::ReadAllText($hashFile)).Trim().ToUpperInvariant() } catch { }
$fs = $null
$got = ''
try {
    $fs = [IO.File]::Open($exe, 'Open', 'Read', 'Read')
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $got = -join ($sha.ComputeHash($fs) | ForEach-Object { $_.ToString('X2') }) } finally { $sha.Dispose() }
} catch { $got = '' }
if (-not $want -or $got -ne $want) {
    if ($fs) { $fs.Dispose() }
    $why = if (-not $want) { 'no record of the installed core' } elseif (-not $got) { 'the core cannot be read' } else { 'the core differs from the one installed' }
    try {
        [IO.File]::WriteAllText($badFile, ((Get-Date).ToUniversalTime().ToString('o') + "`r`n" + $why + "`r`ngot " + $got + "`r`nwant " + $want + "`r`n"), (New-Object Text.UTF8Encoding($false)))
    } catch { }
    exit 3
}
if (Test-Path -LiteralPath $badFile) { Remove-Item -LiteralPath $badFile -Force -ErrorAction SilentlyContinue }
try {
    $psi = New-Object System.Diagnostics.ProcessStartInfo($exe, ('-d "' + $homeDir + '" -f "' + (Join-Path $homeDir 'config.yaml') + '"'))
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = $homeDir
    $p = [System.Diagnostics.Process]::Start($psi)
} finally { $fs.Dispose() }
$p.WaitForExit()
exit $p.ExitCode
