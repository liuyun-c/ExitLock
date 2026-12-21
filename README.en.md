<p align="center">
  <img src="docs/images/banner.en.png" alt="ExitLock: the Windows proxy client that never leaks your IP" width="100%">
</p>

<p align="center">
  <a href="https://github.com/liuyun-c/ExitLock/releases/latest"><img src="https://img.shields.io/github/v/release/liuyun-c/ExitLock" alt="Release"></a>
  <a href="https://github.com/liuyun-c/ExitLock/actions/workflows/build.yml"><img src="https://github.com/liuyun-c/ExitLock/actions/workflows/build.yml/badge.svg?branch=main" alt="CI"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="License: MIT"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6" alt="Platform: Windows 10 | 11">
</p>

<p align="center">
  <b>A Windows proxy client with its own Mihomo core. The moment the proxy fails, the whole PC goes offline; your overseas exit stays locked to the IP you chose; and every protection can be tested to show it holds.</b>
</p>

<p align="center">
  <a href="https://github.com/liuyun-c/ExitLock/releases/latest"><b>Download</b></a> ·
  <a href="#get-started-in-three-steps">Get started</a> ·
  <a href="docs/FAQ.en.md">FAQ</a> ·
  <a href="README.md">中文</a>
</p>

## Why ExitLock

Your proxy is on and so is TUN mode. Is everything going through the proxy? Not always. At these moments a regular proxy client lets programs connect with your real IP, and nothing tells you:

- **The seconds a node drops or the core crashes**: the virtual adapter is gone and Windows quietly falls back to the physical one.
- **After boot, before the proxy starts**: background programs are already online in that gap.
- **WebRTC and QUIC in the browser**: they use UDP, which a residential SOCKS5 cannot carry, so the core sends them out directly.
- **Programs bound to the physical adapter, and a browser's own secure DNS**: one goes around the virtual adapter, the other around the DNS the proxy took over.

For IP-sensitive services such as Claude, ChatGPT and Gemini, a single appearance of your real IP can be enough to put the account under review.

ExitLock follows one rule: **better offline than leaking.** And every protection can be tested on the spot.

## Highlights

- 🔒 **Proxy down, PC offline**<br>
  The kill switch sits in the highest-weight sublayer of the Windows Filtering Platform (WFP) and is in force from the first moment after boot; neither programs bound to the physical adapter nor firewall Allow rules get around it.
- 🏠 **One clean exit IP**<br>
  Chain a jump node to a residential SOCKS5, and overseas sites and AI services always see the same residential IP, while domestic sites connect directly. When the exit IP changes, Claude, ChatGPT and Gemini wait until you confirm the new one.
- 🕳️ **Every side door closed**<br>
  DNS (fake-ip plus domain sniffing), WebRTC, QUIC, IPv6, the browsers' own secure DNS, location and time zone: each one handled, and tested on a schedule.
- ✅ **Proof, not promises**<br>
  9 regular and 3 disruptive acceptance tests (they really stop the core and cut the exit to see whether anything leaks), and a 30-day protection record, one day at a time.
- ⚡ **Paste a link and go**<br>
  The Mihomo core is built in: no other proxy software, no config files. Paste node links or a subscription address, approve one administrator prompt, and it is set up in 3-5 minutes.
- 🩺 **Heals itself**<br>
  SYSTEM tasks check every minute: a stopped core is started again, missing filters are put back, and a core switched to direct or global mode is set back within 10 seconds.

Share links for **Hysteria2, VLESS + REALITY, Trojan, Shadowsocks, VMess, TUIC v5 and AnyTLS**, plus Clash and Base64 subscriptions. The UI is in English or Chinese: it follows the Windows display language, and Settings → Language changes it.

## Compared with a regular proxy client

A regular proxy client aims to get you connected. ExitLock aims to never leak, keep one fixed exit, and prove it.

| Case | A regular proxy client (default settings) | ExitLock |
|---|---|---|
| The node, the core or the TUN adapter fails | ❌ Falls back to the physical adapter; programs use the real IP | ✅ The whole PC goes offline until the proxy is back |
| After boot, before the proxy starts | ❌ The real IP is used meanwhile | ✅ The filters are in place from boot; there is no gap |
| A program binds to the physical adapter, or has a firewall Allow rule | ❌ It can get around the TUN | ✅ Blocked in the highest-weight WFP sublayer, which firewall rules cannot override |
| DNS (including a browser's own secure DNS) | ⚠️ Depends on the setup; a browser's DoH often goes around | ✅ fake-ip and domain sniffing, the browsers' own secure DNS turned off, DNS outside the TUN blocked, tested every 30 minutes |
| WebRTC, QUIC and other UDP | ❌ UDP the proxy cannot carry often goes direct | ✅ Overseas UDP refused, browser policies send UDP only through the proxy, tested with STUN every 5 minutes |
| IPv6 | ⚠️ May go out directly | ✅ Turned off and blocked |
| The core is switched to direct or global mode | ❌ Routing is gone; in direct mode everything uses the real IP | ✅ Checked every 10 seconds; set back to rule mode at once, with a notification |
| The exit IP changes | ❌ You do not know | ✅ A notification; Claude, ChatGPT and Gemini pause until you confirm the new IP |
| Proof that nothing leaks | ❌ None | ✅ Built-in acceptance tests (9 regular, 3 disruptive) and a 30-day protection record |

## Screenshots

<table>
  <tr>
    <td width="50%" align="center"><img src="docs/images/ui-main.en.png" alt="Overview"><br><sub>Overview: the exit route, IP scores and every leak guard at a glance</sub></td>
    <td width="50%" align="center"><img src="docs/images/ui-nodes.en.png" alt="Nodes"><br><sub>Nodes: jumps, residentials, subscriptions, latency tests, connection mode</sub></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="docs/images/ui-accept.en.png" alt="Acceptance tests"><br><sub>Acceptance: test every protection in one click</sub></td>
    <td width="50%" align="center"><img src="docs/images/ui-wizard.en.png" alt="Setup wizard"><br><sub>Setup wizard: paste your links, approve one prompt</sub></td>
  </tr>
</table>

## Get started in three steps

> Bring your own nodes: ExitLock provides no nodes, subscriptions or residential proxies.

1. **Download** `ExitLock-v*.zip` from [Releases](https://github.com/liuyun-c/ExitLock/releases/latest) and extract it to a fixed place such as `D:\ExitLock` (a folder whose name starts with ExitLock, not on the Desktop).
2. **Paste**: double-click `ExitLock.exe` and paste your nodes' share links or a subscription address into the setup wizard, plus a residential SOCKS5 if you have one (the connection mode follows from what you paste).
3. **Turn it on**: click Install and protect and approve the administrator prompt. About 3-5 minutes later the tray shield turns green: you are protected.

If you cannot get online, double-click "ExitLock 恢复网络" (restore network) on the Desktop to turn protection off at any time; see [Emergency and rollback](#emergency-and-rollback). The full steps are under [Installation](#installation).

## Who it is for, and who it is not for

**For:**

- People who need one fixed, clean overseas exit (a residential IP, say) for IP-sensitive services such as Claude, ChatGPT or Gemini, and do not want the real IP or a datacenter IP mixed in.
- People who care about the moment the proxy drops: better offline than leaking.
- People who want evidence: every protection has a test to run, and each day's protection, outages and leaks are on record.

**Not for:**

- Overseas UDP: overseas games, voice and video calls (a residential SOCKS5 carries TCP only, so overseas UDP is refused; domestic UDP is unaffected apart from the usual STUN ports, refused to everything but ExitLock's own check).
- macOS, Linux or phones: Windows 10 22H2 and later and Windows 11 only.
- PCs that must never go offline: when the proxy has a problem, ExitLock takes the whole PC offline (single programs can be set to go direct, and protection can be paused).
- PCs without administrator rights (such as company-managed PCs).
- Anyone who just wants a faster or simpler proxy client: a regular client suits that better.

## Common concerns

**Does it slow down domestic sites?** No. Domestic sites connect directly; only overseas traffic goes through the proxy.

**No residential IP?** Deploy with jump nodes only (sites then see the node's IP). Add a residential in Nodes later and it becomes a chain, with no redeployment.

**What if I am offline?** Being offline means the protection is working: the network comes back with the proxy, and when the core has stopped the watchdog starts it again within about a minute. If you need the network right now, turn the kill switch off in the main window or double-click "ExitLock 恢复网络" on the Desktop.

**Is it safe?** The code is open source (MIT). ExitLock has no server of its own and collects or sends no usage data; logs stay on your PC. In-app updates install only releases with a valid publisher signature, and every push is tested on a throwaway Windows VM with the network really cut.

**Coming from Clash Verge?** From 0.16.0 on ExitLock uses only its built-in core, and the nodes in Clash Verge carry over in one click: see [Upgrading from 0.15 or earlier](#upgrading-from-015-or-earlier). ExitLock was called ClashGuard up to 0.12.1: see [Upgrading from ClashGuard](#upgrading-from-clashguard).

---

## Reference

[Features](#features) · [How it works](#how-it-works) · [Requirements](#requirements) · [Connection modes](#connection-modes) · [Built-in core](#built-in-core) · [Installation](#installation) · [Daily use](#daily-use) · [Checks and privacy](#checks-and-privacy) · [Acceptance tests](#acceptance-tests) · [Emergency and rollback](#emergency-and-rollback) · [What deployment changes](#what-deployment-changes) · [Upgrading from 0.15 or earlier](#upgrading-from-015-or-earlier) · [Upgrading from ClashGuard](#upgrading-from-clashguard) · [Building from source](#building-from-source) · [Documentation](#documentation) · [Known limitations](#known-limitations) · [Feedback and contributing](#feedback-and-contributing) · [Disclaimer](#disclaimer)

## Features

Click a group to see everything in it.

<details>
<summary><b>Kill switch</b>: the highest-weight WFP sublayer, on from boot, self-healing, direct programs, pause, blocked connections</summary>

- Built on the Windows Filtering Platform (WFP). The filters live in ExitLock's own sublayer at the highest weight and are evaluated before Windows Firewall: no firewall Allow rule from another program can get around them, and turning Windows Firewall off does not affect them.
- Only the virtual adapter (TUN), the proxy core, loopback, the local network and DHCP are permitted; every other outbound connection is blocked, including DNS queries outside the TUN.
- The filters are persistent and have boot-time copies: they are enforced from the first moment of startup, with no window after boot.
- Two scheduled tasks running as SYSTEM verify the filters every minute and restore any that are missing.
- Programs that must connect directly, such as ToDesk or Steam, can be set as "direct programs": they are permitted by path and connect around the proxy with the real IP, while everything else stays protected.
- Turning it on or off is atomic, and no Windows Firewall setting is changed.
- Protection can be paused for 5 minutes to 2 hours. The SYSTEM tasks turn it back on when the time is up, even if the tray app has quit or the PC has restarted; Resume now ends the pause early.
- Blocked connections: every minute the watchdog sums up the connections the kill switch stopped (program, count, address), and the Records page lists the last 30 days per program, which shows the programs that try to go around the proxy.

</details>

<details>
<summary><b>Leak protection</b>: DNS, domain sniffing, WebRTC / QUIC, IPv6, location</summary>

- DNS: the system resolver is taken over by the core (fake-ip) and names are resolved on the exit's side of the proxy; the nodes' own names are resolved over encrypted DNS (DoH) too; the tray runs an end-to-end DNS leak test every 30 minutes.
- Domain sniffing: for connections that get around fake-ip (a browser's own secure DNS, programs with hard-coded addresses) the core reads the name from the TLS / HTTP / QUIC handshake and matches the rules with it, so the Claude, ChatGPT and Gemini rules and exit guard, saving and domestic direct apply to them as well; deployment also turns off the own secure DNS of Chrome, Edge and Firefox. An older profile gets the sniffer settings when it is saved once in Nodes.
- WebRTC / QUIC: overseas UDP is refused (browsers fall back to TCP); Chrome, Edge and Brave get a policy to send UDP only through the proxy, and QUIC off (`QuicAllowed=0`: otherwise they try QUIC first and use TCP only after it fails, so pages open noticeably slower), and Firefox is set to use relay servers only; the tray tests this against STUN servers every 5 minutes. The overview shows the browsers' settings (one line when all are in place, with each browser's own line in that row's tooltip), and offers "Fix browser settings" when one is missing, which redoes only that step (Windows asks for administrator approval; protection stays on). Other browsers (360, QQ Browser, Sogou, Vivaldi, Opera) take no such setting from ExitLock: when one is installed, the WebRTC row warns that pages may see the real IP in it, and suggests Chrome, Edge or Firefox.
- IPv6: IPv6 is off in the core, and the kill switch blocks outbound IPv6 as well.
- Location: a site given the location permission can read the real position Windows finds from the Wi-Fi nearby, which the proxy does not hide; the overview checks Windows location services and the location settings of Chrome, Edge and Firefox, and offers "Turn off location" when any is on.

</details>

<details>
<summary><b>Exit monitoring</b>: the IP each site sees, IP scores, IP change alerts, pausing the AI services, exit quality, connections</summary>

- Shows the IP that overseas sites, Claude, ChatGPT and domestic sites each see, and the nodes a Gemini connection passes, with a route map of "this PC → TUN → proxy exit → overseas sites".
- Collects the IPSuper safety score, the IPPure purity score and ip.net.coffee's Claude trust score, and tells residential from data-center and native from announced IPs.
- Alerts when the overseas exit IP changes; the Records page keeps the last 30 days and shows, one day at a time, when the machine was protected, offline or leaking, and what happened that day.
- Exit quality: while protection is on, an overseas site is opened through the jump and the residential once a minute; the Records page shows each day's median latency and failed checks over the last 30 days.
- The Connections page lists the core's open connections per program, with the rule each matched and the nodes it passes, and flags a Claude, ChatGPT or Gemini connection that does not pass the residential exit. Check an address opens one connection to an address through the proxy port and shows where it really goes.
- Pause the AI services when the exit IP changes: when the overseas exit shows an IP not confirmed before (the residential provider changed it, or you switched residentials), only the connections of Claude, ChatGPT and Gemini are refused and other sites carry on; check the IP's type and scores, then click Use this IP on the overview. A confirmed IP is not paused again. Settings can switch this off, or leave out any one service. For Gemini only its own addresses wait; Google search, the account sign-in and other Google services carry on.
- Time zone: pages can read Windows' time zone through the browser. Taipei time is the same clock as Beijing (UTC+8) but reads as Asia/Taipei, so it counts as fine; with Beijing time (Asia/Shanghai) the overview offers Use Taipei time, and the clock stays the same. A zone matching the exit's place counts as fine too. Windows' Set time zone automatically may put Beijing time back, so while it is on the row warns and one click turns it off (Set time automatically stays on); Restore the pre-install state puts the old time zone settings back.
- Residential traffic: while ExitLock runs it counts the traffic through the residential exits (an estimate); Records shows each day's use.

</details>

<details>
<summary><b>Node management</b>: share links and subscriptions, several residentials, latency tests, automatic jump switching, save traffic</summary>

- Add jump nodes by pasting share links (Hysteria2, VLESS + REALITY, Trojan, Shadowsocks, VMess, TUIC v5, AnyTLS); change the residential exit by pasting `host:port:user:password`.
- Subscription import: paste a subscription address (`https://`) where jumps are added, in the deploy wizard or in Nodes; ExitLock downloads it once (a Clash profile or a Base64 list of share links) and you tick the nodes to add. ExitLock remembers the address and the nodes picked: once a day the tray downloads the subscription through the proxy (Settings can switch this off) and tells you when a picked jump changed there (a new password or port, say) or was removed; Nodes checks it as well when it opens, lists the changes, and writes them only on Save and apply (after the core checked them). Nodes not ticked are never added by themselves; importing the same address again does not add nodes already on the list. The subscription addresses themselves go through the jump only, not the residential (rules ExitLock keeps in the profile, updated on save): downloading them uses no residential traffic and still works while the residential is down. When the provider sends the traffic used and the end date with the subscription (`subscription-userinfo`), Nodes shows "Used 12.3 GB / 100 GB · ends 2027-01-31" under the jumps, and so does the overview under the route map; within 3 days of the end, or once 90% of the traffic is used, the tray reminds you once a day.
- Several residential exits, latency tests for jumps and residentials, and switching between the three connection modes. Every change is validated with the Mihomo core before it is saved, without turning the kill switch off.
- Automatic jump switching: with two or more jumps, the next one takes over when the jump in use fails; the residential exit, and so the IP sites see, stays the same (not available with Jump only).
- Save traffic (chained only): video and download sites (YouTube, Netflix, Steam and GitHub downloads and the like) go through the jump only, not the residential; they see the jump's IP, and the AI services and other sites are not affected.
- A node link copied while Nodes is open goes into the matching box by itself; click Add to take it.

</details>

<details>
<summary><b>Acceptance and maintenance</b>: acceptance tests, weekly runs, moving to another PC, signed updates, English and Chinese UI, folder permissions</summary>

- Automated acceptance tests in two groups: the regular tests 1-9 never go offline and usually take under a minute; the disruptive tests 1-3 deliberately cause failures to prove that a dead exit or a stopped service does not leak.
- Weekly acceptance: once the last run is more than 7 days old, the regular tests run in the background while protection is fine; you hear about it only when a test fails.
- Move to another PC: Settings exports the nodes, residentials and direct programs to one file encrypted with a password; the setup wizard on the new PC imports it at the Nodes step.
- One-click off/on, restore to the pre-deployment state, a desktop "restore network" shortcut, a redacted diagnostics zip, and in-app updates (the publisher's signature is checked first; a release without its signature file is not offered, and a wrongly signed one is not installed; if copying the new version fails, or it fails or stops on an error while starting, the previous version is put back).
- The UI is in English or Chinese: it follows the Windows display language by default, and Settings → Language switches it.
- Only administrators, SYSTEM and the current user may change the program folder: ExitLock runs the scripts in it with admin rights, so another account that could change them could gain those rights. Deploying and turning protection on tighten it; Settings can do it as well.

</details>

## How it works

```
Browser / terminal / any program
        │  all traffic enters the virtual adapter ExitLock (TUN)
        ▼
   Mihomo rules ──domestic──► direct (your local broadband IP)
        │
        └──overseas──► jump node ──► residential SOCKS5 ──► website
                                             (sites see the residential IP)

   WFP kill switch: only the TUN, the proxy core, loopback, LAN and DHCP are permitted
   → when the proxy or the TUN fails, programs go offline instead of using the real IP
```

A TUN on its own only points the default route at the virtual adapter; it does nothing when traffic cannot get out. ExitLock deals with each kind of leak:

| Leak | What happens | How ExitLock handles it |
|---|---|---|
| Proxy or TUN fails | Windows falls back to the physical adapter's default route and programs use the real IP | The kill switch blocks all outbound traffic outside the TUN |
| Firewall Allow rules | Allow rules shipped by remote-desktop tools, Store apps and others win over "default block" | The filters sit in a separate highest-weight sublayer, evaluated before Windows Firewall |
| DNS | Queries go straight to the ISP's DNS and reveal the sites you visit | The TUN takes over DNS (fake-ip); ports 53 and 853 outside the TUN are blocked; periodic end-to-end tests |
| WebRTC, QUIC (UDP) | A residential SOCKS5 is TCP only, and Mihomo sends UDP it cannot proxy out directly | The profile refuses overseas UDP; Chrome's and Edge's policies allow only proxied UDP, Firefox uses relays only; periodic STUN tests |
| IPv6 | The TUN carries IPv4 only | IPv6 is off in the core, and the kill switch blocks IPv6 too |

The full design is in [`docs/architecture.md`](docs/architecture.md) (Chinese).

## Requirements

| Item | Requirement |
|---|---|
| Operating system | Windows 11, or Windows 10 22H2 or later (the required .NET Framework 4.8 and WebView2 runtime ship with Windows) |
| Rights | An administrator account: deploying and turning the kill switch on or off ask for confirmation (UAC) |
| Proxy core | Nothing to install: the release includes the Mihomo core (see [Built-in core](#built-in-core)) |
| Nodes | A jump node share link and/or a residential SOCKS5 (`host:port:user:password`, TCP only), depending on the connection mode |

Quit v2rayN and other proxy clients before deploying: their virtual adapters and system proxy settings conflict with the built-in core. Clash Verge need not be uninstalled: installing the core quits it and turns off its start at login.

## Connection modes

| Mode | Path | Needs | IP that sites see |
|---|---|---|---|
| Chained (recommended) | PC → jump node → residential SOCKS5 → site | A jump node and a residential SOCKS5 | Residential IP |
| Jump only | PC → jump node → site | A jump node | The jump's IP (usually a data-center IP) |
| Residential only | PC → residential SOCKS5 → site | A residential SOCKS5 that accepts connections from your network | Residential IP |

The kill switch, DNS and routing rules are identical in all three modes; only the way out for overseas traffic differs. Residential only is the simplest, but SOCKS5 itself is unencrypted: the credentials and the domains you visit cross the local network in clear text, the residential provider sees your real IP, and cross-border connections are more easily disrupted. If unsure, choose chained. Without a residential proxy yet, deploy with Jump only first and add a residential later in Nodes, which turns it into chained mode with no redeployment.

## Built-in core

The release includes the [Mihomo](https://github.com/MetaCubeX/mihomo) core (`core\exitlock-mihomo.exe`, and the arm64 build in `core\arm64\` for Windows on ARM; GPL-3.0); no other proxy software is needed.

- Deployment installs it in `C:\Program Files\ExitLock\core`; the scheduled task ExitLockCore runs it as SYSTEM at startup, its virtual adapter is named ExitLock and its configuration is in `C:\ProgramData\ExitLock\core`. Nodes are managed on the Nodes page.
- The core's configuration also gets `tcp-concurrent: true` (it connects to all the addresses a name resolves to at once and uses the first that answers) and `mtu: 1500` for the virtual adapter (Mihomo's default is 9000), unless the profile sets them itself.
- Settings → Proxy core restarts the core and checks for core updates: only a version tested with ExitLock is offered (its version and SHA-256 are built into the program, the same as the core the release bundles); it is downloaded from the MetaCubeX/mihomo releases on GitHub and replaces the old one only after its SHA-256 matches and it accepts the configuration; otherwise the old core stays. A newer, untested version on GitHub is not installed: it comes with a later ExitLock release.
- When Clash Verge is installed too, installing the core quits it (its background core included), turns off its start at login and sets its service to start on demand (at boot the service starts Clash Verge's core by itself, which takes the TUN address and the proxy port); restoring the pre-install state puts them back. If Clash Verge is opened again later, the watchdog stops its core and tells you.

## Installation

1. Download `ExitLock-v*.zip` from [Releases](https://github.com/liuyun-c/ExitLock/releases/latest) and extract it to a fixed location such as `D:\ExitLock`: a folder of its own, with a name that starts with ExitLock. Do not run it from the Desktop: some security software restricts programs there and the scripts they start. Deployment tightens this folder's permissions so that only administrators, SYSTEM and you can change it.
2. Double-click `ExitLock.exe`. The exe is not code-signed; if SmartScreen warns, choose "More info → Run anyway".
3. On first run the deploy wizard opens. Follow its pages; it takes about 3-5 minutes:

   | Step | What it does |
   |---|---|
   | Welcome | Checks the system, admin rights, the built-in core and other proxy clients |
   | Paste links | Paste the jump share links (several at once if you like) or a subscription address (`https://`), and the residential SOCKS5. A subscription is downloaded and its nodes picked for you (notices such as traffic left or the expiry date are skipped); Pick nodes… changes the choice, and Nodes updates it later. The connection mode follows from what is filled in: jump and residential make a chain, a jump alone is jump only, a residential alone is residential only (with a warning that SOCKS5 is not encrypted); Change the mode… picks it by hand |
   | Install and protect | Generates the routing profile and validates it with the core, installs the built-in core, waits until the core and TUN are ready, then turns protection on by itself: backs up the current settings, sets the browsers' WebRTC handling, installs the kill switch and the self-healing tasks, runs the regular acceptance tests 1-9. The progress shows on the same page; one administrator prompt in all |
   | Done | Optionally runs the disruptive tests 1-3 |

   If the wizard is closed midway, it continues where it stopped next time: the core and profile already installed are kept and it goes straight to turning protection on.

To deploy by hand without the tray app, see [`docs/INSTALL.en.md`](docs/INSTALL.en.md).

## Daily use

ExitLock stays in the system tray; the color of the shield shows the state:

| Icon | Meaning |
|---|---|
| Green √ | Protected, overseas exit working |
| Green ! | Protected and nothing leaks, with a note: for example IP checkers see the residential exit as a datacenter IP or a risky one, or the watchdog needs an update. Click the icon to read it. With Jump only, the jump's datacenter IP is normal and gives no note |
| Amber ! | Needs attention: a node or the residential is down, the TUN is not connected, and so on. The machine is offline and **nothing leaks** |
| Amber — | Kill switch is off |
| Red ! | Leak detected (overseas sites, an AI service, UDP or DNS), or the kill switch is not in place |
| Gray — | Not deployed yet |

Click the icon to open the main window; the side bar switches pages:

| Page | Contents |
|---|---|
| Overview | State and what to do, route map, the three scores, what each site sees, the kill switch card (switch, Pause…, TUN, built-in core, self-healing tasks) with its leak guards: DNS, WebRTC (with each browser's settings; "Fix browser settings" when one is missing), time zone ("Use Taipei time" on Beijing time or a zone that does not match the exit), location ("Turn off location" when it is on); direct programs |
| Acceptance | Run the regular tests 1-9 or the disruptive tests 1-3; the latest result of each test, and the full log |
| Records | The protection record of the last 30 days, the events of the day picked, the connections the kill switch stopped, exit quality, residential traffic, and the raw logs |
| IP checks | The IPSuper, IPPure and ip.net.coffee check pages inside the app |
| Nodes | Add or remove jumps, automatic jump switching, change the residential exit, save traffic, latency tests, connection mode |
| Connections | Each program's open connections, the rule each matched and the nodes it passes, and where an address goes |
| Direct programs | The programs set to go direct, and every program the kill switch stopped over the last 30 days: where its file is, how often it was stopped, and Go direct in one click |
| Help | Step-by-step help when offline, and the diagnostics zip |
| Settings | Autostart, IP change alerts, update checks, weekly acceptance, language, the restore-network shortcut, pausing the AI services when the exit IP changes (Claude, ChatGPT and Gemini each on or off), proxy core (restart and update the built-in core), deploy wizard, moving to another PC, program folder permissions, restore to pre-deployment state, about |

**Direct programs**: the kill switch blocks every connection around the proxy, so programs that need to connect directly, such as ToDesk or Steam, may stop working. The Direct programs page in the side bar lists the programs stopped lately: click Go direct to permit one on its own. The overview's Direct programs card does the same with Add program… (a program stopped lately, or Browse… for its `.exe`): it then connects around the proxy with the real IP, and every other program stays protected. The program's file is looked up in the blocked log, the running programs, the firewall rules, the programs Windows saw run and the installed programs' folders; when none has it, pick it by hand. Programs are matched by path; programs that come with Windows (svchost.exe, powershell.exe and the like) and the WebView2 runtime (msedgewebview2.exe) connect for many others and cannot be added; nor can browsers (Chrome, Edge, Firefox, 360, QQ Browser and others), which would show the real IP to every site they open, or script hosts and runtimes (Java, Python, Node.js, PowerShell, cmd and the like), which go online for any script. A program in a folder your own programs can write to (the Desktop, Downloads, AppData) gets a warning: anything running as you could replace it. Adding and removing ask for UAC, and the list survives turning protection off and on, restarts and self-healing.

**Records**: the last 30 days, one cell per day; click a day for its timeline from 00:00 to 24:00, the running time and the number of cut-offs, IP leaks and exit IP changes, and that day's events: cut-offs and recoveries, pauses, exit IP changes, ExitLock updates, the results of acceptance runs and other tasks (each with its log), the watchdog's repairs, and the connections the kill switch stopped. Below them, the connections stopped over the last 30 days per program, and exit quality (each day's median latency and failed checks). The watchdog writes the blocked connections to `C:\Program Files\ExitLock\blocked.log`, exit quality goes to `%APPDATA%\ExitLock\exit-quality.log`, residential traffic to `%APPDATA%\ExitLock\residential-traffic.txt`, and the other events come from the logs ExitLock keeps anyway.

Closing the main window leaves ExitLock running in the tray; right-click the icon and choose Quit ExitLock to quit. The tray app runs with normal rights and asks for UAC only for actions that need it. The kill switch is kept in place by scheduled tasks and stays active even when the tray app is not running.

Protection only lets traffic out through the built-in core; when the core stops, the whole PC goes offline. Quitting ExitLock while protection is on asks whether to Turn off and quit or Keep it on and quit: Keep it on and quit closes only the tray app, and the core and the kill switch go on working; Turn off and quit turns the kill switch off and stops the built-in core, after which every program goes online directly with your real IP; the core starts again with protection the next time it is turned on (and at startup). Turning protection back on from the tray or the overview takes about 10 seconds; the acceptance tests follow in the background (usually under a minute, no outage), and you are told if any fail.

The watchdog and emergency scripts are copied to `C:\Program Files\ExitLock\`, and updating ExitLock does not replace them; when the overview finds them older than this version it offers Update the watchdog (administrator approval; protection stays on). After an update, if settings are left to finish (updating the watchdog, fixing the browser settings, applying the new profile from Nodes), the top of the overview says how many and the tray says so once; Finish it all does them all with one administrator prompt (applying the profile rebuilds the built-in core's virtual adapter, so the network drops for a few seconds). Nothing is offered or run while protection is off or paused. The watchdog checks every minute and starts the built-in core again when it has stopped or its virtual adapter is gone.

## Checks and privacy

| Check | Source | How often |
|---|---|---|
| Overseas exit | Cloudflare (`1.1.1.1/cdn-cgi/trace`) | Every minute |
| Domestic exit | ipip.net | Every minute |
| Claude and ChatGPT exits | `claude.ai/cdn-cgi/trace`, `chatgpt.com/cdn-cgi/trace` | Every 5 minutes |
| Gemini route | One connection to `gemini.google.com` through the proxy port (the proxy handshake only), reading the rule and nodes the core picked for it | Every 5 minutes |
| WebRTC / QUIC | Domestic and overseas STUN servers | Every 5 minutes; when none answers, again after 1 minute, up to 3 times in a row |
| DNS leaks | The [bash.ws](https://bash.ws) DNS leak test | Every 30 minutes |
| IP type and purity | IPPure, ip-api.com | When the exit IP changes; once a day for the same IP |
| Claude trust score | ip.net.coffee | Same as above |
| IPSuper safety score | The ipsuper.com page | When that page is opened |
| Updates | GitHub API | Once a day; can be turned off in Settings |

- Every check goes out through the proxy, so the services see only the exit IP, the same address every website sees.
- While protection is not in force (not set up yet, paused, protection off), Claude, ChatGPT, Gemini and WebRTC are not checked: those requests could leave with the real IP then. Their rows on the overview say so.
- ip.net.coffee's check page reports the IPs it finds (the domestic one included) back to its site; inside ExitLock that request is blocked.
- WebRTC in the embedded pages may connect only through relays (TURN), the same effect as the browser settings made at deployment.
- Exit quality uses the overseas exit check made every minute anyway; no request is added. Residential traffic reads only the local core's list of connections, and the time zone check uses the exit's zone from the ip-api.com lookup made anyway. The Connections page reads only the local core's list of connections; Check an address opens one connection to that address through the proxy (the proxy handshake only, no request is sent).
- Logs, run records and the protection record stay on this machine (kept for 31 days). A migration file holds the nodes' and residentials' credentials, encrypted with the password set when exporting it (PBKDF2-SHA256 + AES-256, with an integrity check); ExitLock does not keep that password. The diagnostics zip contains no node configuration; passwords, node addresses and user names are replaced and public IPs keep only their first two octets.

## Acceptance tests

The tests come in two groups. Run them from the Acceptance page of the main window, or run the scripts directly: the regular tests `scripts/acceptance.ps1` (normal rights, never offline) and the disruptive tests `scripts/disruptive.ps1` (admin, briefly offline with automatic recovery). The scripts and logs keep the numbers 1-13; the table maps them.

| In the app | In the logs | What it verifies |
|---|---|---|
| Regular 1 | 1 | The built-in core is installed and started at boot by its scheduled task; rule mode; TUN on; IPv6 off; strict-route, stack=mixed, dns-mode=hijack |
| Regular 2 | 2 | The final rule points to the overseas group, which holds only residential SOCKS5 proxies (or the jump group with Jump only), never DIRECT |
| Regular 3 | 3 | Domestic sites connect directly and show the domestic IP |
| Regular 4 | 4 | Several overseas lookup services see the same overseas exit IP, outside mainland China, Hong Kong and Macao |
| Regular 5 | 5 | DNS uses fake-ip, returns no AAAA records, and DoH goes through the overseas exit |
| Regular 6 | 6 | Connecting to 1.1.1.1 directly also leaves through the overseas exit |
| Regular 7 | 7 | The kill switch install log has no failures, and protection is not turned off |
| Regular 8 | 8 | All WFP filters and their boot-time copies are in place (the direct programs' permits included); a connection bound to the physical adapter (bypassing the TUN) is blocked; the self-healing tasks are healthy |
| Regular 9 | 12 | Overseas UDP (WebRTC, QUIC) never leaves with the real IP; other programs cannot see the real IP through a STUN server in China (the usual STUN ports are refused to everything but ExitLock's own check, ahead of the domestic DIRECT rules); the Chrome and Edge (and, when installed, Brave) WebRTC policies, `QuicAllowed=0` and the Firefox relay setting are in place |
| Disruptive 1 | 9 | With the exit down, overseas sites fail and domestic ones work; no fallback to direct |
| Disruptive 2 | 10 | With the built-in core stopped (TUN gone), ordinary programs cannot connect |
| Disruptive 3 | 13 | With the core ended without warning (as in a crash), ordinary programs cannot connect, and the watchdog starts it again within 150 seconds |

How each test decides is described in [`docs/acceptance.md`](docs/acceptance.md) (Chinese).

## Emergency and rollback

If there is no network while ExitLock is on, the proxy itself is usually the problem and the kill switch is doing its job. Try in order:

1. Wait about a minute (the watchdog restarts the core), or click Restart the core on the Help page.
2. Turn off the Protection switch in the main window (or use Pause… to get online for a while).
3. If the tray app will not open, double-click "ExitLock 恢复网络" on the Desktop.
4. If scripts cannot run, run `ExitLock.exe --wfp-remove`.

The complete steps, including every manual command, are in [`docs/emergency.en.md`](docs/emergency.en.md). Take a photo of it after deploying.

Or, in an elevated PowerShell:

```powershell
# Turn the kill switch off (the built-in core keeps running; traffic still goes through the proxy)
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\off.ps1"

# Restore the pre-deployment state (removes the filters, the self-healing tasks and the built-in core's task)
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\restore.ps1"
```

## What deployment changes

The table lists every place deployment changes, and what restoring the pre-deployment state does with it.

<details>
<summary>Show every change (files, WFP filters, scheduled tasks, registry, browser settings)</summary>

| Location | Contents |
|---|---|
| `C:\Program Files\ExitLock\` | The scripts for self-healing, turning off and restoring (`watchdog.ps1`, `off.ps1`, `restore.ps1`, `acceptance.ps1`, `wfp.cs`), `backup-path.txt` pointing to the first backup, the direct program list `direct-apps.txt`, and logs |
| Windows Filtering Platform | The ExitLock sublayer with 22 persistent filters, plus 22 boot-time copies; with direct programs set, 4 more permits and their boot-time copies. For the blocked connections, the watchdog turns network event collection (`FWPM_ENGINE_COLLECT_NET_EVENTS`, on by default in Windows) on if it was off, and restoring turns it off again |
| Scheduled tasks | `ExitLock` (every minute), `ExitLockRepair` (every 5 minutes and at startup) and the built-in core's `ExitLockCore` (at startup), running as SYSTEM |
| Built-in core | The core in `C:\Program Files\ExitLock\core`, its configuration and rule sets in `C:\ProgramData\ExitLock\core`; with Clash Verge installed, its start at login is off and its service set to start on demand (restoring puts them back) |
| Registry | Chrome policy `WebRtcIPHandling`, Edge policy `WebRtcLocalhostIpHandling`, Brave policy `WebRtcIPHandling` (`HKLM\SOFTWARE\Policies\BraveSoftware\Brave`), and `DnsOverHttpsMode=off` and `QuicAllowed=0` (QUIC off) for all three; the value of `QuicAllowed` from before is recorded in the backup's `state.json` and put back when restoring the pre-install state, while the WebRTC policies stay; the autostart entry for ExitLock |
| Firefox | A block setting `media.peerconnection.ice.relay_only` and `network.trr.mode=5` at the end of each profile's `user.js` (marked with ExitLock comments; the rest of the file is kept) |
| "Fix browser settings" (under the WebRTC row, when a browser's setting is missing) | The same browser settings as turning protection on: writes the Chrome, Edge and Brave policies and the Firefox `user.js` block above again, nothing else; logged in `C:\Program Files\ExitLock\browsers.log` |
| "Turn off location" (under the Location row, when location is on) | Chrome, Edge and Brave policy `DefaultGeolocationSetting=2`; Windows location `Value=Deny` under `HKLM\...\CapabilityAccessManager\ConsentStore\location` (the same switch as Settings → Privacy & security → Location, which can turn it back on); a second block `geo.enabled=false` in each Firefox profile's `user.js`. The settings from before are kept in `C:\Program Files\ExitLock\location-before.json`; restoring the pre-install state puts the browsers back and leaves Windows' switch to you |
| Desktop | The "ExitLock 恢复网络" (restore network) shortcut |
| The program folder (such as `D:\ExitLock`) | Administrators and SYSTEM full control, the current user modify, other accounts read only (nothing inherited from the parent folder); only a folder whose name starts with ExitLock and that holds just the release |
| `%USERPROFILE%\exitlock-backup\` | A record of the system settings before turning protection on (`state.json`: system proxy, firewall, browser policies, adapters; the first and the latest 3 are kept), with no nodes or passwords; restoring uses the first to put back the browsers' QUIC policy |
| `%APPDATA%\ExitLock\` | Tray logs, acceptance and action records, the protection record and exit quality (last 31 days), residential traffic, confirmed exit IPs |

</details>

ExitLock does not modify Windows Firewall. Versions 0.4 and earlier built the kill switch on Windows Firewall; in 0.5, turning protection off and on again restores the firewall settings the old version changed and moves to the WFP kill switch.

## Upgrading from 0.15 or earlier

Up to 0.15.0, ExitLock could also write its profile into Clash Verge Rev, or guard the core of another client such as Mihomo Party or FlClash. From 0.16.0 on it uses only its built-in core:

- **If you used Clash Verge**: after the update, the top of the overview says "Move to the built-in core". Click Move to the built-in core and approve the administrator prompt; it takes about a minute. ExitLock keeps the nodes, residential exits and settings it wrote into Clash Verge (the proxy port stays the same), installs the built-in core, quits Clash Verge and turns off its start at login, then turns protection on again. The kill switch filters stay on throughout: the network may drop for a moment, but nothing goes out with the real IP. Clash Verge itself stays; uninstall it once everything works, if you like.
- **If you used another client, or a subscription profile in Clash Verge**: the nodes live in that client and ExitLock cannot carry them over. Move to the built-in core opens the setup wizard; paste the node links or the subscription address there.
- Until you move, the kill switch keeps working as before and the real IP does not leak, but Nodes, the acceptance tests and other features wait until the move.

## Upgrading from ClashGuard

ExitLock was called ClashGuard before 0.13. The old version's updater cannot find the renamed release, so download the new one yourself:

1. Download `ExitLock-v*.zip`, extract it to a new folder (such as `D:\ExitLock`) and run `ExitLock.exe`. The old tray program quits by itself.
2. ExitLock finds the old install and asks whether to take it over. Choose Take over, and Yes when Windows asks for approval; it takes about half a minute.
3. Taking over renames the scheduled tasks `ClashGuard*` to `ExitLock*` and the folders `C:\Program Files\ClashGuard` and `C:\ProgramData\ClashGuard` to `...\ExitLock`; the built-in core and its TUN adapter get the new name, the Desktop shortcut becomes "ExitLock 恢复网络", and start at login points to ExitLock. Nodes, direct programs, settings, the protection record and the backup from before the first install all stay; nothing needs setting up again.
4. The protection filters stay on throughout: the network drops for the few seconds the core takes to switch, but nothing goes out with the real IP.
5. Once everything looks right, you can delete the old program folder (such as `D:\ClashGuard-v0.12.1`).

## Building from source

Requires the [.NET SDK](https://dotnet.microsoft.com/download) (the target framework is .NET Framework 4.8):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File app\build.ps1       # dist\ExitLock\ and a zip
powershell -NoProfile -ExecutionPolicy Bypass -File app\test.ps1        # regression tests
powershell -NoProfile -ExecutionPolicy Bypass -File app\screenshots.ps1 # regenerate the screenshots from sample data (-Language en: English)
```

GitHub Actions builds and runs the regression tests on every push, then cuts the network for real on a throwaway Windows VM. CI, the screenshots, signing and releasing are described in [`docs/development.en.md`](docs/development.en.md).

```
ExitLock/
├─ app/        The tray app ExitLock.exe (C#, .NET Framework 4.8), build and test scripts
├─ scripts/    Deployment, kill switch (wfp.cs), self-healing, off, restore and acceptance scripts
├─ config/     Routing profile templates (chained / residential only); all credentials are placeholders
└─ docs/       Design notes, manual install, acceptance tests, emergency guide
```

## Documentation

| Document | Contents |
|---|---|
| [`docs/architecture.md`](docs/architecture.md) | Design: traffic path, routing and DNS, kill switch, self-healing, what the tests prove (Chinese) |
| [`docs/INSTALL.en.md`](docs/INSTALL.en.md) | Semi-automatic installation without the tray app |
| [`docs/manual.md`](docs/manual.md) | Manual steps, adding jumps and changing residentials (Chinese) |
| [`docs/acceptance.md`](docs/acceptance.md) | How the regular and disruptive tests and the DNS leak check decide (Chinese) |
| [`docs/emergency.en.md`](docs/emergency.en.md) | Emergency guide |
| [`docs/FAQ.en.md`](docs/FAQ.en.md) | Frequently asked questions |
| [`docs/update-rollback-test.en.md`](docs/update-rollback-test.en.md) | Testing the update rollback on your own PC (installed program untouched, no new release needed) |
| [`docs/development.en.md`](docs/development.en.md) | CI, screenshots, signing and releasing (maintainers) |

## Known limitations

- The kill switch stops programs from connecting around the proxy: ToDesk, Steam and other apps that rely on direct connections may not work. Set them as direct programs (they then use the real IP), or turn protection off for a while.
- Direct programs are permitted by path: when an update moves a program to a new folder, click Choose again in the Direct programs card (the tray says when a file is gone); helper processes it connects through (a separate updater or service) have to be added as well.
- Firefox is set to use WebRTC relay servers only: video calls on pages that configure no TURN server may fail to connect in Firefox; Chrome and Edge are not affected.
- The residential proxy is TCP only, so overseas UDP is refused: overseas games and voice or video calls that require UDP do not work (browsers fall back to TCP; domestic UDP is unaffected apart from the usual STUN ports, refused to everything but ExitLock's own check).
- The released exe is not code-signed yet (that takes a paid certificate; `build.ps1` signs it when one is set up), so SmartScreen may warn on first run.
- The embedded IP check pages need the WebView2 runtime; without it only those pages are unavailable.

## Feedback and contributing

ExitLock is written and maintained by one person and has been tested for real on only a handful of PCs. Your feedback is the fastest way to find what is wrong:

- **Something does not work**: check the [FAQ](docs/FAQ.en.md) first (cannot get online, a program does not work, antivirus warnings, the exit IP changed, uninstalling). If that does not help, [open an issue](https://github.com/liuyun-c/ExitLock/issues/new/choose) and attach the diagnostics: main window, Help → Export diagnostics. They hold no node configuration; passwords, node addresses and user names are replaced, and public IPs keep only their first two parts. You can open the zip and check it before you upload it.
- **An idea**: feature requests are welcome as [issues](https://github.com/liuyun-c/ExitLock/issues/new/choose).
- **Find it useful?** A ⭐ Star at the top right helps others who need it find it.

## Disclaimer

- Use only on networks and devices you own or are authorized to use.
- This project provides no nodes, subscriptions or residential proxies; the sample profiles contain no real credentials.
- Deployment changes network settings; make sure you have a fallback (a phone hotspot, for example) before deploying. The authors are not responsible for lost connectivity, data or accounts.

Released under the [MIT License](LICENSE).
