# Frequently asked questions

**English** | [中文](FAQ.md)

- [I cannot get online with ExitLock on](#i-cannot-get-online-with-exitlock-on)
- [ToDesk, Steam or a game does not work](#todesk-steam-or-a-game-does-not-work)
- [Are domestic sites slower?](#are-domestic-sites-slower)
- [Do I need a residential IP?](#do-i-need-a-residential-ip)
- [Can it still work with Clash Verge or Mihomo Party?](#can-it-still-work-with-clash-verge-or-mihomo-party)
- [The exit IP changed and Claude stopped working](#the-exit-ip-changed-and-claude-stopped-working)
- [SmartScreen or my antivirus warns about it](#smartscreen-or-my-antivirus-warns-about-it)
- [Does ExitLock collect my data?](#does-exitlock-collect-my-data)
- [How do I uninstall it?](#how-do-i-uninstall-it)
- [I used ClashGuard before](#i-used-clashguard-before)
- [How do I report a problem?](#how-do-i-report-a-problem)

## I cannot get online with ExitLock on

Usually the proxy itself has a problem: a node is down, the residential plan ran out, or the core is not running. The kill switch is then doing its job: it would rather take you offline than let programs use your real IP. Try these in order:

1. Read the advice on the main window's Overview. It says which part has the problem (the TUN adapter, a jump, the residential, ...).
2. Wait about a minute (the watchdog restarts the core), or click Restart the core on the Help page.
3. Switch Protection off on the main window, or pause it for 5 minutes to 2 hours (it comes back by itself).
4. If the tray program will not open, double-click "ExitLock 恢复网络" (restore network) on the Desktop and choose Yes when Windows asks.
5. If none of that works, follow the manual steps in the [emergency guide](emergency.en.md).

## ToDesk, Steam or a game does not work

There are two possible causes:

- **The program needs to connect directly.** The kill switch blocks every connection that goes around the proxy. Add its `.exe` in the Direct programs card on the Overview: it then goes around the proxy with the real IP, and everything else stays protected. If the program connects through a separate updater or service, add those processes as well.
- **The program needs overseas UDP.** A residential SOCKS5 carries TCP only, so overseas UDP is refused, and overseas games and voice or video calls do not work. This is by design, not a fault. Domestic UDP is unaffected (except UDP to the usual STUN ports, refused to everything but ExitLock's own check), and browsers fall back to TCP by themselves.

## Are domestic sites slower?

No. Domestic sites connect directly over your own broadband and see your local IP. Only overseas traffic goes through the proxy exit.

## Do I need a residential IP?

No. Setup offers three connection modes:

- **Chain** (recommended): PC → jump → residential SOCKS5 → site. Sites see the residential IP.
- **Jump only**: PC → jump → site. Sites see the jump's IP, usually a datacenter one.
- **Residential only**: PC → residential SOCKS5 → site. This is the simplest, but SOCKS5 is not encrypted.

With the built-in core the wizard picks the mode from what you paste: a jump and a residential make Chain, a jump alone Jump only, a residential alone Residential only; Change the mode… picks it by hand.

Without a residential proxy yet, set up with Jump only. Add a residential under Nodes later to switch to Chain without setting up again. The kill switch, DNS and routing rules are the same in all three modes.

## Can it still work with Clash Verge or Mihomo Party?

Not from 0.16.0 on: ExitLock uses only its own built-in core (Mihomo) and needs no other proxy software. Two proxy programs with their virtual adapters on fight over the traffic, so quit v2rayN, Mihomo Party and other proxy software before setting up. Clash Verge may stay installed: installing the built-in core quits it and turns off its start at login; if you open it again later, the watchdog stops its core and the overview tells you.

On a PC set up with Clash Verge or another client by 0.15.0 or earlier, the overview says "Move to the built-in core" after the update: click Move to the built-in core. With Clash Verge its nodes carry over and it takes one administrator prompt; with another client the setup wizard opens, where you paste the node links or the subscription address again. Until then the kill switch keeps working and the IP does not leak. See [Upgrading from 0.15 or earlier](../README.en.md#upgrading-from-015-or-earlier) in the README.

## The exit IP changed and Claude stopped working

This is the pause for AI services after an exit IP change. When the overseas exit becomes an IP you have not confirmed (the residential provider changed it, or you switched residentials), ExitLock refuses only Claude, ChatGPT and Gemini; other sites work as usual. Check the new IP's type and scores on the Overview, then click Use this IP. A confirmed IP never pauses them again. Settings can turn this off, for all three services or one at a time.

## SmartScreen or my antivirus warns about it

The exe is not code-signed yet, because that takes a paid certificate. It also runs scripts as administrator and changes network filters, which makes SmartScreen and security software wary. To make sure you have the real thing:

- Download only from this repository's [Releases](https://github.com/liuyun-c/ExitLock/releases). GitHub Actions builds each release from the source of its version.
- The in-app updater checks the publisher's signature (each release has a `.sig` file) and does not install a release whose signature does not match.
- All the source is public, and you can build it yourself (see Building from source in the README).

When SmartScreen warns, choose More info → Run anyway. If security software blocks the administrator prompt or the scripts, add ExitLock's program folder to its trusted list.

## Does ExitLock collect my data?

No. ExitLock has no analytics or telemetry, and no server of its own. To check the exit IP, DNS and WebRTC, it contacts some third-party services: Cloudflare, ipip.net, STUN servers, and GitHub for updates. Those requests all go through the proxy, so the services see only your exit IP. Checks and privacy in the README has the full list. Logs and records stay on your PC.

## How do I uninstall it?

1. On the main window, choose Settings → Restore the pre-install state. This removes the kill switch's filters and scheduled tasks, stops and removes the built-in core, and puts back the settings that setup changed (with Clash Verge installed, its start at login and its service too).
2. Once the restore passes, ExitLock turns off its own start at login, deletes the "ExitLock 恢复网络" desktop shortcut and asks whether to uninstall. Choose Uninstall and quit and Yes when Windows asks for approval (UAC): after ExitLock quits, it deletes `C:\ProgramData\ExitLock` (the built-in core's node profile with its credentials), `C:\Program Files\ExitLock` (the remaining logs), `%APPDATA%\ExitLock` (logs and records), and the program folder when its name starts with ExitLock and it holds only the program's files. The backup from before the install, `%USERPROFILE%\exitlock-backup`, stays. If you choose Keep, or the program folder holds other files, quit ExitLock and delete those folders by hand.

If the tray program will not open, run this in an administrator PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\restore.ps1"
```

## I used ClashGuard before

ExitLock was called ClashGuard before 0.13. Download the new version and run it: it offers to take over the old install. Nodes, direct programs, settings and records stay, and nothing needs setting up again. See [Upgrading from ClashGuard](../README.en.md#upgrading-from-clashguard) in the README.

## How do I report a problem?

On [GitHub Issues](https://github.com/liuyun-c/ExitLock/issues/new/choose), choose Bug report, fill in the template, and attach the diagnostics (main window: Help → Export diagnostics).

The diagnostics hold no node configuration: passwords, node addresses and user names are replaced, and public IPs keep only their first two parts. You can unzip them and check before you upload. Do not paste node links, subscription URLs or residential accounts into an issue.
