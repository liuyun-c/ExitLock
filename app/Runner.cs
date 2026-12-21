using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>One of the repo's PowerShell scripts, as the tray runs it.</summary>
    sealed class ScriptAction
    {
        public string Key;
        public string Title;
        public string Script;
        public string Args = "";
        public bool Elevated;
        public string Running;
        public string Success;
        public string Failure;
        public bool ParseTests;
        public bool MustNotInterrupt; // touches the firewall: never let the user close mid-run
        /// <summary>
        /// The same step through the ExitLockQuick task, without the administrator prompt (scripts\quick.ps1):
        /// pause-5|15|30|60, resume or core-restart; null for none. When the task is not there, or refuses
        /// (a longer or a 7th pause in a day, a pause already running), the run goes through the prompt as before.
        /// </summary>
        public string Quick;

        /// <summary>
        /// The quick actions are set up on this PC: quick.ps1 in the guard dir of a built-in install (the
        /// task comes with it from 开启保护 or 更新自愈任务). Whether the user may run the task shows only when it runs.
        /// </summary>
        public static bool QuickReady
        {
            get
            {
                try
                {
                    string host = Path.Combine(Paths.GuardDir, "core-host.txt");
                    return File.Exists(Path.Combine(Paths.GuardDir, "quick.ps1")) && File.Exists(host) &&
                           Regex.IsMatch(File.ReadAllText(host), @"(?m)^\s*kind\s*=\s*builtin\s*$") && !File.Exists(Paths.OffFlag);
                }
                catch { return false; }
            }
        }

        /// <summary>A pause of <paramref name="minutes"/> goes without the administrator prompt (none running now, at most an hour).</summary>
        public static bool QuickPause(int minutes)
        {
            return (minutes == 5 || minutes == 15 || minutes == 30 || minutes == 60) && QuickReady && !File.Exists(Paths.PauseFile);
        }

        static string RepoScript(string name)
        {
            return Paths.ScriptsDir == null ? null : Path.Combine(Paths.ScriptsDir, name);
        }

        /// <summary>PowerShell single-quoted literal.</summary>
        public static string Quote(string s) { return "'" + s.Replace("'", "''") + "'"; }

        public static ScriptAction Disruptive()
        {
            return new ScriptAction
            {
                Key = "disruptive", Title = L.T("破坏性验收", "Disruptive acceptance"), Script = RepoScript("disruptive.ps1"),
                Elevated = true, MustNotInterrupt = true, ParseTests = true,
                Running = L.T("正在运行破坏性验收：依次模拟出口失效、内核停止、内核意外退出。期间会短暂断网，每项结束后自动恢复，约需 2-5 分钟…", "Running the disruptive acceptance: a dead exit, a stopped core and the core quitting unexpectedly, one after another. The network drops for short spells and comes back after each one; about 2-5 minutes…"),
                Success = L.T("破坏性验收全部通过：出口失效、内核停止或意外退出时，均不会暴露真实 IP。", "The disruptive acceptance passed: a dead exit, a stopped core or a core that quits never exposes the real IP."),
                Failure = L.T("有项目未通过，请查看日志中的 restored= 行；如网络未恢复，请按「遇到问题」页的步骤处理。", "Some checks failed. See the restored= lines in the log; if the network did not come back, follow the steps on the Help page."),
            };
        }

        public static ScriptAction Off()
        {
            return new ScriptAction
            {
                // The guard dir's off.ps1; this version's own when it is missing (filters put in by an
                // install that was cut short before it copied its helpers).
                Key = "off", Title = L.T("关闭断网保护", "Turn protection off"),
                Script = File.Exists(Paths.OffScript) || RepoScript("killswitch_off.ps1") == null ? Paths.OffScript : RepoScript("killswitch_off.ps1"),
                Elevated = true, MustNotInterrupt = true,
                Running = L.T("正在关闭断网保护，删除 ExitLock 的过滤规则…", "Turning protection off: removing ExitLock's filters…"),
                Success = L.T("断网保护已关闭，过滤规则已删除。\n请注意：此后代理一旦断开，程序会直接使用真实 IP 联网。如为误操作，请点击下方的「重新开启保护」。", "Protection is off and its filters are gone.\nNote: from now on, programs use your real IP as soon as the proxy drops. If this was a mistake, click Turn protection back on below."),
                Failure = L.T("关闭未完成，请查看日志中的 FAIL 行。如仍无法上网，请按「遇到问题」页的步骤处理。", "Turning off did not finish; see the FAIL lines in the log. If you still cannot get online, follow the steps on the Help page."),
            };
        }

        /// <param name="mode">auto, chain or direct (acceptance test 2 checks the profile matches)</param>
        /// <param name="quick">
        /// Leave the acceptance (usually under a minute of the run) to the caller, which runs it quietly
        /// afterwards: protection is on as soon as the filters are in.
        /// </param>
        /// <param name="core">deploy.ps1 -Core: keep (default) or builtin</param>
        public static ScriptAction On(string mode = "auto", bool quick = false, string core = CoreHost.KeepArg)
        {
            return new ScriptAction
            {
                Key = "on", Title = L.T("开启断网保护", "Turn protection on"),
                Script = RepoScript("deploy.ps1"),
                Args = "-Mode " + mode + " -Core " + core + " -UserAppData " + Quote(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) +
                       " -UserSid " + Quote(FolderAcl.UserSid) + (quick ? " -SkipAcceptance" : ""),
                Elevated = true, MustNotInterrupt = true, ParseTests = true,
                Running = quick
                    ? L.T("正在开启断网保护（检查 → 备份 → 浏览器 WebRTC 设置 → 写入过滤规则），约需 10 秒…", "Turning protection on (checks → backup → browser WebRTC settings → filters); about 10 seconds…")
                    : L.T("正在开启断网保护（备份 → 浏览器 WebRTC 设置 → 写入过滤规则 → 普通验收），约需 30 秒…", "Turning protection on (backup → browser WebRTC settings → filters → acceptance); about 30 seconds…"),
                Success = quick
                    ? L.T("断网保护已开启。\n普通验收正在后台运行（通常不到 1 分钟，不断网），如有未通过的项目将发出提醒。", "Protection is on.\nThe acceptance tests now run in the background (usually under a minute, no outage); you are told if any fail.")
                    : L.T("断网保护已开启，普通验收全部通过。", "Protection is on, and the acceptance passed."),
                Failure = L.T("未能全部完成，请查看下方标红的项目和日志中的 FAIL 行。\n如仅验收未通过，断网保护本身可能已开启。", "Not everything finished; see the items in red below and the FAIL lines in the log.\nIf only the acceptance failed, protection itself may already be on."),
            };
        }

        /// <summary>
        /// 关闭保护并退出 (the quit dialog): protection off (off.ps1), then the built-in core stopped and
        /// its TUN gone, so this PC goes online directly (scripts\stop_core.ps1). Exit 4: protection is
        /// off, but the TUN is still up.
        /// </summary>
        public static ScriptAction OffAndStopCore()
        {
            return new ScriptAction
            {
                Key = "offquit", Title = L.T("关闭保护并停止内核", "Turn protection off and stop the core"),
                Script = RepoScript("stop_core.ps1"),
                Args = "-OffScript " + Quote(Paths.OffScript) + " -UserSid " + Quote(FolderAcl.UserSid),
                Elevated = true, MustNotInterrupt = true,
                Running = L.T("正在关闭断网保护并停止内置内核（停止代理）…", "Turning protection off, then stopping the built-in core (the proxy)…"),
                Success = L.T("断网保护和内置内核均已关闭，本机现在直接上网（真实 IP）。重新开启保护时内核会一并启动。", "Protection and the built-in core are both off; this PC now goes online directly (your real IP). Turning protection on starts the core again."),
                Failure = L.T("未全部完成，请查看日志中的 FAIL 行。", "Not everything finished; see the FAIL lines in the log."),
            };
        }

        public static ScriptAction Restore()
        {
            return new ScriptAction
            {
                Key = "restore", Title = L.T("恢复到部署前", "Restore the pre-install state"), Script = Paths.RestoreScript, Elevated = true, MustNotInterrupt = true,
                // This version's wfp.cs, for when the guard dir has lost its own (restore.ps1 step 3).
                Args = Paths.ScriptsDir == null ? "" : "-ScriptsDir " + Quote(Paths.ScriptsDir),
                Running = L.T("正在恢复到部署前的状态…", "Restoring the state from before the install…"),
                Success = L.T("已恢复到部署前的状态，ExitLock 的过滤规则和自愈任务均已移除。", "The pre-install state is back; ExitLock's filters and watchdog tasks are removed."),
                Failure = L.T("恢复未完成，请查看日志中的 FAIL 行；如无法上网，请按「遇到问题」页的步骤处理。", "The restore did not finish; see the FAIL lines in the log. If you cannot get online, follow the steps on the Help page."),
            };
        }

        /// <summary>
        /// 内置内核: puts ExitLock's own core in place and starts it with <paramref name="configFile"/>
        /// (scripts\core_install.ps1), the way a client's service would.
        /// </summary>
        public static ScriptAction CoreInstall(string configFile, string profileFile)
        {
            return new ScriptAction
            {
                Key = "core-install", Title = L.T("安装内置内核", "Install the built-in core"), Script = RepoScript("core_install.ps1"),
                Args = "-ConfigFile " + Quote(configFile) + " -ProfileFile " + Quote(profileFile) +
                       (CoreHost.BundledCore() != null ? " -CoreSource " + Quote(CoreHost.BundledCore()) : "") +
                       " -UserSid " + Quote(FolderAcl.UserSid) + " -UserAppData " + Quote(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)),
                Elevated = true, MustNotInterrupt = true,
                Running = L.T("正在安装内置内核：", "Installing the built-in core: ") + (Paths.FindClashVergeExe() != null ? L.T("退出 Clash Verge、", "Clash Verge quit, ") : "") +
                          L.T("写入配置、注册开机任务、启动内核并开启虚拟网卡（TUN），约需 10-30 秒…", "the config, a start-up task, then the core with its virtual adapter (TUN); about 10-30 seconds…"),
                Success = L.T("内置内核已安装并启动，虚拟网卡（TUN）已连接。", "The built-in core is installed and running, and its virtual adapter (TUN) is connected."),
                Failure = L.T("安装未完成，请查看日志中的 FAIL 行。", "The install did not finish; see the FAIL lines in the log."),
            };
        }

        /// <summary>
        /// The setup wizard's built-in core in one administrator run (scripts\setup_builtin.ps1): the install
        /// (core_install.ps1, the arguments of <see cref="CoreInstall"/>), a wait until the wizard writes "go"
        /// to <paramref name="goFile"/> once the core passes its checks, then protection (deploy.ps1, the
        /// arguments of <see cref="On"/>). <paramref name="stageFile"/> tells the wizard where it stands.
        /// Exit 20 (<see cref="SetupNotProtected"/>): the core is installed, protection not turned on (the
        /// wizard closed, or the core not ready in time).
        /// </summary>
        public static ScriptAction SetupBuiltin(string configFile, string profileFile, string mode, string stageFile, string goFile)
        {
            return new ScriptAction
            {
                Key = "setup-builtin", Title = L.T("安装内置内核并开启保护", "Install the built-in core and turn protection on"), Script = RepoScript("setup_builtin.ps1"),
                Args = "-ConfigFile " + Quote(configFile) + " -ProfileFile " + Quote(profileFile) +
                       (CoreHost.BundledCore() != null ? " -CoreSource " + Quote(CoreHost.BundledCore()) : "") +
                       " -UserSid " + Quote(FolderAcl.UserSid) + " -UserAppData " + Quote(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) +
                       " -Mode " + mode + " -Core builtin -StageFile " + Quote(stageFile) + " -GoFile " + Quote(goFile),
                Elevated = true, MustNotInterrupt = true, ParseTests = true,
                Running = L.T("正在安装内置内核，内核就绪后开启断网保护（只需一次管理员确认）：", "Installing the built-in core, then turning protection on once it is ready (one administrator approval): ") +
                          (Paths.FindClashVergeExe() != null ? L.T("退出 Clash Verge、", "Clash Verge quit, ") : "") +
                          L.T("安装并启动内核 → 等待虚拟网卡、外网测试和分流规则集 → 写入过滤规则 → 普通验收，约需 3-5 分钟…", "the core installed and started → its virtual adapter, the overseas test and the rule sets awaited → the filters → acceptance; about 3-5 minutes…"),
                Success = L.T("内置内核已安装，断网保护已开启，普通验收全部通过。", "The built-in core is installed, protection is on, and the acceptance passed."),
                Failure = L.T("未能全部完成，请查看下方标红的项目和日志中的 FAIL 行。\n如内核已安装而保护未开启（退出码 20），可在向导中点击「开启保护」；如仅验收未通过，断网保护本身可能已开启。", "Not everything finished; see the items in red below and the FAIL lines in the log.\nIf the core is installed but protection is not on (exit code 20), click Turn protection on in the wizard; if only the acceptance failed, protection itself may already be on."),
            };
        }

        /// <summary>
        /// 改用内置内核 (an install of 0.15.0 or earlier that guarded Clash Verge's core): the built-in core
        /// installed with <paramref name="configFile"/> and protection turned on again, in one administrator
        /// run (scripts\setup_builtin.ps1 -Move). The filters let the new core out as soon as it is recorded.
        /// The acceptance is the caller's, quietly afterwards.
        /// </summary>
        public static ScriptAction MoveToBuiltin(string configFile, string profileFile)
        {
            return new ScriptAction
            {
                Key = "core-move", Title = L.T("改用内置内核", "Move to the built-in core"), Script = RepoScript("setup_builtin.ps1"),
                Args = "-Move -ConfigFile " + Quote(configFile) + " -ProfileFile " + Quote(profileFile) +
                       (CoreHost.BundledCore() != null ? " -CoreSource " + Quote(CoreHost.BundledCore()) : "") + UserArgs + " -Mode auto -Core builtin",
                Elevated = true, MustNotInterrupt = true, ParseTests = true,
                Running = L.T("正在改用内置内核（只需一次管理员确认）：", "Moving to the built-in core (one administrator approval): ") +
                          (Paths.FindClashVergeExe() != null ? L.T("退出 Clash Verge 并关闭其开机自启、", "Clash Verge quit with its start at login off, ") : "") +
                          L.T("安装并启动内置内核 → 过滤规则改为放行内置内核 → 重新开启断网保护，约需 1 分钟，期间网络保持保护…", "the built-in core installed and started → the filters let it out instead → protection on again; about a minute, protected throughout…"),
                Success = L.T("已改用内置内核，断网保护已开启。\n普通验收正在后台运行，如有未通过的项目将发出提醒。Clash Verge 已不再需要，可自行卸载。", "The built-in core is in use and protection is on.\nThe acceptance runs in the background; you are told if anything fails. Clash Verge is no longer needed and can be uninstalled."),
                Failure = L.T("未能全部完成，请查看日志中的 FAIL 行。断网保护的过滤规则未删除，真实 IP 不会泄漏；如无法上网，请在「设置」中点击「重新运行部署向导」。", "Not everything finished; see the FAIL lines in the log. The protection filters stay, so the real IP does not leak; if you cannot get online, click Run the setup wizard again in Settings."),
            };
        }

        /// <summary>setup_builtin.ps1's exit code: the core is installed, protection was not turned on.</summary>
        public const int SetupNotProtected = 20;

        /// <summary>设置 → 内核 → 更新内核: a newer core, checked against the config first; the old one comes back if it does not start.</summary>
        public static ScriptAction CoreUpdate(string exe, string sha256)
        {
            return new ScriptAction
            {
                Key = "core-update", Title = L.T("更新内置内核", "Update the built-in core"), Script = RepoScript("core_install.ps1"),
                Args = "-Update -CoreSource " + Quote(exe) + " -Sha256 " + sha256, Elevated = true, MustNotInterrupt = true,
                Running = L.T("正在更新内置内核：校验配置后替换并重启内核，期间网络会中断数秒…", "Updating the built-in core: the config is checked, then the core is swapped and restarted; the network drops for a few seconds…"),
                Success = L.T("内置内核已更新并重新启动。", "The built-in core is updated and running again."),
                Failure = L.T("更新未完成，内置内核保持原版本，请查看日志中的 FAIL 行。", "The update did not finish and the built-in core keeps its version; see the FAIL lines in the log."),
            };
        }

        /// <summary>The signed-in user's SID and AppData\Roaming (an elevated run may see an administrator's): the user whose Clash Verge start at login is turned off, and whose data folder is ExitLock's.</summary>
        static string UserArgs
        {
            get { return " -UserSid " + Quote(FolderAcl.UserSid) + " -UserAppData " + Quote(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)); }
        }

        /// <summary>设置 → 内核 → 重启内核: the built-in core's task stopped and started again (the network drops for a moment).</summary>
        public static ScriptAction CoreRestart()
        {
            return new ScriptAction
            {
                Key = "core-restart", Title = L.T("重启内置内核", "Restart the built-in core"), Script = RepoScript("core_install.ps1"),
                Args = "-Restart", Elevated = true, MustNotInterrupt = true, Quick = "core-restart",
                Running = L.T("正在重启内置内核，网络会中断数秒…", "Restarting the built-in core; the network drops for a few seconds…"),
                Success = L.T("内置内核已重新启动。", "The built-in core is running again."),
                Failure = L.T("重启未完成，请查看日志。自愈任务会在 1-2 分钟内自动启动内核。", "The restart did not finish; see the log. The watchdog starts the core within 1-2 minutes."),
            };
        }

        public static ScriptAction Acceptance()
        {
            return new ScriptAction
            {
                Key = "acceptance", Title = L.T("普通验收", "Acceptance"),
                Script = RepoScript("acceptance.ps1"),
                Args = "-Mode auto", Elevated = false, ParseTests = true,
                Running = L.T("正在运行普通验收（不断网），通常不到 1 分钟…", "Running the acceptance (the network stays up); usually under a minute…"),
                Success = L.T("普通验收全部通过。", "The acceptance passed."),
                Failure = L.T("有项目未通过，请查看下方标红的项目。", "Some checks failed; see the items in red below."),
            };
        }

        /// <summary>"5 分钟", "1 小时": how long a pause lasts.</summary>
        public static string Duration(int minutes)
        {
            if (minutes % 60 == 0) return L.T(minutes / 60 + " 小时", minutes / 60 + (minutes == 60 ? " hour" : " hours"));
            return L.T(minutes + " 分钟", minutes + " minutes");
        }

        /// <summary>
        /// 暂停保护: removes the filters until <paramref name="minutes"/> from now; the SYSTEM watchdog
        /// puts them back then (scripts\pause.ps1).
        /// </summary>
        public static ScriptAction Pause(int minutes)
        {
            string at = DateTime.Now.AddMinutes(minutes).ToString("HH:mm");
            return new ScriptAction
            {
                Key = "pause", Title = L.T("暂停断网保护", "Pause protection"), Script = RepoScript("pause.ps1"),
                Args = "-Minutes " + minutes, Elevated = true, MustNotInterrupt = true,
                Quick = minutes == 5 || minutes == 15 || minutes == 30 || minutes == 60 ? "pause-" + minutes : null,
                Running = L.T("正在暂停断网保护 " + Duration(minutes) + "，删除过滤规则…", "Pausing protection for " + Duration(minutes) + ": removing the filters…"),
                Success = L.T("断网保护已暂停，约 " + at + " 自动恢复。\n暂停期间代理一旦断开，程序会直接使用真实 IP 联网。需要提前结束时，点击「立即恢复」。",
                              "Protection is paused and comes back on at about " + at + ".\nUntil then, programs use your real IP as soon as the proxy drops. Click Resume now to end the pause early."),
                Failure = L.T("暂停未完成，断网保护保持开启。请查看日志中的 FAIL 行。", "The pause did not go through, and protection stays on. See the FAIL lines in the log."),
            };
        }

        /// <summary>
        /// 更新自愈任务: copies this version's helper scripts (the watchdog, wfp.cs, off.ps1...) into
        /// the admin-only guard dir and runs the watchdog once (scripts\pause.ps1 -Helpers). An update
        /// of the app does not touch them, so the tasks run the old code until this or 开启保护.
        /// </summary>
        public static ScriptAction UpdateHelpers()
        {
            return new ScriptAction
            {
                Key = "helpers", Title = L.T("更新自愈任务", "Update the watchdog"), Script = RepoScript("pause.ps1"),
                Args = "-Helpers -UserSid " + Quote(FolderAcl.UserSid), Elevated = true, MustNotInterrupt = true,
                Running = L.T("正在将自愈任务和应急脚本更新为当前版本，并检查过滤规则…", "Bringing the watchdog and the emergency scripts up to this version, then checking the filters once…"),
                Success = L.T("自愈任务已更新为当前版本，断网保护正常生效。", "The watchdog is up to date, and protection is on as before."),
                Failure = L.T("更新未完成，请查看日志中的 FAIL 行。断网保护不受影响，自愈任务继续以旧版本运行。", "The update did not finish; see the FAIL lines in the log. Protection is not affected, and the watchdog keeps running the old version."),
            };
        }

        public static ScriptAction Resume()
        {
            return new ScriptAction
            {
                Key = "resume", Title = L.T("恢复断网保护", "Resume protection"), Script = RepoScript("pause.ps1"),
                Args = "-Resume", Elevated = true, MustNotInterrupt = true, Quick = "resume",
                Running = L.T("正在恢复断网保护，重新写入过滤规则…", "Resuming protection: putting the filters back…"),
                Success = L.T("断网保护已恢复：代理断开时会自动断网。", "Protection is back on: the network is cut whenever the proxy drops."),
                Failure = L.T("恢复未完成，请查看日志中的 FAIL 行。自愈任务每分钟重试一次；如几分钟后仍未恢复，请关闭后重新开启「断网保护」。",
                              "Protection did not come back; see the FAIL lines in the log. The watchdog tries again every minute. If it is still off after a few minutes, turn protection off and on again."),
            };
        }

        /// <summary>设置 → 收紧权限: only administrators, SYSTEM and this user may change the program folder.</summary>
        public static ScriptAction HardenFolder(string dir)
        {
            return new ScriptAction
            {
                Key = "harden", Title = L.T("收紧程序文件夹权限", "Tighten the program folder's permissions"), Script = RepoScript("harden_appdir.ps1"),
                Args = "-Dir " + Quote(dir) + " -UserSid " + Quote(FolderAcl.UserSid), Elevated = true,
                Running = L.T("正在收紧程序文件夹的权限：管理员和系统完全控制，当前账户可以修改，其他账户只能读取和运行…", "Tightening the program folder's permissions: full control for administrators and SYSTEM, change for your account, read and run for everyone else…"),
                Success = L.T("程序文件夹的权限已收紧：其他账户只能读取和运行其中的文件，无法修改。", "The program folder's permissions are tightened: other accounts can only read and run its files, not change them."),
                Failure = L.T("未完成，请查看日志中的 FAIL 或 REFUSED 行。", "It did not finish; see the FAIL or REFUSED lines in the log."),
            };
        }

        /// <summary>
        /// 定位 → 关闭定位: Windows' location service off for the PC, the Chrome and Edge policies, and
        /// geo.enabled false in user.js of each Firefox profile of the user in <paramref name="appData"/>.
        /// </summary>
        public static ScriptAction LocationOff(string appData)
        {
            return new ScriptAction
            {
                Key = "location", Title = L.T("关闭定位", "Turn off location"), Script = RepoScript("location_off.ps1"),
                Args = "-AppData " + Quote(appData), Elevated = true,
                Running = L.T("正在关闭 Windows 定位服务，并为 Chrome、Edge 和 Firefox 禁止网站获取位置…", "Turning off Windows' location service and keeping the location from sites in Chrome, Edge and Firefox…"),
                Success = L.T("定位已关闭：网站无法再读取本机的真实位置。已打开的浏览器需要重启后生效。", "Location is off: sites can no longer read this PC's real position. Browsers already open need a restart first."),
                Failure = L.T("未完成，请查看日志中的 FAIL 行。", "It did not finish; see the FAIL lines in the log."),
            };
        }

        /// <summary>
        /// 语言 → 把英语设为首选 / 改回原来的语言: scripts\language_fix.ps1 (-Undo): the Chrome, Edge and Brave
        /// ForcedLanguages policy (Edge: DefinePreferredLanguages), and intl.accept_languages in user.js of each Firefox profile of the user.
        /// </summary>
        public static ScriptAction LanguageEnglish(string appData, bool undo)
        {
            return new ScriptAction
            {
                Key = "language", Title = undo ? L.T("改回原来的语言", "Put the languages back") : L.T("把英语设为首选", "Put English first"),
                Script = RepoScript("language_fix.ps1"), Args = "-AppData " + Quote(appData) + (undo ? " -Undo" : ""), Elevated = true,
                Running = undo ? L.T("正在把浏览器的首选语言改回原来的设置…", "Putting the browsers' languages back…") : L.T("正在把 Chrome、Edge、Brave 和 Firefox 的首选语言设为英语…", "Putting English first in Chrome, Edge, Brave and Firefox…"),
                Success = undo ? L.T("浏览器的首选语言已改回。已打开的浏览器需要重启后生效。", "The browsers' languages are back. Browsers already open need a restart first.")
                               : L.T("英语已设为首选：网站读到的首选语言与海外出口一致。已打开的浏览器需要重启后生效。", "English is first: sites read a first language that fits the overseas exit. Browsers already open need a restart first."),
                Failure = L.T("未完成，请查看日志中的 FAIL 行。", "It did not finish; see the FAIL lines in the log."),
            };
        }

        /// <summary>浏览器 → 固定浏览器只走代理 / 取消固定: scripts\browser_proxy.ps1 -On / -Off.</summary>
        public static ScriptAction BrowserLock(bool on)
        {
            return on
                ? new ScriptAction
                {
                    Key = "browserlock", Title = L.T("固定浏览器只走代理", "Lock the browsers to the proxy"), Script = RepoScript("browser_proxy.ps1"),
                    Args = "-On", Elevated = true,
                    Running = L.T("正在为 Chrome、Edge、Brave 和 Firefox 设置代理策略，固定为本机内核…", "Setting the proxy policies of Chrome, Edge, Brave and Firefox to the core here…"),
                    Success = L.T("浏览器已固定为只经本机内核联网，内核停止时浏览器断网。已打开的浏览器需要重启后生效。", "The browsers now connect only through the core here, and have no network with it stopped. Browsers already open need a restart first."),
                    Failure = L.T("未完成，请查看日志中的 FAIL 行。内核需要正在运行。", "It did not finish; see the FAIL lines in the log. The core has to be running."),
                }
                : new ScriptAction
                {
                    Key = "browserunlock", Title = L.T("取消固定浏览器", "Unlock the browsers"), Script = RepoScript("browser_proxy.ps1"),
                    Args = "-Off", Elevated = true,
                    Running = L.T("正在还原浏览器原来的代理设置…", "Putting the browsers' own proxy settings back…"),
                    Success = L.T("已取消固定：浏览器恢复了原来的代理设置。已打开的浏览器需要重启后生效。", "Unlocked: the browsers have their own proxy settings back. Browsers already open need a restart first."),
                    Failure = L.T("未完成，请查看日志中的 FAIL 行。", "It did not finish; see the FAIL lines in the log."),
                };
        }

        /// <summary>
        /// 时区 → 改为台北时区 while Windows sets the zone by itself, or 关闭自动设置时区 (<paramref name="autoOnly"/>):
        /// 自动设置时区 off (tzautoupdate) and, unless <paramref name="autoOnly"/>, the zone set to Taipei time
        /// (scripts\timezone_fix.ps1, elevated). 自动设置时间 (the clock's sync) stays on.
        /// </summary>
        public static ScriptAction TimeZoneFix(bool autoOnly)
        {
            return new ScriptAction
            {
                Key = "timezone", Title = autoOnly ? L.T("关闭自动设置时区", "Turn off automatic time zone") : L.T("改为台北时区", "Use Taipei time"),
                Script = RepoScript("timezone_fix.ps1"), Args = autoOnly ? "-AutoOnly" : "", Elevated = true,
                Running = autoOnly ? L.T("正在关闭 Windows 的自动设置时区…", "Turning off Windows' automatic time zone…")
                                   : L.T("正在关闭 Windows 的自动设置时区，并改为台北时区…", "Turning off Windows' automatic time zone and setting Taipei time…"),
                Success = (autoOnly ? L.T("已关闭自动设置时区：Windows 不会再自动改回北京时间。", "Automatic time zone is off: Windows will not put Beijing time back by itself.")
                                    : L.T("已改为台北时区，并关闭了自动设置时区。", "Windows now uses Taipei time, and automatic time zone is off.")) +
                          L.T("自动设置时间保持开启。已打开的网页需要刷新后才会读到新的时区。", " Set time automatically stays on. Pages already open read the new zone once reloaded."),
                Failure = L.T("未完成，请查看日志中的 FAIL 行。", "It did not finish; see the FAIL lines in the log."),
            };
        }

        /// <summary>
        /// WebRTC → 补全浏览器设置: the browser step of 开启保护 alone (scripts\browsers.ps1's
        /// Set-BrowserWebRtc): the Chrome and Edge policies (QuicAllowed too), and user.js of each Firefox profile of the
        /// user in <paramref name="appData"/>.
        /// </summary>
        public static ScriptAction BrowsersFix(string appData)
        {
            return new ScriptAction
            {
                Key = "browsers", Title = L.T("补全浏览器设置", "Fix browser settings"), Script = RepoScript("browsers_fix.ps1"),
                Args = "-AppData " + Quote(appData), Elevated = true,
                Running = L.T("正在为 Chrome、Edge 和 Firefox 设置 WebRTC 限制，关闭它们自带的安全 DNS，并关闭 Chrome、Edge 的 QUIC…", "Setting the WebRTC limits for Chrome, Edge and Firefox, turning their own secure DNS off, and QUIC off in Chrome and Edge…"),
                Success = L.T("浏览器设置已补全。已打开的浏览器需要重启后生效。", "The browser settings are in place. Browsers already open need a restart first."),
                Failure = L.T("未完成，请查看日志中的 FAIL 行。", "It did not finish; see the FAIL lines in the log."),
            };
        }

        /// <summary>
        /// 一键补齐 after an update: 更新自愈任务, 补全浏览器设置 and/or 关闭自动设置时区 in one administrator run
        /// (scripts\post_update.ps1 runs pause.ps1 -Helpers, browsers_fix.ps1 and timezone_fix.ps1 -AutoOnly one after the other).
        /// <paramref name="profileNext"/>: the tray applies the profile after it (no administrator needed).
        /// </summary>
        public static ScriptAction FinishUpdate(bool helpers, bool browsers, bool timeZone, string appData, bool profileNext)
        {
            var what = new List<string>();
            if (helpers) what.Add(L.T("更新自愈任务", "updating the watchdog"));
            if (browsers) what.Add(L.T("补全浏览器设置", "fixing the browser settings"));
            if (timeZone) what.Add(L.T("关闭自动设置时区", "turning off automatic time zone"));
            string list = string.Join(L.T("、", " and "), what);
            string cap = list.Length > 0 ? char.ToUpperInvariant(list[0]) + list.Substring(1) : list;
            return new ScriptAction
            {
                Key = "after-update", Title = L.T("更新后补齐设置", "Finish the update"), Script = RepoScript("post_update.ps1"),
                Args = (helpers ? "-Helpers " : "") + (browsers ? "-Browsers " : "") + (timeZone ? "-TimeZone " : "") + "-AppData " + Quote(appData) + " -UserSid " + Quote(FolderAcl.UserSid),
                Elevated = true, MustNotInterrupt = true,
                Running = L.T("正在" + list + "，约需 10-30 秒，断网保护不中断…", cap + "; about 10-30 seconds, protection stays on…"),
                Success = L.T("已完成：" + list + "。", "Done: " + list + ".") +
                          (browsers ? L.T("已打开的浏览器需要重启后生效。", " Browsers already open need a restart first.") : "") +
                          (profileNext ? L.T("\n接下来在后台应用新配置，网络会中断几秒，结果显示在概览中。", "\nThe new profile is applied next, in the background: the network drops for a few seconds, and the overview shows the result.") : ""),
                Failure = L.T("未全部完成，请查看日志中的 FAIL 行。断网保护不受影响。", "Not everything finished; see the FAIL lines in the log. Protection is not affected."),
            };
        }

        /// <summary>
        /// 局域网网关: the Windows Firewall rule that lets devices on the local network reach the core's LAN
        /// port (scripts\lan_gateway.ps1); <paramref name="port"/> 0 takes the rule away. The port itself
        /// comes and goes with the core's config (LanGateway.Refresh), without the administrator prompt.
        /// </summary>
        public static ScriptAction LanGateway(int port, string phone)
        {
            bool on = port > 0;
            return new ScriptAction
            {
                Key = "lan-gateway", Title = on ? L.T("开启局域网网关", "Turn the LAN gateway on") : L.T("关闭局域网网关", "Turn the LAN gateway off"),
                Script = RepoScript("lan_gateway.ps1"), Args = on ? "-Port " + port : "-Off", Elevated = true,
                Running = on ? L.T("正在为局域网网关添加 Windows 防火墙规则…", "Adding the LAN gateway's Windows Firewall rule…")
                             : L.T("正在删除局域网网关的 Windows 防火墙规则…", "Removing the LAN gateway's Windows Firewall rule…"),
                Success = on ? L.T("局域网网关已开启。在手机连接同一 Wi-Fi，将该 Wi-Fi 的代理设为「手动」，填写：\n", "The LAN gateway is on. On the phone, join the same Wi-Fi and set that Wi-Fi's proxy to Manual with:\n") + phone +
                               L.T("\n若日志中的 NOTE 提示网络为公用网络，设备将无法连接：请在 Windows 设置 → 网络和 Internet 中将此网络的类型改为「专用网络」。",
                                   "\nIf the log has a NOTE that the network is Public, the device cannot connect: in Windows Settings → Network & internet, set this network's type to Private.")
                             : L.T("局域网网关已关闭，防火墙规则已删除。", "The LAN gateway is off and its firewall rule is gone."),
                Failure = on ? L.T("防火墙规则未添加，局域网网关保持关闭。请查看日志中的 FAIL 行。", "The firewall rule was not added, so the LAN gateway stays off. See the FAIL lines in the log.")
                             : L.T("防火墙规则未删除；局域网端口已关闭，设备已无法连接。请查看日志。", "The firewall rule was not removed; the LAN port is already closed, so no device can connect. See the log."),
            };
        }

        /// <param name="listFile">one full .exe path per line; empty for none</param>
        public static ScriptAction DirectApps(string listFile)
        {
            return new ScriptAction
            {
                Key = "direct", Title = L.T("设置直连程序", "Set direct programs"), Script = RepoScript("direct_apps.ps1"),
                Args = "-ListFile " + Quote(listFile), Elevated = true, MustNotInterrupt = true,
                Running = L.T("正在更新直连程序，并重新写入断网保护的过滤规则…", "Updating the direct programs and rewriting the protection filters…"),
                Success = L.T("直连程序已更新。列表中的程序可以绕过代理、使用真实 IP 联网，其他程序仍受断网保护。", "The direct programs are updated. The programs on the list may bypass the proxy and use the real IP; all others stay protected."),
                Failure = L.T("更新未完成，请查看日志中的 FAIL 行。原有的过滤规则保持不变。", "The update did not finish; see the FAIL lines in the log. The filters stay as they were."),
            };
        }
    }

    sealed class TestResult
    {
        public int Number;
        public string State;
        public string Detail;
    }

    /// <summary>
    /// Runs a script in a hidden PowerShell (elevated through UAC when needed) and
    /// tails its output. The child writes to a UTF-8 file, so this works across the
    /// elevation boundary and never depends on console code pages.
    /// </summary>
    sealed class RunnerForm : Form
    {
        // Keyed by the scripts' numbers (their logs keep them).
        static readonly Dictionary<int, string> TestNames = new Dictionary<int, string>
        {
            { 1, L.T("内置内核设置正确（规则模式、TUN、开机自启、关闭 IPv6）", "The built-in core is set up right (rule mode, TUN, start with Windows, IPv6 off)") }, // see TestName: named after the core
            { 2, L.T("兜底规则指向海外出口组，出口为住宅（或跳板）", "The final rule points at the overseas exit group, and the exit is the residential (or the jump)") },
            { 3, L.T("国内网站直连，不经过代理", "Domestic sites go direct, not through the proxy") },
            { 4, L.T("各海外检测源看到同一个出口 IP", "Every overseas checker sees the same exit IP") },
            { 5, L.T("DNS 无泄漏（fake-ip、无 AAAA 记录、DoH 经海外出口）", "No DNS leak (fake-ip, no AAAA records, DoH through the overseas exit)") },
            { 6, L.T("直接访问 IP 地址（1.1.1.1）同样经海外出口", "Going to an IP address directly (1.1.1.1) also takes the overseas exit") },
            { 7, L.T("断网保护安装日志中没有失败记录", "The protection install log has no failures") },
            { 8, L.T("WFP 过滤规则完整，绕过 TUN 的连接被拦截，自愈任务正常", "The WFP filters are complete, connections around TUN are blocked, and the watchdog works") },
            { 9, L.T("出口失效时，海外访问失败且不绕过代理", "With a dead exit, overseas access fails and does not go around the proxy") },
            { 10, L.T("内核停止后，普通程序被拦截", "With the core stopped, ordinary programs are blocked") },
            { 11, L.T("关闭代理客户端界面后不泄漏（0.15.0 及更早版本）", "No leak after closing the proxy client's window (0.15.0 and earlier)") },
            { 12, L.T("海外 UDP（WebRTC、QUIC）不暴露真实 IP，浏览器 WebRTC 设置到位", "Overseas UDP (WebRTC, QUIC) does not expose the real IP, and the browsers' WebRTC settings are in place") },
            { 13, L.T("内核意外退出时不泄漏，并由自愈任务自动恢复", "No leak when the core quits unexpectedly, and the watchdog starts it again") },
        };

        /// <summary>The scripts' numbers of 普通验收 (shown as 1-9) and 破坏性验收 (shown as 1-3), in order.
        /// 11 (a client's window closed) is from 0.15.0 and earlier: an old run's log may still have it, as 3.</summary>
        public static readonly int[] QuietTests = { 1, 2, 3, 4, 5, 6, 7, 8, 12 };
        public static readonly int[] DisruptiveTests = { 9, 10, 13 };

        public static bool IsDisruptive(int n) { return (n >= 9 && n <= 11) || n == 13; }

        /// <summary>The number shown for a test: its place in 普通验收 or 破坏性验收.</summary>
        public static int TestLabel(int n)
        {
            if (n == 11) return 3;
            int i = Array.IndexOf(IsDisruptive(n) ? DisruptiveTests : QuietTests, n);
            return i >= 0 ? i + 1 : n;
        }

        public static string TestName(int n)
        {
            string name;
            if (!TestNames.TryGetValue(n, out name)) return "";
            return name;
        }

        readonly ScriptAction _action;
        readonly Panel _header;
        readonly MarkBox _mark;
        readonly Label _title, _status;
        readonly BusyBar _bar;
        readonly TextBox _log;
        readonly Card _testsCard;
        readonly EntryList _tests;
        readonly Label _testsTitle;
        readonly FlatButton _close;
        readonly FlatButton _diag;
        readonly FlatButton _followUp;
        readonly Timer _timer;
        bool _preview;
        readonly StringBuilder _all = new StringBuilder();
        readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();
        Process _proc;
        string _logPath;
        long _pos;
        bool _running;

        /// <summary>Exit code, or null when the user cancelled UAC / it never started.</summary>
        public int? ExitCode { get; private set; }
        bool _done;
        /// <summary>Not finished yet (also before the script starts).</summary>
        public bool Busy { get { return !_done; } }
        public ScriptAction Action { get { return _action; } }
        /// <summary>The close button's text (inside the main window it goes back to the page before).</summary>
        public string CloseText { set { _close.Text = value; } }
        public event Action<RunnerForm> Finished;
        public Action ExportDiagnostics;
        /// <summary>Optional next step offered after success (e.g. turn protection back on after "off").</summary>
        public string FollowUpText;
        public Action FollowUp;

        public RunnerForm(ScriptAction action)
        {
            _action = action;
            Text = "ExitLock · " + action.Title;
            Theme.Window(this);
            StartPosition = FormStartPosition.CenterScreen;
            // Tall enough for all nine results above the log; smaller screens get what fits.
            ClientSize = Ui.Size(720, 900);
            MinimumSize = Ui.Size(520, 420);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (Height > wa.Height - Ui.Px(20)) Height = Math.Max(MinimumSize.Height, wa.Height - Ui.Px(20));

            // header: what runs, and how it is going
            _header = new Panel { Dock = DockStyle.Top, BackColor = Theme.Rail, Height = Ui.Px(76) };
            _mark = new MarkBox { Location = new Point(Ui.Px(20), Ui.Px(18)), Size = Ui.Size(28, 28) };
            _title = new Label { Text = action.Title, AutoSize = true, Font = Theme.H2, Location = new Point(Ui.Px(62), Ui.Px(16)) };
            _status = new WrapLabel { Text = action.Running, AutoSize = true, ForeColor = Theme.Muted, UseMnemonic = false };
            _header.Controls.Add(_mark);
            _header.Controls.Add(_title);
            _header.Controls.Add(_status);
            _bar = new BusyBar { Dock = DockStyle.Top };

            // body: test results (when the script runs acceptance), then the log
            var body = new Panel { Dock = DockStyle.Fill, Padding = Ui.Pad(16, 14, 16, 4) };
            _testsCard = new Card { Dock = DockStyle.Top, Padding = Ui.Pad(8, 34, 8, 6), Visible = false };
            _testsTitle = new Label { Text = action.Key == "disruptive" ? L.T("破坏性验收结果", "Disruptive acceptance results") : L.T("普通验收结果", "Acceptance results"), AutoSize = true, Font = Theme.Strong, Location = new Point(Ui.Px(14), Ui.Px(10)) };
            _tests = new EntryList(Ui.Px(400), 4) { Dock = DockStyle.Fill, Margin = Padding.Empty };
            _tests.ItemHeight = Ui.Px(40);
            _tests.Describe = o =>
            {
                var t = (TestResult)o;
                string name = TestName(t.Number);
                return new EntryRow
                {
                    Title = TestLabel(t.Number) + ".  " + name, Detail = t.Detail,
                    Badge = t.State == "PASS" ? L.T("通过", "Pass") : t.State == "FAIL" ? L.T("失败", "Fail") : L.T("跳过", "Skipped"),
                    BadgeMark = t.State == "PASS" ? Mark.Ok : t.State == "FAIL" ? Mark.Fail : Mark.None,
                    Dim = t.State == "SKIP",
                };
            };
            _testsCard.Controls.Add(_tests);
            _testsCard.Controls.Add(_testsTitle);
            var gap = new Panel { Dock = DockStyle.Top, Height = Ui.Px(12), Visible = false };
            _testsCard.VisibleChanged += (s, e) => gap.Visible = _testsCard.Visible;
            var logCard = new Card { Dock = DockStyle.Fill, Padding = Ui.Pad(12, 34, 6, 8) };
            logCard.Controls.Add(new Label { Text = L.T("运行日志", "Log"), AutoSize = true, Font = Theme.Strong, Location = new Point(Ui.Px(14), Ui.Px(10)) });
            _log = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                Font = Ui.NewFont("Consolas", 9f), BackColor = Theme.Surface, ForeColor = Theme.Text2, BorderStyle = BorderStyle.None,
                TabStop = false, // focus would select the whole log
            };
            Theme.DarkScroll(_log);
            _tests.TabStop = false;
            logCard.Controls.Add(_log);
            body.Controls.Add(logCard);
            body.Controls.Add(gap);
            body.Controls.Add(_testsCard);

            // footer
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = Ui.Px(58), Padding = Ui.Pad(16, 12, 8, 12),
            };
            _close = new FlatButton(L.T("关闭", "Close")) { Enabled = !action.MustNotInterrupt };
            _close.Click += (s, e) => Close();
            _diag = new FlatButton(L.T("导出诊断包", "Export diagnostics"), ButtonKind.Secondary, Theme.GlyphPackage) { Visible = false };
            _diag.Click += (s, e) => { if (ExportDiagnostics != null) ExportDiagnostics(); };
            _followUp = new FlatButton("", ButtonKind.Primary) { Visible = false };
            _followUp.Click += (s, e) =>
            {
                Action next = FollowUp;
                Close(); // the tray allows one runner at a time, so close this one first
                if (next != null) next();
            };
            buttons.Controls.Add(_close);
            buttons.Controls.Add(_followUp);
            buttons.Controls.Add(_diag);

            Controls.Add(body);
            Controls.Add(_bar);
            Controls.Add(_header);
            Controls.Add(buttons);
            _mark.Spin = true;
            LayoutHeader();

            _timer = new Timer { Interval = 300 };
            _timer.Tick += (s, e) => Pump();
        }

        void LayoutHeader()
        {
            int x = Ui.Px(62);
            _status.MaximumSize = new Size(Math.Max(Ui.Px(200), _header.Width - x - Ui.Px(20)), 0);
            _status.Location = new Point(x, _title.Bottom + Ui.Px(4));
            _header.Height = Math.Max(Ui.Px(76), _status.Bottom + Ui.Px(16));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_header != null) LayoutHeader();
            if (_testsCard != null && _testsCard.Visible) FitTests();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_testsCard.Visible) FitTests(); // results shown before the window had its final size
            if (_preview) return;
            _bar.Start();
            Start();
        }

        /// <summary>ExitLock.exe --preview-run: the window with sample output, nothing runs.</summary>
        public static RunnerForm Preview(string state)
        {
            ScriptAction a = state == "off" ? ScriptAction.Off() : ScriptAction.Acceptance();
            var f = new RunnerForm(a) { _preview = true };
            if (state == "blocked") // the administrator prompt was declined, or never showed
            {
                f._action.Elevated = true;
                f.Done(null, L.T("已取消：未在管理员确认窗口中选择「是」。", "Cancelled: Yes was not chosen in the administrator prompt.") + "\n" + ElevationBlockedHelp, false);
                return f;
            }
            string log = "> acceptance.ps1 -Mode auto\r\nTEST 1 PASS mode=rule tun=on autostart=on ipv6=off\r\nTEST 2 PASS mode=chain group=海外出口 inUse=住宅SOCKS5\r\n" +
                         "TEST 3 PASS myip=CN log=loyalsoldier-direct -> DIRECT\r\nTEST 4 " + (state == "fail" ? "FAIL ipify=timeout" : "PASS country=US") + "\r\n" +
                         "TEST 5 PASS fake-ip aaaa=none doh=海外出口\r\nTEST 6 PASS loc=US\r\nTEST 7 PASS\r\nTEST 8 PASS rules=12 watchdog=ok\r\n" +
                         "TEST 12 PASS domestic=0/3 tun=timeout tun=timeout tun-ip=timeout bypass=timeout ipv6=no-ipv6 chromePolicy=disable_non_proxied_udp\r\n" +
                         "TEST 9 SKIP not run\r\nTEST 10 SKIP not run\r\nTEST 11 SKIP not run\r\n";
            if (state == "running")
            {
                f._log.Text = log.Substring(0, log.IndexOf("TEST 4", StringComparison.Ordinal));
                f._bar.Start();
                return f;
            }
            f._all.Append(log);
            f._log.Text = log;
            f.Finish(state == "fail" ? 1 : 0);
            return f;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_running && _action.MustNotInterrupt)
            {
                e.Cancel = true;
                Dialog.Show(this, L.T("脚本正在修改断网保护的规则，中途停止可能导致断网，请等待运行结束。", "The script is changing the protection filters, and stopping it halfway could cut the network. Wait for it to finish."), "ExitLock",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _timer.Stop();
            _timer.Dispose();
            if (_proc != null) _proc.Dispose();
            base.OnFormClosed(e);
        }

        static string Quote(string s) { return ScriptAction.Quote(s); }

        /// <summary>Why <paramref name="a"/> cannot start (its script is missing), or null.</summary>
        /// <summary>What to do when the administrator prompt never shows (security software stops it).</summary>
        static string ElevationBlockedHelp
        {
            get
            {
                return L.T("如未弹出管理员确认窗口，通常是安全软件（如卡巴斯基）拦截了 ExitLock 申请管理员权限并记住了该选择。请在安全软件中将 ExitLock 所在文件夹加入信任（排除）后重试；也可退出 ExitLock，右键 ExitLock.exe 选择「以管理员身份运行」后再操作。",
                           "If no administrator prompt showed at all, security software (Kaspersky, say) usually stopped ExitLock from asking for administrator rights, and remembers that choice. Add ExitLock's folder to its trusted list (exclusions) and try again; or quit ExitLock, right-click ExitLock.exe, choose Run as administrator and try again.");
            }
        }

        public static string Missing(ScriptAction a)
        {
            if (!string.IsNullOrEmpty(a.Script) && File.Exists(a.Script)) return null;
            return L.T("找不到脚本：" + (a.Script ?? "scripts\\ 目录") + "\n请从完整的发布包（包含 scripts 文件夹）中运行 ExitLock.exe。",
                       "Script not found: " + (a.Script ?? "the scripts\\ folder") + "\nRun ExitLock.exe from the complete release folder (with its scripts folder).");
        }

        /// <summary>
        /// Starts <paramref name="a"/> in a hidden PowerShell (through UAC when it is elevated) that
        /// copies the output into a new UTF-8 log in runs\, ending with the exit code. Throws a
        /// Win32Exception with NativeErrorCode 1223 when UAC was declined.
        /// </summary>
        public static Process Launch(ScriptAction a, out string logPath)
        {
            logPath = Path.Combine(Paths.RunsDir, "run-" + a.Key + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            File.WriteAllText(logPath, "", new UTF8Encoding(false));
            OldFiles.PruneRuns(logPath);

            // The script itself runs in its own "powershell -File" process, exactly as the
            // README tells people to run it by hand: a try/catch around "& script" here
            // would turn its non-terminating errors into terminating ones. This outer shell
            // only copies the output into a UTF-8 log the tray can tail.
            string wrapper = a.Quick != null ? QuickWrapper(a, logPath) :
                "$ErrorActionPreference = 'Continue'\n" +
                "try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }\n" +
                "$log = " + Quote(logPath) + "\n" +
                "$enc = New-Object System.Text.UTF8Encoding($false)\n" +
                "function W([string]$s) { try { [IO.File]::AppendAllText($log, $s + \"`r`n\", $enc) } catch { } }\n" +
                "W ('> ' + " + Quote(a.Script) + ")\n" +
                "$global:LASTEXITCODE = 1\n" +
                "& " + Quote(Paths.PowerShellExe) + " -NoProfile -NonInteractive -ExecutionPolicy Bypass -File " +
                Quote(a.Script) + " " + a.Args + " 2>&1 | ForEach-Object { W ([string]$_) }\n" +
                "$code = $LASTEXITCODE\n" +
                "if ($null -eq $code) { $code = 1 }\n" +
                "W ('__EXITLOCK_EXIT__ ' + $code)\n" +
                "exit $code\n";
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapper));

            var psi = new ProcessStartInfo(Paths.PowerShellExe,
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded)
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(a.Script),
            };
            if (a.Elevated && a.Quick == null) psi.Verb = "runas";
            Process p = Process.Start(psi);
            App.Log("run " + a.Key + " pid=" + (p == null ? "?" : p.Id.ToString()) + " log=" + logPath);
            return p;
        }

        /// <summary>Exit codes of a quick run that send the step through the administrator prompt instead.</summary>
        public const int QuickRefused = 10, QuickUnavailable = 11;

        /// <summary>
        /// The wrapper for a quick run (not elevated): runs the ExitLockQuick task with the step and a fresh
        /// nonce, then waits for quick-result.txt with that nonce and copies its lines into the log. 11 when
        /// the task is missing or the user may not run it; 1 when no answer comes within two minutes (the
        /// step may have happened, so it is not tried again through the prompt).
        /// </summary>
        static string QuickWrapper(ScriptAction a, string logPath)
        {
            string nonce = Guid.NewGuid().ToString("N").Substring(0, 8);
            return
                "$ErrorActionPreference = 'Continue'\n" +
                "$log = " + Quote(logPath) + "\n" +
                "$enc = New-Object System.Text.UTF8Encoding($false)\n" +
                "function W([string]$s) { try { [IO.File]::AppendAllText($log, $s + \"`r`n\", $enc) } catch { } }\n" +
                "function Quit([int]$c) { W ('__EXITLOCK_EXIT__ ' + $c); exit $c }\n" +
                "W '> quick " + a.Quick + "'\n" +
                "$res = " + Quote(Path.Combine(Paths.GuardDir, "quick-result.txt")) + "\n" +
                "try {\n" +
                "  $svc = New-Object -ComObject Schedule.Service\n" +
                "  $svc.Connect()\n" +
                "  [void]$svc.GetFolder('\\').GetTask('ExitLockQuick').Run('" + a.Quick + ":" + nonce + "')\n" +
                "} catch { W ('quick actions not available: ' + $_.Exception.Message); Quit " + QuickUnavailable + " }\n" +
                "$deadline = (Get-Date).AddSeconds(120)\n" +
                "while ((Get-Date) -lt $deadline) {\n" +
                "  Start-Sleep -Milliseconds 300\n" +
                "  $lines = $null\n" +
                "  try { $lines = [IO.File]::ReadAllLines($res) } catch { continue }\n" +
                "  if ($lines.Count -ge 2 -and $lines[0] -eq '" + nonce + "' -and $lines[$lines.Count - 1] -match '^code=(\\d+)$') {\n" +
                "    $code = [int]$Matches[1]\n" +
                "    for ($i = 1; $i -lt $lines.Count - 1; $i++) { W $lines[$i] }\n" +
                "    Quit $code\n" +
                "  }\n" +
                "}\n" +
                "W 'no answer from the quick-actions task within 2 minutes (see quick.log in the ExitLock folder under Program Files)'\n" +
                "Quit 1\n";
        }

        void Start()
        {
            string missing = Missing(_action);
            if (missing != null)
            {
                if (!_preview) App.Log("run " + _action.Key + " not started: script missing: " + _action.Script);
                Done(null, missing, false);
                return;
            }
            var started = Stopwatch.StartNew();
            try
            {
                _proc = Launch(_action, out _logPath);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                // Also what comes back, with no prompt shown, when security software stops the request
                // (issue #3: after Kaspersky blocked it once, every later try ended here at once).
                App.Log("run " + _action.Key + " not started: elevation cancelled (1223) after " + started.ElapsedMilliseconds + " ms");
                Done(null, L.T("已取消：未在管理员确认窗口中选择「是」。", "Cancelled: Yes was not chosen in the administrator prompt.") +
                           (_action.Elevated ? "\n" + ElevationBlockedHelp : ""), false);
                return;
            }
            catch (Exception ex)
            {
                var w = ex as Win32Exception;
                App.Log("run " + _action.Key + " not started: " + ex.GetType().Name + (w != null ? " " + w.NativeErrorCode : "") + " " + ex.Message +
                        " after " + started.ElapsedMilliseconds + " ms");
                Done(null, L.T("启动失败：", "Could not start: ") + ex.Message + (_action.Elevated ? "\n" + ElevationBlockedHelp : ""), false);
                return;
            }
            _running = true;
            _timer.Start();
        }

        void Pump()
        {
            ReadNew();
            if (_proc != null && _proc.HasExited)
            {
                _timer.Stop();
                ReadNew();
                int code;
                try { code = _proc.ExitCode; }
                catch { code = SentinelCode(); }
                Finish(code);
            }
        }

        void ReadNew()
        {
            if (_logPath == null || !File.Exists(_logPath)) return;
            try
            {
                using (var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length <= _pos) return;
                    fs.Seek(_pos, SeekOrigin.Begin);
                    var buf = new byte[fs.Length - _pos];
                    int n = fs.Read(buf, 0, buf.Length);
                    _pos += n;
                    var chars = new char[_decoder.GetCharCount(buf, 0, n)];
                    _decoder.GetChars(buf, 0, n, chars, 0);
                    string text = new string(chars);
                    _all.Append(text);
                    string shown = Regex.Replace(text, @"__EXITLOCK_EXIT__ -?\d+\r?\n?", "");
                    if (shown.Length > 0) _log.AppendText(shown.Replace("\r\n", "\n").Replace("\n", "\r\n"));
                }
            }
            catch (IOException) { }
        }

        int SentinelCode()
        {
            MatchCollection ms = Regex.Matches(_all.ToString(), @"__EXITLOCK_EXIT__ (-?\d+)");
            return ms.Count > 0 ? int.Parse(ms[ms.Count - 1].Groups[1].Value) : -1;
        }

        void Finish(int code)
        {
            // The quick way would not do it (refused, or no task to run): the same step through the
            // administrator prompt, as before the quick actions.
            if (_action.Quick != null && (code == QuickRefused || code == QuickUnavailable) && !_preview)
            {
                App.Log("run " + _action.Key + " quick " + _action.Quick + " code=" + code + ": through the administrator prompt");
                _action.Quick = null;
                _log.AppendText(L.T("\r\n需要管理员确认，正在请求…\r\n", "\r\nThis needs administrator approval; asking…\r\n"));
                _logPath = null;
                _pos = 0;
                Start();
                return;
            }
            _running = false;
            bool ok = code == 0;
            // Only this run's group: acceptance.ps1 also lists the disruptive tests as not run.
            bool disruptive = _action.Key == "disruptive";
            List<TestResult> tests = _action.ParseTests ? ParseTests(_all.ToString()).Where(t => IsDisruptive(t.Number) == disruptive).ToList() : new List<TestResult>();
            if (tests.Count > 0) ShowTests(tests);
            string msg = ok ? _action.Success : _action.Failure + L.T("（退出码 ", " (exit code ") + code + L.T("）", ")");
            if (tests.Count > 0)
            {
                int pass = 0, fail = 0, skip = 0;
                foreach (TestResult t in tests)
                {
                    if (t.State == "PASS") pass++; else if (t.State == "FAIL") fail++; else skip++;
                }
                msg += "\n" + (disruptive ? L.T("破坏性验收", "Disruptive acceptance") : L.T("普通验收", "Acceptance")) +
                       L.T("：通过 " + pass + " 项，失败 " + fail + " 项" + (skip > 0 ? "，跳过 " + skip + " 项" : "") + "。",
                           ": " + pass + " passed, " + fail + " failed" + (skip > 0 ? ", " + skip + " skipped" : "") + ".");
            }
            Done(code, msg, ok);
        }

        void Done(int? code, string message, bool ok)
        {
            _running = false;
            _done = true;
            ExitCode = code;
            Mark mark = ok ? Mark.Ok : code == null ? Mark.Warn : Mark.Fail;
            _bar.Stop(Marks.Color(mark));
            _mark.Spin = false;
            _mark.Mark = mark;
            _title.Text = _action.Title + (ok ? L.T("：完成", ": done") : code == null ? L.T("：未开始", ": not started") : L.T("：未全部成功", ": not all succeeded"));
            _status.Text = message;
            _status.ForeColor = ok ? Theme.Text : code == null ? Theme.Muted : Theme.BadText;
            LayoutHeader();
            _close.Enabled = true;
            _diag.Visible = code != null && !ok;
            if (ok && FollowUp != null && !string.IsNullOrEmpty(FollowUpText))
            {
                _followUp.Text = FollowUpText;
                _followUp.Visible = true;
            }
            if (!_preview) App.Log("run " + _action.Key + " done code=" + (code.HasValue ? code.Value.ToString() : "none"));
            if (Finished != null) Finished(this);
        }

        public static List<TestResult> ParseTests(string text)
        {
            // Keep the last result per test (deploy.ps1 may print acceptance twice).
            var map = new SortedDictionary<int, TestResult>();
            // acceptance.ps1 writes "TEST 9 PASS", disruptive.ps1 writes "TEST9 PASS".
            foreach (Match m in Regex.Matches(text, @"TEST ?(\d+) (PASS|FAIL|SKIP) ?([^\r\n]*)"))
            {
                int n = int.Parse(m.Groups[1].Value);
                map[n] = new TestResult { Number = n, State = m.Groups[2].Value, Detail = m.Groups[3].Value };
            }
            var list = new List<TestResult>(map.Values);
            // Run order, not number order: 12 runs right after 8, the disruptive 9-11
            // after it, and anything skipped goes to the bottom.
            list.Sort((a, b) =>
            {
                int c = (a.State == "SKIP").CompareTo(b.State == "SKIP");
                return c != 0 ? c : Place(a.Number).CompareTo(Place(b.Number));
            });
            return list;
        }

        static int Place(int n) { return IsDisruptive(n) ? n + 100 : n; }

        void ShowTests(List<TestResult> tests)
        {
            _tests.BeginUpdate();
            _tests.Items.Clear();
            int pass = 0, fail = 0;
            foreach (TestResult t in tests)
            {
                _tests.Items.Add(t);
                if (t.State == "PASS") pass++; else if (t.State == "FAIL") fail++;
            }
            _tests.EndUpdate();
            _testsTitle.Text = (_action.Key == "disruptive" ? L.T("破坏性验收结果", "Disruptive acceptance results") : L.T("普通验收结果", "Acceptance results")) +
                               L.T(" · 通过 " + pass + " 项" + (fail > 0 ? "，失败 " + fail + " 项" : ""), " · " + pass + " passed" + (fail > 0 ? ", " + fail + " failed" : ""));
            _testsTitle.ForeColor = fail > 0 ? Theme.BadText : Theme.Text;
            _testsCard.Visible = true;
            FitTests();
        }

        /// <summary>Every result row when the window has room, keeping at least a few lines of log below.</summary>
        void FitTests()
        {
            int rows = _tests.Items.Count;
            Control body = _testsCard.Parent;
            int room = body.ClientSize.Height - body.Padding.Vertical - Ui.Px(12) - Ui.Px(110) - _testsCard.Padding.Vertical - Ui.Px(2);
            int fit = Math.Max(3, room / _tests.ItemHeight);
            _testsCard.Height = _testsCard.Padding.Vertical + _tests.ItemHeight * Math.Min(rows, fit) + Ui.Px(2);
        }
    }

    /// <summary>
    /// A run without a window (the acceptance after 开启保护, the weekly one). Its log lands in runs\
    /// like any other run's, so the 验收 page shows the results. Never elevated.
    /// </summary>
    sealed class QuietRun
    {
        const int LimitMinutes = 10;

        readonly ScriptAction _action;
        readonly Action<QuietRun> _done;
        readonly DateTime _started = DateTime.Now;
        Process _proc;
        Timer _timer;
        string _log;

        public ScriptAction Action { get { return _action; } }
        /// <summary>The script's exit code; -1 when it could not run or was stopped.</summary>
        public int ExitCode = -1;
        /// <summary>The results of 普通验收 in run order (the disruptive ones left out).</summary>
        public List<TestResult> Tests = new List<TestResult>();

        QuietRun(ScriptAction a, Action<QuietRun> done)
        {
            _action = a;
            _done = done;
        }

        /// <summary>Starts <paramref name="a"/>; <paramref name="done"/> runs on the UI thread when it ends. Throws when it cannot start.</summary>
        public static QuietRun Start(ScriptAction a, Action<QuietRun> done)
        {
            if (a.Elevated) throw new InvalidOperationException("a quiet run is never elevated");
            string missing = RunnerForm.Missing(a);
            if (missing != null) throw new FileNotFoundException(missing);
            var r = new QuietRun(a, done);
            r._proc = RunnerForm.Launch(a, out r._log);
            r._timer = new Timer { Interval = 2000 };
            r._timer.Tick += (s, e) => r.Poll();
            r._timer.Start();
            return r;
        }

        bool _abandoned;

        /// <summary>
        /// Stops the run (another task takes over, e.g. 关闭保护 or 暂停, which would make its tests fail):
        /// its whole process tree ends and its callback never comes.
        /// </summary>
        public void Abandon()
        {
            if (_abandoned) return;
            _abandoned = true;
            App.Log("quiet run " + _action.Key + ": stopped for another task");
            try { _timer.Stop(); _timer.Dispose(); } catch { }
            KillTree();
            try { if (_proc != null) _proc.Dispose(); } catch { }
        }

        // the whole tree: the wrapper's inner powershell would keep running after Kill()
        void KillTree()
        {
            if (_proc == null) return;
            try
            {
                if (_proc.HasExited) return;
                var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/T /F /PID " + _proc.Id)
                { UseShellExecute = false, CreateNoWindow = true };
                using (var k = System.Diagnostics.Process.Start(psi)) k.WaitForExit(5000);
            }
            catch { }
            try { if (!_proc.HasExited) _proc.Kill(); } catch { }
        }

        void Poll()
        {
            if (_abandoned) return;
            bool over = (DateTime.Now - _started).TotalMinutes > LimitMinutes;
            if (_proc != null && !_proc.HasExited && !over) return;
            _timer.Stop();
            _timer.Dispose();
            if (over && _proc != null && !_proc.HasExited)
            {
                App.Log("quiet run " + _action.Key + ": still running after " + LimitMinutes + " min, stopped");
                KillTree();
            }
            else
            {
                try { ExitCode = _proc.ExitCode; } catch { ExitCode = -1; }
            }
            if (_proc != null) _proc.Dispose();
            string text = Probe.ReadTail(_log, 256 * 1024) ?? "";
            Tests = RunnerForm.ParseTests(text).Where(t => !RunnerForm.IsDisruptive(t.Number)).ToList();
            App.Log("quiet run " + _action.Key + " done code=" + ExitCode + " tests=" + Tests.Count);
            try { _done(this); } catch (Exception e) { App.Log("quiet run callback: " + e); }
        }
    }

    /// <summary>
    /// The newest acceptance results the tray has (「运行验收」 or 「开启断网保护」, which runs
    /// them too), read back from its run log for the main window.
    /// </summary>
    sealed class LastRun
    {
        public string LogPath;
        public DateTime Time;
        public List<TestResult> Tests;
        public bool Finished;  // the log has the script's last lines (acceptance.ps1's SUMMARY, disruptive.ps1's RESULT)
        public bool Running;   // no SUMMARY yet and written to in the last 15 minutes

        static string _cacheKey, _disruptiveKey;
        static LastRun _cache, _disruptive;

        /// <summary>For previews: <see cref="Override"/> and <see cref="OverrideDisruptive"/> (sample results, or none) instead of this machine's logs.</summary>
        public static bool Preview;
        public static LastRun Override, OverrideDisruptive;

        /// <summary>The newest run with results of 普通验收 (scripts' 1-8 and 12: 运行验收, or the acceptance inside 开启保护).</summary>
        public static LastRun Read()
        {
            if (Preview) return Override;
            return Find(n => n.StartsWith("run-acceptance-", StringComparison.Ordinal) || n.StartsWith("run-on-", StringComparison.Ordinal) ||
                             n.StartsWith("run-setup-builtin-", StringComparison.Ordinal),
                "SUMMARY pass=", ref _cacheKey, ref _cache);
        }

        /// <summary>The newest run of 破坏性验收 (scripts' 9-11; disruptive.ps1 ends with RESULT lines).</summary>
        public static LastRun ReadDisruptive()
        {
            if (Preview) return OverrideDisruptive;
            return Find(n => n.StartsWith("run-disruptive-", StringComparison.Ordinal), "RESULT ", ref _disruptiveKey, ref _disruptive);
        }

        static LastRun Find(Func<string, bool> name, string done, ref string cacheKey, ref LastRun cache)
        {
            try
            {
                var dir = new DirectoryInfo(Paths.RunsDir);
                if (!dir.Exists) return null;
                FileInfo[] logs = dir.GetFiles("run-*.log").Where(f => name(f.Name))
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(5).ToArray();
                string key = string.Join("|", logs.Select(f => f.Name + ":" + f.Length + ":" + f.LastWriteTimeUtc.Ticks));
                if (key == cacheKey) return cache;
                LastRun found = null;
                foreach (FileInfo f in logs)
                {
                    string text = Probe.ReadTail(f.FullName, 256 * 1024) ?? "";
                    var r = new LastRun { LogPath = f.FullName, Time = f.LastWriteTime, Tests = RunnerForm.ParseTests(text) };
                    r.Finished = text.Contains(done);
                    r.Running = !r.Finished && (DateTime.Now - f.LastWriteTime).TotalMinutes < 15;
                    // A run that failed before the tests (UAC declined, deploy error) says nothing about them.
                    if (r.Tests.Count > 0 || r.Running) { found = r; break; }
                }
                cacheKey = key;
                cache = found;
                return found;
            }
            catch (Exception e)
            {
                App.Log("last run: " + e.Message);
                return null;
            }
        }
    }
}
