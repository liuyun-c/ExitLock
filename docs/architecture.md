# 原理详解

这篇是写给想**搞懂原理**的个人开发者的：每一层解决什么问题、为什么这样配、脚本按什么顺序改了什么、验收又是怎么证明的。读完你应该能自己排错，也能把方案改成你想要的样子。

- 只想部署：用托盘程序的部署向导，见 [`../README.md`](../README.md)。
- 想一条条命令手敲：看 [`manual.md`](manual.md)（用脚本分步安装见 [`INSTALL.md`](INSTALL.md)）。

---

## 1. 目标：什么叫“不漏”

一句话：**海外网站永远只能看到住宅 IP；任何故障都只能导致“断网”，不能导致“换成真实 IP 继续连”。**

拆成可验证的条件：

| 条件 | 对应层 | 对应验收 |
|---|---|---|
| 国内流量直连，海外流量只走住宅出口 | 分流规则 | 2、3、4、6 |
| DNS 查询不暴露（海外域名不经国内 DNS 解析） | DNS | 5 |
| 浏览器 WebRTC、QUIC 不暴露真实 IP | 海外 UDP 拒绝 + Chrome / Edge 策略 + Firefox relay_only + 断网保护 | 12 |
| 出口节点挂了不会自动换成直连 | 分流规则（海外组无 DIRECT） | 9 |
| 代理内核 / TUN 挂了，普通程序无法用物理网卡上网 | WFP 断网保护 | 8、10、13 |
| 断网保护被清掉能自己补回来、开机即生效 | 持久规则 + 开机副本 + 自愈任务 | 8 |

## 2. 整体结构

```
 ┌──────────────────────────── 你的电脑 ────────────────────────────┐
 │                                                                  │
 │  Chrome / 终端 / 任意程序                                         │
 │      │ ① 默认路由被 TUN 接管（auto-route + strict-route）           │
 │      ▼                                                           │
 │  虚拟网卡 ExitLock ──► 内置 Mihomo 内核（exitlock-mihomo.exe，SYSTEM）│
 │                      │ ② DNS 劫持 + fake-ip                       │
 │                      │ ③ 规则分流                                  │
 │          ┌───────────┴────────────┐                              │
 │       DIRECT                    Overseas                         │
 │          │                         │ ResidentialSOCKS5           │
 │          │                         │   dialer-proxy: Jump        │
 │          │                         ▼                             │
 │          │                     Jump 组（HY2 / VLESS…）             │
 │          ▼                         ▼                             │
 │   ════ 物理网卡 WLAN / 以太网 ════════════════════                 │
 │   ④ WFP 断网保护（ExitLock 子层，先于 Windows 防火墙判定）        │
 │      只放行：内核 exe、经 TUN 的流量、loopback、LAN、DHCP              │
 └──────────────────────────────────────────────────────────────────┘
          │ 国内站看到：家宽 IP          │ 海外站看到：住宅 IP
```

四层各管一件事：①TUN 让所有程序的流量“进得来”；②DNS 保证域名解析不泄露；③规则决定“走哪儿”；④断网保护保证“出不去时就断”。前三层都是 Mihomo 的标准能力，第④层是本项目的核心。

## 3. 分流规则（`config/guard.example.yaml` 的 `rules:`）

Mihomo 规则**从上到下第一条命中生效**，所以顺序就是语义：

```yaml
rules:
  - DOMAIN-SUFFIX,claude.ai,Claude            # ① AI 服务的域名放最前面兜底，每个服务一个组
  - DOMAIN-SUFFIX,chatgpt.com,ChatGPT         #   （Claude / ChatGPT / Gemini 组 = Overseas 或 REJECT）
  - DOMAIN-SUFFIX,gemini.google.com,Gemini
  - IP-CIDR,192.168.0.0/16,DIRECT,no-resolve  # ② 局域网 / 保留地址（含 100.64/10）直连
  - IP-CIDR,<RESIDENTIAL_IP>/32,Jump,no-resolve  # ③ 住宅服务器本身经跳板连
  - AND,((NETWORK,UDP),(DST-PORT,3478-3479/5349-5350/19302-19309),(NOT,((PROCESS-NAME,ExitLock.exe)))),REJECT  # ⑧ 国内 STUN 端口拒绝（ExitLock 自己的检测除外）—— 必须在 ④ 之前
  - DOMAIN-SUFFIX,bilibili.com,DIRECT         # ④ 个别要直连的国内服务
  - AND,((NETWORK,UDP),(DST-PORT,123),(OR,(...常用时间服务器...))),DIRECT # ⑧ 对时（NTP）直连
  - AND,((NETWORK,UDP),(GEOSITE,geolocation-!cn)),REJECT  # ⑧ 去海外的 UDP 拒绝
  - GEOSITE,geolocation-!cn,Overseas          # ⑤ 海外域名名单 —— 必须在国内名单之前
  - RULE-SET,loyalsoldier-direct,DIRECT       # ⑥ 国内域名名单（Loyalsoldier，每天更新）
  - RULE-SET,loyalsoldier-cncidr,DIRECT,no-resolve  #   国内 IP 段
  - GEOSITE,cn,DIRECT
  - GEOIP,CN,DIRECT,no-resolve
  - NETWORK,UDP,REJECT                        # ⑧ 其余 UDP 拒绝
  - MATCH,Overseas                            # ⑦ 其余全部走海外
```

几个不显然的点：

- **⑤ 在 ⑥ 前面**：国内名单里混着一些海外统计/广告域名（`googletagmanager`、`doubleclick` 等），如果国内名单先命中，这些请求会用国内 IP 发出去，而它们恰恰是跨站追踪的那一批。
- **③ 住宅服务器走 Jump**：如果本机有程序（例如 AdsPower 之类指纹浏览器）自己直接连住宅 SOCKS5，这个连接的目标是住宅服务器 IP，它会落到 ⑦ `MATCH,Overseas`，也就是“经住宅代理去连住宅代理自己”，表现为 TCP 能连、SOCKS5 握手立刻被关。单独给它一条走 `Jump` 的规则就好了。
- **① 指向各服务的组**：Claude、ChatGPT、Gemini 各有一个同名的 select 组，成员只有 `Overseas` 和 `REJECT`，平时选 `Overseas`，与直接写 `Overseas` 没有区别。托盘程序发现海外出口变成了没确认过的 IP 时，经内核 API 把设置中选择的服务的组切到 `REJECT`，并关闭这些服务已有的连接；在概览点击「确认使用此 IP」后切回。其他网站不受影响。确认过的 IP 记在 `%APPDATA%\ExitLock\confirmed-ips.txt`（第一次看到的 IP 自动算确认过）。内核记住组的选择（store-selected），所以内核重启后仍是 `REJECT`；托盘程序每次出口检查都核对一遍，不一致就改回来。没有这个组的旧配置，在「管理节点」中会作为待保存的改动自动加上（`ProfileEditor.AddAiGates`；0.9 的配置只有 Claude 组，ChatGPT 和 Gemini 的组和规则也这样补上，规则插在 Claude 规则之后）。验收 4 接受 `Claude[住宅]` 这样的链路。Gemini 只包含其自身的网址（`gemini.google.com`、`aistudio.google.com`、`generativelanguage.googleapis.com` 等），Google 搜索和账号登录仍走 ⑤。
- **省流（可选，仅链式代理）**：在「管理节点」开启后，在 ⑤ 前面插入一组 `DOMAIN-SUFFIX,<视频/下载域名>,Jump`（以 `# ExitLock saver` 注释标记，`ProfileEditor.SaverDomains`），这些网站只经过跳板、不消耗住宅流量，看到的是跳板的 IP。切到只用住宅时自动移除。
- **`no-resolve`**：IP 类规则遇到域名时不去本地解析，避免为了匹配规则而发出一次 DNS 查询。
- **`Overseas` 组里只有住宅代理，没有 DIRECT**：所以住宅或跳板挂了，海外请求直接失败，而不是悄悄换成直连（验收 9 就是在验证这一点）。
- **⑧ UDP 规则**：“第一条命中生效”对 UDP 有例外。规则指向的代理不支持 UDP（住宅是 `udp: false`）时，Mihomo 跳过这条规则继续往下找，全部跳过后用 `DIRECT`（`tunnel/tunnel.go` 的 `match()`）。没有 ⑧ 的话，去海外的 UDP 会跳过 ① ⑤ ⑦，由内核用真实 IP 直连送出；内核本身是断网保护放行的，拦不住。实测海外 STUN 看到的是家宽 IP。所以 ⑤ 前面先拒掉命中海外名单的 UDP，`MATCH` 前面拒掉剩下的 UDP；国内 UDP 在中间的国内规则里直连，不受影响（STUN 常用端口除外，见下一条）。NTP（123 端口）在拒绝规则之前直连，否则 Windows 对时会失败、时钟慢慢跑偏。验收 12 检查这一项。
- **⑧ 的 STUN 规则在 ④ 之前**：国内 UDP 直连，网页可以把 STUN 服务器指到国内（如 `stun.chat.bilibili.com:3478`，bilibili 域名下就有 STUN 服务器），所以发往 STUN 常用端口的 UDP 对除 ExitLock.exe 以外的所有程序一律拒绝（ExitLock 自己的检测仍能到国内 STUN 服务器作对照）。这条规则必须在 ④ 这类国内直连规则之前：放在后面时，发往 `stun.chat.bilibili.com` 的 UDP 会先命中 `DOMAIN-SUFFIX,bilibili.com,DIRECT` 直连出去，规则形同虚设（0.17.0 的模板就是这样，验收 12 报 `STUN in China answered`）。旧配置由「管理节点」或「一键补齐」把规则移到国内直连规则之前。

### 链式代理：为什么要“跳板”

```yaml
- name: "ResidentialSOCKS5"
  type: socks5
  udp: false
  dialer-proxy: "Jump"
```

住宅 SOCKS5 通常在海外，国内直连不稳定甚至连不上；而且 SOCKS5 是明文协议，直连会被看到。`dialer-proxy: Jump` 的意思是：**连住宅服务器这一步本身，先经过 `Jump` 组里选中的节点**。最终链路是 `本机 → 跳板（加密）→ 住宅 SOCKS5 → 目标网站`，网站看到的是住宅 IP。

`udp: false`：多数住宅 SOCKS5 不支持 UDP。注意这**不会**让海外 UDP 自己失败：Mihomo 会跳过指向它的规则，最后用 `DIRECT` 送出（见上面 ⑧）。是 ⑧ 的 `REJECT` 让海外 UDP（例如 QUIC）失败，浏览器再自动退回 TCP/HTTPS 走住宅。

`Dead` 节点（`127.0.0.1:1`）放在 `Jump` 组最后，平时不会被选中，只给验收 9 用：把跳板切到它，证明“跳板挂了 = 海外断网”。

### 只用住宅：不经跳板（`config/guard.direct.example.yaml`）

如果住宅服务商支持从你的网络直接连，可以不要跳板。只用住宅模板和链式代理模板只差三处，其余（规则、DNS、TUN、断网保护）完全一样：

- 住宅 SOCKS5 **没有** `dialer-proxy`，内核直接拨住宅服务器；
- 没有 `Jump` 组、跳板节点和 `Dead`；
- ③ 那条住宅服务器规则指向 `DIRECT`（`IP-CIDR,<RESIDENTIAL_IP>/32,DIRECT,no-resolve`）：AdsPower 这类程序自己连住宅时，和内核一样直接连过去。

链路是 `本机 → 住宅 SOCKS5 → 目标网站`。代价就是上一节说的：SOCKS5 握手（含账号密码）和目标域名会明文经过本地网络，住宅服务商看到的是你的真实 IP，跨境 SOCKS5 也更容易被干扰。断网保护不受影响：内核本来就在放行名单里，直接连住宅的流量也是内核发出的。

### 只用跳板：不用住宅

还没有住宅时用：链式代理模板删掉住宅节点和 ③ 那条住宅服务器规则，`Overseas` 组里只放 `Jump` 组。链路是 `本机 → 跳板 → 目标网站`，网站看到的是跳板的 IP。`Jump` 组和 `Dead` 节点照旧（验收 9 照样把跳板切到 `Dead`）。以后在「管理节点」里加住宅，就变回链式代理。

部署时用 `-Mode chain|direct|jump` 告诉验收你选的是哪种；验收 2 会按住宅有没有 `dialer-proxy`（海外组里只有跳板组、没有住宅就是 `jump`）判断 profile 的实际模式并核对。

## 4. DNS（`dns:` 段）

| 配置 | 作用 |
|---|---|
| `enhanced-mode: fake-ip` | 程序查询任何域名，Mihomo 立刻返回一个 `198.18.x.x` 假地址；真正的解析在代理出口那一侧完成。好处：本机不需要真的去解析海外域名，也就不会把海外域名发给国内 DNS |
| `nameserver: https://1.1.1.1/dns-query#Overseas` | 需要真解析时，用 DoH，并且 **DoH 连接本身走 `Overseas`**（`#组名` 语法） |
| `nameserver-policy: geosite:cn → 阿里/腾讯 DoH` | 国内域名用国内 DNS，拿到就近的 CDN 地址 |
| `proxy-server-nameserver` / `default-nameserver` | 解析**节点自己的域名**和 DoH 服务器地址时用国内 DNS，避免“要连上代理才能解析代理地址”的死循环。`proxy-server-nameserver` 用国内 DoH（`https://223.5.5.5/dns-query`、`https://1.12.12.12/dns-query`，IP 形式，无需再解析），节点域名不以明文发出；`default-nameserver` 只用来解析 DoH 服务器的域名 |
| `ipv6: false` | 不返回 AAAA，所有流量只走 IPv4，少一条可能绕过的路径 |
| `tun.dns-hijack: any:53` | 程序自己指定 DNS（比如写死 8.8.8.8）也会被劫持进 Mihomo |
| `sniffer:`（顶层） | 浏览器自带的 DoH、写死 IP 的程序绕过 fake-ip，连接只有 IP；内核从 TLS SNI / HTTP Host / QUIC 读出域名用于匹配规则（`override-destination: false`，目标地址不变）。否则 Claude/ChatGPT/Gemini 规则、出口守卫、省流和国内直连都看不到这些连接。部署时另用策略关闭 Chrome/Edge 的 `DnsOverHttpsMode` 和 Firefox 的 `network.trr.mode`（=5） |

## 5. TUN（`tun:` 段）与内置内核

- **以 SYSTEM 运行**：创建虚拟网卡需要管理员权限。内置内核由计划任务 `ExitLockCore` 在开机时以 SYSTEM 身份运行，与托盘程序无关：退出 ExitLock 不会停内核，流量照常走代理。
- **`auto-route`**：把系统默认路由指向虚拟网卡 `ExitLock`（名字由 `tun.device` 设定，记在 `core-host.txt` 中；各脚本用同一个 `Get-TunName` 读取，由 `app\test.ps1` 检查）。
- **`strict-route`**：加严路由，防止流量绕过 TUN 走物理网卡。但它**拦不住**“程序主动把 socket 绑到 WLAN IP”的情况，Chrome WebRTC 就是这么做的，这也是第 6 节要加断网保护的原因之一。
- **`stack: mixed`**：TCP 用系统栈、UDP 用 gVisor，兼顾性能和兼容。

### 内置内核（`scripts/corehost.ps1`、`scripts/core_install.ps1`）

- 内核记在 `C:\Program Files\ExitLock\core-host.txt`（只有管理员能改，`kind=builtin`）。各脚本经 `corehost.ps1` 读取它，托盘程序经 `CoreHost.cs` 读取：断网保护放行的程序（`allow=`）、TUN 网卡名、代理端口、控制接口和要等待的进程都以它为准。
- `core_install.ps1` 把发布包中的 `core\exitlock-mihomo.exe` 复制到 `C:\Program Files\ExitLock\core`，配置写在 `C:\ProgramData\ExitLock\core\config.yaml`（由 `profile.yaml` 加上代理端口、TUN 网卡名 `ExitLock` 和控制接口生成；控制接口只监听 `127.0.0.1:47897`，带随机密钥），并注册开机启动的 SYSTEM 计划任务 `ExitLockCore`。更新内核时新文件先放在 `.new`，核对 SHA-256、用新内核 `-t` 校验配置后才替换，失败则保留旧内核。自愈任务发现内核未运行就立即启动该任务（第 7 节第 2 步）。
- 装有 Clash Verge 时，`core_install.ps1` 先退出它（窗口、服务和内核），关闭它的开机自启（记在 `verge-autostart.txt`），并把它的服务改为手动启动：这个服务开机时会自己启动 Clash Verge 的内核，占用虚拟网卡地址和代理端口。`restore.ps1` 还原这两项。之后 Clash Verge 的内核又和内置内核同时运行时，自愈任务停掉它（第 7 节第 3 步）。
- **部署向导**：安装、等待就绪和开启保护只弹一次管理员确认。向导以管理员身份运行 `setup_builtin.ps1`，它先运行 `core_install.ps1`，在数据文件夹的 `setup-stage.txt` 中写入 `installed`，再等待向导的答复：向导以普通权限每 3 秒检查一次内核（服务、TUN、端口、配置、外网测试、分流规则集），全部通过后在 `setup-go.txt` 中写入 `go`，脚本随即运行 `deploy.ps1`（参数与单独开启保护时相同）。`setup-go.txt` 在用户可写的文件夹中，脚本只读其中的一个词（`go`、`cancel` 或 `rules`），所有参数在提权时已经确定。向导被关闭、或用户点击「停止等待，修改链接」时写入 `cancel`；其余检查都已通过、只差分流规则集仍在下载时写入 `rules`，脚本的等待上限随之从 3 分钟延长到 10 分钟（节点不可用时不必等满 10 分钟）。等待期间向导自动切到前面，显示未通过的检查和处理办法；限定时间内未就绪或被取消时以退出码 20 结束：内核已安装、保护未开启，向导中的「开启保护」再单独运行 `deploy.ps1`（第二次确认只在这种情况下出现）。
- **从 0.15.0 及以前升级**（改用内置内核）：那时 ExitLock 也可以把配置写进 Clash Verge（没有 `core-host.txt`），或保护其他客户端的内核（`kind=client`）。0.16.0 的概览对这样的安装只提供「改用内置内核」：托盘把 Clash Verge 中由 ExitLock 写入的 `guard` 配置原样交给内置内核（端口沿用 Clash Verge 的），以管理员身份运行 `setup_builtin.ps1 -Move`：`core_install.ps1` 安装内核，断网保护开着时它的 `Update-Filters` 立即把放行的程序换成新内核，再运行 `deploy.ps1 -SkipAcceptance` 换上新版的自愈脚本。过滤规则全程都在，可能短暂断网，但不会经真实 IP 联网。其他客户端的节点、或 Clash Verge 中不是 ExitLock 写入的配置无法沿用，改为打开部署向导。改用之前，旧版本留在 `C:\Program Files\ExitLock` 的自愈脚本照常工作，新版的 `deploy.ps1`、`pause.ps1 -Helpers`、`direct_apps.ps1` 拒绝在这样的安装上运行，免得新脚本在旧内核上放错程序。

## 6. 断网保护（`scripts/wfp.cs`、`scripts/killswitch_install.ps1`）

### 6.1 为什么用 WFP，而不是 Windows 防火墙

0.4 及更早的版本用 Windows 防火墙实现：三个配置文件出站默认 Block，再加一组放行规则。它的问题在于防火墙的判定顺序是**显式 Block > 显式 Allow > 默认动作**：任何一条已有的出站 Allow 规则（商店应用、svchost、各种安装包自己加的，普通电脑上有上百条）都能绕过默认 Block，所以只能把它们全部禁用并持续盯防；关闭时还必须严格按顺序恢复，否则会出现“默认 Block + 零放行”的断网状态。

Windows 防火墙本身也是建立在 Windows 筛选平台（WFP）之上的。0.5 起 ExitLock 直接使用 WFP：

- 所有过滤规则放在 ExitLock **自己的子层**里，子层权重为最高（0xFFFF），先于 Windows 防火墙的子层判定。这里的拦截不会被任何防火墙 Allow 规则推翻，关闭 Windows 防火墙也不影响它；这里的放行是“软放行”，防火墙或安全软件别处的拦截依然有效。
- 规则是**持久**的：重启电脑、重启基础筛选引擎（BFE）后都还在。每条规则另有一份**开机副本**（BOOTTIME），从 TCP/IP 启动的那一刻生效，直到 BFE 接手，所以开机过程中没有空窗。
- 每条规则的键由它的名字固定算出，普通权限也能判断它在不在（引擎对存在的对象回答“拒绝访问”，对不存在的回答“未找到”）。托盘程序就是这样在不提权的情况下显示「WFP 过滤规则 22/22 条」的。
- 不修改 Windows 防火墙的任何设置，也不用停任何系统服务。

`wfp.cs` 是 C# 5 写的，由 Windows PowerShell 5.1 的 `Add-Type` 当场编译，脚本不需要额外的 exe；托盘程序也链接同一个文件来读取状态。

### 6.2 规则（按权重从高到低，第一条命中即定论）

| 权重 | 规则 | 为什么 |
|---|---|---|
| 15 | 放行内置内核（按程序路径） | `exitlock-mihomo.exe` 要从物理网卡把代理流量发出去 |
| 15 | 放行用户设置的直连程序（按程序路径，可选） | ToDesk、Steam 这类需要直接联网的程序。列表在 `C:\Program Files\ExitLock\direct-apps.txt`（只有管理员能改），由主界面「直连程序」通过 `direct_apps.ps1` 写入；列表为空时没有这几条规则 |
| 14 | 放行本机回环 | 程序连本机 `7897` 代理端口等 |
| 13 | 放行 TUN（按 TUN 的本机地址 `198.18.0.1`） | 普通程序经虚拟网卡的流量会进内核再出去。地址在 TUN 出现之前就能设好，TUN 消失后这条自然不再命中 |
| 12 | 放行 DHCP / DHCPv6 | 不放行就拿不到 IP |
| 11 | 拦截 TUN 以外的 DNS（53、853 端口） | 代理断开时，域名也不会发给路由器或运营商的 DNS。它排在局域网放行之前 |
| 10 | 放行局域网（`10/8`、`172.16/12`、`192.168/16`、`169.254/16`、`100.64/10`） | 打印机、NAS、路由器管理页 |
| 0 | 拦截其余全部 | — |

这些规则装在 IPv4、IPv6 的“发起连接”（ALE_AUTH_CONNECT）和“接受连接”（ALE_AUTH_RECV_ACCEPT）层上（TUN 和局域网只有 IPv4，DHCP 和 DHCPv6 各管一侧，DNS 只管发起连接），共 22 条，外加 22 条开机副本；设置了直连程序时，再加 4 条放行规则（四个层各一条，列表里的程序写成多个按程序路径的 OR 条件）和 4 条开机副本。于是：TUN 正常时，普通程序的流量走虚拟网卡，放行；TUN 挂了，默认路由回落到物理网卡，普通程序从物理网卡发出的连接一条放行都命中不了，被最后一条拦掉。Chrome WebRTC 绑在物理网卡上的 UDP、IPv6 直连也是同样的结果。

### 6.3 安装（`killswitch_install.ps1`）

```
preflight：core-host.txt 为内置内核、ExitLock 网卡 Up、默认路由经它、内核在运行、代理端口监听、经 TUN 能拿到 204
          （deploy.ps1 调用时带 -EgressChecked：204 它已测过）
  │
  1. 按这台电脑生成计划：内核的程序路径（core-host.txt 的 allow=）、TUN 的地址
  2. 一个事务里写入全部过滤规则：要么全部生效，要么一条都没有；写完逐条核对
  3. 验证：经 TUN 204、经 7897 代理 204（两个同时测），并且一个绑定物理网卡、绕过 TUN 的连接被拒绝
  4. 复制 watchdog / off / restore / acceptance / corehost 和 wfp.cs 到 C:\Program Files\ExitLock（只有管理员能改）
  5. 从 0.4 升级的电脑：此时 WFP 已经接手，才把旧版改过的 Windows 防火墙恢复原样，再验证一次绕过被拒绝
  6. 注册两个自愈任务，删除 off.flag
  └─ 第 2 步之后任何一步失败 → 删除全部过滤规则（网络保持可用），安装报错退出
```

### 6.4 关闭（`killswitch_off.ps1`）

1. 写 `off.flag`、结束正在运行的 watchdog、删除两个计划任务（否则它会在关闭途中把规则补回去）；
2. 一个事务里删除全部过滤规则和 ExitLock 子层；失败时逐条删除，拦截规则优先；
3. 这台电脑还留有旧版防火墙方案时，一并恢复。

WFP 的事务让开和关都是原子的，不存在旧方案那种“顺序错了就断网”的中间状态。托盘程序打不开、PowerShell 也被拦截时，`ExitLock.exe --wfp-remove` 用编译进程序的同一份代码完成上面的步骤，见 [`emergency.md`](emergency.md)。

退出 ExitLock 时选「关闭保护并退出」，运行的是 `stop_core.ps1`（管理员）：
1. 先运行上面的 `off.ps1`。失败就到此为止：内核不动，`exit 1`。
2. 停止计划任务 `ExitLockCore` 并结束内核进程。任务保留：下次开机 Windows 会再启动内核，重新开启保护时 `deploy.ps1` 也会先启动它。
3. 指向本机（127.x、localhost、::1）的系统代理或 PAC 一并清除。
4. 最后确认 ExitLock 网卡已不是 `Up`，否则 `exit 4`：保护已关，但流量仍经代理。

`-DryRun` 只报告每一步会做什么，不需要管理员。判断写在 `Test-Loopback` 里，`app\test.ps1` 测试它和各步的顺序。

## 7. 自愈（`killswitch_watchdog.ps1`）

两个 SYSTEM 计划任务运行同一个脚本：`ExitLock`（开机 + 每 1 分钟）和 `ExitLockRepair`（开机 + 每 5 分钟，作为备份）。每次运行：

1. 有 `off.flag` → 什么都不做（用户主动关闭了）；`pause-until.txt` 未到期 → 规则保持删除（暂停中）。暂停只删除持久规则，ExitLock 子层和开机副本保留：开机副本只在开机时、BFE 启动之前生效，Windows 运行中不拦截任何连接；在暂停中重启电脑，从 TCP/IP 启动到 BFE 接手这段仍有保护，之后由自愈任务的第一次运行决定是否放行。关闭保护（`off.ps1`）和恢复到部署前才删除全部规则和子层。
2. 按这台电脑重新生成计划（内核换了路径、TUN 地址变了都会反映进来），和已装的规则逐条比较；有缺失、被禁用或不一致的，在一个事务里整体重写，并在 `watchdog.log` 记一行 `WFP filters repaired`。0.15.0 及以前「退出 Clash Verge 后直接联网」留下的状态文件（`verge-closed.txt` 等）在这里删除，规则随即写回。
3. 内核进程不在就立即启动计划任务 `ExitLockCore`（`core_install.ps1` 或 `deploy.ps1` 运行中除外）；连续退出时前 3 次立即启动，之后每 5 分钟一次（`Get-CoreCrashStep`，记在 `core-crash.txt`），第 3 次时在本机直接运行一次内核，把它的错误输出记入日志，并写 `core-crashing.txt`（时间和内核输出）让托盘提醒；内核持续运行 5 分钟后两个文件删除。内核在运行却没有虚拟网卡时（例如开机时网卡驱动还没就绪）重新启动它，记在 `core-notun.txt`。Clash Verge 的内核和内置内核同时运行时（它的服务开机自己启动了内核，或用户又打开了 Clash Verge），停掉 Clash Verge 的内核并让内置内核重新拿到虚拟网卡；10 分钟内已经这样做过两次就先不再动，并在日志中说明。暂停保护期间这一步照常进行（暂停只针对过滤规则）；`pause.ps1` 开始暂停时，若自愈任务正在重新启动内核，会等它完成再结束正在运行的自愈任务。
3c. 浏览器锁定开着（有 `browser-proxy.json`）时，检查 Chrome、Edge、Brave、Firefox 的代理策略是否仍指向内核的代理端口，被删或被改就写回（`browser lock repaired`），内核端口变了一并更新记录。见第 8 节的「浏览器锁定」。
4. 两个计划任务互相检查，被删就重建。
5. 拦截记录（最后一步，单独 try/catch，失败只记日志、不影响前面各步）：从 WFP 的网络事件中读取上次运行之后、由 ExitLock 自己的 block 过滤规则造成的丢弃（classify drop，按过滤规则的运行时 ID 匹配，Windows 防火墙和其他过滤规则的丢弃不计），按程序汇总后追加到 `blocked.log`（UTC 时间、程序、次数、一个目标地址、最后一次的时间、程序的设备路径，由 `Format-Blocked` 生成，`app\test.ps1` 测试它与「记录」页的读取是否一致）；读到的位置记在 `blocked-since.txt`。引擎的网络事件收集若被关闭，就将其开启并写 `netevents-on.txt`，`restore.ps1` 据此再关闭。两个任务用命名互斥锁 `Global\ExitLockBlockedLog` 避免重复写入。

这些脚本复制在 `C:\Program Files\ExitLock\`，更新 ExitLock 不会替换它们。托盘程序比较 `watchdog.ps1`、`wfp.cs`、`off.ps1`、`acceptance.ps1`、`restore.ps1`、`corehost.ps1` 与程序文件夹里的版本，不一致时在概览提供「更新自愈任务」：以管理员身份运行 `pause.ps1 -Helpers`，复制这些文件并运行一次自愈。

两个任务可能同时运行，日志写入用命名互斥锁串行化。

## 8. 部署链路（`scripts/deploy.ps1`）

```
deploy.ps1（管理员）
 ├─ 0. migrate_legacy.ps1   ClashGuard（0.12.1 及以前）的安装先改成 ExitLock 的名字；没有就立即返回
 ├─ 0a. core-host.txt   必须是内置内核（否则停下，提示改用内置内核）；内核被「关闭保护并退出」停掉了就先启动它；
 │                      Clash Verge 的内核同时在运行就停掉它；后台开始经 TUN 测 204
 ├─ 0b. harden_appdir.ps1   程序文件夹只允许管理员、SYSTEM 和当前用户修改
 ├─ 1. preflight        ExitLock 网卡 Up、内核在运行、代理端口监听；204 在记录完成后取结果，不通过就停在这里
 ├─ 2. create_exitlock_backup.ps1
 │                      把系统代理、防火墙配置、Chrome / Edge / Brave 策略和网卡状态记入
 │                      %USERPROFILE%\exitlock-backup\deploy-<时间>\state.json；
 │                      首次的路径写入 C:\Program Files\ExitLock\backup-path.txt（保留首次和最近 3 次）
 ├─ 2b. 浏览器 WebRTC   browsers.ps1：Chrome 策略 WebRtcIPHandling、Edge 策略 WebRtcLocalhostIpHandling
 │                      = disable_non_proxied_udp，两者 QuicAllowed=0（关闭 QUIC，免得先等被拒的 UDP 失败）；
 │                      当前用户每个 Firefox 配置文件的 user.js 写 relay_only
 │                      浏览器锁定开着时（有 browser-proxy.json），按内核现在的端口重新固定，见下
 ├─ 3. killswitch_install.ps1   见第 6 节
 ├─ 3b. 桌面快捷方式    「ExitLock 恢复网络」：以管理员身份运行 off.ps1
 └─ 4. acceptance.ps1   验收 1-8、12（界面上的普通验收 1-9）；带 -SkipAcceptance 时跳过
```

在托盘或概览里重新开启保护时，会带上 `-SkipAcceptance`：
- 规则写入后（约 10 秒）就算完成。经代理链的一次 204 要 2 秒多，所以开启前只测一次（在后台，和文件夹检查、preflight、记录设置同时进行），写入规则后经 TUN 和经代理端口的两次同时测。
- 托盘程序随后以普通权限在后台运行同一份普通验收（通常不到 1 分钟），用气泡提示结果。
- 验收约占整个部署四分之三的时间，而且只检查、不改动任何东西，放到后台不影响保护本身。
- 部署向导第一次部署时，仍在部署里跑完验收。

### 浏览器锁定（`scripts/browser_proxy.ps1`，可选，默认关闭）

托盘「防泄漏」下的「浏览器」一行开启。开启后浏览器只能经本机内核的代理端口联网，没有直连的退路：

- Chrome、Edge、Brave：机器策略 `ProxySettings` = `{"ProxyMode":"fixed_servers","ProxyServer":"127.0.0.1:<端口>","ProxyBypassList":"<local>;10.0.0.0/8;172.16.0.0/12;192.168.0.0/16;169.254.0.0/16;100.64.0.0/10"}`。
- Firefox：机器策略 `HKLM\SOFTWARE\Policies\Mozilla\Firefox\Proxy`（`Mode=manual`、`Locked=1`、`HTTPProxy`、`UseHTTPProxyForAllProtocols=1`、`Passthrough` 同上）。
- 绕过名单和断网保护放行的局域网范围相同，路由器后台、NAS 照常直连。域名交给内核解析，浏览器不再自己查 DNS。
- 内核停止或卡住时浏览器打不开网页；即使 TUN、路由或过滤规则失效，浏览器也不会用真实 IP 连出去。它只护浏览器，其他程序仍靠 TUN 和断网保护。

开启时要求内核正在监听端口（否则浏览器会立即断网），并把各浏览器原来的值记入 `C:\Program Files\ExitLock\browser-proxy.json`（只记一次），复制一份 `browsers.ps1` 给自愈任务用。之后：

| 时机 | 做什么 |
|---|---|
| 关闭保护并退出（`stop_core.ps1`） | 内核停掉后还原原来的值，记录保留，浏览器恢复直连 |
| 开启保护（`deploy.ps1` 2b） | 按记录重新固定，端口以 `core-host.txt` 为准 |
| 自愈任务（3c） | 保护开着时，策略缺失或被改就写回 |
| 托盘「取消固定」（`-Off`）、恢复到部署前（`restore.ps1` 0a） | 还原原来的值并删除记录 |

浏览器重启后才读到策略的变化。验收 12 在锁定开着时一并检查策略。

任何一步失败都会 `exit 1` 并在 `deploy.log` 写 `FAIL:` 原因；断网保护自己的失败会自动撤掉已写入的规则。托盘程序的部署向导和「断网保护」开关调用的都是这同一套脚本。

## 9. 回滚与状态文件

| 文件 | 写入者 | 用途 |
|---|---|---|
| `C:\Program Files\ExitLock\backup-path.txt` | deploy（只写一次） | 部署前的记录，`restore.ps1` 用它还原浏览器的 QUIC 策略 |
| `...\off.flag` | off | 存在时 watchdog 不工作 |
| `...\browser-proxy.json` | browser_proxy -On | 浏览器锁定开着；端口和各浏览器原来的代理策略，`-Off` 和 `restore.ps1` 据此还原并删除 |
| `...\core-host.txt` | core_install | 内置内核的程序路径、TUN 网卡名、代理端口、计划任务 |
| `...\verge-autostart.txt` | core_install | 装有 Clash Verge 时，它原来的开机自启；`restore.ps1` 据此还原 |
| `...\watchdog.log`、`killswitch-install.log`、`killswitch-off.log`、`core-install.log` | 各脚本 | 运行记录；诊断包会带上 |
| `...\firewall-*.json` | 0.4 及更早版本的 install | 旧防火墙方案的原始状态；升级时用来恢复，之后不再使用 |
| `%USERPROFILE%\exitlock-backup\deploy-<时间>\` | backup | `state.json`（不含节点和密码）和 `deploy.log` |

“只写一次”是刻意的：重复部署时机器已经处于保护状态，如果重新记录，就会把“已加固”当成“原始状态”。

- `off.ps1`：只撤销断网保护（过滤规则、自愈任务），内置内核照常运行，流量照常走代理。
- `restore.ps1`：在 off 的基础上，删除内核的计划任务和程序（`C:\ProgramData\ExitLock\core` 中的配置保留），还原浏览器的 QUIC 和定位设置；装有 Clash Verge 的，恢复它的开机自启和服务。

## 10. 验收是怎么“证明”的

`acceptance.ps1` 全程用**普通权限** + `curl.exe --noproxy '*'`（不走任何代理环境变量，模拟最普通的程序），并且通过内置内核的控制接口（`127.0.0.1:47897`，带密钥）订阅实时日志，抓取每个请求实际命中的 `规则 → 出口链`。所以它不只看“返回了什么 IP”，还看“内核确实把它分到了哪个出口”：

- 3：`www.baidu.com` 命中国内名单 → `DIRECT`，且 myip 显示中国。
- 4：ipify / ipinfo / httpbin 三个独立来源看到同一个 IP，国家不是 CN/HK/MO。
- 5：fake-ip 生效、没有 AAAA、DoH 连接本身走海外出口。
- 6：直接请求 IP `1.1.1.1`（不经 DNS）也命中 `MATCH → Overseas`，说明 TUN 接管了纯 IP 流量。
- 8：22 条过滤规则和开机副本都在（普通权限按固定键读取），并实际发起一个绑定物理网卡、绕过 TUN 的连接，必须被拒绝。
- 12：UDP 用 STUN 测（`scripts/stun.ps1`）。国内 STUN 由脚本（PowerShell，不是 ExitLock.exe）发，必须没有回应：STUN 常用端口除 ExitLock.exe 外一律拒绝，且规则排在国内直连规则之前；海外 STUN 按域名、按真实 IP、绑物理网卡绕 TUN、走 IPv6 各发一次，只能没有回应或看到住宅 IP。3-6 都是 TCP，测不出 ⑧ 那种 UDP 直连。

`disruptive.ps1` 用**真故障**验证：通过内核 API 把 `Jump` 切到 `Dead`（9；只用住宅没有跳板，改为在脚本自己的临时 WFP 会话里加一条规则挡住住宅服务器地址，测完会话结束、规则消失）、停止计划任务 `ExitLockCore` 让 TUN 消失（10）、强制结束内核并等自愈任务自己把它拉起来（13），每次都测完立刻恢复并等到 204。

托盘程序在验收之外持续检测：每 5 分钟用 STUN 查海外 UDP，每 30 分钟做一次端到端的 DNS 泄漏测试（bash.ws：经代理访问一次性域名，看是哪些 DNS 服务器去解析了它们），结果显示在主界面的「防泄漏」一栏。判定方法见 [`acceptance.md`](acceptance.md)。

## 11. 已知局限

- **局域网放行**：同一局域网里如果有别的设备做代理/网关，程序仍可经它出去。这是为了打印机、NAS 等可用而做的取舍。
- **浏览器 WebRTC**：Chrome、Edge、Brave 用机器策略（只发经代理的 UDP；Brave 读取同名的 Chromium 策略，位于 `HKLM\SOFTWARE\Policies\BraveSoftware\Brave`），Firefox 没有对应的企业策略，改为在 `user.js` 里设 `media.peerconnection.ice.relay_only`（只经 TURN 中继）。代价是在 Firefox 里，没有配置 TURN 服务器的网页通话可能连不上。设置在部署（或关闭再开启保护）时写入；之后新建的 Firefox 配置文件、其他 Windows 用户的 Firefox，以及其他 Chromium 内核浏览器（如 360、QQ 浏览器）没有这项设置：它们绑定物理网卡的 UDP 仍被断网保护拦掉，去海外 STUN 的 UDP 被规则 ⑧ 拒绝，国内 STUN 在常用端口上也被规则 ⑧ 拒绝；规则未覆盖的其他端口上的国内 STUN 服务器仍能拿到真实 IP。托盘程序发现装有 360、QQ 浏览器、搜狗、Vivaldi 或 Opera 时，在 WebRTC 一行提醒这一点并建议改用 Chrome、Edge 或 Firefox。
- **直连程序**按程序路径放行，绕过代理、使用真实 IP，这正是它的用途；放行后该程序的全部流量都不受断网保护限制。Windows 目录下的程序（svchost、powershell 等会替其他程序联网）、WebView2 网页组件（msedgewebview2.exe，同理）、代理软件和 ExitLock 自己的程序不能加入。程序换了安装位置需要重新添加；通过其他进程联网的程序，那些进程也要分别添加。
- **UDP 应用**（ToDesk、Steam、部分游戏）：程序经 TUN 去海外的 UDP 被规则 ⑧ 拒绝（住宅不支持 UDP），程序自己直连的 UDP 被断网保护拦。把程序设为直连程序（或关掉断网保护）只恢复后者：它自己绑定物理网卡发出的连接可以通过，经 TUN 的海外 UDP 仍然不通。
- **管理员级恶意程序**不在防护范围内：拿到管理员权限的程序可以删掉过滤规则。放行内核是按程序路径匹配的：内核在 `C:\Program Files\ExitLock\core`，只有管理员能改，普通进程无法替换被放行的 exe。
- 原需求里的 `isp.ac` DNS 泄漏 API 已失效（NXDOMAIN），验收 5 改用内核日志证据；端到端的 DNS 泄漏测试由托盘程序做，见 [`acceptance.md`](acceptance.md)。

更多审计过程中发现并修复的问题见 [`audit-findings.md`](audit-findings.md)（其中关于 Windows 防火墙的条目属于 0.4 及更早的版本）。
