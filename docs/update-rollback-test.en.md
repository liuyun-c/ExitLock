# Testing the update rollback on your own PC

[中文](update-rollback-test.md)

Since 0.14.0, the tray's "Update to vX" puts the old version back when the copy fails or the new version quits with an error right after it starts; since 0.15.0 also when the new version stops on an error while starting (on an error dialog, say) or does not finish starting within 60 seconds. This page shows how to run that logic for real on your own PC:

- **your real install is not touched**: the program folder (such as `D:\ExitLock`), the data in `%APPDATA%\ExitLock` and the real `update.log` stay as they are;
- **no new GitHub release is needed**: nothing is downloaded;
- you need ExitLock 0.14.0 installed (built-in core, protection on).

## How it works

When you click Update, ExitLock writes an `apply.ps1`, hands it to PowerShell and exits. `apply.ps1`:

1. waits for ExitLock to exit (for it to let go of its single-instance mutex `Local\ExitLockTray`; 3 minutes at most);
2. backs the program folder up (without its `data\`) to `<data folder>\update-backup\v<old version>`; only the latest backup is kept;
3. copies the new version over the program folder with robocopy;
4. starts the new `ExitLock.exe` (the tray's update adds `--after-update "<data folder>\update-started.txt"`). Once its tray is fully up, the new version writes its version into that file; before that, an error makes it exit with a non-zero code instead of showing an error window. Writing its version, or exiting with code 0, within 60 seconds counts as success; a non-zero exit before that, or neither within 60 seconds (its process is then ended), counts as a failure. (A script written by 0.14.x only checks for a non-zero exit within 20 seconds; the update from 0.14.0 to 0.15.0 still runs such a script.)
5. when step 3 or 4 fails, copies the backup back and starts the old version;
6. writes one line per step to `<data folder>\update.log`; the next ExitLock to start reads the last result and shows a balloon.

`ExitLock.exe` has two hidden switches for testing exactly this (the regression test `app\test.ps1` does the same):

| Switch | What it does |
|---|---|
| `--apply-script <out.ps1> <src> <dst> <dataDir> <from> <tag> <pid> [startArgs [startSeconds]]` | Writes the same `apply.ps1` a real update runs, with your paths: `src` the new version's folder, `dst` the program folder, `dataDir` the data folder (`update.log` and `update-backup` go there), `from` the old version (no v, such as `0.14.0`), `tag` the new one (with v, such as `v0.14.1`), `pid` the process to wait for, `startArgs` the arguments both the new and the old ExitLock are started with, `startSeconds` how long the new version has to finish starting (since 0.15.0; default 60) |
| `--update-result <update.log> <out>` | Writes to `out` what the next start would report about the update (it does not mark the log as seen); exit code 0 with a result, 1 without |

Both only write a file and exit: no window, and no clash with the tray if it is running.

In the test, `src` and `dst` are scratch folders whose `ExitLock.exe` is **a copy of `cmd.exe`**: `apply.ps1` starts it with `startArgs`, so `/c exit 0` is "started fine" and `/c exit 3` is "quit with code 3 right after starting". `cmd.exe` never writes `update-started.txt`, so here "started fine" is its exit with code 0.

> Do not copy the real `ExitLock.exe` into the test folders instead of `cmd.exe`: after a rollback `apply.ps1` starts the "old version" again, and with the wrong arguments it would run as a tray app from the scratch folder and point Start at login at that folder.

## Step 0: preparation (the tray may stay open)

Open **Windows PowerShell** (no administrator needed) and paste this block. Change the first line to your own path first:

```powershell
$exe  = 'D:\ExitLock\ExitLock.exe'
$root = Join-Path $env:TEMP 'ExitLock-rollback-test'
$ps51 = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$cmd  = Join-Path $env:SystemRoot 'System32\cmd.exe'
(Get-Item -LiteralPath $exe).VersionInfo.FileVersion
if ($root.StartsWith((Split-Path -Parent $exe), [StringComparison]::OrdinalIgnoreCase)) { throw 'root must not be inside the ExitLock folder' }
New-Item -ItemType Directory -Force -Path $root | Out-Null
# a process that has already exited: apply.ps1 waits for this pid (at most 30 s), it is gone at once
$gone = Start-Process -FilePath $cmd -ArgumentList '/c exit' -WindowStyle Hidden -PassThru
$gone.WaitForExit()
$deadPid = $gone.Id
```

The version shown should start with `0.14.0`.

Then paste these three functions (pasting only defines them; nothing runs yet):

```powershell
function Invoke-ExitLock([string]$arguments) {
    $p = Start-Process -FilePath $exe -ArgumentList $arguments -Wait -PassThru
    return $p.ExitCode
}

function New-UpdateCase([string]$name, [string]$startArgs, [string]$startSeconds) {
    $d = Join-Path $root $name
    $c = @{
        Dir  = $d
        Src  = (Join-Path $d 'new\ExitLock')
        Dst  = (Join-Path $d 'ExitLock')
        Data = (Join-Path $d 'AppData-ExitLock')
        Ps   = (Join-Path $d 'apply.ps1')
    }
    if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force }
    New-Item -ItemType Directory -Force -Path (Join-Path $c.Src 'scripts'), (Join-Path $c.Dst 'scripts'), (Join-Path $c.Dst 'data'), $c.Data | Out-Null
    Copy-Item -LiteralPath $cmd -Destination (Join-Path $c.Src 'ExitLock.exe')
    Copy-Item -LiteralPath $cmd -Destination (Join-Path $c.Dst 'ExitLock.exe')
    Set-Content -LiteralPath (Join-Path $c.Dst 'version.txt') -Value 'old version' -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $c.Src 'version.txt') -Value 'new' -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $c.Dst 'scripts\deploy.ps1') -Value '# old version' -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $c.Src 'scripts\deploy.ps1') -Value '# new' -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $c.Src 'only-in-new.txt') -Value 'added by the new version' -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $c.Dst 'data\mine.txt') -Value 'mine' -Encoding ASCII
    $a = '--apply-script "' + $c.Ps + '" "' + $c.Src + '" "' + $c.Dst + '" "' + $c.Data + '" 0.14.0 v0.14.1 ' + $deadPid + ' "' + $startArgs + '"'
    if ($startSeconds) { $a += ' ' + $startSeconds }
    $c.Gen = Invoke-ExitLock $a
    return $c
}

function Show-UpdateCase($c) {
    $log = Join-Path $c.Data 'update.log'
    $bak = Join-Path $c.Data 'update-backup\v0.14.0'
    $out = Join-Path $c.Dir 'result.txt'
    '== program folder: ' + $c.Dst
    '  version.txt        : ' + (Get-Content -LiteralPath (Join-Path $c.Dst 'version.txt'))
    '  scripts\deploy.ps1 : ' + (Get-Content -LiteralPath (Join-Path $c.Dst 'scripts\deploy.ps1'))
    '  only-in-new.txt    : ' + (Test-Path -LiteralPath (Join-Path $c.Dst 'only-in-new.txt'))
    '  data\mine.txt      : ' + (Get-Content -LiteralPath (Join-Path $c.Dst 'data\mine.txt'))
    '== backup: ' + $bak
    '  version.txt        : ' + $(if (Test-Path -LiteralPath (Join-Path $bak 'version.txt')) { Get-Content -LiteralPath (Join-Path $bak 'version.txt') } else { 'missing' })
    '  ExitLock.exe       : ' + (Test-Path -LiteralPath (Join-Path $bak 'ExitLock.exe'))
    '  data\              : ' + (Test-Path -LiteralPath (Join-Path $bak 'data'))
    '== update.log'
    if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log | ForEach-Object { '  ' + $_ } } else { '  (none)' }
    $rc = Invoke-ExitLock ('--update-result "' + $log + '" "' + $out + '"')
    '== --update-result (exit ' + $rc + ')'
    '  ' + $(if (Test-Path -LiteralPath $out) { (Get-Content -LiteralPath $out -Raw).Trim() } else { '(no output)' })
}
```

Each case's folders (`<case>` is `ok`, `crash` or `locked`):

```
%TEMP%\ExitLock-rollback-test\<case>\
├─ ExitLock\               ← stands for the installed program folder (dst): version.txt = old version, data\mine.txt = mine
├─ new\ExitLock\           ← stands for the downloaded, unpacked new version (src): version.txt = new, plus only-in-new.txt
├─ AppData-ExitLock\       ← stands for %APPDATA%\ExitLock (dataDir): update.log and update-backup\v0.14.0 go here
├─ apply.ps1               ← the update script your ExitLock 0.14.0 wrote
└─ result.txt              ← what --update-result wrote
```

## Step 1: quit the tray (keep protection on)

The first thing `apply.ps1` does is wait for `Local\ExitLockTray` to be let go, and **the pid does not skip that wait** (the pid is only waited for afterwards, 30 s at most). With the tray running, the script waits 3 minutes for nothing and gives up (see "If you forget to quit the tray" below), so quit the tray before running any `apply.ps1`:

1. Right-click ExitLock's shield icon in the tray → Quit ExitLock;
2. in "ExitLock · Quit ExitLock?", choose **Keep it on and quit** (not "Turn off and quit").

The built-in core runs as a system task and protection is the system's, so you stay online and protected while the tray is closed. Check that it is gone:

```powershell
try { ([Threading.Mutex]::OpenExisting('Local\ExitLockTray')).Dispose(); 'ExitLock is still running' } catch { 'ExitLock has exited' }
```

It should say `ExitLock has exited`. (Only running `apply.ps1` needs the tray closed; `ExitLock.exe --apply-script` and `--update-result` work with it open.)

The four cases below take about a minute together. Black console windows may flash: that is `cmd.exe` standing in for ExitLock.exe.

## Case 1: a good update

```powershell
$c1 = New-UpdateCase 'ok' '/c exit 0'
'generated: ' + $c1.Gen
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $c1.Ps
'apply.ps1 exit code: ' + $LASTEXITCODE
Show-UpdateCase $c1
```

Expected (times, your user folder and the number after robocopy will differ):

```
generated: 0
apply.ps1 exit code: 0
== program folder: C:\Users\you\AppData\Local\Temp\ExitLock-rollback-test\ok\ExitLock
  version.txt        : new
  scripts\deploy.ps1 : # new
  only-in-new.txt    : True
  data\mine.txt      : mine
== backup: C:\Users\you\AppData\Local\Temp\ExitLock-rollback-test\ok\AppData-ExitLock\update-backup\v0.14.0
  version.txt        : old version
  ExitLock.exe       : True
  data\              : False
== update.log
  2026-12-14 10:00:01 update 0.14.0 -> v0.14.1: waiting for ExitLock to exit
  2026-12-14 10:00:02 update 0.14.0 -> v0.14.1: backed up v0.14.0 to C:\Users\you\...\ok\AppData-ExitLock\update-backup\v0.14.0
  2026-12-14 10:00:02 update 0.14.0 -> v0.14.1: OK (robocopy 3)
== --update-result (exit 0)
  ok=True rolledBack=False to= from=0.14.0 target=v0.14.1 detail=robocopy 3 named=True
```

If `generated` is not 0: 64 means this ExitLock.exe has no `--apply-script` switch yet (older than 0.14.0), 2 means the pid was not a number.

The program folder has the new files; `data\mine.txt` is untouched; the backup holds the old files and no `data\`. Any N from 0 to 7 in `OK (robocopy N)` means the copy went through (usually 1 or 3; 3 = files copied, plus a `data\` in the target that the new version does not have).

## Case 2: the new version quits with an error right away (exit code 3)

```powershell
$c2 = New-UpdateCase 'crash' '/c exit 3'
'generated: ' + $c2.Gen
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $c2.Ps
'apply.ps1 exit code: ' + $LASTEXITCODE
Show-UpdateCase $c2
```

Expected:

```
generated: 0
apply.ps1 exit code: 1
== program folder: ...\crash\ExitLock
  version.txt        : old version
  scripts\deploy.ps1 : # old version
  only-in-new.txt    : True
  data\mine.txt      : mine
== backup: ...\crash\AppData-ExitLock\update-backup\v0.14.0
  version.txt        : old version
  ExitLock.exe       : True
  data\              : False
== update.log
  ... update 0.14.0 -> v0.14.1: waiting for ExitLock to exit
  ... update 0.14.0 -> v0.14.1: backed up v0.14.0 to ...\crash\AppData-ExitLock\update-backup\v0.14.0
  ... update 0.14.0 -> v0.14.1: OK (robocopy 3)
  ... update 0.14.0 -> v0.14.1: ROLLED BACK to v0.14.0 (exited with code 3 within 60 s)
== --update-result (exit 0)
  ok=False rolledBack=True to=v0.14.0 from=0.14.0 target=v0.14.1 detail=exited with code 3 within 60 s named=True
```

(With a script written by a 0.14.x ExitLock.exe, both say `within 20 s`.)

The copy itself worked (the `OK` line), but the new version exited with code 3 before it had finished starting, so the backup was copied back (`version.txt` and `deploy.ps1` are the old ones again) and the last line is `ROLLED BACK to v0.14.0 (...)`. `only-in-new.txt` is still there, as expected: the rollback copies the old files back and does not delete what the new version added.

For real, the next start of 0.14.0 would show the balloon:

- Title: **The update did not succeed; restored v0.14.0**
- Text: The new version quit right after it started (exit code 3). v0.14.0 was put back; nodes and settings are kept. Click to open the release page to read more or download the new version yourself.

(The Chinese UI shows 「更新未成功，已还原到 v0.14.0」 / 「新版本启动后很快退出（退出代码 3）。已还原到 v0.14.0，节点和设置均已保留。点击打开发布页，可查看说明或手动下载新版本。」)

## Case 3: the copy fails (a file is held open)

This opens `version.txt` in this window with read-only sharing: the backup can read it, the new version cannot replace it. Paste the whole block at once; `finally` lets go of the file at the end.

```powershell
$c3 = New-UpdateCase 'locked' '/c exit 0'
'generated: ' + $c3.Gen
$lock = [IO.File]::Open((Join-Path $c3.Dst 'version.txt'), 'Open', 'Read', 'Read')
try { & $ps51 -NoProfile -ExecutionPolicy Bypass -File $c3.Ps; 'apply.ps1 exit code: ' + $LASTEXITCODE } finally { $lock.Dispose() }
Show-UpdateCase $c3
```

robocopy tries 10 more times, 1 second apart, so this sits silent for about 10–15 seconds. Expected:

```
generated: 0
apply.ps1 exit code: 1
== program folder: ...\locked\ExitLock
  version.txt        : old version
  scripts\deploy.ps1 : # old version
  only-in-new.txt    : True
  data\mine.txt      : mine
== backup: ...\locked\AppData-ExitLock\update-backup\v0.14.0
  version.txt        : old version
  ExitLock.exe       : True
  data\              : False
== update.log
  ... update 0.14.0 -> v0.14.1: waiting for ExitLock to exit
  ... update 0.14.0 -> v0.14.1: backed up v0.14.0 to ...\locked\AppData-ExitLock\update-backup\v0.14.0
  ... update 0.14.0 -> v0.14.1: ROLLED BACK to v0.14.0 (robocopy 11)
== --update-result (exit 0)
  ok=False rolledBack=True to=v0.14.0 from=0.14.0 target=v0.14.1 detail=robocopy 11 named=True
```

There is no `OK` line and the new version was never started; a robocopy number of 8 or more means some files were not copied (usually 9 or 11). `deploy.ps1`, which had been copied, is the old one again. The balloon for real:

- Title: **The update did not succeed; restored v0.14.0**
- Text: Some files could not be copied (robocopy 11); another program may have had them open. v0.14.0 was put back; nodes and settings are kept. Click to open the release page to read more or download the new version yourself.

## Case 4: the new version stops while starting (since 0.15.0)

This stands in for a new version that neither finishes starting nor exits (stopped on an error dialog, say): `cmd.exe` waits 30 seconds, and the start limit here is 10 seconds (the third argument; a real update allows 60). The script must be written by ExitLock.exe 0.15.0 or later.

```powershell
$c4 = New-UpdateCase 'hang' '/c ping -n 30 127.0.0.1 >nul' 10
'generated: ' + $c4.Gen
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $c4.Ps
'apply.ps1 exit code: ' + $LASTEXITCODE
Show-UpdateCase $c4
```

After about 10 seconds, expect the same as case 2, except that the reason in `update.log` and `--update-result` is `did not finish starting within 10 s`: the new version's process was ended and the backup copied back. (The "old version" started after the rollback is the same 30-second `cmd.exe`, and ends by itself.) The balloon for real:

- Title: **The update did not succeed; restored v0.14.0**
- Text: The new version did not finish starting (it may have stopped on an error) and was ended. v0.14.0 was put back; nodes and settings are kept. Click to open the release page to read more or download the new version yourself.

## Step 2: open ExitLock again and clean up

```powershell
Start-Process -FilePath $exe
```

(or double-click `D:\ExitLock\ExitLock.exe` / the desktop shortcut). The test only wrote to scratch folders, so **no** update balloon appears. Check on the overview that protection is still on.

Delete the test folders:

```powershell
Remove-Item -LiteralPath $root -Recurse -Force
```

Optionally, check the real install was left alone:

```powershell
Test-Path -LiteralPath (Join-Path $env:APPDATA 'ExitLock\update-backup')
if (Test-Path -LiteralPath (Join-Path $env:APPDATA 'ExitLock\update.log')) { Get-Content -LiteralPath (Join-Path $env:APPDATA 'ExitLock\update.log') -Tail 5 }
```

`update-backup` is normally `False` (only update scripts written by 0.14.0 or later make one); if it is `True`, an earlier in-app update left it and its date is not today. The last lines of `update.log` should not have today's `0.14.0 -> v0.14.1`.

## If you forget to quit the tray

`apply.ps1` waits quietly for 3 minutes (Ctrl+C stops it), then:

```
... update 0.14.0 -> v0.14.1: waiting for ExitLock to exit
... update 0.14.0 -> v0.14.1: FAILED (ExitLock did not exit within 3 minutes; nothing was copied)
```

Exit code 1; the program folder is unchanged and there is no backup (it is made after the wait). `--update-result` gives `ok=False rolledBack=False to= from=0.14.0 target=v0.14.1 detail=ExitLock did not exit within 3 minutes; nothing was copied named=True`. In a real update the balloon would be "The update did not finish; still v0.14.0" / "ExitLock did not exit within 3 minutes, so nothing was copied. Click to open the release page, download the new version and unpack it over this one." Quit the tray and run the case again.

## The real update to 0.14.1

Once 0.14.1 is published:

1. right-click the tray icon → "Update to v0.14.1…", or "Update to v0.14.1" in the main window's sidebar, or Settings → About → Check for updates;
2. in "ExitLock · Update to v0.14.1?" choose Download and update, and wait for the "Downloading ExitLock v0.14.1" window;
3. the tray icon goes away for a few seconds and comes back.

**Success**: a balloon "Updated to v0.14.1" / "ExitLock started again; nodes and settings are kept." (about 8 seconds). Settings → About shows 0.14.1, and the Records page has "ExitLock updated to 0.14.1" for the day. The end of `%APPDATA%\ExitLock\update.log`:

```
... update 0.14.0 -> v0.14.1: waiting for ExitLock to exit
... update 0.14.0 -> v0.14.1: backed up v0.14.0 to C:\Users\you\AppData\Roaming\ExitLock\update-backup\v0.14.0
... update 0.14.0 -> v0.14.1: OK (robocopy 1)
... result seen by 0.14.1
```

(Any robocopy number from 0 to 7 means the copy went through.)

**Rolled back**: a balloon titled "The update did not succeed; restored v0.14.0" (warning icon, about 15 seconds; clicking it opens the release page). The text depends on why:

| Last result line in update.log | Balloon text starts with |
|---|---|
| `ROLLED BACK to v0.14.0 (exited with code N within 60 s)` (0.14.x's script: `within 20 s`) | The new version quit right after it started (exit code N). |
| `ROLLED BACK to v0.14.0 (did not finish starting within 60 s)` (since 0.15.0) | The new version did not finish starting (it may have stopped on an error) and was ended. |
| `ROLLED BACK to v0.14.0 (robocopy N)` | Some files could not be copied (robocopy N); another program may have had them open. |
| `ROLLED BACK to v0.14.0 (could not start: ...)` | The new version could not be started. |

followed by "v0.14.0 was put back; nodes and settings are kept. Click to open the release page to read more or download the new version yourself." The line after it is `result seen by 0.14.0`. If the new version reported success first and then did not finish starting (within 60 seconds; with 0.14.x's script, quit with an error within 20 seconds), you see "Updated to" and then "The update did not succeed"; the second one counts.

**Not finished** (nothing was copied): the title is "The update did not finish; still v0.14.0", for instance `FAILED (backup robocopy N; nothing was copied)` → "The current version could not be backed up, so nothing was copied."

If no balloon showed (Do Not Disturb / Focus Assist, for instance), `update.log` has the answer:

```powershell
Get-Content -LiteralPath (Join-Path $env:APPDATA 'ExitLock\update.log') -Tail 6
```

If `%APPDATA%\ExitLock` cannot be written to, ExitLock uses the `data\` folder in the program folder instead; the log and the backup are then under `D:\ExitLock\data\`.

**The new version goes wrong later** (once it has finished starting and written `update-started.txt`, or with 0.14.x's script after 20 seconds, the automatic rollback no longer applies): the backup is still in `%APPDATA%\ExitLock\update-backup\v0.14.0`, and you can put it back by hand. Quit the tray as in step 1 (keep protection on), then:

```powershell
robocopy (Join-Path $env:APPDATA 'ExitLock\update-backup\v0.14.0') 'D:\ExitLock' /E
Start-Process -FilePath 'D:\ExitLock\ExitLock.exe'
```

This is what the automatic rollback does: only the program folder is put back; nodes and settings are not affected. Only the latest backup is kept; the next update replaces it.
