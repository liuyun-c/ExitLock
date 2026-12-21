# 验收

托盘程序左栏的「验收」页可以直接运行两组验收，并逐项显示最近一次的结果；下面是脚本本身的说明。

界面上按组重新编号：**普通验收 1-9** 对应脚本的 1-8 和 12（不断网），**破坏性验收 1-3** 对应脚本的 9、10、13（会短暂断网）。脚本、日志和诊断包仍使用 1-13 的编号，本文也按脚本编号说明。

`scripts/acceptance.ps1` 跑 1-8 和 12（普通权限，不断网）；9、10、13 由管理员运行 `scripts/disruptive.ps1`。`-Mode chain|direct|jump` 让测试 2 核对连接方式（默认 `auto`：都接受，日志里写 `mode=chain|direct|jump`）。

| # | 项目 | 期望 |
|---|---|---|
| 1 | 内置内核已安装（`core-host.txt` 中 `kind=builtin`）、计划任务 `ExitLockCore` 未禁用（普通权限读不到任务时以内核进程在运行代替）；规则模式/TUN/IPv6 off/strict-route/mixed/hijack | PASS |
| 2 | 最后规则 `MATCH` 指向唯一海外组；组内只有住宅 SOCKS5（可以有几个，此时组必须是 `select`、连法一致）；无 DIRECT；链式代理有 `dialer-proxy`，只用住宅没有。组里还可以有住宅所经过的跳板组（管理节点的「直连」选项）；用「直连」部署的配置组里只有跳板组（里面要有验收 9 用的 `Dead` 节点）。正在用直连时照样通过，详情里注明网站看到的是跳板的 IP | PASS |
| 3 | 国内直连，myip 显示中国；核心日志 `loyalsoldier-direct -> DIRECT` | PASS |
| 4 | ipify/ipinfo/httpbin 三源一致，country 不是 CN/HK/MO；核心日志 `DomainSuffix(claude.ai) -> 海外出口` | PASS |
| 5 | fake-ip/无 AAAA/DoH；DoH 查询的连接日志走海外出口 | PASS |
| 6 | 1.1.1.1 trace 出口=住宅，loc 不是 CN；核心日志 `Match -> 海外出口` | PASS |
| 7 | 安装段无 FAIL，off.flag 不存在 | PASS |
| 8 | ExitLock 的 WFP 过滤规则全部就位（含开机副本；设置了直连程序时，直连放行规则和它的开机副本条数一致）；绑定物理网卡、绕过 TUN 的连接被过滤规则拒绝；两个自愈任务都在。旧版防火墙方案留下的规则只记录条数 | PASS |
| 12 | 海外 UDP：国内 STUN 对脚本（非 ExitLock.exe）也没有回应（STUN 规则对除 ExitLock 自己的检测以外的程序拒绝 STUN 常用端口，且排在国内直连规则之前）；海外 STUN 按域名、按真实 IP、绑物理网卡、IPv6 都没回应或只看到住宅 IP；Chrome、Edge 的 WebRTC 策略、QuicAllowed=0 和 Firefox 的 relay_only 设置就位 | PASS |
| 9 | 死节点：claude/ipify 失败、baidu 200、无 DIRECT 回退 | PASS |
| 10 | 停止内置内核（TUN 消失）：普通 curl 被拦（exit 6/7/28） | PASS |
| 13 | 强制结束内核：普通 curl 被拦；自愈任务 150 秒内把内核拉起来并恢复 204 | PASS |

界面编号对照：普通验收 1-8 = 脚本 1-8，普通验收 9 = 脚本 12；破坏性验收 1、2、3 = 脚本 9、10、13。（11 是 0.15.0 及以前配合 Clash Verge 时的「退出界面后流量仍经代理」，已不再使用。）

## 破坏性验收：9、10、13

`scripts/disruptive.ps1`（管理员权限）依次完成三项，每步测完自动恢复：

- 13：强制结束 `exitlock-mihomo`（模拟崩溃），等 `ExitLock` 网卡消失后普通 curl 必须 exit 6/7/28；之后不由脚本启动，等自愈任务（每分钟一次）自己把内核拉起来并恢复 204，150 秒内没恢复判失败，脚本再自己启动计划任务 `ExitLockCore`。
- 9：自动识别模式。链式代理：经内置内核的 API（`config.yaml` 的 `external-controller` 和 `secret`）把跳板组切到死节点（`Dead`/`死节点`）→ claude/ipify 失败、baidu 200 → 自动切回。只用住宅：没有跳板可切，在脚本自己的临时 WFP 会话里加一条过滤规则挡住住宅服务器地址，模拟住宅挂掉 → 同样检查 → 删除（脚本退出时会话结束，规则也随之消失）。住宅是域名时用 223.5.5.5 解析真实 IP（TUN 下系统 DNS 返回的是 fake-ip）；日志只写地址个数，不写 IP。
- 10：持有自愈任务的启动互斥锁 `Global\ExitLockCoreStart`（期间自愈任务不会启动内核），停止计划任务 `ExitLockCore` 并结束内核 → 网卡消失、curl exit 6/7/28 → 启动计划任务并等 204，再释放锁。

三项都会短暂断网，脚本每步都会自动恢复；加 `-Only 9|10|13` 单独跑，日志在 `scripts/disruptive.log`。组名会自动识别（住宅 `dialer-proxy` 指向的组，或 `跳板`/`Jump`；死节点 `死节点`/`Dead`），其他名字用 `-JumpGroup <组> -DeadNode <节点>`；`config/guard.example.yaml` 已自带 `Dead`（`127.0.0.1:1`）。旧版本留下的防火墙测试规则（组 `ExitLockTest`）会在跑 9 时先清掉。

保护已关闭或暂停中时，过滤规则不在，停止或结束内核会让程序直接用真实 IP 联网，所以脚本不运行，各项记为 SKIP 并写明原因。还没有改用内置内核的旧部署（0.15.0 及以前配合 Clash Verge 或其他客户端）同样记为 SKIP。

## 测试 12：海外 UDP 不漏真实 IP

`acceptance.ps1` 在 8 之后跑，用 `scripts/stun.ps1` 发 STUN Binding 请求（RFC 5389）。STUN 服务器回报它看到的公网地址，浏览器的 WebRTC 就是这样拿到地址交给网页的。

- **国内 STUN**（`stun.miwifi.com`、`stun.qq.com`、`stun.chat.bilibili.com`）：脚本自己（PowerShell，不是 ExitLock.exe）发，应当都没有回应。规则里 STUN 常用端口对除 ExitLock.exe 以外的程序一律拒绝，且这条规则排在国内直连规则（`bilibili.com` 等）之前；任何一个有回应，说明 STUN 规则缺失或排在直连规则后面（如 `stun.chat.bilibili.com` 先命中 `DOMAIN-SUFFIX,bilibili.com,DIRECT`），回应里的地址就是真实 IP（和测试 3 的 myip 一起作为“真实 IP”集合）。ExitLock.exe 自己的检测不受这条规则限制，仍用国内 STUN 服务器作对照。
- **海外，按域名**（`stun.l.google.com:19302`、`stun.cloudflare.com:3478`，系统解析拿到 fake-ip，和浏览器一样）。
- **海外，按真实 IP**：用 DoH（经海外出口）查到 Cloudflare STUN 的真实地址再发，走规则里的 IP 匹配。
- **绕 TUN**：同一个真实地址，socket 绑定物理网卡的 IPv4 并设 `IP_UNICAST_IF`，模拟程序绕过 TUN；断网保护在时应该超时或被拒。
- **IPv6**：网卡有公网 IPv6（2000::/3）时，直接用 IPv6 发给 Google STUN 的真实 AAAA 地址；TUN 只管 IPv4，所以必须没有回应。没有公网 IPv6 时记 `ipv6=no-ipv6`。
- **浏览器设置**（`deploy.ps1` 通过 `scripts/browsers.ps1` 写入）：
  - Chrome：`HKLM\SOFTWARE\Policies\Google\Chrome\WebRtcIPHandling` 必须是 `disable_non_proxied_udp`；
  - Edge：`HKLM\SOFTWARE\Policies\Microsoft\Edge\WebRtcLocalhostIpHandling` 必须是 `disable_non_proxied_udp`；
  - Brave（只在已安装时计入）：`HKLM\SOFTWARE\Policies\BraveSoftware\Brave\WebRtcIPHandling` 必须是 `disable_non_proxied_udp`，`QuicAllowed` 也必须是 `0`；
  - Chrome、Edge：两者的 `QuicAllowed`（DWORD）都必须是 `0`，关闭 QUIC：海外 UDP 被规则拒绝，开着 QUIC 时网页要先等 QUIC 失败才改用 TCP，打开明显变慢；
  - Firefox：没有管 WebRTC 的企业策略，所以在当前用户每个配置文件（`%APPDATA%\Mozilla\Firefox\profiles.ini` 里列出的）的 `user.js` 中写 `user_pref("media.peerconnection.ice.relay_only", true);`，所有配置文件都要有。没有装 Firefox 时这一条不计。

判定：国内 STUN 任何一个有回应 → FAIL；任何一个海外探测回应里的地址属于“真实 IP”集合、或者和测试 4 的住宅 IP 不同 → FAIL；IPv6 有回应 → FAIL；任何一个浏览器设置不对 → FAIL。其余 PASS：国内 STUN 都被拒绝，海外 UDP 没回应（被规则拒绝）或只看到住宅 IP。

为什么需要这一项：住宅 SOCKS5 是 `udp: false`。mihomo 匹配规则时，规则指向的代理不支持 UDP 就跳过这条规则，全部跳过后用 `DIRECT`；内核本身是断网保护放行的，所以测试 1-8 全过的机器上，QUIC（HTTP/3）、WebRTC 也会用真实 IP 连海外网站。模板里的 UDP 规则（`AND,((NETWORK,UDP),(DST-PORT,123),...),DIRECT`、`AND,((NETWORK,UDP),(GEOSITE,geolocation-!cn)),REJECT`、`AND,((NETWORK,UDP),(DST-PORT,3478-...),(NOT,((PROCESS-NAME,ExitLock.exe)))),REJECT`、`MATCH` 前的 `NETWORK,UDP,REJECT`）把去海外的 UDP 改成拒绝，国内 STUN 端口也拒绝；STUN 规则必须排在国内直连规则之前。旧配置 FAIL 时打开托盘的「管理节点」或「一键补齐」，它会自动补上这几条并调整位置，点「保存并生效」。

托盘程序也会做同样的检查（只有按域名的国内对照和海外两项，最多 5 分钟一次，点「立即检查」马上查；连国内对照都没回应时 1 分钟后重测，最多连续 3 次），结果在主界面「断网保护」卡片的「防泄漏 · WebRTC」一行；漏了会把整体状态变成红色的“检测到泄漏”。

## 托盘的 DNS 泄漏检测

除了测试 5，托盘程序每 30 分钟做一次端到端的 DNS 泄漏测试，结果在「防泄漏 · DNS」一行：

- 向 [bash.ws](https://bash.ws) 申请一个一次性 ID，经 TUN 访问几个 `<n>.<ID>.bash.ws`（和普通程序一样走 fake-ip、按规则交给代理），再取回 bash.ws 的权威 DNS 记录到的解析服务器列表。
- 解析服务器里有中国大陆的 → 判为泄漏（整体状态变红）；和出口不在同一个国家 → 提示（部分网站会据此判断用了代理）；正常情况下解析发生在出口一侧，服务器和出口同属一个国家。
- 同时用一个随机域名查本机 DNS：返回 `198.18.0.0/15` 里的地址，说明查询被内核接管（fake-ip），没有直接发给运营商的 DNS。
- bash.ws 只看到海外出口的 IP（和任何网站看到的一样）。出口变化、泄漏或测试失败时会更快重查。

## 说明

- 判断有没有漏：国内站（百度、B 站、`ippure.com`）显示国内 IP 是正常的；海外站才应该显示美国住宅 IP。推荐用 https://ipsuper.com 看 IP 类型（原生/家宽）、归属地和 WebRTC；旧标签页可能缓存 IP，用无痕窗口或硬刷新。
- 测试 3/4/5/6 会从内置内核 API 的 `/logs` 抓取 `match 规则 using 出口` 行并写进 `acceptance.log`；API 不可用时显示 `log=n/a`，不判失败。
- 原清单里的 `https://isp.ac/dns-leak-test` 已失效：`isp.ac` 解析为 NXDOMAIN（域名不存在），无法调用。DNS 侧改用“DoH 查询的连接必须走海外出口”的核心日志证据；这个核心版本即使 debug 级别也不记录逐域名 DNS 查询。
- 出口检查：ExitLock 概览的「各网站看到的出口」最直接（经代理查询）；ipsuper 首页的搜索框可能记住上次查询的值，不代表当前出口，用无痕窗口或点 × 清空；`https://cf.ipsuper.com/cdn-cgi/trace` 可看站点后端实际看到的 `ip=` / `loc=`。
- 测试 8 的 task 检查在普通用户下可能读不到 SYSTEM 任务（`C:\Windows\System32\Tasks\ExitLock` Access denied）；脚本用 5 分钟内的 `watchdog.log` 作为证据。
