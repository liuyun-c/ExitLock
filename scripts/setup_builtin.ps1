#Requires -RunAsAdministrator
<#
  The setup wizard's built-in core, in one elevated run (one administrator prompt): the core's
  install (core_install.ps1), a wait while the wizard checks that the core is ready, then
  protection (deploy.ps1). Each of the two is the script that does it on its own, unchanged, run
  in its own powershell.exe with the arguments the tray would give it, its output passed on (the
  tray reads deploy.ps1's acceptance lines from it).

  Run elevated by the tray:
    setup_builtin.ps1 -ConfigFile <config.yaml> -ProfileFile <profile.yaml> [-CoreSource <exe>]
                      -UserSid <sid> -UserAppData <dir> -Mode chain|direct|jump|auto -Core builtin
                      -StageFile <file> -GoFile <file> [-WaitSeconds 180] [-DownloadSeconds 600]
  -StageFile and -GoFile are in the signed-in user's data folder:
    1. StageFile says "installing <utc ticks>", core_install.ps1 runs;
       a failure ends this run with its exit code.
    2. StageFile says "installed <utc ticks>"; the wizard checks the core (service, TUN, port,
       profile, overseas test, rule sets) and, once all pass, writes "go" to GoFile. This run
       waits for it (every 2 s, at most -WaitSeconds): a "go" written after the install ended
       goes on to step 3; "cancel" (the wizard was closed, or its user stopped the wait to change
       the links) or no word in time ends it with exit 20. "rules" (everything is up but the rule
       sets, still downloading) makes the limit -DownloadSeconds instead: a download on a slow
       link may take long, a node that does not work is better told soon.
    3. StageFile says "protecting <utc ticks>", deploy.ps1 runs; its exit code is this run's.
  GoFile is in a folder the user may write to, so only its one word is read here: never a path,
  an argument or anything to run (the arguments are the ones given at elevation). This elevated
  run deletes nothing there (a link higher up the path could point a delete anywhere): the
  wizard deletes both files, before the run and after it, as the user. A go file from before
  the install ended is not taken, so an old one does no harm.

  -Move (the tray's move to the built-in core: an install of 0.15.0 or earlier that guarded Clash Verge's core or
  another client's, moved to the built-in core with protection staying on): no wizard and none of
  its files; step 2 is core_install.ps1's own wait for the TUN and the proxy port, and step 3 runs
  deploy.ps1 with -SkipAcceptance (the tray runs the acceptance quietly afterwards). The filters let
  the new core out as soon as it is recorded (core_install.ps1), so the network never goes direct.

  Exit codes: core_install.ps1's when the install fails; 20 when the core is installed but
  protection was not turned on (wizard closed, or the core not ready in time); 2 when the
  files are missing from the arguments; otherwise deploy.ps1's (0 protection on and the
  acceptance passed).
#>
param(
    # core_install.ps1's
    [string]$ConfigFile = '',
    [string]$ProfileFile = '',
    [string]$CoreSource = '',
    [string]$UserSid = '',
    [string]$UserAppData = $env:APPDATA,
    # deploy.ps1's (with -UserSid and -UserAppData above)
    [ValidateSet('auto', 'chain', 'direct', 'jump')][string]$Mode = 'auto',
    [ValidateSet('builtin')][string]$Core = 'builtin',
    # between the wizard and this run
    [string]$StageFile = '',
    [string]$GoFile = '',
    [int]$WaitSeconds = 180,
    [int]$DownloadSeconds = 600,
    [switch]$Move
)
# Continue, not Stop: in Windows PowerShell 5.1 a native program's stderr line under 2>&1 would
# otherwise end this script. The two scripts set their own.
$ErrorActionPreference = 'Continue'
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$NotProtected = 20

# A file of the wizard's: written only when it is a plain file (or not there yet), never through a link.
function Write-Word([string]$Path, [string]$Text) {
    try {
        if (Test-Path -LiteralPath $Path) {
            $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
            if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                Write-Host ('WARN: setup: not a plain file, left alone: ' + $Path)
                return
            }
        }
        [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
    } catch {
        Write-Host ('WARN: setup: could not write ' + $Path + ': ' + $_.Exception.Message)
    }
}


# GoFile's word, lower case, with when it was written; $null when there is none. Nothing else is read from it.
function Read-Word {
    try {
        if (-not (Test-Path -LiteralPath $GoFile -PathType Leaf)) { return $null }
        $item = Get-Item -LiteralPath $GoFile -Force -ErrorAction Stop
        if ($item.Length -gt 64) { return $null }
        $text = ([string][IO.File]::ReadAllText($GoFile)).Trim().ToLowerInvariant()
        return New-Object PSObject -Property @{ Word = $text; Time = $item.LastWriteTimeUtc }
    } catch {
        return $null
    }
}

# One of the two scripts next to this one in its own powershell.exe, its output passed on. Its exit code.
function Invoke-Child([string]$Script, [string[]]$ChildArgs) {
    $path = Join-Path $PSScriptRoot $Script
    if (-not (Test-Path -LiteralPath $path)) {
        Write-Host ('FAIL: setup: missing next to this script: ' + $Script)
        return 1
    }
    $global:LASTEXITCODE = 1
    & $ps -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $path @ChildArgs 2>&1 | ForEach-Object { Write-Host ([string]$_) }
    $code = $LASTEXITCODE
    if ($null -eq $code) { $code = 1 }
    return [int]$code
}

function Finish([int]$Code) {
    exit $Code
}

if (-not $Move -and (-not $StageFile -or -not $GoFile)) {
    Write-Host 'FAIL: setup: -StageFile and -GoFile are needed'
    exit 2
}

# 1. the core
$startedAt = [DateTime]::UtcNow
if (-not $Move) { Write-Word $StageFile ('installing ' + $startedAt.Ticks) }
$coreArgs = @('-ConfigFile', $ConfigFile, '-ProfileFile', $ProfileFile)
if ($CoreSource) { $coreArgs += @('-CoreSource', $CoreSource) }
# (Windows PowerShell 5.1 drops an empty argument: a pair goes in only with its value)
if ($UserSid) { $coreArgs += @('-UserSid', $UserSid) }
if ($UserAppData) { $coreArgs += @('-UserAppData', $UserAppData) }
Write-Host 'setup: installing the built-in core (core_install.ps1)'
$code = Invoke-Child 'core_install.ps1' $coreArgs
if ($code -ne 0) {
    Write-Host ('FAIL: setup: the built-in core was not installed (core_install.ps1 exit code ' + $code + '); protection not turned on')
    Finish $code
}

# 2. the wizard's word (moved: core_install.ps1 waited for the TUN and the port already)
$installedAt = [DateTime]::UtcNow
if ($Move) {
    Write-Host 'setup: the built-in core is installed and its filters are in place; turning protection on again (deploy.ps1)'
    $deployArgs = @('-Mode', $Mode, '-Core', $Core, '-SkipAcceptance')
    if ($UserAppData) { $deployArgs += @('-UserAppData', $UserAppData) }
    if ($UserSid) { $deployArgs += @('-UserSid', $UserSid) }
    $code = Invoke-Child 'deploy.ps1' $deployArgs
    Write-Host ('setup: deploy.ps1 exit code ' + $code)
    Finish $code
}
Write-Word $StageFile ('installed ' + $installedAt.Ticks)
Write-Host ('setup: the built-in core is installed; waiting for the wizard to find it ready (at most ' + $WaitSeconds + ' s, ' + $DownloadSeconds + ' s while the rule sets download)')
$limit = $WaitSeconds
$deadline = $installedAt.AddSeconds($limit)
$nextNote = $installedAt.AddSeconds(30)
$word = ''
while ($true) {
    $w = Read-Word
    # "cancel" counts from the start of this run (the wizard may be closed during the install);
    # "go" and "rules" only once the install is done (one written before is not about this core)
    if ($null -ne $w -and $w.Word -eq 'cancel' -and $w.Time -ge $startedAt) { $word = 'cancel'; break }
    if ($null -ne $w -and $w.Word -eq 'go' -and $w.Time -ge $installedAt) { $word = 'go'; break }
    if ($null -ne $w -and $w.Word -eq 'rules' -and $w.Time -ge $installedAt -and $limit -lt $DownloadSeconds) {
        $limit = $DownloadSeconds
        $deadline = $installedAt.AddSeconds($limit)
        Write-Host ('setup: the core is up; only the rule sets are still downloading (waiting at most ' + $limit + ' s in all)')
    }
    $now = [DateTime]::UtcNow
    if ($now -ge $deadline) { $word = 'timeout'; break }
    if ($now -ge $nextNote) {
        Write-Host ('setup: still waiting for the core to be ready (' + [int](($now - $installedAt).TotalSeconds) + ' s of at most ' + $limit + ' s); the setup wizard shows which check is not passing yet')
        $nextNote = $now.AddSeconds(30)
    }
    Start-Sleep -Milliseconds 500 # reading the word file is cheap: turn protection on as soon as the wizard says go
}
if ($word -eq 'cancel') {
    Write-Host 'FAIL: setup: protection not turned on: the setup wizard was closed, or its wait was stopped. The built-in core is installed; turn protection on from ExitLock (exit code 20).'
    Finish $NotProtected
}
if ($word -ne 'go') {
    Write-Host ('FAIL: setup: protection not turned on: the core was not ready within ' + $limit + ' s; the setup wizard shows which check failed. The built-in core is installed; turn protection on from ExitLock once its checks pass (exit code 20).')
    Finish $NotProtected
}

# 3. protection
Write-Word $StageFile ('protecting ' + [DateTime]::UtcNow.Ticks)
$deployArgs = @('-Mode', $Mode, '-Core', $Core)
if ($UserAppData) { $deployArgs += @('-UserAppData', $UserAppData) }
if ($UserSid) { $deployArgs += @('-UserSid', $UserSid) }
Write-Host 'setup: the core is ready; turning protection on (deploy.ps1)'
$code = Invoke-Child 'deploy.ps1' $deployArgs
Write-Host ('setup: deploy.ps1 exit code ' + $code)
Finish $code
