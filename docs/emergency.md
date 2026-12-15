# 断网急救

适用于 ExitLock 0.5 及以后的版本（WFP 断网保护）。建议部署完成后把这一页拍照存在手机上。

## 先判断原因

断网保护的作用就是：代理不通时，整台电脑断网，任何程序都不能绕过代理、用真实 IP 上网。所以「开着 ExitLock 上不了网」，多数情况是代理本身出了问题（代理内核、跳板节点或住宅代理），保护在正常工作。

代理内核是 ExitLock 的**内置内核**，由计划任务 ExitLockCore 运行，退出 ExitLock 不影响它。

请按下面的顺序处理，前一步能解决就不必做后一步。重启电脑**不会**解除断网保护：过滤规则在开机时就生效，这是有意的设计。

## 1. 让代理内核恢复，等 1 分钟

等待约 1 分钟。自愈任务每分钟检查一次，内核停止或无响应时会自动重新启动它。也可以立即在 ExitLock 左栏「遇到问题」页点击「重启内核」（或「设置 → 代理内核」中的「重启内核」），在管理员确认（UAC）中点「是」。

0.15.0 及以前用 Clash Verge 或其他客户端部署、还没有「改用内置内核」的电脑：打开原来的客户端（Clash Verge 等），确认已开启虚拟网卡（TUN）模式，等 1 分钟。

内核和虚拟网卡（TUN）恢复后，网络会自动恢复。也可以在 ExitLock 的「管理节点」里测速并换一个跳板或住宅出口。

## 2. 在 ExitLock 里关闭断网保护

主界面「概览」里关掉「断网保护」开关，或左栏「遇到问题」→「关闭断网保护…」，在管理员确认（UAC）中点「是」。

关闭后，代理断开时程序会直接用真实 IP 上网。问题解决后重新打开开关即可恢复保护。

只想临时上网一会儿时，可以改用「概览」里的「暂停…」：到时间后保护会自动恢复。

## 3. ExitLock 打不开时：桌面快捷方式

双击桌面上的「ExitLock 恢复网络」，在 UAC 中点「是」。它以管理员身份运行 `C:\Program Files\ExitLock\off.ps1`，不依赖托盘程序。

快捷方式不在时，以管理员身份打开「终端」或「Windows PowerShell」，运行同一个脚本：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\off.ps1"
```

## 4. 脚本无法运行时：程序自带的紧急开关

如果 PowerShell 被安全软件拦截，或 `off.ps1` 报错，运行 ExitLock 程序文件夹里的（会自己请求管理员权限）：

```
D:\ExitLock\ExitLock.exe --wfp-remove
```

把 `D:\ExitLock` 换成你存放 ExitLock 的文件夹。它会让自愈任务停止工作、删除自愈任务，然后删除全部过滤规则。

## 5. 程序文件也找不到时：手动删除

以管理员身份打开「Windows PowerShell」，逐行运行：

```powershell
# 让自愈任务停手，再结束并删除它们
New-Item -ItemType File -Path 'C:\Program Files\ExitLock\off.flag' -Force | Out-Null
schtasks /end /tn ExitLock; schtasks /delete /tn ExitLock /f
schtasks /end /tn ExitLockRepair; schtasks /delete /tn ExitLockRepair /f

# 用安装时留下的 wfp.cs 删除过滤规则（返回删除的条数）
Add-Type -Path 'C:\Program Files\ExitLock\wfp.cs'
[ExitLockWfp.Guard]::Remove()
```

## 6. 彻底回到部署前

主界面「设置」→「恢复到部署前…」，或在管理员 PowerShell 中运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\restore.ps1"
```

它会删除过滤规则、自愈任务和内置内核的计划任务，还原浏览器的 QUIC 和定位设置，以及浏览器锁定前的代理设置；装有 Clash Verge 的，恢复它的开机自启和服务。浏览器设置按 `C:\Program Files\ExitLock\backup-path.txt` 记录的首次备份还原；也可以指定备份目录：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\restore.ps1" -BackupRoot "$env:USERPROFILE\exitlock-backup\deploy-<时间>"
```

## 6a. 只有浏览器打不开网页

开启了「浏览器」一行的锁定、内核又没有运行时，浏览器会断网（这是有意的：不用真实 IP 连出去）。先在托盘里重启内核或「取消固定」。托盘打不开时，在管理员 PowerShell 中运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\ExitLock\restore.ps1"
```

只想去掉浏览器锁定、别的不动，可以手动删掉这几项策略（会同时丢掉锁定前浏览器自己的代理策略，一般没有），然后重启浏览器：

```powershell
Remove-ItemProperty 'HKLM:\SOFTWARE\Policies\Google\Chrome','HKLM:\SOFTWARE\Policies\Microsoft\Edge','HKLM:\SOFTWARE\Policies\BraveSoftware\Brave' -Name ProxySettings -ErrorAction SilentlyContinue
Remove-Item 'HKLM:\SOFTWARE\Policies\Mozilla\Firefox\Proxy' -Recurse -ErrorAction SilentlyContinue
Remove-Item 'C:\Program Files\ExitLock\browser-proxy.json' -ErrorAction SilentlyContinue
```

## 7. 仍然无法上网

- 用手机热点查找资料。
- 网络恢复后，在 ExitLock「遇到问题」里导出诊断包，附在 [GitHub Issues](https://github.com/liuyun-c/ExitLock/issues) 中。诊断包不含节点配置，密码、节点地址和用户名已替换，公网 IP 只保留前两段。

## 附：从 0.4 及更早版本升级的电脑

0.4 及更早的版本用 Windows 防火墙实现断网保护（三个配置文件出站默认阻断，加规则组 `ExitLock`）。第 2、3、6 步会一并恢复这些设置。如果只剩防火墙还在阻断，在管理员 PowerShell 中**按顺序**运行（先放行再删规则，顺序反过来会彻底断网）：

```powershell
Set-NetFirewallProfile -Profile Domain,Private,Public -DefaultOutboundAction Allow
Remove-NetFirewallRule -Group ExitLock -ErrorAction SilentlyContinue
```
