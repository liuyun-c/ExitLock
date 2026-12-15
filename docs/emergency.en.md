# Network emergency guide

For ExitLock 0.5 and later (the WFP kill switch). Take a photo of this page with your phone after setting up.

## First, why is the network down?

The kill switch exists so that when the proxy fails, the whole PC goes offline and no program can get around the proxy with your real IP. So "no network with ExitLock on" usually means the proxy itself has a problem (the proxy core, the jump node or the residential proxy), and protection is doing its job.

The proxy core is ExitLock's **built-in core**, run by the scheduled task ExitLockCore; quitting ExitLock does not affect it.

Work through the steps below in order; stop as soon as one fixes it. Restarting the PC does **not** lift the kill switch: the filters are in effect from boot, on purpose.

## 1. Get the proxy core back, and wait a minute

Wait about a minute. The watchdog checks every minute and starts the core again when it stopped or does not answer. Or restart it now: Help → Restart the core in ExitLock's sidebar (or Restart the core under Settings → Proxy core), and choose Yes when Windows asks for administrator approval (UAC).

On a PC set up with Clash Verge or another client by 0.15.0 or earlier that has not moved to the built-in core yet: open that client (Clash Verge or the like), make sure its TUN mode is on, and wait a minute.

Once the core and its virtual adapter (TUN) are back, so is the network. You can also test speed in ExitLock's Nodes window and switch to another jump or residential exit.

## 2. Turn protection off in ExitLock

Switch Protection off on the Overview page, or use Help → Turn protection off… in the sidebar, and choose Yes when Windows asks for administrator approval (UAC).

While it is off, programs use your real IP whenever the proxy drops. Switch it back on once the problem is solved.

To get online for a short while only, use Pause… on the Overview page instead: protection comes back by itself when the time is up.

## 3. ExitLock will not open: the Desktop shortcut

Double-click "ExitLock 恢复网络" on the Desktop and choose Yes in UAC. It runs `C:\Program Files\ExitLock\off.ps1` as administrator and does not need the tray program.

If the shortcut is gone, open Terminal or Windows PowerShell as administrator and run the same script:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\off.ps1"
```

## 4. The script will not run: the program's own emergency switch

If security software blocks PowerShell, or `off.ps1` fails, run this from ExitLock's program folder (it asks for administrator rights itself):

```
D:\ExitLock\ExitLock.exe --wfp-remove
```

Replace `D:\ExitLock` with the folder you keep ExitLock in. It stops and deletes the watchdog tasks, then removes all the filters.

## 5. The program files are gone too: remove it by hand

Open Windows PowerShell as administrator and run these lines one at a time:

```powershell
# Make the watchdog tasks stand down, then end and delete them
New-Item -ItemType File -Path 'C:\Program Files\ExitLock\off.flag' -Force | Out-Null
schtasks /end /tn ExitLock; schtasks /delete /tn ExitLock /f
schtasks /end /tn ExitLockRepair; schtasks /delete /tn ExitLockRepair /f

# Remove the filters with the wfp.cs left at install time (prints how many were removed)
Add-Type -Path 'C:\Program Files\ExitLock\wfp.cs'
[ExitLockWfp.Guard]::Remove()
```

## 6. Go all the way back to before the install

Settings → Restore… in the main window, or in an administrator PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\restore.ps1"
```

It removes the filters, the watchdog tasks and the built-in core's task, and puts back the browsers' QUIC and location settings; with Clash Verge installed, its start at login and its service come back too. The browser settings come from the first backup recorded in `C:\Program Files\ExitLock\backup-path.txt`; you can also name the backup folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\restore.ps1" -BackupRoot "$env:USERPROFILE\exitlock-backup\deploy-<time>"
```

## 7. Still no network

- Use a phone hotspot to look things up.
- Once you are back online, export diagnostics from ExitLock's Help page and attach them to a [GitHub issue](https://github.com/liuyun-c/ExitLock/issues). Diagnostics hold no node settings: passwords, node addresses and usernames are replaced, and public IPs keep only their first two parts.

## Appendix: PCs upgraded from 0.4 or earlier

Version 0.4 and earlier built the kill switch from the Windows firewall (outbound blocked by default in all three profiles, plus the rule group `ExitLock`). Steps 2, 3 and 6 undo those settings too. If only the firewall is still blocking, run these in an administrator PowerShell **in this order** (allow first, then delete the rules; the other way round cuts the network completely):

```powershell
Set-NetFirewallProfile -Profile Domain,Private,Public -DefaultOutboundAction Allow
Remove-NetFirewallRule -Group ExitLock -ErrorAction SilentlyContinue
```
