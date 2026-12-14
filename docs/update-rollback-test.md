# 在自己电脑上测试更新回滚

[English](update-rollback-test.en.md)

0.14.0 起，托盘里的「更新到 vX」在复制失败、或新版本启动后立即出错退出时，会自动还原到原来的版本；0.15.0 起，新版本启动时出错停住（例如停在错误对话框上）、60 秒内没能启动完成，也会还原。这篇说明怎样在自己的电脑上把这套逻辑真实跑一遍：

- **不动真实安装**：程序文件夹（如 `D:\ExitLock`）、`%APPDATA%\ExitLock` 里的数据、真实的 `update.log` 都不会被改；
- **不需要新的 GitHub 发布**：不下载任何东西；
- 前提：已装好 ExitLock 0.14.0（内置内核、断网保护开启）。

## 原理

点「更新」时，ExitLock 会写一个 `apply.ps1` 并交给 PowerShell 执行，然后自己退出。`apply.ps1` 依次：

1. 等 ExitLock 退出（等它释放单实例互斥体 `Local\ExitLockTray`，最多 3 分钟）；
2. 把程序文件夹（不含其中的 `data\`）备份到 `<数据文件夹>\update-backup\v<旧版本>`，只保留最近一份；
3. 用 robocopy 把新版本复制到程序文件夹；
4. 启动新的 `ExitLock.exe`（托盘里的更新带上参数 `--after-update "<数据文件夹>\update-started.txt"`）。新版本在托盘完全启动后把自己的版本号写进这个文件；在此之前出错时直接以非 0 代码退出，不弹出错误窗口。60 秒内写入了版本号、或以代码 0 退出，算成功；在此之前以非 0 代码退出、或 60 秒内两者都没有（这时结束新版本的进程），算作失败。（0.14.x 写出的脚本只看新版本是否在 20 秒内以非 0 代码退出；从 0.14.0 更新到 0.15.0 时用的还是这种脚本。）
5. 第 3 步或第 4 步失败时，把备份复制回去，再启动旧版本；
6. 每一步写一行到 `<数据文件夹>\update.log`，下次启动的 ExitLock 读最后一条结果，弹出气泡提示。

`ExitLock.exe` 有两个隐藏的命令行开关，专门用来测试这一段（回归测试 `app\test.ps1` 也是这样做的）：

| 开关 | 作用 |
|---|---|
| `--apply-script <out.ps1> <src> <dst> <dataDir> <from> <tag> <pid> [startArgs [startSeconds]]` | 写出与真实更新完全相同的 `apply.ps1`，但路径换成你给的：`src` 新版本文件夹，`dst` 程序文件夹，`dataDir` 数据文件夹（`update.log` 和 `update-backup` 写在这里），`from` 旧版本（不带 v，如 `0.14.0`），`tag` 新版本（带 v，如 `v0.14.1`），`pid` 要等它退出的进程号，`startArgs` 启动新旧 ExitLock 时附加的参数，`startSeconds` 新版本最多可用多少秒完成启动（0.15.0 起；默认 60） |
| `--update-result <update.log> <out>` | 把「下次启动会怎样报告这次更新」写到 `out`（不会在日志里标记“已读”）；有结果时退出代码 0，没有时 1 |

这两个开关只写文件就退出，不显示界面，也不会和正在运行的托盘冲突。

测试里的 `src` 和 `dst` 都是临时文件夹，其中的 `ExitLock.exe` 是 **`cmd.exe` 的副本**：`apply.ps1` 用 `startArgs` 启动它，`/c exit 0` 就是“正常启动”，`/c exit 3` 就是“启动后立即以代码 3 退出”。`cmd.exe` 不会写 `update-started.txt`，所以这里的“正常启动”靠的是以代码 0 退出。

> 不要把真正的 `ExitLock.exe` 复制进测试文件夹来代替 `cmd.exe`：回滚后 `apply.ps1` 会再启动一次“旧版本”，参数不对时它会以托盘方式从临时文件夹运行，并把「开机自动启动」改指向那个临时文件夹。

## 第 0 步：准备（托盘可以先开着）

打开 **Windows PowerShell**（不需要管理员），整段粘贴。先把第一行改成你自己的路径：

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

显示的版本号应以 `0.14.0` 开头。

再整段粘贴下面三个函数（只是定义，粘贴后不会执行任何操作）：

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

每个测试情况的文件夹结构（`<情况>` 是 `ok`、`crash` 或 `locked`）：

```
%TEMP%\ExitLock-rollback-test\<情况>\
├─ ExitLock\               ← 模拟“已安装的程序文件夹”(dst)：version.txt = old version，data\mine.txt = mine
├─ new\ExitLock\           ← 模拟“下载解压后的新版本”(src)：version.txt = new，多一个 only-in-new.txt
├─ AppData-ExitLock\       ← 模拟 %APPDATA%\ExitLock(dataDir)：update.log 和 update-backup\v0.14.0 写在这里
├─ apply.ps1               ← 你的 ExitLock 0.14.0 生成的更新脚本
└─ result.txt              ← --update-result 的输出
```

## 第 1 步：退出托盘（保持保护）

`apply.ps1` 第一件事是等 `Local\ExitLockTray` 被释放，**进程号不能跳过这一步**（进程号只用于之后再等最多 30 秒）。托盘开着时，脚本会白等 3 分钟然后放弃（见后文「忘了退出托盘会怎样」），所以运行 `apply.ps1` 之前必须先退出托盘：

1. 右键托盘里的 ExitLock 盾牌图标 →「退出 ExitLock」；
2. 弹出「ExitLock · 退出 ExitLock？」时，选 **「保持保护并退出」**（不要选「关闭保护并退出」）。

内置内核由系统任务运行，断网保护由系统负责，托盘退出后照常上网、照常受保护。确认托盘已退出：

```powershell
try { ([Threading.Mutex]::OpenExisting('Local\ExitLockTray')).Dispose(); 'ExitLock is still running' } catch { 'ExitLock has exited' }
```

应显示 `ExitLock has exited`。（只有运行 `apply.ps1` 需要托盘已退出；`ExitLock.exe --apply-script` 和 `--update-result` 不受托盘影响，开着时也能用。）

下面四种情况一共约 1 分钟；运行时可能会闪过黑色的命令行窗口，那是代替 ExitLock.exe 的 `cmd.exe`。

## 情况 1：正常更新

```powershell
$c1 = New-UpdateCase 'ok' '/c exit 0'
'generated: ' + $c1.Gen
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $c1.Ps
'apply.ps1 exit code: ' + $LASTEXITCODE
Show-UpdateCase $c1
```

预期（时间、用户名路径和 robocopy 后的数字会不同）：

```
generated: 0
apply.ps1 exit code: 0
== program folder: C:\Users\你\AppData\Local\Temp\ExitLock-rollback-test\ok\ExitLock
  version.txt        : new
  scripts\deploy.ps1 : # new
  only-in-new.txt    : True
  data\mine.txt      : mine
== backup: C:\Users\你\AppData\Local\Temp\ExitLock-rollback-test\ok\AppData-ExitLock\update-backup\v0.14.0
  version.txt        : old version
  ExitLock.exe       : True
  data\              : False
== update.log
  2026-12-14 10:00:01 update 0.14.0 -> v0.14.1: waiting for ExitLock to exit
  2026-12-14 10:00:02 update 0.14.0 -> v0.14.1: backed up v0.14.0 to C:\Users\你\...\ok\AppData-ExitLock\update-backup\v0.14.0
  2026-12-14 10:00:02 update 0.14.0 -> v0.14.1: OK (robocopy 3)
== --update-result (exit 0)
  ok=True rolledBack=False to= from=0.14.0 target=v0.14.1 detail=robocopy 3 named=True
```

`generated` 不是 0 时：64 表示这个 ExitLock.exe 还没有 `--apply-script` 开关（早于 0.14.0），2 表示进程号没写对。

要点：程序文件夹换成了新文件；`data\mine.txt` 没被动；备份里是旧文件、不含 `data\`。`OK (robocopy N)` 里 N 在 0–7 之间都表示复制成功（常见 1 或 3，3 = 有复制 + 目标里有新版本没有的 `data\`）。

## 情况 2：新版本启动后立即出错退出（退出代码 3）

```powershell
$c2 = New-UpdateCase 'crash' '/c exit 3'
'generated: ' + $c2.Gen
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $c2.Ps
'apply.ps1 exit code: ' + $LASTEXITCODE
Show-UpdateCase $c2
```

预期：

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

（用 0.14.x 的 ExitLock.exe 生成脚本时，这两处是 `within 20 s`。）

要点：复制本身成功了（`OK` 行），但新版本在完成启动之前以代码 3 退出，于是备份被复制回去（`version.txt`、`deploy.ps1` 又是旧的），日志最后一行是 `ROLLED BACK to v0.14.0 (...)`。`only-in-new.txt` 还在，这是预期的：回滚只把旧文件复制回去，不删除新版本多出来的文件。

真实情况下，下次启动的 0.14.0 会弹出气泡：

- 标题：**更新未成功，已还原到 v0.14.0**
- 内容：新版本启动后很快退出（退出代码 3）。已还原到 v0.14.0，节点和设置均已保留。点击打开发布页，可查看说明或手动下载新版本。

## 情况 3：复制失败（文件被占用）

这里在当前窗口里以只读共享方式打开 `version.txt`：备份可以读它，但新版本无法覆盖它。必须整段一起粘贴，`finally` 会在结束后松开文件。

```powershell
$c3 = New-UpdateCase 'locked' '/c exit 0'
'generated: ' + $c3.Gen
$lock = [IO.File]::Open((Join-Path $c3.Dst 'version.txt'), 'Open', 'Read', 'Read')
try { & $ps51 -NoProfile -ExecutionPolicy Bypass -File $c3.Ps; 'apply.ps1 exit code: ' + $LASTEXITCODE } finally { $lock.Dispose() }
Show-UpdateCase $c3
```

robocopy 会重试 10 次、每次等 1 秒，所以这一步约 10–15 秒没有输出，属正常。预期：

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

要点：没有 `OK` 行，新版本根本没被启动；robocopy 的数字 ≥ 8 表示有文件没复制成功（常见 9 或 11）。已复制过去的 `deploy.ps1` 被还原成旧的。真实情况下的气泡：

- 标题：**更新未成功，已还原到 v0.14.0**
- 内容：部分文件未能复制（robocopy 11），可能正被其他程序占用。已还原到 v0.14.0，节点和设置均已保留。点击打开发布页，可查看说明或手动下载新版本。

## 情况 4：新版本启动后停住（0.15.0 起）

模拟新版本既没有完成启动、也不退出（例如停在错误对话框上）：`cmd.exe` 等 30 秒，而这里把启动时限设为 10 秒（第三个参数；真实更新是 60 秒）。需要 0.15.0 或更高版本的 ExitLock.exe 生成脚本。

```powershell
$c4 = New-UpdateCase 'hang' '/c ping -n 30 127.0.0.1 >nul' 10
'generated: ' + $c4.Gen
& $ps51 -NoProfile -ExecutionPolicy Bypass -File $c4.Ps
'apply.ps1 exit code: ' + $LASTEXITCODE
Show-UpdateCase $c4
```

约 10 秒后，预期与情况 2 相同，只是 `update.log` 和 `--update-result` 中的原因是 `did not finish starting within 10 s`：新版本的进程被结束，备份被复制回去。（回滚后再启动的“旧版本”同样是等 30 秒的 `cmd.exe`，它会自己结束。）真实情况下的气泡：

- 标题：**更新未成功，已还原到 v0.14.0**
- 内容：新版本启动后没能正常运行起来（可能停在了错误上），已被结束。已还原到 v0.14.0，节点和设置均已保留。点击打开发布页，可查看说明或手动下载新版本。

## 第 2 步：重新打开 ExitLock，清理

```powershell
Start-Process -FilePath $exe
```

（或双击 `D:\ExitLock\ExitLock.exe` / 桌面快捷方式。）因为测试只写了临时文件夹，打开后**不会**出现任何更新气泡。确认概览里断网保护仍为开启。

删除测试文件夹：

```powershell
Remove-Item -LiteralPath $root -Recurse -Force
```

确认真实安装没被动过（可选）：

```powershell
Test-Path -LiteralPath (Join-Path $env:APPDATA 'ExitLock\update-backup')
if (Test-Path -LiteralPath (Join-Path $env:APPDATA 'ExitLock\update.log')) { Get-Content -LiteralPath (Join-Path $env:APPDATA 'ExitLock\update.log') -Tail 5 }
```

`update-backup` 一般为 `False`（只有 0.14.0 起写出的更新脚本才做备份）；如果是 `True`，那是以前某次应用内更新留下的，修改时间不会是今天。`update.log` 的最后几行里不应出现今天测试的 `0.14.0 -> v0.14.1`。

## 忘了退出托盘会怎样

`apply.ps1` 会安静地等 3 分钟（可按 Ctrl+C 中止），然后：

```
... update 0.14.0 -> v0.14.1: waiting for ExitLock to exit
... update 0.14.0 -> v0.14.1: FAILED (ExitLock did not exit within 3 minutes; nothing was copied)
```

退出代码 1，程序文件夹和备份都没有变化（备份在等待之后才做，所以没有 `update-backup`）。`--update-result` 输出 `ok=False rolledBack=False to= from=0.14.0 target=v0.14.1 detail=ExitLock did not exit within 3 minutes; nothing was copied named=True`。真实更新里对应的气泡是「更新未完成，仍为 v0.14.0」/「ExitLock 未能在 3 分钟内退出，没有复制任何文件。点击打开发布页，可手动下载新版本并解压覆盖。」退出托盘后重新运行该情况即可。

## 正式更新到 0.14.1

发布 0.14.1 后：

1. 托盘右键「更新到 v0.14.1…」，或主界面左栏「更新到 v0.14.1」，或「设置」→「关于」→「检查更新」；
2. 对话框「ExitLock · 更新到 v0.14.1？」→「下载并更新」，等下载窗口「正在下载 ExitLock v0.14.1」走完；
3. 托盘图标消失几秒后重新出现。

**成功**：气泡标题「已更新到 v0.14.1」，内容「ExitLock 已重新启动，节点和设置均已保留。」（约 8 秒）。「设置」→「关于」显示 0.14.1，「记录」页当天有「ExitLock 已更新到 0.14.1」。`%APPDATA%\ExitLock\update.log` 末尾：

```
... update 0.14.0 -> v0.14.1: waiting for ExitLock to exit
... update 0.14.0 -> v0.14.1: backed up v0.14.0 to C:\Users\你\AppData\Roaming\ExitLock\update-backup\v0.14.0
... update 0.14.0 -> v0.14.1: OK (robocopy 1)
... result seen by 0.14.1
```

（robocopy 后的数字 0–7 都表示复制成功。）

**回滚**：气泡标题「更新未成功，已还原到 v0.14.0」（警告图标，约 15 秒，点击打开发布页），内容按原因不同：

| update.log 最后的结果行 | 气泡内容开头 |
|---|---|
| `ROLLED BACK to v0.14.0 (exited with code N within 60 s)`（0.14.x 的脚本：`within 20 s`） | 新版本启动后很快退出（退出代码 N）。 |
| `ROLLED BACK to v0.14.0 (did not finish starting within 60 s)`（0.15.0 起） | 新版本启动后没能正常运行起来（可能停在了错误上），已被结束。 |
| `ROLLED BACK to v0.14.0 (robocopy N)` | 部分文件未能复制（robocopy N），可能正被其他程序占用。 |
| `ROLLED BACK to v0.14.0 (could not start: ...)` | 新版本无法启动。 |

之后都接「已还原到 v0.14.0，节点和设置均已保留。点击打开发布页，可查看说明或手动下载新版本。」其后一行是 `result seen by 0.14.0`。如果新版本先报告了成功、随后又没能完成启动（60 秒内；0.14.x 的脚本：20 秒内以错误退出），会先后看到「已更新到」和「更新未成功」两个气泡，以后一个为准。

**未完成**（没有复制任何文件）：标题「更新未完成，仍为 v0.14.0」，例如 `FAILED (backup robocopy N; nothing was copied)` →「无法备份当前版本，没有复制任何文件。」

没看到气泡（例如开了勿扰/专注助手）时，以 `update.log` 为准：

```powershell
Get-Content -LiteralPath (Join-Path $env:APPDATA 'ExitLock\update.log') -Tail 6
```

如果 `%APPDATA%\ExitLock` 不可写，ExitLock 会改用程序文件夹里的 `data\`，这时日志和备份在 `D:\ExitLock\data\` 下。

**新版本运行一段时间后才出问题**（它已完成启动、写入了 `update-started.txt` 之后；0.14.x 的脚本：超过 20 秒之后，自动回滚不会触发）：备份仍在 `%APPDATA%\ExitLock\update-backup\v0.14.0`，可以手动退回——先按第 1 步退出托盘（保持保护），再：

```powershell
robocopy (Join-Path $env:APPDATA 'ExitLock\update-backup\v0.14.0') 'D:\ExitLock' /E
Start-Process -FilePath 'D:\ExitLock\ExitLock.exe'
```

这与自动回滚做的事相同：只还原程序文件夹，节点和设置不受影响。备份只保留最近一份，下一次更新时会被替换。
