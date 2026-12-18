#Requires -RunAsAdministrator
<#
  Puts English first in the browsers (the tray's English-first button, which the user clicks; never
  run by itself), so sites read English as the preferred language, matching an overseas exit:
    - Chrome and Brave: machine policy ForcedLanguages = en-US, en; Edge: its own policy
      DefinePreferredLanguages = "en-US,en" (Edge does not read ForcedLanguages). The browsers'
      language list shows it as set by the organization while the policy is there.
    - Firefox: each profile of the user gets intl.accept_languages "en-US, en" in user.js (browsers.ps1).
  The browsers apply it after they restart. Windows' own display language is left alone.

  Run elevated by the tray:
    language_fix.ps1 -AppData C:\Users\x\AppData\Roaming
    language_fix.ps1 -AppData C:\Users\x\AppData\Roaming -Undo
  -AppData is the signed-in user's AppData\Roaming (an elevated run may see an administrator's);
  Firefox's profiles are found there. -LogFile also appends the log lines to that file.

  The first run records the settings from before it in C:\Program Files\ExitLock\language-before.json
  (admin-only); a later run keeps that record, so it stays the real "before", and only adds to it a
  setting it lacks (one an earlier version did not touch, such as Edge's). -Undo puts them back
  from it and removes it; so does restore.ps1 (restore the pre-install state), with the copy of
  browsers.ps1 this script leaves next to it.

  Exit codes: 0 done, 1 failed (FAIL line).
#>
param(
    [string]$AppData = $env:APPDATA,
    [string]$LogFile = '',
    [switch]$Undo
)
$ErrorActionPreference = 'Stop'
$guard = 'C:\Program Files\ExitLock'
$log = Join-Path $guard 'language.log'
$beforeFile = Join-Path $guard 'language-before.json'

function Log([string]$m) {
    Write-Host $m
    $line = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m
    try { $line | Out-File -LiteralPath $log -Append -Encoding utf8 } catch { }
    if ($LogFile) {
        try { ('[' + (Get-Date -Format 'HH:mm:ss') + '] language: ' + $m) | Out-File -LiteralPath $LogFile -Append -Encoding utf8 } catch { }
    }
}
function Fail([string]$m) {
    Log ('FAIL: ' + $m)
    exit 1
}

try {
    New-Item -ItemType Directory -Path $guard -Force | Out-Null
    $lib = Join-Path $PSScriptRoot 'browsers.ps1'
    if (-not (Test-Path -LiteralPath $lib)) { Fail ('browsers.ps1 missing next to this script: ' + $lib) }
    . $lib

    if ($Undo) {
        Log 'language back: start'
        if (-not (Test-Path -LiteralPath $beforeFile)) { Log 'nothing recorded: English first was not set by ExitLock'; exit 0 }
        $ok = Restore-LanguageBefore $beforeFile @($AppData) { param($m) Log $m }
        if (-not $ok) { Fail 'not everything was put back; language-before.json kept' }
        Remove-Item -LiteralPath $beforeFile -Force
        Log 'language back: OK'
        exit 0
    }

    Log 'English first: start'
    # a. The settings from before, recorded once, before anything changes.
    if (Test-Path -LiteralPath $beforeFile) {
        $kept = [IO.File]::ReadAllText($beforeFile) | ConvertFrom-Json
        $missing = @($script:LanguagePolicyKeys | Where-Object { -not $kept.PSObject.Properties[$_.Field] })
        if ($missing.Count -eq 0) {
            Log ('settings from before already recorded, kept: ' + $beforeFile)
        } else {
            foreach ($b in $missing) { $kept | Add-Member -MemberType NoteProperty -Name $b.Field -Value (Get-LanguagePolicy $b) }
            [IO.File]::WriteAllText($beforeFile, ($kept | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
            Log ('settings from before kept; added ' + (($missing | ForEach-Object { $_.Browser + ' ' + $_.Name }) -join ', ') + ' to ' + $beforeFile)
        }
    } else {
        $before = [ordered]@{ recorded = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); appData = $AppData }
        foreach ($b in $script:LanguagePolicyKeys) { $before[$b.Field] = (Get-LanguagePolicy $b) }
        [IO.File]::WriteAllText($beforeFile, ($before | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
        Log ('settings from before recorded in ' + $beforeFile + ': ' + (($script:LanguagePolicyKeys | ForEach-Object {
            $v = $before[$_.Field]; $_.Browser + ' ' + $_.Name + '=' + $(if ($null -eq $v) { 'absent' } else { @($v) -join ',' }) }) -join ', '))
    }
    # restore.ps1 runs from this admin-only folder: it takes the functions from here.
    Copy-Item -LiteralPath $lib -Destination (Join-Path $guard 'browsers.ps1') -Force

    # b. Chrome, Edge and Brave: English first.
    foreach ($b in $script:LanguagePolicyKeys) {
        Set-LanguagePolicy $b $script:EnglishFirst
        $now = Get-LanguagePolicy $b
        if ($null -eq $now -or (@($now) -join ',') -ne ($script:EnglishFirst -join ',')) { Fail ($b.Browser + ' policy ' + $b.Name + ' is ' + (@($now) -join ',') + ', not ' + ($script:EnglishFirst -join ',')) }
        Log ($b.Browser + ' policy ' + $b.Name + '=' + ($script:EnglishFirst -join ',') + ' (restart ' + $b.Browser + ' to apply)')
    }

    # c. Firefox: every profile of the user.
    $profiles = @(Get-FirefoxProfiles $AppData)
    if ($profiles.Count -eq 0) { Log 'Firefox: no profile found (not installed, or not used by this user)' }
    foreach ($dir in $profiles) {
        $name = Split-Path -Leaf $dir
        try { Set-FirefoxLangEn $dir } catch { Fail ('Firefox profile ' + $name + ': ' + $_.Exception.Message) }
        if (-not (Test-FirefoxLangEn $dir)) { Fail ('Firefox profile ' + $name + ': the language block is not in user.js') }
        Log ('Firefox profile ' + $name + ': user.js intl.accept_languages=en-US, en (restart Firefox to apply)')
    }

    Log 'English first: OK'
    exit 0
} catch {
    Log ('FAIL: ' + $_)
    exit 1
}
