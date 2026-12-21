# 手动操作版

不使用托盘程序、逐步手动部署时参考。按顺序做，别跳步；第 5 步会开始拦截代理以外的流量，开始前先确认第 4 步经 TUN 能拿到 204。用脚本一步到位的做法见 [`INSTALL.md`](INSTALL.md)。

## 0. 记录当前设置

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\create_exitlock_backup.ps1
```

它把系统代理、防火墙、浏览器策略和网卡的当前状态记在 `%USERPROFILE%\exitlock-backup\<时间>\state.json`（不含节点和密码）。恢复到部署前时，`restore.ps1` 用第一次的记录还原浏览器的 QUIC 策略。

## 1. 修 WebRTC

```powershell
New-Item 'HKLM:\SOFTWARE\Policies\Google\Chrome' -Force | Out-Null
Set-ItemProperty 'HKLM:\SOFTWARE\Policies\Google\Chrome' -Name WebRtcIPHandling -Value disable_non_proxied_udp
New-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' -Force | Out-Null
Set-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' -Name WebRtcLocalhostIpHandling -Value disable_non_proxied_udp
```

Firefox 没有对应的策略：在每个配置文件夹（`about:profiles` 里的「根目录」）的 `user.js` 末尾加一行：

```js
user_pref("media.peerconnection.ice.relay_only", true);
```

重启浏览器，开 browserleaks 看 WebRTC 的 Public IP 不再是真实 IP。

## 2. 其他代理软件

v2rayN 等其他代理软件先退出，并清掉系统代理：

```powershell
Get-Process v2rayN -ErrorAction SilentlyContinue | Stop-Process -Force
$is = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
Set-ItemProperty $is -Name ProxyEnable -Value 0
Set-ItemProperty $is -Name ProxyServer -Value ''
Set-ItemProperty $is -Name AutoConfigURL -Value ''
netsh winhttp reset proxy
```

装有 Clash Verge 不必卸载：第 4 步的 `core_install.ps1` 会退出它（窗口、服务和内核），关闭其开机自启，并把它的服务改为手动启动。

## 3. 写配置

最省事的是用 `ExitLock.exe --make-profile` 生成（见 [`INSTALL.md`](INSTALL.md) 第 1 步）。手写时，链式代理用 `config/guard.example.yaml`，只用住宅用 `config/guard.direct.example.yaml`，替换所有 `<...>`：

- `proxies`：跳板节点、住宅 SOCKS5（`udp: false`、`dialer-proxy: Jump`）。只用住宅没有跳板节点，住宅也不写 `dialer-proxy`。
- 如果本机有程序（AdsPower 等指纹浏览器）直接连住宅 SOCKS5，规则里要给住宅服务器地址加一条 `IP-CIDR,<住宅IP>/32,跳板,no-resolve`（只用住宅是 `DIRECT`；域名则用 `DOMAIN-SUFFIX`），否则这条连接会被 `MATCH` 送回住宅自己，握手失败。
- `proxy-groups`：`Jump`（select，只用住宅没有；里面留一个 `Dead` 死节点给验收 9 用，平时别选它）、`Overseas`（select，**只放住宅**；可以放几个住宅，一次只用一个）。
- `rules`：Claude、ChatGPT、Gemini 的域名 → 各自的同名策略组（成员为 Overseas 和 REJECT，平时选 Overseas）；私有/局域网 → DIRECT；住宅服务器地址 → 跳板（只用住宅为 DIRECT）；`AND,((NETWORK,UDP),(DST-PORT,3478-3479/5349-5350/19302-19309),(NOT,((PROCESS-NAME,ExitLock.exe)))),REJECT`（国内 STUN 常用端口拒绝，**必须排在国内直连规则之前**，否则 `bilibili.com` 等直连规则下的 STUN 服务器会先命中直连）；个别要直连的国内服务（`bilibili.com`、`weixin.qq.com` 等）→ DIRECT；`AND,((NETWORK,UDP),(DST-PORT,123),(OR,(...常用时间服务器...))),DIRECT`（对时）、`AND,((NETWORK,UDP),(GEOSITE,geolocation-!cn)),REJECT`；`GEOSITE,geolocation-!cn` → Overseas；`GEOSITE,cn`/`GEOIP,CN` → DIRECT；`NETWORK,UDP,REJECT`；最后 `MATCH,Overseas`。**不要有 DIRECT 回退**。这几条 UDP 规则不能省：住宅是 `udp: false`，Mihomo 会跳过指向它的规则，最后把海外 UDP 用 `DIRECT` 送出（见 `docs/architecture.md` 第 3 节）。
- `sniffer`：开启，`parse-pure-ip: true`、`override-destination: false`，嗅探 HTTP / TLS / QUIC（直连 IP 的连接也按域名匹配规则）。
- `dns`：fake-ip；`nameserver` 用 `https://1.1.1.1/dns-query#Overseas`；`proxy-server-nameserver` 用国内 DoH（`https://223.5.5.5/dns-query`）；`fake-ip-filter` 加 `geosite:cn`/`geosite:private`。
- `tun`：`stack: mixed`、`strict-route: true`、`dns-mode: hijack`；`ipv6: false`。

写好的配置存为 `guard.yaml`，再生成内核用的 `config.yaml`（加上代理端口、带密钥的本机 API 和虚拟网卡名 ExitLock）：

```powershell
.\ExitLock.exe --make-core-config "$PWD\guard.yaml" "$PWD\config.yaml" | Out-Null
```

## 4. 安装内置内核

先在普通（非管理员）PowerShell 中取得你的账户 SID：`(whoami /user /fo csv | ConvertFrom-Csv).SID`。然后在管理员 PowerShell 中：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\core_install.ps1 -ConfigFile "$PWD\config.yaml" -ProfileFile "$PWD\guard.yaml" -UserSid <你的 SID>
```

它把内核复制到 `C:\Program Files\ExitLock\core`，配置放到 `C:\ProgramData\ExitLock\core`（`config.yaml` 和 `profile.yaml`），注册并启动计划任务 ExitLockCore（开机时以 SYSTEM 身份运行），等虚拟网卡 `ExitLock` 和代理端口就绪，最后写 `C:\Program Files\ExitLock\core-host.txt`（后面的脚本从这里读内核的位置、虚拟网卡和端口）。日志在 `C:\Program Files\ExitLock\core-install.log`。然后：

```powershell
Get-NetAdapter -Name ExitLock | Select Status
curl.exe --noproxy '*' -s -o NUL -w "%{http_code}\n" https://www.google.com/generate_204
```

## 5. 断网保护

断网保护是 Windows 筛选平台（WFP）里的一组过滤规则（设计见 `docs/architecture.md` 第 6 节）。Windows 没有现成的命令能写这类规则，所以这一步用仓库里的脚本完成：它把 `scripts/wfp.cs` 当场编译，在一个事务里写入全部规则，再验证代理仍然可用、绕过 TUN 的连接被拒绝，任何一步失败都会把规则全部撤掉。

### 5.1 安装

管理员 PowerShell，在仓库根目录：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\killswitch_install.ps1
```

它要求内置内核已安装（`core-host.txt`）、`ExitLock` 虚拟网卡是 Up、默认路由经过它、内核进程在运行、代理端口（默认 7897，不同时加 `-MixedPort <端口>`）在监听、经 TUN 能拿到 204。日志在 `C:\Program Files\ExitLock\killswitch-install.log`，最后一行应为 `killswitch install OK`。安装同时会把 `watchdog.ps1`、`off.ps1`、`restore.ps1`、`acceptance.ps1` 和 `wfp.cs` 复制到 `C:\Program Files\ExitLock\`，并注册两个自愈任务。

### 5.2 验证

```powershell
curl.exe --noproxy '*' -s -o NUL -w "%{http_code}\n" https://www.google.com/generate_204
curl.exe -x http://127.0.0.1:7897 -s -o NUL -w "%{http_code}\n" https://www.google.com/generate_204

# 规则状态（普通权限即可）：On=True，Filters 和 BootFilters 都等于 Slots
Add-Type -Path 'C:\Program Files\ExitLock\wfp.cs'
[ExitLockWfp.Guard]::Read()
```

前两个都应该是 204。

### 5.3 自愈任务（两个，SYSTEM）

安装脚本会注册它们，这里列出来便于核对：

| 任务 | 触发 | 作用 |
|---|---|---|
| `ExitLock` | 开机、每 1 分钟 | 运行 `C:\Program Files\ExitLock\watchdog.ps1`：规则缺失、被禁用或与本机不符时整体重写；内置内核停止或丢了虚拟网卡时重新启动它；Clash Verge 的内核和它抢虚拟网卡时停掉 Clash Verge 的内核；另一个任务被删时重建 |
| `ExitLockRepair` | 开机、每 5 分钟 | 同一个脚本，作为备份 |

`C:\Program Files\ExitLock\off.flag` 存在时，两个任务什么都不做。

### 5.4 关闭

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\off.ps1"
```

它先写 `off.flag`、结束并删除两个自愈任务，再删除全部过滤规则。脚本无法运行时的办法见 `docs/emergency.md`。

## 6. 验收

跑 `scripts/acceptance.ps1`；破坏性的 9、10、13 用管理员权限运行 `scripts/disruptive.ps1`（会短暂断网，脚本每步自动恢复）。判定方法见 `docs/acceptance.md`。

## 7. 最容易踩的坑

1. 手改 `C:\ProgramData\ExitLock\core\config.yaml` 后要先校验再重启内核（见 8.2）：配置有错时内核起不来，断网保护会让整台电脑断网。
2. 关闭断网保护要用 `off.ps1`（或托盘的开关）：只删计划任务不删规则会一直断网；只删规则不写 `off.flag`、不删任务，一分钟内又会被自愈任务补回来。
3. 含中文的 PowerShell 脚本在 5.1 里必须存成 UTF-8 BOM，否则按 ANSI 读取，`中国`、`跳板` 等会变成乱码，规则匹配全部失效。

## 8. 加跳板 / 换住宅 IP

下面是链式代理模式的写法。只用住宅没有跳板：8.3 不适用；8.4 里新住宅不写 `dialer-proxy`，给 AdsPower 用的那条规则指向 `DIRECT` 而不是 `跳板`。想不连住宅、只走跳板出去（只用跳板：本机 → 跳板 → 网站），最省事的是托盘「管理节点」最上面的「出口方式」：选「只用跳板」再点「保存并生效」即可，选「链式代理」再保存就切回去，不用重新粘贴链接；用哪个跳板还是在「跳板节点」里选。它的写法是把跳板组本身也放进 `Overseas`（海外出口）组，例如 `proxies: [ResidentialSOCKS5, Jump]`，海外出口组必须是 `select`。第一次点「只用跳板」时管理节点会先把 `Jump` 加进组里，保存时会校验、备份、重新载入内核并检查外网。只用住宅部署的配置没有跳板组，粘贴一个跳板链接点「改成链式代理」就改成链式代理。手动改的话：只用住宅 → 链式代理，按 `config/guard.example.yaml` 加跳板节点、`Jump` 组（含 `Dead`），给住宅加 `dialer-proxy`，住宅地址规则从 `DIRECT` 改成 `Jump`；反过来就是删掉这些。

推荐用托盘「管理节点」：它会先用内核校验、备份，再让内核重新载入，不用重启。下面是手动改法。

### 8.1 改哪个文件

```
C:\ProgramData\ExitLock\core\profile.yaml
```

这是「管理节点」维护的配置（不含端口、API 密钥和虚拟网卡名，这些由 ExitLock 加在 `config.yaml` 里）。改前先复制一份备份。

### 8.2 让内核用上改动

在 ExitLock 程序文件夹里运行（第三条需要管理员 PowerShell）：

```powershell
$h = 'C:\ProgramData\ExitLock\core'
$port = (Select-String -Path "$h\config.yaml" -Pattern '^mixed-port:\s*(\d+)').Matches[0].Groups[1].Value
Copy-Item "$h\config.yaml" "$h\config.yaml.bak"
.\ExitLock.exe --make-core-config "$h\profile.yaml" "$h\config.new.yaml" $port | Out-Null
& 'C:\Program Files\ExitLock\core\exitlock-mihomo.exe' -t -d $h -f "$h\config.new.yaml"   # 应显示 test is successful
Move-Item "$h\config.new.yaml" "$h\config.yaml" -Force
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\core_install.ps1 -Restart
```

重启内核会断网几秒。校验失败时不要替换 `config.yaml`，先改好 `profile.yaml`。

### 8.3 加一个跳板节点

```yaml
proxies:
  - name: "新跳板-1"
    type: hysteria2
    server: "<HOST>"
    port: <PORT>
    password: "<PASSWORD>"
    sni: "<SNI>"
    skip-cert-verify: false
```

加进 `跳板` 组：

```yaml
  - name: "跳板"
    type: select
    proxies:
      - "<JUMP_NODE_1>"
      - "<JUMP_NODE_2>"
      - "<DEAD_NODE>"
      - "新跳板-1"
```

英文模板里组名是 `Jump` / `Overseas`；按你 profile 里的实际名字替换。

住宅的 `dialer-proxy: 跳板` 指向的是这个组，所以在「管理节点」把跳板切到新节点，住宅出口会自动跟着走。

### 8.4 加第二个住宅 IP

最省事的是托盘「管理节点」：在「住宅出口」粘贴 `host:端口:用户名:密码`，点「添加为新出口」→「保存并生效」，以后选中一个点击「使用」，再点击「保存并生效」即可切换。下面是手动改法。

```yaml
  - name: "住宅2"
    type: socks5
    server: "<RESIDENTIAL2_HOST>"
    port: <PORT>
    username: "<USER>"
    password: "<PASS>"
    udp: false
    dialer-proxy: "跳板"
```

- **当主出口**：把 `住宅2` 加进 `海外出口` 组（和 `住宅SOCKS5` 放在一起），并给它的地址加一条走 `跳板` 的规则（见下一条）。组里可以有几个住宅，一次只用一个：在「管理节点」选中后点「使用」+「保存并生效」（会顺便断开还在走旧住宅的连接）。几条规矩：
  - 组的类型必须是 `select`。不要用 `url-test` / `fallback` / `load-balance`，它们会自己换住宅，IP 跟着变。
  - 组里只放住宅 SOCKS5，不放 `DIRECT`、机场节点或别的组。
  - 每个住宅的 `dialer-proxy` 都一样（链式代理都是 `跳板`；只用住宅都不写）。
  - 验收测试 2 会检查这几条。
- **只给 AdsPower 等直接连住宅的程序用**：不用放进 `海外出口`，但要在 `rules:` 加一条，放在现有住宅 IP 规则后面：

  ```yaml
  - IP-CIDR,<RESIDENTIAL2_IP>/32,跳板,no-resolve
  ```

  如果服务商给的是域名，用 `DOMAIN-SUFFIX,<域名>,跳板`。

### 8.5 验证

```powershell
curl.exe --noproxy '*' -s https://ipinfo.io/ip
```

显示的是你选中的住宅出口就对了；AdsPower 重新打开环境，代理检测应该过。

### 8.6 注意

- 改前备份 `profile.yaml`；带凭据的配置不要提交到 git。
- 新住宅服务器地址必须加走 `跳板` 的规则，否则 AdsPower 这类直接连住宅的连接会绕回住宅自己。
- 改完按 8.2 校验并重启内核；会断几秒，等 `ExitLock` 虚拟网卡回来、`curl` 204 即可。
