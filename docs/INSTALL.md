# 安装

[English](INSTALL.en.md) | 中文

一般情况下直接运行 `ExitLock.exe`，按部署向导操作即可（见 README 的[安装与部署](../README.md#安装与部署)）。这里是不经过向导、用脚本逐步安装的方法，适合想看清每一步的人。

## 前置

- Windows 11（Windows 10 22H2+ 也可）
- 管理员权限
- 发布包解压到固定位置，例如 `D:\ExitLock`（下面的命令都在这个文件夹里运行）
- 住宅 SOCKS5（`host:port:用户名:密码`），和/或跳板节点的分享链接
- 先选连接方式：
  - **链式代理**（推荐）：本机 → 跳板节点 → 住宅。需要跳板节点（Hysteria2 / VLESS+REALITY 等）和住宅。
  - **只用住宅**：本机 → 住宅。不要跳板；住宅服务商要支持直接连。SOCKS5 不加密，账号密码和访问的域名会明文经过本地网络，服务商能看到你的真实 IP。
  - **只用跳板**（还没有住宅）：本机 → 跳板 → 网站。只要跳板节点，网站看到的是跳板的 IP；以后在「管理节点」里加住宅。
- v2rayN 等别的代理软件先退出：它们的虚拟网卡和系统代理会抢走流量。装有 Clash Verge 不必卸载，第 3 步会退出它并关闭它的开机自启。

## 步骤

### 1. 生成分流配置

新建一个文本文件 `nodes.txt`，每行一项：

```
mode=chain
jump=hysteria2://...
residential=host:port:用户名:密码
```

`mode` 为 `chain`（链式代理）、`direct`（只用住宅）或 `jump`（只用跳板，不写 `residential`）；`jump` 最多两行。然后：

```powershell
.\ExitLock.exe --make-profile "$PWD\nodes.txt" "$PWD\guard.yaml" | Out-Null
.\ExitLock.exe --make-core-config "$PWD\guard.yaml" "$PWD\config.yaml" | Out-Null
```

第一条生成分流配置 `guard.yaml`，第二条在它上面加上内核自己需要的设置（代理端口 7897、带密钥的本机 API、虚拟网卡 ExitLock），写成 `config.yaml`；要用别的端口，在末尾再加一个端口号参数。出错时同一文件夹里会有 `guard.yaml.error.txt` 或 `config.yaml.error.txt`。

也可以手写：模板在 `config/guard.example.yaml`（链式代理）和 `config/guard.direct.example.yaml`（只用住宅），替换所有 `<...>`。`<RESIDENTIAL_IP>` 是住宅服务器的地址：本机有程序直接连它（AdsPower 等）时，这条规则让它走跳板（只用住宅模板里是 `DIRECT`），否则会被 `MATCH` 送回住宅自己。

`nodes.txt` 和两个 yaml 都含有密码，用完请删除，不要提交到 git。

### 2. 取得你的账户 SID

在**普通**（非管理员）PowerShell 中运行：

```powershell
(whoami /user /fo csv | ConvertFrom-Csv).SID
```

记下输出（`S-1-5-21-...`）：内核的配置文件夹会给这个账户写权限，「管理节点」改节点时要用到。

### 3. 安装内置内核

管理员 PowerShell：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\core_install.ps1 -ConfigFile "$PWD\config.yaml" -ProfileFile "$PWD\guard.yaml" -UserSid S-1-5-21-...
```

它会把内核复制到 `C:\Program Files\ExitLock\core`，配置放到 `C:\ProgramData\ExitLock\core`，注册并启动计划任务 ExitLockCore（开机时以系统身份运行），等虚拟网卡 ExitLock 和代理端口就绪。装有 Clash Verge 时先退出它（窗口、服务和内核），关闭其开机自启，并把它的服务改为手动启动。第一次启动时内核会下载规则集，可能要等一两分钟。

确认：

```powershell
Get-NetAdapter -Name ExitLock | Select Status
Get-ScheduledTask -TaskName ExitLockCore | Select State
curl.exe -s -o NUL -w "%{http_code}\n" https://www.google.com/generate_204
```

### 4. 开启保护

同一个管理员 PowerShell：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\deploy.ps1 -Mode chain -UserSid S-1-5-21-...   # 只用跳板用 -Mode jump，只用住宅用 -Mode direct
```

它会做 preflight（内置内核在运行、虚拟网卡已连接、海外能通）→ 记录当前的系统设置 → 浏览器 WebRTC 设置（Chrome、Edge、Brave 策略，Firefox 的 user.js）→ 断网保护（WFP 过滤规则和两个自愈任务）→ 桌面「ExitLock 恢复网络」快捷方式 → 验收。

之后运行 `ExitLock.exe`：它识别已完成的部署，直接显示状态，并设为开机自启。

### 5. 验收

`scripts/acceptance.ps1` 跑 1-8 和 12（普通权限，不断网）；`-Mode chain|direct|jump` 让测试 2 核对连接方式。
破坏性验收用管理员权限运行 `scripts/disruptive.ps1`：切到不可用的节点、停止内核、强制结束内核后等自愈任务恢复（脚本的 9、10、13），会短暂断网，每步测完自动恢复。托盘程序的「验收」页可以直接运行这两组：界面上的普通验收 1-9 对应脚本的 1-8 和 12，破坏性验收 1-3 对应 9、10、13。详见 `docs/acceptance.md`。

### 6. 回滚

- 临时关闭断网保护（内核继续运行）：`C:\Program Files\ExitLock\off.ps1`
- 恢复到部署前（删除过滤规则、自愈任务和内核的计划任务）：`C:\Program Files\ExitLock\restore.ps1`
- 断网时：`docs/emergency.md`

## 注意

- 断网保护会阻断普通程序的直连；ToDesk、Steam 等应用可能无法使用。可以在托盘程序的「直连程序」里单独放行它们（它们会使用真实 IP），或临时关闭保护。
- 内核由计划任务运行，退出托盘程序不会停止内核，流量照常走代理。
- 不要把带凭据的配置提交到 git。
