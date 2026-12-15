# Install

**English** | [中文](INSTALL.md)

Normally you just run `ExitLock.exe` and follow the setup wizard (see [Installation](../README.en.md#installation) in the README). This page installs it step by step with the scripts instead of the wizard, for those who want to see each step.

## Prerequisites

- Windows 11 (Windows 10 22H2+ also works)
- Administrator
- The release extracted to a fixed place such as `D:\ExitLock` (the commands below run in that folder)
- Your residential SOCKS5 (`host:port:user:password`) and/or your jump nodes' share links
- Pick a connection mode first:
  - **Chained** (recommended): PC → jump node → residential. Needs your jump node(s) (Hysteria2 / VLESS+REALITY, etc.) and the residential.
  - **Residential only** ("只用住宅"): PC → residential. No jump; the provider must accept direct connections. SOCKS5 is not encrypted: the username/password and the domains you visit cross your local network in clear text, and the provider sees your real IP.
  - **Jump only** ("只用跳板", no residential yet): PC → jump node → website. Only the jump node(s); websites see the jump's IP. Add a residential later on the Nodes page.
- Quit v2rayN and other proxy clients first: their virtual adapters and system proxy take the traffic. Clash Verge need not be uninstalled: step 3 quits it and turns off its start at login.

## Steps

### 1. Make the routing profile

Create a text file `nodes.txt`, one item per line:

```
mode=chain
jump=hysteria2://...
residential=host:port:user:password
```

`mode` is `chain`, `direct` (residential only) or `jump` (jump only, with no `residential` line); up to two `jump` lines. Then:

```powershell
.\ExitLock.exe --make-profile "$PWD\nodes.txt" "$PWD\guard.yaml" | Out-Null
.\ExitLock.exe --make-core-config "$PWD\guard.yaml" "$PWD\config.yaml" | Out-Null
```

The first writes the routing profile `guard.yaml`; the second adds what the core needs on its own (proxy port 7897, a local API with a secret, the virtual adapter ExitLock) and writes `config.yaml`. For another port, add it as one more argument. On an error, `guard.yaml.error.txt` or `config.yaml.error.txt` appears in the same folder.

You can also write the profile by hand: the templates are `config/guard.example.yaml` (chained) and `config/guard.direct.example.yaml` (residential only); replace every `<...>`. `<RESIDENTIAL_IP>` is the residential server's address: when a local app connects to it directly (AdsPower, etc.), this rule sends that connection through the jump (`DIRECT` in the residential-only template); otherwise `MATCH` would send it back into the residential itself.

`nodes.txt` and both yaml files hold passwords: delete them when done, and never commit them to git.

### 2. Get your account's SID

In a **normal** (not elevated) PowerShell:

```powershell
(whoami /user /fo csv | ConvertFrom-Csv).SID
```

Note the output (`S-1-5-21-...`): this account gets write access to the core's configuration folder, which the Nodes page needs to change nodes.

### 3. Install the built-in core

In an elevated PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\core_install.ps1 -ConfigFile "$PWD\config.yaml" -ProfileFile "$PWD\guard.yaml" -UserSid S-1-5-21-...
```

It copies the core to `C:\Program Files\ExitLock\core` and its configuration to `C:\ProgramData\ExitLock\core`, registers and starts the scheduled task ExitLockCore (which runs it as SYSTEM at startup), and waits for the virtual adapter ExitLock and the proxy port. With Clash Verge installed, it quits it first (window, service and core), turns off its start at login and sets its service to start on demand. On its first start the core downloads its rule sets, which may take a minute or two.

Check:

```powershell
Get-NetAdapter -Name ExitLock | Select Status
Get-ScheduledTask -TaskName ExitLockCore | Select State
curl.exe -s -o NUL -w "%{http_code}\n" https://www.google.com/generate_204
```

### 4. Turn protection on

In the same elevated PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\deploy.ps1 -Mode chain -UserSid S-1-5-21-...   # -Mode jump for jump only, -Mode direct for residential only
```

It runs preflight (the built-in core running, its virtual adapter up, overseas reachable) → records the current system settings → browser WebRTC settings (Chrome, Edge and Brave policies, Firefox's user.js) → the kill switch (WFP filters and two self-healing tasks) → the "ExitLock 恢复网络" (restore network) shortcut on the Desktop → acceptance.

Then run `ExitLock.exe`: it recognizes the finished deployment, shows the state right away and sets itself to start at login.

### 5. Acceptance

`scripts/acceptance.ps1` runs 1-8 and 12 (normal rights, never offline); `-Mode chain|direct|jump` makes test 2 check the connection mode.
For the disruptive tests run `scripts/disruptive.ps1` as administrator: it switches to a dead node, stops the core, and ends the core without warning and waits for the watchdog to start it again (the scripts' 9, 10 and 13); the network drops briefly and comes back after each step. The tray app's Acceptance page runs both groups: regular 1-9 in the app are the scripts' 1-8 and 12, disruptive 1-3 are 9, 10 and 13. See `docs/acceptance.md`.

### 6. Roll back

- Turn the kill switch off for now (the core keeps running): `C:\Program Files\ExitLock\off.ps1`
- Restore the pre-deployment state (removes the filters, the self-healing tasks and the core's task): `C:\Program Files\ExitLock\restore.ps1`
- No network: `docs/emergency.en.md`

## Notes

- The kill switch blocks ordinary programs from connecting directly; ToDesk, Steam and similar apps may stop working. Set them as direct programs in the tray app (they then use the real IP), or turn protection off for a while.
- The core runs as a scheduled task: quitting the tray app does not stop it, and traffic keeps going through the proxy.
- Never commit a profile with credentials to git.
