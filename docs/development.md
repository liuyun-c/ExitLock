# 开发与发布

[English](development.en.md) | 中文

构建、回归测试和截图的命令见 README 的[从源码构建](../README.md#从源码构建)。

## 持续集成

每次推送都会由 GitHub Actions 编译并运行回归测试，再在一次性的 Windows 虚拟机上真实断网测试一遍（`app\e2e.ps1`，只在 GitHub 托管的机器上运行）：装好后停掉内核，确认 HTTPS、直连 IP、TCP 和 DNS 都出不去，内核能自己恢复，关闭保护和还原后不留下任务和文件；另一轮先装 ClashGuard 0.12.1，再确认新版能完整接管。截图也会用示例数据重新渲染（中英文各一套），在 Actions 页面手动运行 build 并勾选 screenshots，会把这次渲染的截图提交到所在分支。推送 `v*` 标签时自动打包并上传到对应的 Release。发布前，维护者在本机用自己的私钥运行 `app\sign-release.ps1 -Tag vX.Y.Z`，为 zip 生成签名文件并上传；应用内更新只安装签名有效的版本。如有代码签名证书，构建前设置 `EXITLOCK_SIGN_PFX`（.pfx 文件）和 `EXITLOCK_SIGN_PASSWORD`，`build.ps1` 会用 signtool（Windows SDK）为 ExitLock.exe 本身签名，SmartScreen 便不再警告；未设置时 exe 保持未签名。

## 发布新版本（维护者）

在 `app\ExitLock.csproj` 中提高 `<Version>`，提交并推送到 main，然后在本机的仓库目录运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File app\release.ps1 -DryRun   # 只做检查，不打标签、不上传、不发布
powershell -NoProfile -ExecutionPolicy Bypass -File app\release.ps1           # 发布（发布前询问；加 -Yes 不询问）
```

`release.ps1` 先检查：已安装并登录 GitHub CLI（`gh`，`sign-release.ps1` 也用它）、当前在 main 分支、没有未提交的修改、与 origin/main 是同一个提交、标签 `v<Version>` 在本地和 GitHub 上都不存在且没有同名 Release、版本号高于最新发布的版本、签名私钥存在、这个提交在 main 上的 CI 已通过（仍在运行时等它结束，失败则停止）。然后推送标签，每 20 秒查看一次标签的 CI（最长 40 分钟，`-TimeoutMinutes` 可改），等草稿 Release 和 zip 出现后运行 `app\sign-release.ps1 -Tag v<Version>` 签名并上传 .sig，确认签名已在 Release 上，列出版本、文件和大小、链接，确认后把草稿发布为最新版本。标签推送之后任何一步失败，脚本都会说明此时的状态（标签、CI、草稿、zip 和签名）并给出继续的命令：排除问题后（CI 失败时在 GitHub 上重新运行失败的任务）运行 `app\release.ps1 -Resume -Tag v<Version>`，从等待 CI 处继续；在询问时回答 N 也可以之后用同一命令发布。

**在 GitHub 上自动签名并发布：** 把签名私钥的内容存为仓库的 Actions 机密（Settings → Secrets and variables → Actions → New repository secret，名称 `EXITLOCK_SIGNING_KEY`，值为 `release-signing-key.xml` 的全部文本）后，推送 `v<Version>` 标签即可：编译、测试和两种端到端测试全部通过后，CI 的 release 任务用这个私钥签名草稿上的 zip、上传 .sig 并发布为最新版本。私钥只在签名那一步的环境变量中，不写入磁盘、不出现在日志或产物里。发布说明取自 `docs/releases/v<Version>.md`（没有时由 GitHub 按提交生成；草稿上已手写的说明会保留）。想先检查再手动发布，把仓库变量 `EXITLOCK_RELEASE_DRAFT` 设为 `true`，CI 只签名、保留草稿。没有设置这个机密时，仍按上面的方式在本机签名发布；设置之后 `release.ps1` 也可以继续用，它会看到 CI 已发布并结束。私钥存在 GitHub 上意味着 GitHub 账号被盗时可能被拿去签名假更新：请为账号开启两步验证，并在本机离线保留一份私钥。

发布前想在自己电脑上确认更新的回滚（复制失败或新版本启动即退出时还原旧版本）是否正常，不必发新版本，也不会动到已安装的程序：见 [`update-rollback-test.md`](update-rollback-test.md)。
