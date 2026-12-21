using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ExitLock
{
    static partial class Program
    {
        // Set by --after-update (the first start of a new version, from the update's apply.ps1) until
        // the tray is up: the file it then writes its version into. Meanwhile Crash exits with an error.
        static volatile string _afterUpdate;
        // Once that start is up: until when apply.ps1 still watches it (Updater.ProbationSeconds). A crash
        // before then offers 退回到更新前的版本 (exit Updater.ProbationExitCode; apply.ps1 puts it back).
        static DateTime _probationUntil = DateTime.MinValue;

        [STAThread]
        static int Main(string[] args)
        {
            App.NoLog = args.Length > 0 && args[0].StartsWith("--preview-", StringComparison.Ordinal);
            // The checks block on the network in pool threads (STUN alone takes six at once, each
            // waiting up to 2.5 s). The pool starts with one thread per core and adds about one a
            // second beyond that: on a 2- or 4-core PC the checks queued behind each other.
            int minWorker, minIo;
            System.Threading.ThreadPool.GetMinThreads(out minWorker, out minIo);
            System.Threading.ThreadPool.SetMinThreads(Math.Max(minWorker, 24), minIo);
            // A web request keeps the address it looked up for a host for 2 minutes. Through the TUN
            // that address is the core's fake IP; a core started again can give the host a new one,
            // and the checks went to the old one, failing for up to 2 minutes (seen in a VM). The
            // lookup is local and instant, so it is made for every request.
            System.Net.ServicePointManager.DnsRefreshTimeout = 0;
            // ExitLock.exe --selftest <file>: write one status check to a file and exit.
            // No UI; used by maintainers and scripts to read what the tray would show.
            if (args.Length >= 2 && args[0] == "--selftest") return SelfTest(args[1]);

            // ExitLock.exe --stun-selftest <out.txt>: the STUN parser against RFC 5769's samples
            // (no network). Writes "PASS ..." or "FAIL ..."; exit code 0 or 1.
            if (args.Length >= 2 && args[0] == "--stun-selftest")
            {
                string r = Stun.SelfTest();
                File.WriteAllText(args[1], r, new System.Text.UTF8Encoding(false));
                return r.StartsWith("PASS", StringComparison.Ordinal) ? 0 : 1;
            }

            // ExitLock.exe --sign-selftest <out.txt>: the release signature checks with a throwaway key
            // (no network). Writes "PASS ..." or "FAIL ..."; exit code 0 or 1.
            if (args.Length >= 2 && args[0] == "--sign-selftest")
            {
                string r = ReleaseSignature.SelfTest();
                File.WriteAllText(args[1], r, new System.Text.UTF8Encoding(false));
                return r.StartsWith("PASS", StringComparison.Ordinal) ? 0 : 1;
            }

            // ExitLock.exe --logic-selftest <out.txt>: 0.9's pure pieces (the 连接 page's
            // classes and Claude domains). Writes "PASS ..." or "FAIL ..."; exit code 0 or 1.
            if (args.Length >= 2 && args[0] == "--logic-selftest")
            {
                string r = LogicSelfTest();
                File.WriteAllText(args[1], r, new UTF8Encoding(false));
                return r.StartsWith("PASS", StringComparison.Ordinal) ? 0 : 1;
            }

            // ExitLock.exe --core-selftest <profile.yaml> <testdata dir> <out dir>: 0.11/0.12's pure pieces
            // (core-host.txt, the built-in core's config, subscriptions). Writes result.txt ("PASS ..." or
            // "FAIL ..."), builtin.yaml and subscription-profile.yaml for the core to check; exit code 0 or 1.
            if (args.Length >= 4 && args[0] == "--core-selftest")
            {
                string r;
                try { r = CoreSelfTest(args[1], args[2], args[3]); }
                catch (Exception e) { r = "FAIL " + e.GetType().Name + ": " + e.Message; }
                File.WriteAllText(Path.Combine(args[3], "result.txt"), r, new UTF8Encoding(false));
                return r.StartsWith("PASS", StringComparison.Ordinal) ? 0 : 1;
            }

            // ExitLock.exe --core-latest <out.txt>: what 设置 → 代理内核 → 检查更新 offers (a tested core; upstream= is
            // GitHub's latest), no download.
            if (args.Length >= 2 && args[0] == "--core-latest")
            {
                string r;
                try
                {
                    CoreUpdate.Build b = CoreUpdate.Latest();
                    string bundled = CoreHost.BundledCore();
                    string have = bundled != null ? CoreHost.CoreVersion(bundled) : "";
                    r = "tag=" + b.Tag + " name=" + b.Name + " size=" + b.Size + " sha256=" + b.Sha256 + " url=" + b.Url + " bundled=" + have + " newer=" + CoreUpdate.IsNewer(b, have) +
                        " upstream=" + b.Upstream;
                }
                catch (Exception e) { r = "error " + e.GetType().Name + ": " + e.Message; }
                File.WriteAllText(args[1], r, new UTF8Encoding(false));
                return r.StartsWith("tag=", StringComparison.Ordinal) ? 0 : 1;
            }

            // ExitLock.exe --parse-blocked <blocked.log> <out.txt>: how 记录 reads the watchdog's blocked.log
            // (one line per entry: program, count, UTC from, UTC to, address, and its path when logged). For the tests.
            if (args.Length >= 3 && args[0] == "--parse-blocked")
            {
                using (var r = new StreamReader(args[1], Encoding.UTF8))
                    File.WriteAllLines(args[2], Records.ParseBlocked(r).Select(b => b.App + " " + b.Count + " " + b.From.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss") + " " +
                                                                                b.To.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss") + " " + b.Sample +
                                                                                (b.Path.Length > 0 ? " " + b.Path : "")).ToArray(), new UTF8Encoding(false));
                return 0;
            }

            // ExitLock.exe --find-app <out.txt> <name.exe>...: where 直连程序 finds each program, the quick
            // way and after walking the installed programs' folders (one line each). Only reads.
            if (args.Length >= 3 && args[0] == "--find-app")
            {
                string[] names = args.Skip(2).ToArray();
                var quick = names.Select(n => AppFinder.Locate(n, null) ?? "-").ToArray();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                AppFinder.Search(names);
                long ms = watch.ElapsedMilliseconds;
                File.WriteAllLines(args[1], names.Select((n, i) => n + "\t" + quick[i] + "\t" + (AppFinder.Locate(n, null) ?? "-")).Concat(new[] { "search " + ms + " ms" }).ToArray(), new UTF8Encoding(false));
                return 0;
            }

            // ExitLock.exe --verify-release <ExitLock-vX.Y.Z.zip> <its .sig> [<public key .xml>]: what the
            // updater would decide about this zip (the built-in key unless one is given). Exit 0 valid, 1 not.
            if (args.Length >= 3 && args[0] == "--verify-release")
            {
                try
                {
                    var key = args.Length >= 4 ? ReleaseSignature.ParseXml(File.ReadAllText(args[3])) : ReleaseSignature.PublicKey;
                    return ReleaseSignature.Verify(Path.GetFileName(args[1]), ReleaseSignature.Sha256File(args[1]), File.ReadAllText(args[2]), key) ? 0 : 1;
                }
                catch { return 1; }
            }

            // ExitLock.exe --folder-acl <dir> <out.txt>: who else can change <dir>, and whether
            // harden_appdir.ps1 would fix it ("writers=a|b" and "refuse=..." lines).
            if (args.Length >= 3 && args[0] == "--folder-acl")
            {
                FolderAcl.Result r = FolderAcl.Check(args[1]);
                File.WriteAllText(args[2], "writers=" + string.Join("|", r.Writers) + "\r\nrefuse=" + (r.Refuse ?? "") +
                    (r.Error != null ? "\r\nerror=" + r.Error : ""), new System.Text.UTF8Encoding(false));
                return r.Error == null ? 0 : 1;
            }

            // ExitLock.exe --make-profile <input.txt> <out.yaml>: build a profile without installing it.
            // input.txt lines: mode=chain|direct|jump, jump=<share link> (0-2), residential=<host:port:user:pass> (not with mode=jump)
            if (args.Length >= 3 && args[0] == "--make-profile") return MakeProfile(args[1], args[2]);

            // ExitLock.exe --make-core-config <profile.yaml> <config.yaml> [port]: the built-in core's config
            // (core_install.ps1 -ConfigFile) from a profile, with a new API secret; port 7897 when not given.
            if (args.Length >= 3 && args[0] == "--make-core-config")
            {
                try
                {
                    int port = 7897;
                    if (args.Length >= 4 && (!int.TryParse(args[3], out port) || port < 1 || port > 65535)) throw new FormatException("port: " + args[3]);
                    string profile = File.ReadAllText(args[1], Encoding.UTF8).TrimStart('\uFEFF');
                    File.WriteAllText(args[2], CoreHost.ComposeBuiltin(profile, CoreHost.NewSecret(), port), new UTF8Encoding(false));
                    return 0;
                }
                catch (Exception e)
                {
                    try { File.WriteAllText(args[2] + ".error.txt", e.Message); } catch { }
                    return 1;
                }
            }

            // ExitLock.exe --edit-profile <ops.txt> <in.yaml> <out.yaml>: run the node manager's edits
            // without touching Clash Verge. ops.txt lines: add-jump=<link>, remove-jump=<name>,
            // exit=<host:port:user:pass> (replaces the first exit), add-exit=<residential>,
            // remove-exit=<name>, replace-exit=<name> | <residential>, add-route=<host>,
            // remove-route=<host>, jump-only=1|0 (the jump group in the exit group: 「只用跳板」, or not),
            // to-direct=1, to-chain=<link>[ | <link>...]. Writes <out>.summary.txt
            // (no credentials, addresses masked) or <out>.error.txt.
            if (args.Length >= 4 && args[0] == "--edit-profile") return EditProfile(args[1], args[2], args[3]);

            // ExitLock.exe --exit-watch <in.txt> <out.txt>: feeds the exit-IP change logic one check per
            // line ("<ip> <country> <0|1 switching in 管理节点>") and writes one event per line.
            if (args.Length >= 3 && args[0] == "--exit-watch") return ExitWatchTest(args[1], args[2]);

            // ExitLock.exe --update-selftest <outdir>: the whole update path against the latest release,
            // whatever its version: check, download, verify, unpack, and copy it over this folder once
            // this process exits; the copied exe then renders --preview-glyphs into <outdir>\started.png.
            // For a scratch copy of the program only (it replaces the folder it runs from).
            if (args.Length >= 2 && args[0] == "--update-selftest") return UpdateSelfTest(args[1]);
            // ExitLock.exe --apply-script <out.ps1> <src> <dst> <dataDir> <from> <tag> <pid> [startArgs [startSeconds]]: writes the
            // update's apply.ps1 (test.ps1 runs it on scratch folders). --update-result <update.log> <out>: what
            // the next start would report about the last update. (Program.UpdateChecks.cs)
            if (args.Length >= 8 && args[0] == "--apply-script") return ApplyScriptTest(args);
            if (args.Length >= 3 && args[0] == "--update-result") return UpdateResultTest(args[1], args[2]);
            // ExitLock.exe --ledger-report <dir> <nowLocal|-> <out.html> <out.txt>: the 保护报告 on the ledger in dir. (Program.LedgerChecks.cs)
            if (args.Length >= 5 && args[0] == "--ledger-report") return LedgerReportTest(args[1], args[2], args[3], args[4]);

            // ExitLock.exe --preview-nodes <profile.yaml> [<out.png> [ops.txt]]: the node manager
            // without the tray; never writes. With a png path it renders one screenshot and exits.
            if (args.Length >= 2 && args[0] == "--preview-nodes") return PreviewNodes(args);

            // ExitLock.exe --connections <out.txt> [address]: what the 连接 page reads (the core's connections
            // per program, the Claude ones that miss the residential exit) and, with an address, where it goes
            // (one CONNECT through the proxy port). Changes nothing.
            if (args.Length >= 2 && args[0] == "--connections") return ConnectionsTest(args[1], args.Length >= 3 ? args[2] : null);

            // ExitLock.exe --diagnostics <dir>: write the diagnostics zip into <dir> and exit.
            if (args.Length >= 2 && args[0] == "--diagnostics")
            {
                try
                {
                    LocalState l = Probe.Local();
                    ExitState x = Probe.Exits();
                    Diagnostics.Export(l, x, Probe.Evaluate(l, x, 0), args[1]);
                    return 0;
                }
                catch (Exception e)
                {
                    try { File.WriteAllText(Path.Combine(args[1], "diagnostics-error.txt"), e.ToString()); } catch { }
                    return 1;
                }
            }

            // ExitLock.exe --preview-wizard <page 0-6> [<out.png>] [<variant>]: show the wizard without running
            // anything; with a png path it renders one screenshot and exits (the variants: WizardForm.Preview).
            if (args.Length >= 2 && args[0] == "--preview-wizard")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                int page;
                int.TryParse(args[1], out page);
                if (args.Length >= 3) return Previews.Shot(WizardForm.Preview(page, args.Length >= 4 ? args[3] : null), args[2]);
                Application.Run(WizardForm.Preview(page));
                return 0;
            }

            // Screenshots with sample data (nothing runs): --preview-status <png> [state] [WxH] (states in Previews.Status),
            // --preview-run <png> [running|pass|fail|off], --preview-menu <png>, --preview-glyphs <png>.
            if (args.Length >= 2 && (args[0] == "--preview-status" || args[0] == "--preview-run" || args[0] == "--preview-menu" || args[0] == "--preview-glyphs" ||
                                     args[0] == "--preview-dialog"))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string state = args.Length >= 3 ? args[2] : "";
                if (args[0] == "--preview-dialog") return Previews.Dialog(args[1], state);
                if (args[0] == "--preview-status")
                    return Previews.Status(args[1], state, args.Length >= 4 ? args[3] : null, args.Length >= 5 ? args[4] : null, args.Length >= 6 ? args[5] : null);
                if (args[0] == "--preview-run") return Previews.Runner(args[1], state);
                if (args[0] == "--preview-menu") return Previews.Menu(args[1]);
                return Previews.Glyphs(args[1]);
            }

            // ExitLock.exe --run <off|on|restore|acceptance>: open just the runner window.
            if (args.Length >= 2 && args[0] == "--run")
            {
                ScriptAction a = args[1] == "off" ? ScriptAction.Off() : args[1] == "on" ? ScriptAction.On() :
                                 args[1] == "restore" ? ScriptAction.Restore() : args[1] == "acceptance" ? ScriptAction.Acceptance() : null;
                if (a == null) return 64;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var form = new RunnerForm(a);
                Application.Run(form);
                return form.ExitCode ?? 1223;
            }

            // ExitLock.exe --wfp-remove: the last resort when off.ps1 cannot run (PowerShell or its
            // C# compiler blocked): stops the watchdog and removes the WFP kill switch filters with
            // the code compiled into this exe. Asks for admin rights (UAC) itself.
            if (args.Length >= 1 && args[0] == "--wfp-remove") return WfpRemove();

            // ExitLock.exe --relaunch <pid>: started by 设置 → 语言's restart. Waits for the old
            // instance to exit (it holds the tray mutex), then runs as the tray.
            if (args.Length >= 2 && args[0] == "--relaunch")
            {
                int pid;
                if (int.TryParse(args[1], out pid))
                {
                    try { using (var old = System.Diagnostics.Process.GetProcessById(pid)) old.WaitForExit(15000); }
                    catch { } // gone already
                }
                args = new string[0];
            }

            // ExitLock.exe --moved-from <old folder> <pid>: the copy Relocate.OfferMove made and started. Waits
            // for the old instance, removes its files, then runs as the tray.
            string movedFrom = null;
            if (args.Length >= 3 && args[0] == "--moved-from")
            {
                movedFrom = args[1];
                Relocate.WaitFor(args[2]);
                args = new string[0];
            }

            // ExitLock.exe --after-update "<dataDir>\update-started.txt": the new version's first start by the
            // update's apply.ps1 (Updater.ApplyScript). Runs as the tray; see MarkStartedAfterUpdate and Crash.
            if (args.Length >= 2 && args[0] == Updater.AfterUpdateSwitch)
            {
                try
                {
                    if (Path.IsPathRooted(args[1]) && string.Equals(Path.GetFileName(args[1]), Updater.StartedMarker, StringComparison.OrdinalIgnoreCase))
                        _afterUpdate = args[1];
                }
                catch (ArgumentException) { } // not a path
                args = new string[0];
            }

            // An unknown or malformed switch must never fall through to tray mode
            // (first run would set autostart and create the desktop shortcut).
            if (args.Length > 0 && args[0].StartsWith("--")) return 64;

            bool created;
            using (var mutex = new Mutex(true, @"Local\ExitLockTray", out created))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ExitLockShow"))
            {
                if (!created)
                {
                    // Already running: ask that instance to open its panel.
                    show.Set();
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => Crash(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception);

                // The old tray program (from when this was called ClashGuard) first: it holds the old
                // data folder, which Paths.DataDir then moves to the new one.
                Legacy.StopOldTray();
                // on the Desktop, in Downloads ... before the first deployment: offered a move (then the copy runs)
                if (movedFrom != null) Relocate.FinishMove(movedFrom);
                else if (Relocate.OfferMove()) return 0;
                string marker = Path.Combine(Paths.DataDir, "first-run.done");
                bool firstRun = !File.Exists(marker);
                // (uptime: a start within a few minutes of boot was the login autostart)
                App.Log("start " + App.Version + " scripts=" + (Paths.ScriptsDir ?? "none") + " firstRun=" + firstRun +
                        " uptime=" + (int)Diagnostics.Uptime.TotalMinutes + "m verge=" + (System.Diagnostics.Process.GetProcessesByName("clash-verge").Length > 0 ? "running" : "closed"));
                try { if (firstRun) File.WriteAllText(marker, DateTime.Now.ToString("o")); } catch { }
                if (Legacy.DataDirMoved != null) App.Log(Legacy.DataDirMoved);

                var tray = new TrayApp(show, firstRun);
                if (_afterUpdate != null) MarkStartedAfterUpdate();
                Application.Run(tray);
                GC.KeepAlive(mutex);
                return 0;
            }
        }

        static int MakeProfile(string input, string output)
        {
            try
            {
                bool chain = true, jumpOnly = false;
                var jumps = new System.Collections.Generic.List<JumpNode>();
                Residential res = null;
                foreach (string raw in File.ReadAllLines(input))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (line.Length == 0 || line.StartsWith("#") || eq < 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                    if (k == "mode") { chain = v != "direct"; jumpOnly = v == "jump"; }
                    else if (k == "jump") jumps.Add(LinkParser.ParseJump(v));
                    else if (k == "residential") res = LinkParser.ParseResidential(v);
                }
                // mode=jump: 只用跳板, no residential
                if (jumpOnly && res != null) throw new FormatException("mode=jump takes no residential=");
                if (!jumpOnly && res == null) throw new FormatException("missing residential=");
                File.WriteAllText(output, ProfileBuilder.Build(chain, jumps, res), new System.Text.UTF8Encoding(false));
                return 0;
            }
            catch (Exception e)
            {
                try { File.WriteAllText(output + ".error.txt", e.Message); } catch { }
                return 1;
            }
        }

        static int EditProfile(string opsFile, string input, string output)
        {
            try
            {
                var ed = ProfileEditor.Load(input);
                foreach (string raw in File.ReadAllLines(opsFile))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (line.Length == 0 || line.StartsWith("#") || eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "add-jump") ed.AddJump(LinkParser.ParseJump(v));
                    else if (k == "remove-jump") ed.RemoveJump(v);
                    else if (k == "exit") ed.ReplaceExit(LinkParser.ParseResidential(v));
                    else if (k == "add-exit") ed.AddExit(LinkParser.ParseResidential(v));
                    else if (k == "remove-exit") ed.RemoveExit(v);
                    else if (k == "replace-exit")
                    {
                        int bar = v.IndexOf(" | ", StringComparison.Ordinal);
                        if (bar < 0) throw new FormatException("replace-exit=<name> | <residential>");
                        ed.ReplaceExit(v.Substring(0, bar).Trim(), LinkParser.ParseResidential(v.Substring(bar + 3)));
                    }
                    else if (k == "add-route") ed.AddRoute(v);
                    else if (k == "add-routes") ed.AddRoutes(v);
                    else if (k == "remove-route") ed.RemoveRoute(v);
                    else if (k == "jump-only") { if (v == "0") ed.RemoveJumpOnlyOption(); else ed.AddJumpOnlyOption(); }
                    else if (k == "to-direct") ed.SwitchToDirect();
                    else if (k == "to-chain") ed.SwitchToChain(v.Split(new[] { " | " }, StringSplitOptions.RemoveEmptyEntries).Select(LinkParser.ParseJump).ToList());
                    else if (k == "udp-guard") ed.AddUdpGuard();
                    else if (k == "narrow-ntp") ed.NarrowNtp();
                    else if (k == "stun-guard") ed.AddStunGuard();
                    else if (k == "sniffer") ed.AddSniffer();
                    else if (k == "saver") { if (v == "0") ed.RemoveSaver(); else ed.AddSaver(); }
                    else if (k == "strict") { if (v == "0") ed.RemoveStrict(); else ed.AddStrict(); }
                    else if (k == "ai-gate" || k == "claude-gate") ed.AddAiGates();
                    else if (k == "bind-ai") // 一号一出口: <service id>:<residential exit>, or <service id>:- to follow the exit group again
                    {
                        int c = v.IndexOf(':');
                        AiService s = c > 0 ? AiService.ById(v.Substring(0, c)) : null;
                        if (s == null) throw new FormatException("bind-ai=<claude|chatgpt|gemini>:<exit or ->");
                        string x = v.Substring(c + 1).Trim();
                        ed.BindAi(s, x == "-" ? null : x);
                    }
                    else if (k == "auto-jump") { if (v == "0") ed.RemoveAutoJump(); else ed.AddAutoJump(); }
                    // the subscription addresses (space-separated URLs; none: no subscription left), as 管理节点 saves them
                    else if (k == "subs") ed.SetSubscriptionRoutes(v.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(u => new SubscriptionEntry { Url = u }.Host));
                    else if (k == "move-jump")
                    {
                        int c = v.LastIndexOf(':');
                        if (c <= 0) throw new FormatException("move-jump=<name>:<place>");
                        ed.MoveJump(v.Substring(0, c), int.Parse(v.Substring(c + 1), System.Globalization.CultureInfo.InvariantCulture));
                    }
                    else if (k != "check") throw new FormatException("unknown op " + k);
                }
                if (ed.Problem != null) throw new InvalidOperationException(ed.Problem);
                File.WriteAllBytes(output, ed.ToBytes());
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("mode=" + (ed.NoResidential ? "jump" : ed.Chain ? "chain" : "direct"));
                sb.AppendLine("exitGroup=" + ed.ExitGroup + " exitName=" + ed.ExitName);
                sb.AppendLine("exit=" + Mask(ed.ExitHost) + ":" + ed.ExitPort + " user=" + (string.IsNullOrEmpty(ed.ExitUser) ? "none" : "set"));
                sb.AppendLine("exits=" + string.Join(",", ed.Exits.Select(x => x.Name + "(" + Mask(x.Host) + ":" + x.Port + ")")));
                sb.AppendLine("exitMembers=" + string.Join(",", ed.ExitMembers) + " jumpOnly=" + (ed.JumpOnlyOption ? "yes" : "no") +
                              (ed.LegacyJumpExits.Count > 0 ? " legacy=" + string.Join(",", ed.LegacyJumpExits) : ""));
                sb.AppendLine("jumpGroup=" + ed.JumpGroup + (ed.JumpProblem != null ? " problem=" + ed.JumpProblem : ""));
                sb.AppendLine("jumps=" + string.Join(",", ed.Jumps.Select(j => j.Name + "(" + (j.Dead ? "dead" : j.Type) + ")")));
                sb.AppendLine("routes=" + string.Join(",", ed.Routes.Select(r => Mask(r.Host) + (r.IsExit ? "(exit)" : ""))));
                sb.AppendLine("proxies=" + string.Join(",", ed.ProxyNames));
                sb.AppendLine("groups=" + string.Join(",", ed.GroupNames));
                sb.AppendLine("udpGuard=" + (ed.UdpGuardMissing ? "missing" : "ok"));
                sb.AppendLine("ntp=" + (ed.WideNtp ? "wide" : "ok"));
                sb.AppendLine("stun=" + (ed.StunOpen ? "open" : "ok"));
                sb.AppendLine("sniffer=" + (ed.SnifferMissing ? "missing" : "ok"));
                sb.AppendLine("saver=" + (ed.SaverOn ? "on" : "off"));
                sb.AppendLine("strict=" + (ed.StrictOn ? "on" : "off"));
                sb.AppendLine("subRoutes=" + string.Join(",", ed.SubscriptionRoutes.Select(Mask)));
                sb.AppendLine("claudeGroup=" + (ed.ClaudeGroup ?? "") + (ed.AiGroups.Count > 0 && ed.AiGroups[0].Missing ? " missing" : ""));
                sb.AppendLine("aiGroups=" + string.Join(",", ed.AiGroups.Select(a => a.Service.Id + ":" + (a.Group ?? (a.Missing ? (a.NoRules ? "norules" : "missing") : "")))));
                sb.AppendLine("aiBound=" + string.Join(",", ed.AiGroups.Where(a => a.Bound != null).Select(a => a.Service.Id + ":" + a.Bound)));
                sb.AppendLine("auto=" + (ed.AutoJumpGroup ?? "") + (ed.AutoJumpGroup != null ? "(" + ed.Jumps.First(j => j.Auto).Type + ":" + string.Join(",", ed.AutoJumpMembers) + ")" : ""));
                sb.AppendLine("changes=" + ed.Changes.Count);
                File.WriteAllText(output + ".summary.txt", sb.ToString(), new System.Text.UTF8Encoding(false));
                return 0;
            }
            catch (Exception e)
            {
                try { File.WriteAllText(output + ".error.txt", e.Message, new System.Text.UTF8Encoding(false)); } catch { }
                return 1;
            }
        }

        static int ExitWatchTest(string input, string output)
        {
            try
            {
                var w = new ExitWatch();
                var sb = new System.Text.StringBuilder();
                // An optional fourth column is the check's time in minutes from the start; without it
                // the checks are further apart than ExitWatch.RotateWindow (no rotation is seen).
                DateTime start = new DateTime(2026, 1, 1, 0, 0, 0);
                int line = 0;
                foreach (string raw in File.ReadAllLines(input))
                {
                    string[] p = raw.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length < 3) continue;
                    double minutes;
                    if (p.Length < 4 || !double.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out minutes))
                        minutes = line * (ExitWatch.RotateWindow.TotalMinutes + 1);
                    line++;
                    ExitEvent ev = w.Observe(p[0], p[1], p[2] == "1", start.AddMinutes(minutes));
                    sb.AppendLine(ev + (ev == ExitEvent.Changed || ev == ExitEvent.ChangedExpected ? " " + w.PrevIp + "->" + w.LastIp : ""));
                }
                sb.AppendLine("last=" + w.LastIp + " " + w.LastCountry);
                File.WriteAllText(output, sb.ToString(), new System.Text.UTF8Encoding(false));
                return 0;
            }
            catch (Exception e)
            {
                try { File.WriteAllText(output, "error=" + e.Message, new System.Text.UTF8Encoding(false)); } catch { }
                return 1;
            }
        }

        static string Mask(string host)
        {
            if (string.IsNullOrEmpty(host)) return "";
            if (ProfileEditor.IsIPv4(host)) { string[] p = host.Split('.'); return p[0] + ".x.x." + p[3]; }
            int d = host.IndexOf('.');
            return d > 0 ? "*" + host.Substring(d) : "*";
        }

        static int PreviewNodes(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            NodesForm f = NodesForm.Preview(args[1]);
            if (args.Length < 3)
            {
                Application.Run(f);
                return 0;
            }
            return Previews.Shot(f, args[2], () => { if (args.Length >= 4) f.PreviewEdits(File.ReadAllLines(args[3])); });
        }

        static int WfpRemove()
        {
            var me = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent());
            if (!me.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath, "--wfp-remove")
                    { UseShellExecute = true, Verb = "runas" });
                    return 0;
                }
                catch (Exception e)
                {
                    MessageBox.Show(L.T("需要管理员权限才能删除断网保护规则（", "Removing the protection filters needs administrator rights (") + e.Message + L.T("）。", ")."), "ExitLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }
            }
            string msg;
            int code = 0;
            try
            {
                // The watchdog would put the filters back within a minute: stand it down first.
                Directory.CreateDirectory(Paths.GuardDir);
                File.WriteAllText(Paths.OffFlag, "");
                foreach (string task in new[] { "ExitLock", "ExitLockRepair", "ExitLockQuick" })
                {
                    using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/Delete /TN " + task + " /F")
                    { UseShellExecute = false, CreateNoWindow = true }))
                        p.WaitForExit(15000);
                }
                // The guard service (scripts\guard_service.cs) runs the watchdog's task when the filters go.
                foreach (string sc in new[] { "stop ExitLockGuard", "delete ExitLockGuard" })
                {
                    using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("sc.exe", sc)
                    { UseShellExecute = false, CreateNoWindow = true }))
                        p.WaitForExit(20000);
                }
                int n = ExitLockWfp.Guard.Remove();
                ExitLockWfp.State s = ExitLockWfp.Guard.Read();
                bool gone = s.Known && !s.SubLayer && s.Filters == 0 && s.BootFilters == 0;
                if (!gone) code = 1;
                msg = gone ? L.T("断网保护已关闭：删除了 ", "Protection is off: removed ") + n + L.T(" 条 WFP 过滤规则，自愈任务也已停止。\n如需重新开启，请在 ExitLock 中打开「断网保护」开关。", " WFP filters and stopped the watchdog.\nTo turn it back on, switch Protection on in ExitLock.")
                           : L.T("删除了 ", "Removed ") + n + L.T(" 条，但仍有残留：", ", but some are left: ") + s;
            }
            catch (Exception e)
            {
                code = 1;
                msg = L.T("删除断网保护规则失败：", "Could not remove the protection filters: ") + e.Message;
            }
            MessageBox.Show(msg, "ExitLock", MessageBoxButtons.OK, code == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            return code;
        }

        static int SelfTest(string outFile)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                LocalState l = Probe.Local();
                long localMs = sw.ElapsedMilliseconds;
                ExitState x = Probe.Exits(early: e => { });
                Verdict v = Probe.Evaluate(l, x, x.Overseas.Ok ? 0 : 2);
                sb.AppendLine("version=" + App.Version + " scripts=" + (Paths.ScriptsDir ?? "none"));
                sb.AppendLine("local_ms=" + localMs + " total_ms=" + sw.ElapsedMilliseconds);
                sb.AppendLine("exit_timing " + x.Timing);
                sb.AppendLine("deployed=" + l.Deployed + " restore=" + l.RestoreAvailable + " offflag=" + l.OffFlag);
                sb.AppendLine("killswitch_on=" + l.KillSwitchOn + " wfp=" + l.Wfp + " legacy_firewall=" + l.LegacyFirewall);
                sb.AppendLine("firewall_block=" + l.FirewallBlock + " detail=" + l.FirewallDetail + " guard_rules=" + l.GuardRules + " other_allow=" + l.OtherOutboundAllow +
                              " source=" + l.FirewallSource + (l.FirewallError != null ? " error=" + l.FirewallError : ""));
                sb.AppendLine("tun=" + l.TunUp + " core_installed=" + l.ServiceInstalled + " core_running=" + l.ServiceRunning + " needs_builtin=" + l.NeedsBuiltin);
                sb.AppendLine("watchdog_last=" + l.WatchdogLast + " failed=" + l.WatchdogFailed + " stale=" + Probe.WatchdogStale(l));
                sb.AppendLine("folder=" + FolderAcl.Describe(l.Folder) + " direct=" + l.DirectApps.Count + " direct_missing=" + l.MissingDirectApps.Count);
                sb.AppendLine("paused=" + l.Paused + " pause_until=" + (l.PauseUntil.HasValue ? l.PauseUntil.Value.ToString("yyyy-MM-dd HH:mm:ss") : "") +
                              " lang=" + (L.English ? "en" : "zh") + " lang_choice=" + L.Choice + " core_conflict=" + l.CoreConflict);
                sb.AppendLine("other_clients=" + string.Join(",", l.OtherClients) + " foreign_proxy=" + (l.ForeignProxy ?? ""));
                sb.AppendLine("domestic ok=" + x.Domestic.Ok + " ip=" + x.Domestic.Ip + " where=" + x.Domestic.Where + " err=" + x.Domestic.Error);
                sb.AppendLine("overseas ok=" + x.Overseas.Ok + " ip=" + x.Overseas.Ip + " country=" + x.Overseas.Country + " err=" + x.Overseas.Error);
                sb.AppendLine("leak=" + Probe.IsLeak(x));
                if (x.Claude != null)
                    sb.AppendLine("claude ok=" + x.Claude.Ok + " ip=" + x.Claude.Ip + " country=" + x.Claude.Country + " err=" + x.Claude.Error + " leak=" + Probe.EdgeLeak(x, x.Claude));
                if (x.ChatGpt != null)
                    sb.AppendLine("chatgpt ok=" + x.ChatGpt.Ok + " ip=" + x.ChatGpt.Ip + " country=" + x.ChatGpt.Country + " err=" + x.ChatGpt.Error + " leak=" + Probe.EdgeLeak(x, x.ChatGpt));
                if (x.Gemini != null)
                    sb.AppendLine("gemini error=" + (x.Gemini.Error ?? "") + (x.Gemini.Conn != null ? " rule=" + Conns.RuleText(x.Gemini.Conn) + " chain=" + Conns.ChainText(x.Gemini.Conn) : "") + " leak=" + Probe.RouteLeak(x.Gemini));
                if (x.Type != null)
                    sb.AppendLine("type ok=" + x.Type.Ok + " ip=" + x.Type.Ip + " hosting=" + x.Type.Hosting + " proxy=" + x.Type.Proxy + " mobile=" + x.Type.Mobile +
                                  " as=" + x.Type.As + " err=" + x.Type.Error);
                if (x.Pure != null)
                    sb.AppendLine("ippure ok=" + x.Pure.Ok + " ip=" + x.Pure.Ip + " for=" + x.Pure.ForIp + " score=" + x.Pure.Score +
                                  " residential=" + x.Pure.Residential + " broadcast=" + x.Pure.Broadcast + " as=AS" + x.Pure.Asn + " " + x.Pure.AsOrg +
                                  " where=" + x.Pure.Place + " " + x.Pure.CountryCode + " err=" + x.Pure.Error);
                if (x.Trust != null)
                    sb.AppendLine("netcoffee ok=" + x.Trust.Ok + " for=" + x.Trust.ForIp + " trust=" + x.Trust.Score + " residential=" + x.Trust.Residential +
                                  " datacenter=" + x.Trust.Datacenter + " flags=" + string.Join(",", x.Trust.Flags) + " as=AS" + x.Trust.Asn + " " + x.Trust.AsOrg +
                                  " cc=" + x.Trust.CountryCode + " err=" + x.Trust.Error);
                string concern = Probe.QualityConcern(x);
                if (concern != null) sb.AppendLine("quality_concern=" + concern);
                if (x.Udp != null)
                    foreach (StunReply r in x.Udp.Domestic.Concat(x.Udp.Overseas))
                        sb.AppendLine("stun " + r.Server + " mapped=" + r.Mapped + " err=" + r.Error);
                StunReply udpLeak = Probe.UdpLeak(x);
                sb.AppendLine("udp_leak=" + (udpLeak != null) + (udpLeak != null ? " server=" + udpLeak.Server : ""));
                sb.AppendLine("verdict=" + v.State + " severity=" + v.Severity);
                sb.AppendLine("headline=" + v.Headline);
                sb.AppendLine("advice=" + v.Advice.Replace("\n", " / "));
                File.WriteAllText(outFile, sb.ToString(), new System.Text.UTF8Encoding(false));
                return v.Severity == Severity.Bad ? 2 : 0;
            }
            catch (Exception e)
            {
                File.WriteAllText(outFile, sb + "\nERROR " + e, new System.Text.UTF8Encoding(false));
                return 1;
            }
        }

        static string CoreSelfTest(string profilePath, string testdata, string outDir)
        {
            var fails = new List<string>();
            Action<bool, string> check = (ok, what) => { if (!ok) fails.Add(what); };

            // core-host.txt, as corehost.ps1 writes it
            CoreHost b = CoreHost.Parse(new[] { "# made by core_install.ps1", "kind=builtin", "name=ExitLock", "task=ExitLockCore", "tun=ExitLock", "port=7897",
                                                "controller=http:127.0.0.1:47897", @"allow=C:\x\a.exe", @"allow=C:\x\b.exe", "coreproc=exitlock-mihomo", "bogus" });
            check(b != null && b.Installed && b.Tun == "ExitLock" && b.Allow.Count == 2 && b.MixedPort == 7897 && b.Task == "ExitLockCore" && b.CoreProcs.Count == 1, "builtin host");
            // an older version's other client, or Clash Verge (no file): not the built-in core, to be moved (LegacyCore)
            check(CoreHost.Parse(new[] { "kind=client", "name=Mihomo Party", @"controller=pipe:MihomoParty\mihomo", "port=7890" }) == null, "client host is not read");
            check(CoreHost.Parse(new[] { "kind=verge", "name=x" }) == null && CoreHost.Parse(new string[0]) == null, "no host");
            string ep, secret;
            check(b.Endpoint(out ep, out secret) && ep == "http:127.0.0.1:47897", "builtin endpoint " + ep);
            check(!CoreHost.NotInstalled().Installed && CoreHost.NotInstalled().Tun == "ExitLock", "not installed");
            check(CoreHost.SampleBuiltin().Installed, "samples");

            // the built-in core's config
            string profile = File.ReadAllText(profilePath, Encoding.UTF8);
            string composed = CoreHost.ComposeBuiltin(profile, "0123456789abcdef0123456789abcdef", 7897);
            File.WriteAllText(Path.Combine(outDir, "builtin.yaml"), composed, new UTF8Encoding(false));
            check(CoreHost.YamlTop(composed, "external-controller") == "127.0.0.1:47897", "controller");
            check(CoreHost.YamlTop(composed, "secret") == "0123456789abcdef0123456789abcdef", "secret");
            check(CoreHost.YamlTop(composed, "mixed-port") == "7897" && Regex.Matches(composed, @"(?m)^mixed-port:").Count == 1, "one mixed-port");
            check(Regex.Matches(composed, @"(?m)^tun:").Count == 1 && Regex.Matches(composed, @"(?m)^  device: ExitLock$").Count == 1, "tun device");
            check(Regex.Matches(composed, @"(?m)^proxies:").Count == 1 && Regex.Matches(composed, @"(?m)^rules:").Count == 1, "profile kept");
            check(CoreHost.ComposeBuiltin(composed, "0123456789abcdef0123456789abcdef", 7897) == composed, "composed twice");
            check(CoreHost.YamlTop(composed, "geo-auto-update") == "true" && CoreHost.YamlTop(composed, "geo-update-interval") == "168" &&
                  Regex.Matches(composed, @"(?m)^geo-auto-update:").Count == 1, "geo databases updated weekly");
            // speed defaults, unless the profile sets them itself: tcp-concurrent on (top level), the TUN's mtu 1500
            Func<string, string> tunOf = y => { Match t = Regex.Match(y, @"(?m)^tun:[^\n]*\n(?:[ \t]+[^\n]*\n|[ \t]*\n)*"); return t.Success ? t.Value : ""; };
            const string key32 = "0123456789abcdef0123456789abcdef";
            check(CoreHost.YamlTop(composed, "tcp-concurrent") == "true" && Regex.Matches(composed, @"(?m)^tcp-concurrent:").Count == 1 &&
                  tunOf(composed).Contains("\n  mtu: ") && Regex.Matches(tunOf(composed), @"(?m)^\s+mtu\s*:").Count == 1 && tunOf(composed).Contains("\n  mtu: 1500\n"),
                  "tcp-concurrent and the TUN's mtu 1500");
            const string bare = "proxies: []\ntun:\n  enable: true\n  stack: mixed\nrules:\n  - MATCH,DIRECT\n";
            string bareComposed = CoreHost.ComposeBuiltin(bare, key32, 7897);
            string ownComposed = CoreHost.ComposeBuiltin(bare.Replace("  stack: mixed\n", "  stack: mixed\n  mtu: 9000\n").Replace("rules:", "tcp-concurrent: false\nrules:"), key32, 7897);
            string noTun = CoreHost.ComposeBuiltin("proxies: []\nrules:\n  - MATCH,DIRECT\n", key32, 7897);
            check(tunOf(bareComposed).Contains("\n  mtu: 1500\n") && CoreHost.YamlTop(bareComposed, "tcp-concurrent") == "true" &&
                  CoreHost.ComposeBuiltin(bareComposed, key32, 7897) == bareComposed && tunOf(noTun).Contains("\n  mtu: 1500\n"),
                  "mtu 1500 and tcp-concurrent added to a profile without them");
            check(tunOf(ownComposed).Contains("\n  mtu: 9000\n") && !ownComposed.Contains("mtu: 1500") &&
                  CoreHost.YamlTop(ownComposed, "tcp-concurrent") == "false" && Regex.Matches(ownComposed, @"(?m)^tcp-concurrent:").Count == 1 &&
                  CoreHost.ComposeBuiltin(ownComposed, key32, 7897) == ownComposed, "a profile's own mtu and tcp-concurrent kept");
            // at start (DropStoredFakeIp): a config composed before gets tcp-concurrent where composing puts it
            string noTcp = composed.Replace("tcp-concurrent: true\n", "");
            check(noTcp != composed && CoreHost.WithTcpConcurrent(noTcp) == composed &&
                  CoreHost.WithTcpConcurrent(noTcp.Replace("\n", "\r\n")) == composed.Replace("\n", "\r\n") &&
                  CoreHost.WithTcpConcurrent(composed) == composed && CoreHost.WithTcpConcurrent(ownComposed) == ownComposed &&
                  CoreHost.WithTcpConcurrent("unified-delay: true\n") == "unified-delay: true\n", "tcp-concurrent added to a config composed before");
            // fake-ips stay in memory: kept in cache.db, every DNS answer waits for the disk
            string oldComposed = composed.Replace("  store-selected: true\n", "  store-selected: true\n  store-fake-ip: true\n");
            check(!composed.Contains("store-fake-ip") && oldComposed != composed && CoreHost.WithoutStoredFakeIp(oldComposed) == composed &&
                  CoreHost.WithoutStoredFakeIp(oldComposed.Replace("\n", "\r\n")) == composed.Replace("\n", "\r\n") &&
                  CoreHost.WithoutStoredFakeIp(composed) == composed && CoreHost.WithoutStoredFakeIp("profile:\n  store-fake-ip: true\n") == "profile:\n  store-fake-ip: true\n",
                  "fake-ips not kept on disk");
            // 住宅握手: a residential HTTP was confirmed for is type http in the core's config, only that
            // line changing; without the confirmation it is socks5 again; a one-line node stays
            ProfileEditor resProf = ProfileEditor.Load(profilePath);
            YamlItem res0 = resProf.ExitItems.FirstOrDefault();
            string resKey = res0 == null ? "" : ResidentialHttp.Key(res0.Get("server"), res0.Port, res0.Get("username"), res0.Get("password"));
            string viaHttp = ResidentialHttp.Apply(composed, resProf, new HashSet<string> { resKey });
            File.WriteAllText(Path.Combine(outDir, "builtin-http.yaml"), viaHttp, new UTF8Encoding(false));
            string[] cl = composed.Split('\n'), hl = viaHttp.Split('\n');
            int[] diff = Enumerable.Range(0, Math.Min(cl.Length, hl.Length)).Where(i => cl[i] != hl[i]).ToArray();
            check(res0 != null && cl.Length == hl.Length && diff.Length == 1 && Regex.IsMatch(hl[diff[0]], @"^\s+type: http$") && Regex.IsMatch(cl[diff[0]], @"^\s+type: socks5$") &&
                  ResidentialHttp.Apply(viaHttp, resProf, new HashSet<string>()) == composed &&
                  ResidentialHttp.Apply(composed, resProf, new HashSet<string>()) == composed &&
                  ResidentialHttp.Apply(viaHttp, resProf, new HashSet<string> { resKey }) == viaHttp &&
                  ResidentialHttp.Apply(composed.Replace("\n", "\r\n"), resProf, new HashSet<string> { resKey }) == viaHttp.Replace("\n", "\r\n") &&
                  ResidentialHttp.Key("A.example", 1080, "u", "p") == ResidentialHttp.Key("a.example ", 1080, "u", "p") && ResidentialHttp.Key("a.example", 1080, "u", "p") != ResidentialHttp.Key("a.example", 1080, "u", "q"),
                  "residential asked with HTTP once confirmed");
            check(new ProfileEditor(null, Encoding.UTF8.GetBytes("proxies:\n  - {name: R, type: socks5, server: 192.0.2.5, port: 1080}\nproxy-groups:\n  - name: G\n    type: select\n    proxies: [R]\nrules:\n  - MATCH,G\n"))
                      .WithProxyType("R", "http") == null, "one-line residential left as it is");

            // from before the rename (ClashGuard): the markers it wrote are still recognised
            check(CoreHost.ComposeBuiltin(Legacy.ComposedHeader + " written by ClashGuard from profile.yaml\n" + profile, "0123456789abcdef0123456789abcdef", 7897) == composed &&
                  !composed.Contains("ClashGuard"), "old composed header dropped");
            check(ProfileBuilder.IsGenerated("# Generated by ClashGuard 0.12.1 (chain) on 2026-01-01 10:00") && ProfileBuilder.IsGenerated("﻿" + ProfileBuilder.Header + " 0.13.0 (direct)") &&
                  ProfileBuilder.IsGenerated(profile.Substring(0, profile.IndexOf('\n'))) && !ProfileBuilder.IsGenerated("# Generated by Clash Verge") && !ProfileBuilder.IsGenerated(null), "generated header, old and new");
            ProfileEditor saver = ProfileEditor.Load(profilePath);
            saver.AddSaver();
            string oldSaver = saver.ToText().Replace(ProfileEditor.SaverMark, Legacy.SaverMark);
            saver = new ProfileEditor(profilePath, new UTF8Encoding(false).GetBytes(oldSaver));
            bool saverWasOn = saver.SaverOn && oldSaver.Contains(Legacy.SaverMark);
            saver.RemoveSaver();
            check(saverWasOn && saver.Problem == null && !saver.SaverOn && !saver.ToText().Contains("saver (") && saver.ToText().Replace("\r\n", "\n") == profile.Replace("\r\n", "\n"), "old saving rules turned off");

            // subscriptions: Clash YAML (one-line and block items, nested options), and Base64 share links
            int unknown;
            List<JumpNode> yaml = Subscription.Parse(File.ReadAllText(Path.Combine(testdata, "subscription.yaml"), Encoding.UTF8), out unknown);
            check(string.Join(",", yaml.Select(n => n.Name)) == "HK 01,JP-VMess-WS,US Reality,SG-HY2", "yaml nodes " + string.Join(",", yaml.Select(n => n.Name)));
            check(yaml.Count == 4 && yaml[1].RawBlock != null && yaml[1].RawBlock.Any(l => l == "      headers:") && yaml[0].RawFlow != null && yaml[0].Field("password") == "example-pass", "yaml raw");
            List<JumpNode> links = Subscription.Parse(File.ReadAllText(Path.Combine(testdata, "subscription-b64.txt"), Encoding.UTF8), out unknown);
            check(links.Count == 2 && unknown == 1 && links[0].Name == "TJ-Sub", "base64 links " + links.Count + "/" + unknown);
            check(Subscription.IsUrl("https://sub.example.com/api?token=x") && !Subscription.IsUrl("hysteria2://a@b:1") && !Subscription.IsUrl("https://a b"), "subscription url");
            // 一键导入 links: the address inside (encoded, or not with its own "&" pieces), and nothing else
            const string subAddr = "https://sub.example.com/api/v1/client/subscribe?token=abc&flag=clash";
            check(Subscription.FromInstallLink("clash://install-config?url=" + Uri.EscapeDataString(subAddr) + "&name=Example") == subAddr, "install link encoded");
            check(Subscription.FromInstallLink("clash-verge://install-config?url=" + subAddr + "&name=Example") == subAddr, "install link plain");
            check(Subscription.FromInstallLink("sing-box://import-remote-profile?url=" + Uri.EscapeDataString(subAddr) + "#Example") == subAddr, "install link sing-box");
            check(Subscription.FromInstallLink("CLASHMETA://install-config?name=x&url=" + Uri.EscapeDataString(subAddr)) == subAddr, "install link url later");
            check(Subscription.FromInstallLink("clash://install-config?url=file%3A%2F%2F%2Fc%3A%2Fx.yaml") == null && Subscription.FromInstallLink("hysteria2://a@b:1?url=https://x") == null &&
                  Subscription.FromInstallLink("clash://install-config") == null && Subscription.FromInstallLink(subAddr) == null, "install link refused");
            JumpInput subInst = WizardLinks.Classify("  clash://install-config?url=" + Uri.EscapeDataString(subAddr) + "  ");
            check(subInst.What == JumpInput.Kind.Subscription && subInst.Url == subAddr, "install link in the wizard box");
            check(WizardLinks.Classify("clash://install-config?url=" + Uri.EscapeDataString(subAddr) + " hysteria2://example-password@hy.example.com:443/?sni=hy.example.com#A").What == JumpInput.Kind.Invalid, "install link among links");
            // the clipboard, when the wizard's 节点信息 opens: links and subscriptions only
            check(WizardLinks.FromClipboard("hysteria2://example-password@hy.example.com:443/?sni=hy.example.com#A\r\nhysteria2://example-password@hy2.example.com:443/?sni=hy2.example.com#B\r\n") == "hysteria2://example-password@hy.example.com:443/?sni=hy.example.com#A hysteria2://example-password@hy2.example.com:443/?sni=hy2.example.com#B", "clipboard links");
            check(WizardLinks.FromClipboard(subAddr) == subAddr && WizardLinks.FromClipboard("https://example.com/s/Ab12Cd34Ef") != null, "clipboard subscription");
            check(WizardLinks.FromClipboard("https://www.example.com/news/today") == null && WizardLinks.FromClipboard("hello world, nothing here") == null &&
                  WizardLinks.FromClipboard("192.0.2.5:1080:user1:example") == null && WizardLinks.FromClipboard("socks5://u:p@192.0.2.5:1080") == null && WizardLinks.FromClipboard("") == null, "clipboard other text");
            // a failed download says what it means for the subscription, not GitHub
            string subWhy = Subscription.Explain(new System.Net.WebException("x", System.Net.WebExceptionStatus.Timeout)) + Subscription.Explain(new System.Net.WebException("x", System.Net.WebExceptionStatus.NameResolutionFailure)) +
                         Subscription.Explain(new System.Net.WebException("x", System.Net.WebExceptionStatus.TrustFailure));
            // a program folder in a poor place, and the move: only the release's files copied, and only
            // identical copies removed from the old place (a file of the user's, and a changed one, stay)
            check(Relocate.Why(@"C:\Users\a\Desktop\ExitLock", @"C:\Users\a\Desktop", @"C:\Users\a\Downloads", @"C:\Users\a\AppData\Local\Temp\") != null &&
                  Relocate.Why(@"C:\Users\a\Downloads\ExitLock-v0.14.0\ExitLock", @"C:\Users\a\Desktop", @"C:\Users\a\Downloads", @"C:\Users\a\AppData\Local\Temp\") != null &&
                  Relocate.Why(@"C:\Users\a\AppData\Local\Temp\Temp1_ExitLock.zip\ExitLock", @"C:\Users\a\Desktop", @"C:\Users\a\Downloads", @"C:\Users\a\AppData\Local\Temp\") != null &&
                  Relocate.Why(@"D:\ExitLock", @"C:\Users\a\Desktop", @"C:\Users\a\Downloads", @"C:\Users\a\AppData\Local\Temp\") == null &&
                  Relocate.Why(@"C:\Users\a\DesktopTools\ExitLock", @"C:\Users\a\Desktop", @"C:\Users\a\Downloads", @"C:\Users\a\AppData\Local\Temp\") == null, "poor locations");
            string mvRoot = Path.Combine(outDir, "relocate");
            if (Directory.Exists(mvRoot)) Directory.Delete(mvRoot, true);
            string mvOld = Path.Combine(mvRoot, "ExitLock-v9", "ExitLock"), mvNew = Path.Combine(mvRoot, "D", "ExitLock");
            Directory.CreateDirectory(Path.Combine(mvOld, "scripts"));
            Directory.CreateDirectory(Path.Combine(mvOld, "docs", "img"));
            File.WriteAllText(Path.Combine(mvOld, "ExitLock.exe"), "exe");
            File.WriteAllText(Path.Combine(mvOld, "scripts", "deploy.ps1"), "deploy");
            File.WriteAllText(Path.Combine(mvOld, "docs", "img", "a.png"), "png");
            File.WriteAllText(Path.Combine(mvOld, "notes-of-mine.txt"), "mine");
            check(Relocate.OwnFolder(mvOld) && !Relocate.OwnFolder(Path.GetDirectoryName(mvOld)), "own folder");
            Relocate.Copy(mvOld, mvNew);
            bool mvCopied = File.Exists(Path.Combine(mvNew, "docs", "img", "a.png")) && File.Exists(Path.Combine(mvNew, "scripts", "deploy.ps1")) && !File.Exists(Path.Combine(mvNew, "notes-of-mine.txt"));
            bool mvRefused = false;
            try { Relocate.Copy(mvOld, mvNew); } catch (IOException) { mvRefused = true; }
            File.WriteAllText(Path.Combine(mvOld, "scripts", "deploy.ps1"), "changed here");
            int mvLeft = Relocate.CleanOld(mvOld, mvNew);
            check(mvCopied && mvRefused && mvLeft == 2 && File.Exists(Path.Combine(mvOld, "notes-of-mine.txt")) && File.Exists(Path.Combine(mvOld, "scripts", "deploy.ps1")) &&
                  !File.Exists(Path.Combine(mvOld, "ExitLock.exe")) && !Directory.Exists(Path.Combine(mvOld, "docs")) && File.Exists(Path.Combine(mvNew, "ExitLock.exe")), "move keeps what is not an identical copy " + mvLeft);
            File.Delete(Path.Combine(mvOld, "notes-of-mine.txt"));
            File.WriteAllText(Path.Combine(mvOld, "scripts", "deploy.ps1"), "deploy");
            check(Relocate.CleanOld(mvOld, mvNew) == 0 && !Directory.Exists(mvOld) && !Directory.Exists(Path.GetDirectoryName(mvOld)) && Relocate.CleanOld(mvNew, mvNew) == -1, "move removes the old folder");
            check(subWhy.IndexOf("GitHub", StringComparison.OrdinalIgnoreCase) < 0 && subWhy.Length > 40, "subscription errors " + subWhy);
            ProfileEditor ed = ProfileEditor.Load(profilePath);
            int before = ed.Jumps.Count(j => j.IsProxy && !j.Dead);
            foreach (JumpNode n in yaml.Concat(links)) ed.AddJump(n);
            int dup = 0;
            try { ed.AddJump(Subscription.Parse(File.ReadAllText(Path.Combine(testdata, "subscription.yaml"), Encoding.UTF8), out unknown)[0]); }
            catch (InvalidOperationException) { dup = 1; }
            File.WriteAllBytes(Path.Combine(outDir, "subscription-profile.yaml"), ed.ToBytes());
            check(ed.Jumps.Count(j => j.IsProxy && !j.Dead) == before + 6 && dup == 1, "jumps added " + (ed.Jumps.Count(j => j.IsProxy && !j.Dead) - before) + " dup " + dup);

            // 订阅更新: the jumps the subscription gave follow it (HK 01 gets a new password, SG-HY2 is dropped
            // there); the others stay as they are, and the second run changes nothing
            string subText = File.ReadAllText(Path.Combine(testdata, "subscription.yaml"), Encoding.UTF8);
            var sub = new SubscriptionEntry { Url = "https://sub.example.com/api?token=x" };
            foreach (JumpNode n in yaml) sub.Nodes.Add(new KeyValuePair<string, string>(n.Name, n.Name));
            {
                // 粘贴说明: text that is not a share link says what it looks like; several links or a subscription's
                // content pasted into the jump box are taken as nodes to tick
                string pzTwo = "hysteria2://example-password@hy.example.com:443/?sni=hy.example.com#A\nhysteria2://example-password@hy2.example.com:443/?sni=hy2.example.com#B";
                string pzB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(pzTwo));
                string pzGeneric = LinkParser.NotALink("hello world");
                string pzSub = LinkParser.NotALink(pzB64);
                string[] pzKinds = { pzGeneric, pzSub, LinkParser.NotALink("proxies:\n  - nothing: here\n"), LinkParser.NotALink("{\"outbounds\": [], \"log\": {}}"),
                                     LinkParser.NotALink("[Interface]\nPrivateKey = abc\nAddress = 10.0.0.2/32"), LinkParser.NotALink("192.0.2.5:1080:user1:example") };
                check(pzSub.Contains("2") && pzKinds.Distinct().Count() == 6 && LinkParser.NotALink(subText).Contains(yaml.Count.ToString()), "paste: what text that is not a link looks like");
                string pzErr = null;
                try { LinkParser.ParseJump(pzB64); } catch (FormatException pzEx) { pzErr = pzEx.Message; }
                check(pzErr == pzSub, "paste: a jump box's error names a subscription's content");
                int pzUnknown;
                List<JumpNode> pzB = WizardLinks.PastedNodes(pzB64, out pzUnknown), pzL = WizardLinks.PastedNodes(pzTwo, out pzUnknown), pzY = WizardLinks.PastedNodes(subText, out pzUnknown);
                check(pzB != null && pzB.Count == 2 && pzL != null && pzL.Count == 2 && pzL[1].Name == "B" && pzY != null && pzY.Count == yaml.Count, "paste: several nodes in a jump box");
                check(WizardLinks.PastedNodes("hysteria2://example-password@hy.example.com:443/?sni=hy.example.com#A", out pzUnknown) == null && WizardLinks.PastedNodes(subAddr, out pzUnknown) == null &&
                      WizardLinks.PastedNodes("", out pzUnknown) == null && WizardLinks.PastedNodes("hello world", out pzUnknown) == null, "paste: one link, an address or nothing is not a list");
                check(!SubscriptionSync.TooManyGone(1, 1) && SubscriptionSync.TooManyGone(2, 2) && !SubscriptionSync.TooManyGone(2, 1) && SubscriptionSync.TooManyGone(5, 3) &&
                      !SubscriptionSync.TooManyGone(10, 5) && !SubscriptionSync.TooManyGone(4, 0), "subscription: most jumps gone at once are left to Nodes");
            }
            string newer = Regex.Replace(subText.Replace("\"example-pass\"", "\"new-pass\""), @"(?m)^  - \{name: SG-HY2,.*\r?\n", "");
            List<JumpNode> fresh = Subscription.Parse(newer, out unknown);
            ProfileEditor synced = ProfileEditor.Load(Path.Combine(outDir, "subscription-profile.yaml"));
            int changesBefore = synced.Changes.Count;
            SyncResult sr = SubscriptionSync.Sync(synced, sub, fresh);
            string syncedText = synced.ToText();
            check(fresh.Count == 3 && sr.Updated == 1 && sr.Removed == 1 && sr.Unchanged == 2 && sub.Nodes.Count == 3, "sync " + fresh.Count + " u" + sr.Updated + " r" + sr.Removed + " s" + sr.Unchanged + " kept " + sub.Nodes.Count);
            check(syncedText.Contains("\"new-pass\"") && !syncedText.Contains("example-pass") && !synced.Jumps.Any(j => j.Name == "SG-HY2") &&
                  synced.Jumps.Any(j => j.Name == "HK 01") && synced.Jumps.Count(j => j.IsProxy && !j.Dead) == before + 5, "sync result");
            check(synced.Problem == null && synced.Changes.Count == changesBefore + 2, "sync changes " + (synced.Changes.Count - changesBefore));
            SyncResult again = SubscriptionSync.Sync(synced, sub, fresh);
            check(!again.Any && again.Unchanged == 3 && synced.ToText() == syncedText, "sync twice");
            File.WriteAllBytes(Path.Combine(outDir, "subscription-synced.yaml"), synced.ToBytes());
            // a provider renames a node (the traffic left in its name): found by protocol, server and port,
            // unchanged, and remembered under its new name
            List<JumpNode> renamed = Subscription.Parse(newer.Replace("'US Reality'", "'US Reality | 12.5 GB left'"), out unknown);
            SyncResult rn = SubscriptionSync.Sync(synced, sub, renamed);
            check(!rn.Any && rn.Unchanged == 3 && rn.Gone.Count == 0 && sub.Nodes.Any(n => n.Key == "US Reality" && n.Value == "US Reality | 12.5 GB left") &&
                  synced.ToText() == syncedText, "sync renamed " + rn.Unchanged + "/" + rn.Gone.Count);
            // an answer with none of them (a provider's error, another account's list): nothing is removed
            var lost = new SubscriptionEntry { Url = sub.Url, Nodes = new List<KeyValuePair<string, string>>(sub.Nodes) };
            List<JumpNode> other = Subscription.Parse("proxies:\n  - {name: Other, type: ss, server: 192.0.2.99, port: 1, cipher: aes-256-gcm, password: x}\n", out unknown);
            SyncResult none = SubscriptionSync.Sync(synced, lost, other);
            check(other.Count == 1 && !none.Any && none.Gone.Count == 3 && lost.Nodes.Count == 3 && synced.ToText() == syncedText, "sync none found " + none.Removed + "/" + none.Gone.Count);
            // the list: JSON round trip, and a jump deleted by hand is forgotten
            List<SubscriptionEntry> stored = SubscriptionSync.FromJson(SubscriptionSync.ToJson(new List<SubscriptionEntry> { sub }));
            check(stored.Count == 1 && stored[0].Url == sub.Url && stored[0].Nodes.Select(n => n.Key + "=" + n.Value).SequenceEqual(sub.Nodes.Select(n => n.Key + "=" + n.Value)), "subscriptions json");
            check(SubscriptionSync.FromJson("[{\"url\":\"not a url\",\"nodes\":[]}]").Count == 0 && SubscriptionSync.FromJson("garbage?").Count == 0, "subscriptions json bad");
            // a file that is not a list is told apart from an empty one (Read keeps it aside, not overwritten)
            bool badJson, badList, badEmpty, badBlank;
            SubscriptionSync.FromJson("[{\"url\":", out badJson);
            SubscriptionSync.FromJson("{\"url\":\"https://sub.example.com/x\"}", out badList);
            SubscriptionSync.FromJson("[]", out badEmpty);
            SubscriptionSync.FromJson(" \r\n", out badBlank);
            check(badJson && badList && !badEmpty && !badBlank, "subscriptions json: not a list is bad, empty is not");
            synced.RemoveJump("HK 01");
            SubscriptionSync.Prune(stored, synced);
            check(stored[0].Nodes.Count == 2 && !stored[0].Nodes.Any(n => n.Key == "HK 01"), "prune");
            // 订阅地址: the hosts of the subscriptions that still have a jump in the profile, each once, what is
            // pending over what is stored; the profile's rules for them go to the jump group, written once
            var noJump = new SubscriptionEntry { Url = "https://gone.example.org/x" };
            noJump.Nodes.Add(new KeyValuePair<string, string>("No Such Jump", "No Such Jump"));
            var sameHost = new SubscriptionEntry { Url = "https://SUB.example.com/other", Nodes = new List<KeyValuePair<string, string>>(stored[0].Nodes) };
            List<string> subHosts = SubscriptionSync.Hosts(new[] { stored[0], noJump, sameHost }, new SubscriptionEntry[0], synced);
            check(subHosts.Count == 1 && subHosts[0] == "sub.example.com", "subscription hosts " + string.Join(",", subHosts));
            check(SubscriptionSync.Hosts(new[] { stored[0] }, new[] { new SubscriptionEntry { Url = stored[0].Url } }, synced).Count == 0 &&
                  SubscriptionSync.Hosts(new SubscriptionEntry[0], new[] { stored[0] }, synced).Count == 1, "subscription hosts, pending over stored");
            bool subAdded = synced.SetSubscriptionRoutes(subHosts);
            string rulesText = synced.ToText();
            check(subAdded && !synced.SetSubscriptionRoutes(subHosts) && synced.ToText() == rulesText &&
                  Regex.Matches(rulesText, "(?m)^  - DOMAIN,sub\\.example\\.com,Jump " + Regex.Escape(ProfileEditor.SubscriptionMark) + "\\r?$").Count == 1 &&
                  synced.SubscriptionRoutes.SequenceEqual(subHosts) && !synced.Routes.Any(r => r.Host == "sub.example.com"), "subscription rules written once");
            // 部署向导 with a subscription address: its nodes ticked by default, the first profile built from them with the
            // subscription's host through the jump alone (wizard-subscription.yaml, for the core to check); none of those
            // rules without a residential (everything goes through the jump then)
            List<JumpNode> wizardNodes = WizardLinks.DefaultPicks(Subscription.Parse(subText, out unknown));
            string wizardFirst = WizardLinks.WithAutoJump(WizardLinks.WithSubscriptionRoutes(ProfileBuilder.Build(true, wizardNodes, LinkParser.ParseResidential("192.0.2.5:1080:user1:example")), new[] { "sub.example.com" }));
            File.WriteAllText(Path.Combine(outDir, "wizard-subscription.yaml"), wizardFirst, new UTF8Encoding(false));
            var wizardEd = new ProfileEditor(null, new UTF8Encoding(false).GetBytes(wizardFirst));
            check(wizardNodes.Count == 4 && wizardEd.Problem == null && wizardEd.Chain && wizardEd.Jumps.Count(j => j.IsProxy && !j.Dead) == 4 &&
                  wizardEd.SubscriptionRoutes.SequenceEqual(new[] { "sub.example.com" }) && ProfileBuilder.IsGenerated(wizardFirst.Substring(0, wizardFirst.IndexOf('\n'))) &&
                  Regex.Matches(wizardFirst, "(?m)^  - DOMAIN,sub\\.example\\.com,Jump " + Regex.Escape(ProfileEditor.SubscriptionMark) + "\\r?$").Count == 1,
                  "wizard: the first profile from a subscription " + wizardNodes.Count + "/" + (wizardEd.Problem ?? "") + "/" + string.Join(",", wizardEd.SubscriptionRoutes));
            string wizardJumpOnly = ProfileBuilder.Build(true, Subscription.Parse(subText, out unknown).Take(1).ToList(), null);
            check(WizardLinks.WithSubscriptionRoutes(wizardJumpOnly, new[] { "sub.example.com" }) == wizardJumpOnly, "wizard: no subscription rules without a residential");
            // 跳板自动切换 on from the first profile with two jumps or more: first in the jump group (the core's
            // default), the jumps in their order, the dead node still last (acceptance check 9); not with one jump
            WizardAutoJumpCheck(check, wizardEd);
            check(WizardLinks.WithAutoJump(wizardJumpOnly) == wizardJumpOnly && WizardLinks.WithAutoJump(wizardFirst) == wizardFirst &&
                  WizardLinks.WithAutoJump("not a profile") == "not a profile", "wizard: no automatic jump switching with one jump, or twice");
            string wizardJumpOnly2 = WizardLinks.WithAutoJump(ProfileBuilder.Build(true, Subscription.Parse(subText, out unknown).Take(2).ToList(), null));
            File.WriteAllText(Path.Combine(outDir, "wizard-jump-only-auto.yaml"), wizardJumpOnly2, new UTF8Encoding(false));
            var jumpOnlyAuto = new ProfileEditor(null, new UTF8Encoding(false).GetBytes(wizardJumpOnly2));
            check(jumpOnlyAuto.Problem == null && jumpOnlyAuto.AutoJumpGroup != null && jumpOnlyAuto.AutoJumpMembers.Count == 2,
                  "wizard: automatic jump switching with two jumps and no residential");

            // 切换内核: ExitLock's own profile carries over to the new core; another config never does
            BackupContent carried = WizardForm.Carried(new UTF8Encoding(false).GetString(ed.ToBytes()));
            check(carried != null && carried.Editor().Jumps.Count(j => j.IsProxy && !j.Dead) == before + 6, "carried over");
            check(WizardForm.Carried(composed) == null && WizardForm.Carried(File.ReadAllText(Path.Combine(testdata, "subscription.yaml"), Encoding.UTF8)) == null && WizardForm.Carried("") == null, "others not carried");

            return fails.Count == 0 ? "PASS core hosts, built-in config, subscriptions" : "FAIL " + string.Join("; ", fails);
        }

        /// <summary>The setup wizard's first profile: 跳板自动切换 first in the jump group, over the jumps in order, the dead node last.</summary>
        static void WizardAutoJumpCheck(Action<bool, string> check, ProfileEditor ed)
        {
            string auto = ed.AutoJumpGroup;
            List<string> order = ed.JumpOrder;
            check(auto != null && ed.Jumps.Count > 0 && ed.Jumps[0].Name == auto && ed.Jumps[ed.Jumps.Count - 1].Dead &&
                  ed.AutoJumpMembers.SequenceEqual(order) && order.Count == 4,
                  "wizard: automatic jump switching first in the jump group " + (auto ?? "none") + "/" + string.Join(",", ed.Jumps.Select(j => j.Name)));
        }

        static string LogicSelfTest()
        {
            var bad = new System.Collections.Generic.List<string>();
            int n = 0;
            Action<bool, string> check = (ok, what) => { n++; if (!ok) bad.Add(what); };
            check(Conns.IsAi("claude.ai") && Conns.IsAi("API.Anthropic.com") && Conns.IsAi("a.claudeusercontent.com.") &&
                  !Conns.IsAi("notclaude.ai") && !Conns.IsAi("anthropic.com.evil.net") && !Conns.IsAi(""), "claude domains");
            Func<string, string, Conn> conn = (host, chain) => new Conn { Host = host, Chains = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Reverse(chain.Split('>'))) };
            check(Conns.Way(conn("claude.ai", "Overseas>Res"), "Overseas") == ConnWay.Proxy, "way claude via exit");
            check(Conns.Way(conn("claude.ai", "DIRECT"), "Overseas") == ConnWay.AiOff, "way claude direct");
            check(Conns.Way(conn("claude.ai", "Other>Node"), "Overseas") == ConnWay.AiOff, "way claude other group");
            check(Conns.Way(conn("claude.ai", "Other>Node"), null) == ConnWay.Proxy, "way claude, exit group unknown");
            check(Conns.Way(conn("claude.ai", "REJECT"), "Overseas") == ConnWay.Reject, "way claude rejected");
            check(Conns.Way(conn("www.bilibili.com", "DIRECT"), "Overseas") == ConnWay.Direct, "way direct");
            check(Conns.ChainText(conn("x", "Overseas>Jump>Res")) == "Overseas → Jump → Res", "chain text");
            check(CoreMode.Decide("rule", "direct") == CoreMode.Act.FixAndTell && CoreMode.Decide("rule", "global") == CoreMode.Act.FixAndTell &&
                  CoreMode.Decide("direct", "direct") == CoreMode.Act.Fix && CoreMode.Decide("direct", "global") == CoreMode.Act.FixAndTell &&
                  CoreMode.Decide("direct", "rule") == CoreMode.Act.None && CoreMode.Decide("rule", null) == CoreMode.Act.None, "core mode set back to rule, told once per change");
            check(AiService.ForHost("chatgpt.com") == AiService.ChatGpt && AiService.ForHost("cdn.oaistatic.com") == AiService.ChatGpt &&
                  AiService.ForHost("api.openai.com.") == AiService.ChatGpt && AiService.ForHost("gemini.google.com") == AiService.Gemini &&
                  AiService.ForHost("aistudio.google.com") == AiService.Gemini && AiService.ForHost("www.google.com") == null &&
                  AiService.ForHost("accounts.google.com") == null && AiService.ForHost("notopenai.com") == null, "ai service hosts");
            check(!Probe.SafeForSlow(false), "no STUN or AI service check without the filters");
            check(AiService.ChatGpt.IsRule("DOMAIN-SUFFIX,chatgpt.com,ChatGPT") && AiService.Gemini.IsRule("domain, gemini.google.com ,X") &&
                  !AiService.Gemini.IsRule("DOMAIN-SUFFIX,google.com,X") && !AiService.Claude.IsRule("DOMAIN-SUFFIX,chatgpt.com,X") &&
                  !AiService.ChatGpt.IsRule("DOMAIN-KEYWORD,openai,X"), "ai service rules");
            check(Conns.Way(conn("gemini.google.com", "DIRECT"), "Overseas") == ConnWay.AiOff && Conns.Way(conn("chatgpt.com", "ChatGPT>Overseas>Res"), "Overseas") == ConnWay.Proxy, "way gemini / chatgpt");
            {
                // 一号一出口: a service fixed to its own residential passes that exit, not the exit group; the gate leaves it alone
                HashSet<string> keep = Conns.BoundExits;
                Conns.BoundExits = new HashSet<string> { "Res2" };
                check(Conns.Way(conn("claude.ai", "Claude>Res2"), "Overseas") == ConnWay.Proxy && Conns.Way(conn("claude.ai", "Other>Node"), "Overseas") == ConnWay.AiOff, "way claude via its fixed exit");
                Conns.BoundExits = keep;
                var rb = new RouteInfo { ExitGroup = "Overseas" };
                rb.Ai.Add(new RouteInfo.AiRoute { Service = AiService.Claude, Group = "Claude", Bound = "Res2" });
                rb.Ai.Add(new RouteInfo.AiRoute { Service = AiService.ChatGpt, Group = "ChatGPT" });
                List<AiService> heldB = AiGate.Held(rb);
                check(!heldB.Contains(AiService.Claude) && heldB.Contains(AiService.ChatGpt) == (AiGate.Enabled && AiGate.ServiceOn(AiService.ChatGpt)), "gate does not hold a service fixed to its own exit");
            }
            {
                var gx = new ExitState { Domestic = new ExitInfo { Ok = true, Ip = "198.51.100.23", Country = "CN" }, Overseas = new ExitInfo { Ok = true, Ip = "203.0.113.45", Country = "US" } };
                gx.Claude = new ExitInfo { Ok = true, Ip = "203.0.113.45", Country = "US" };
                gx.ChatGpt = new ExitInfo { Ok = true, Ip = "198.51.100.23", Country = "CN" };
                check(Probe.AiLeak(gx, AiService.All) == AiService.ChatGpt, "ai leak chatgpt edge");
                gx.ChatGpt = new ExitInfo { Ok = true, Ip = "203.0.113.45", Country = "US" };
                gx.Gemini = new TraceResult { Host = "gemini.google.com", ExitGroup = "Overseas", Conn = conn("gemini.google.com", "DIRECT") };
                check(Probe.AiLeak(gx, AiService.All) == AiService.Gemini, "ai leak gemini route");
                gx.Gemini.Conn = conn("gemini.google.com", "Gemini>Overseas>Res");
                check(Probe.AiLeak(gx, AiService.All) == null, "ai no leak");
            }
            {
                // AI 流量走向: every program's connections to an AI service's own hosts that did not pass the exit group;
                // a rejected one (AI 闸门) and a shared CDN are not listed; the same program and host count once
                Func<string, string, string, Conn> pc = (proc, host, chain) => { Conn c = conn(host, chain); c.Process = proc; return c; };
                var snap = new ConnSnapshot { ExitGroup = "Overseas" };
                snap.List.Add(pc("chrome.exe", "claude.ai", "Claude>Overseas>Res"));
                snap.List.Add(pc("claude.exe", "api.anthropic.com", "DIRECT"));
                snap.List.Add(pc("claude.exe", "api.anthropic.com", "DIRECT"));
                snap.List.Add(pc("chrome.exe", "chatgpt.com", "Other>Node"));
                snap.List.Add(pc("chrome.exe", "gemini.google.com", "REJECT"));
                snap.List.Add(pc("chrome.exe", "www.gstatic.com", "DIRECT"));
                System.Collections.Generic.List<StrayConn> st = AiRouting.Stray(snap, AiService.All);
                check(st != null && st.Count == 2 && st[0].Service == AiService.Claude && st[0].Direct && st[0].Count == 2 &&
                      st[1].Service == AiService.ChatGpt && !st[1].Direct, "ai routing: stray connections");
                check(AiRouting.Stray(snap, new[] { AiService.Gemini }).Count == 0 && AiRouting.Stray(new ConnSnapshot { Error = "x" }, AiService.All) == null, "ai routing: only services on, none on error");
                string line = AiRouting.Line(st, AiService.Claude);
                check(line != null && line.Contains("claude.exe") && line.Contains("api.anthropic.com") && AiRouting.Line(st, AiService.Gemini) == null && AiRouting.Line(null, AiService.Claude) == null, "ai routing: the row's line");
            }
            {
                // AI 出口一致性: only masked addresses; one exit all month is steady; moves are counted, the exit in
                // use when the 30 days began counts as their first; a leak or an unchecked state records nothing
                check(AiExits.Mask("203.0.113.45") == "203.0.113.*" && AiExits.Mask("2001:db8:1:2::5") == "2001:db8:1::*" &&
                      AiExits.Mask("not an ip") == "" && AiExits.Mask(null) == "", "ai exits: masked");
                DateTime now0 = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
                var lines = new System.Collections.Generic.List<AiExitSeen>
                {
                    new AiExitSeen { Time = now0.AddDays(-40), Service = "claude", Exit = "203.0.113.*", Country = "US" },
                    new AiExitSeen { Time = now0.AddDays(-2), Service = "claude", Exit = "203.0.113.*", Country = "US" },
                    new AiExitSeen { Time = now0.AddDays(-20), Service = "chatgpt", Exit = "198.51.100.*", Country = "US" },
                    new AiExitSeen { Time = now0.AddDays(-10), Service = "chatgpt", Exit = "192.0.2.*", Country = "JP" },
                    new AiExitSeen { Time = now0.AddDays(-9), Service = "chatgpt", Exit = "198.51.100.*", Country = "US" },
                    new AiExitSeen { Time = now0.AddDays(-5), Service = "chatgpt", Exit = "192.0.2.*", Country = "JP" },
                };
                AiExitSummary cs = AiExits.Summarize(lines, AiService.Claude, now0);
                check(cs.Any && cs.Exits == 1 && cs.Changes == 0 && cs.Current == "203.0.113.*", "ai exits: steady claude");
                AiExitSummary gs = AiExits.Summarize(lines, AiService.ChatGpt, now0);
                check(gs.Exits == 2 && gs.Changes == 3 && gs.Current == "192.0.2.*" && gs.Country == "JP" && gs.Since.ToUniversalTime() == now0.AddDays(-5), "ai exits: chatgpt moved three times");
                check(!AiExits.Summarize(lines, AiService.Gemini, now0).Any, "ai exits: gemini none");
                Mark am;
                AiExits.Text(cs, out am);
                Mark gm;
                string gt = AiExits.Text(gs, out gm);
                check(am == Mark.Ok && gm == Mark.Warn && gt.Contains("192.0.2.*") && !gt.Contains("192.0.2.1"), "ai exits: the record's text");
                // a log that began two days ago does not claim 30 days
                AiExitSummary fresh2 = AiExits.Summarize(lines.Skip(1).ToList(), AiService.Claude, now0);
                Mark fm;
                check(cs.Whole && !fresh2.Whole && fresh2.Changes == 0 && AiExits.Text(fresh2, out fm).Split(':', '：')[0] != AiExits.Text(cs, out am).Split(':', '：')[0] && fm == Mark.Ok, "ai exits: a short record says so");
                var ax = new ExitState { Time = now0, Domestic = new ExitInfo { Ok = true, Ip = "198.51.100.23", Country = "CN" }, Overseas = new ExitInfo { Ok = true, Ip = "203.0.113.45", Country = "US" } };
                ax.Claude = new ExitInfo { Ok = true, Ip = "203.0.113.45", Country = "US" };
                ax.ChatGpt = new ExitInfo { Ok = true, Ip = "198.51.100.23", Country = "CN" }; // a leak: not recorded
                ax.Gemini = new TraceResult { Host = "gemini.google.com", ExitGroup = "Overseas", Conn = conn("gemini.google.com", "Gemini>Overseas>Res") };
                System.Collections.Generic.List<AiExitSeen> seen = AiExits.Seen(ax, AiService.All);
                check(seen.Count == 2 && seen[0].Service == "claude" && seen[0].Exit == "203.0.113.*" && seen[1].Service == "gemini" && seen.All(v => v.Exit.EndsWith("*")), "ai exits: what a check saw");
                ax.NotChecked = true;
                check(AiExits.Seen(ax, AiService.All).Count == 0, "ai exits: nothing when not checked");
            }
            {
                // 防封体检: all right is 100; a ! takes half a ✗; a leak caps it at 49; unknowns are left out; the most first
                Func<string, Mark, int, AntiBanItem> ab = (k, m, w) => new AntiBanItem { Key = k, Label = k, Mark = m, Weight = w, Text = k + " says\nmore" };
                AntiBanResult good = AntiBan.Compute(new[] { ab("exit", Mark.Ok, AntiBan.Leak), ab("lang", Mark.Info, AntiBan.Language), ab("tz", Mark.Wait, AntiBan.TimeZone) });
                check(good.Score == 100 && good.Fixes.Count == 0 && good.Checked == 2 && good.Unknown == 1 && good.Mark == Mark.Ok, "anti-ban: all right");
                AntiBanResult some = AntiBan.Compute(new[] { ab("exit", Mark.Ok, AntiBan.Leak), ab("lang", Mark.Warn, AntiBan.Language), ab("type", Mark.Warn, AntiBan.IpType), ab("tz", Mark.Fail, AntiBan.TimeZone) });
                check(some.Score == 100 - 5 - 10 - 15 && some.Mark == Mark.Warn && some.Fixes.Select(f => f.Key).SequenceEqual(new[] { "tz", "type", "lang" }), "anti-ban: weights and order");
                AntiBanResult leak = AntiBan.Compute(new[] { ab("dns", Mark.Fail, AntiBan.DnsLeak), ab("lang", Mark.Ok, AntiBan.Language) });
                check(leak.Score == 49 && leak.Mark == Mark.Fail && leak.Fixes[0].Key == "dns", "anti-ban: a leak is never fair");
                check(AntiBan.Compute(new[] { ab("a", Mark.None, 10) }).Score == -1 && AntiBan.Compute(null).Score == -1, "anti-ban: nothing checked");
                check(AntiBan.Compute(Enumerable.Range(0, 12).Select(i => ab("x" + i, Mark.Fail, 20))).Score == 0, "anti-ban: not below 0");
                check(AntiBan.FixLine(ab("lang", Mark.Warn, AntiBan.Language)).StartsWith("lang") && !AntiBan.FixLine(ab("lang", Mark.Warn, 10)).Contains("more"), "anti-ban: a fix's first line");
                check(AntiBan.PureMark(10) == Mark.Ok && AntiBan.PureMark(45) == Mark.Warn && AntiBan.PureMark(IpPure.RiskyScore) == Mark.Fail && AntiBan.PureMark(-1) == Mark.None &&
                      AntiBan.TrustMark(80) == Mark.Ok && AntiBan.TrustMark(30) == Mark.Warn && AntiBan.TrustMark(10) == Mark.Fail, "anti-ban: the sites' scores as marks");
            }
            {
                // 换出口前预检: ip-api's answer; what holds a switch back (no connection, data center, another country,
                // a third move in 30 days) and what is only noted (a proxy listing, the same network)
                PrecheckSeen pr = ExitPrecheck.Parse("{\"status\":\"success\",\"countryCode\":\"US\",\"isp\":\"Comcast\",\"hosting\":false,\"proxy\":true,\"mobile\":false,\"query\":\"203.0.113.77\"}");
                check(pr.Reached && pr.Country == "US" && pr.Ip == "203.0.113.77" && pr.Proxy && !pr.Hosting && pr.Isp == "Comcast", "precheck: ip-api parsed");
                PrecheckSeen pf = ExitPrecheck.Parse("{\"status\":\"fail\",\"message\":\"reserved range\"}");
                check(!pf.Reached && pf.Error.Contains("reserved range") && !ExitPrecheck.Parse("<html>").Reached, "precheck: ip-api refused");
                var pnow = new ExitState { Domestic = new ExitInfo { Ok = true, Ip = "198.51.100.23", Country = "CN" }, Overseas = new ExitInfo { Ok = true, Ip = "203.0.113.45", Country = "US" } };
                DateTime pt = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
                PrecheckVerdict pv = ExitPrecheck.Decide(pr, pnow, new List<AiExitSeen>(), AiService.All, pt);
                check(!pv.Hold && pv.Notes.Any(n => n.Contains("203.0.113.*")) && !string.Join("|", pv.Notes).Contains("203.0.113.77") && pv.Notes.Count == 3, "precheck: same network, a proxy listing: no hold");
                PrecheckSeen ph = new PrecheckSeen { Reached = true, Ip = "192.0.2.9", Country = "JP", Hosting = true };
                check(ExitPrecheck.Decide(ph, pnow, null, null, pt).Problems.Count == 2, "precheck: data center in another country");
                check(ExitPrecheck.Decide(new PrecheckSeen { Error = "refused" }, pnow, null, null, pt).Hold, "precheck: no connection");
                check(!ExitPrecheck.Decide(new PrecheckSeen { Skipped = true, Error = "https" }, pnow, null, null, pt).Hold, "precheck: a kind it cannot reach is not held");
                var moves = new List<AiExitSeen>
                {
                    new AiExitSeen { Time = pt.AddDays(-20), Service = "claude", Exit = "198.51.100.*", Country = "US" },
                    new AiExitSeen { Time = pt.AddDays(-10), Service = "claude", Exit = "192.0.2.*", Country = "US" },
                    new AiExitSeen { Time = pt.AddDays(-5), Service = "claude", Exit = "203.0.113.*", Country = "US" },
                };
                PrecheckSeen pus = new PrecheckSeen { Reached = true, Ip = "198.18.0.5", Country = "US" };
                check(ExitPrecheck.Decide(pus, pnow, moves, new[] { AiService.Claude }, pt).Problems.Single().Contains("Claude") &&
                      !ExitPrecheck.Decide(pr, pnow, moves, new[] { AiService.Claude }, pt).Hold, "precheck: a third move is held, staying is not");
                check(ExitPrecheck.DecideJump(null, "timeout").Hold && !ExitPrecheck.DecideJump(120, null).Hold, "precheck: a jump's speed test");
                check(ExitPrecheck.Question("Res2", ExitPrecheck.Decide(ph, pnow, null, null, pt)).Contains("Res2"), "precheck: the question names the target");
            }
            check(Conns.Bytes(512) == "512 B" && Conns.Bytes(1536) == "1.5 KB" && Conns.Bytes(5L * 1048576) == "5.0 MB" && Conns.Bytes(50L * 1048576) == "50 MB", "bytes");

            // AI 闸门's decision
            var none = new System.Collections.Generic.List<string>();
            var known = new System.Collections.Generic.List<string> { "203.0.113.1" };
            check(AiGate.Decide(true, true, none, null, "203.0.113.1") == AiGate.Step.Baseline, "gate first ip is the baseline");
            check(AiGate.Decide(true, true, known, null, "203.0.113.1") == AiGate.Step.None, "gate confirmed ip");
            check(AiGate.Decide(true, true, known, null, "203.0.113.2") == AiGate.Step.Close, "gate new ip closes");
            check(AiGate.Decide(true, true, known, "203.0.113.2", "203.0.113.2") == AiGate.Step.None, "gate stays closed on the same ip");
            check(AiGate.Decide(true, true, known, "203.0.113.2", "203.0.113.3") == AiGate.Step.Close, "gate another new ip");
            check(AiGate.Decide(true, true, known, "203.0.113.2", "203.0.113.1") == AiGate.Step.Open, "gate back to a confirmed ip opens");
            check(AiGate.Decide(true, true, known, "203.0.113.2", null) == AiGate.Step.None, "gate no ip seen: unchanged");
            check(AiGate.Decide(false, true, known, "203.0.113.2", "203.0.113.2") == AiGate.Step.Open, "gate turned off opens");
            check(AiGate.Decide(true, false, known, "203.0.113.2", "203.0.113.2") == AiGate.Step.Open, "gate without its group opens");
            check(AiGate.Decide(false, true, known, null, "203.0.113.9") == AiGate.Step.None, "gate off: nothing");

            // 住宅流量: counting from the core's connections
            check(Traffic.Size(0) == "0 MB" && Traffic.Size(850L * 1024 * 1024) == "850 MB" && Traffic.Size(3355443200L) == "3.1 GB", "traffic size");
            Func<string, long, long, string[], object> c2 = (id, up, down, chains) => new System.Collections.Generic.Dictionary<string, object>
            {
                { "id", id }, { "upload", up }, { "download", down }, { "chains", chains.Cast<object>().ToArray() },
            };
            var keys = new System.Collections.Generic.Dictionary<string, string> { { "Res-A", "a:1" }, { "Res-B", "b:2" } };
            var added = new System.Collections.Generic.Dictionary<string, long>();
            Action<string, long, long> add = (k, u, d) => { long o; added.TryGetValue(k, out o); added[k] = o + u + d; };
            var last = TrafficMeter.Count(new object[] { c2("1", 100, 1000, new[] { "Res-A", "Overseas" }), c2("2", 5, 5, new[] { "DIRECT" }) }, null, keys, add);
            check(added.Count == 0, "traffic baseline adds nothing");
            last = TrafficMeter.Count(new object[] { c2("1", 150, 3000, new[] { "Res-A", "Overseas" }), c2("3", 10, 20, new[] { "Res-B", "Overseas" }), c2("2", 50, 50, new[] { "DIRECT" }) }, last, keys, add);
            long ga, gb2;
            check(added.TryGetValue("a:1", out ga) && ga == 2050 && added.TryGetValue("b:2", out gb2) && gb2 == 30 && added.Count == 2, "traffic counts the growth through residentials only");
            last = TrafficMeter.Count(new object[] { c2("3", 10, 20, new[] { "Res-B", "Overseas" }) }, last, keys, add);
            check(added["a:1"] == 2050 && added["b:2"] == 30, "traffic a closed connection adds nothing more");

            // 时区: Taipei is fine whatever the exit; Beijing time offers Taipei; else the exit's own offset is fine
            TimeSpan eight = TimeSpan.FromHours(8), minus5 = TimeSpan.FromHours(-5);
            check(TimeZoneCheck.Evaluate(TimeZoneCheck.Taipei, "Taipei", eight, -18000, "America/New_York", false).Kind == TimeZoneCheck.Kind.Taipei, "tz taipei with a US exit");
            check(TimeZoneCheck.Evaluate(TimeZoneCheck.Taipei, "Taipei", eight, null, null, false).Mark == Mark.Ok, "tz taipei with no exit");
            TimeZoneCheck.Result bj = TimeZoneCheck.Evaluate(TimeZoneCheck.Beijing, "Beijing", eight, 28800, "Asia/Shanghai", false);
            check(bj.Kind == TimeZoneCheck.Kind.Beijing && bj.OfferTaipei, "tz beijing offers taipei");
            check(TimeZoneCheck.Evaluate("Eastern Standard Time", "Eastern", minus5, -18000, "America/New_York", false).Kind == TimeZoneCheck.Kind.Matches, "tz matches the exit");
            TimeZoneCheck.Result diff = TimeZoneCheck.Evaluate("Tokyo Standard Time", "Tokyo", TimeSpan.FromHours(9), -18000, "America/New_York", false);
            check(diff.Kind == TimeZoneCheck.Kind.Differs && diff.OfferTaipei, "tz differs offers taipei");
            check(TimeZoneCheck.Evaluate("Tokyo Standard Time", "Tokyo", TimeSpan.FromHours(9), null, null, false).Kind == TimeZoneCheck.Kind.Unknown, "tz exit unknown");
            // 自动设置时区 on: a zone that is fine now warns (Windows may put Beijing time back) and offers to turn it off;
            // a zone that is not fine offers Taipei, and the fix turns it off too (AutoOn)
            TimeZoneCheck.Result ta = TimeZoneCheck.Evaluate(TimeZoneCheck.Taipei, "Taipei", eight, -18000, "America/New_York", true);
            check(ta.Kind == TimeZoneCheck.Kind.Taipei && ta.Mark == Mark.Warn && ta.OfferAutoOff && !ta.OfferTaipei && ta.AutoOn && ta.OfferFix && ta.Text.Split('\n').Length == 2, "tz taipei with automatic time zone on");
            check(!TimeZoneCheck.Evaluate(TimeZoneCheck.Taipei, "Taipei", eight, null, null, false).OfferFix, "tz taipei, automatic time zone off: nothing to do");
            TimeZoneCheck.Result ma = TimeZoneCheck.Evaluate("Eastern Standard Time", "Eastern", minus5, -18000, "America/New_York", true);
            check(ma.Kind == TimeZoneCheck.Kind.Matches && ma.Mark == Mark.Warn && ma.OfferAutoOff, "tz matches with automatic time zone on");
            TimeZoneCheck.Result ba = TimeZoneCheck.Evaluate(TimeZoneCheck.Beijing, "Beijing", eight, 28800, "Asia/Shanghai", true);
            check(ba.OfferTaipei && !ba.OfferAutoOff && ba.AutoOn && ba.Mark == Mark.Warn, "tz beijing with automatic time zone on offers taipei");
            check(TimeZoneCheck.Evaluate("Tokyo Standard Time", "Tokyo", TimeSpan.FromHours(9), null, null, true).OfferAutoOff, "tz exit unknown, automatic time zone on");

            // 定位: all off is fine; Windows or any browser on offers to turn it off
            LocationCheck.Result lo = LocationCheck.Evaluate(false, false, false, 2, 2);
            check(lo.Mark == Mark.Ok && !lo.OfferFix, "location all off");
            check(DirectApps.Never(@"D:\Apps\Chrome\Application\chrome.exe") != null && DirectApps.Never(@"D:\Tools\Python312\python.exe") != null &&
                  DirectApps.Never(@"C:\Program Files\nodejs\node.exe") != null && DirectApps.Never(@"D:\Brave\BRAVE.EXE") != null &&
                  DirectApps.Never(@"C:\Program Files\ToDesk\ToDesk.exe") == null && DirectApps.IsBrowser("360se.exe") && !DirectApps.IsHost("steam.exe"),
                  "browsers and script hosts never go direct");
            check(LocationCheck.Evaluate(false, null, false, 0, 0).Mark == Mark.Ok, "location off, no chrome, no firefox");
            LocationCheck.Result lw = LocationCheck.Evaluate(true, false, false, 0, 0);
            check(lw.Mark == Mark.Warn && lw.OfferFix && lw.Text.Contains("Windows"), "location windows on");
            LocationCheck.Result lc = LocationCheck.Evaluate(false, true, false, 1, 1);
            check(lc.Mark == Mark.Warn && lc.Text.Contains("Chrome") && !lc.Text.Contains("Windows"), "location chrome on");
            check(LocationCheck.Evaluate(false, false, true, 0, 0).OfferFix, "location edge on");
            LocationCheck.Result lf = LocationCheck.Evaluate(false, false, false, 2, 1);
            check(lf.Mark == Mark.Warn && lf.Text.Contains("Firefox"), "location a firefox profile on");

            // 语言: Chinese first with an overseas exit warns and offers English first (only on a click); traditional
            // Chinese fits a Taiwan exit; English first set by the button offers going back
            LanguageCheck.Result lz = LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "zh-CN", Edge = "en-US", WindowsLanguage = "en-US" }, "US");
            check(lz.Mark == Mark.Warn && lz.OfferFix && !lz.Forced && lz.Chinese == 1 && lz.Text.Contains("Chrome") && lz.Text.Contains("US"), "language chrome chinese");
            check(LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "en-US", Firefox = "en", WindowsLanguage = "en-GB" }, "US").Mark == Mark.Ok, "language english");
            check(LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "zh-TW" }, "TW").Mark == Mark.Ok && LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "zh-TW" }, "JP").Mark == Mark.Warn, "language traditional chinese");
            LanguageCheck.Result lfo = LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "en-US", ChromeForced = true, Firefox = "zh-CN", FirefoxForced = false }, "US");
            check(lfo.Forced && lfo.OfferFix && lfo.Mark == Mark.Warn && lfo.Text.Contains("Firefox"), "language chrome forced, firefox still chinese");
            LanguageCheck.Result lback = LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "en-US", ChromeForced = true }, "US");
            check(lback.Mark == Mark.Ok && lback.Forced && !lback.OfferFix, "language forced english offers going back");
            check(LanguageCheck.Evaluate(new LanguageCheck.Sample { WindowsLanguage = "zh-CN" }, "US").Mark == Mark.Info, "language no browsers");
            check(LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "en-US", WindowsLanguage = "zh-CN" }, "US").Text.Split('\n').Length == 2 &&
                  LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "en-US", WindowsLanguage = "en-US", WindowsRegion = "CN" }, "US").Text.Split('\n').Length == 2 &&
                  LanguageCheck.Evaluate(new LanguageCheck.Sample { Chrome = "en-US", WindowsLanguage = "en-US", WindowsRegion = "US" }, "US").Text.Split('\n').Length == 1, "language windows note");
            check(LanguageCheck.First("zh-CN,zh;q=0.9,en") == "zh-CN" && LanguageCheck.IsChinese("zh") && LanguageCheck.IsChinese("zh_CN") && LanguageCheck.IsChinese("ZH-hans") &&
                  !LanguageCheck.IsChinese("zu") && !LanguageCheck.IsChinese("") && LanguageCheck.FitsExit("zh-Hant-HK", "HK") && !LanguageCheck.FitsExit("zh-CN", "HK"), "language tags");

            // 浏览器锁定: off offers to lock; on and in place offers to unlock; lifted with the core
            // stopped is fine; wanted but not in place with the core running warns and offers again
            Func<bool, bool, bool, bool, BrowserLock.Result> bl = (wanted, inPlace, running, installed) =>
                BrowserLock.Evaluate(new BrowserLock.Sample { Wanted = wanted, Port = 7897, InPlace = inPlace, CoreRunning = running, CoreInstalled = installed });
            check(bl(false, false, true, true).Offer == BrowserLock.Offer.On && bl(false, false, true, true).Mark == Mark.Info, "browser lock off offers on");
            check(bl(false, false, false, false).Offer == BrowserLock.Offer.None, "browser lock needs the built-in core");
            check(bl(true, true, true, true).Mark == Mark.Ok && bl(true, true, true, true).Offer == BrowserLock.Offer.Off && bl(true, true, true, true).Text.Contains("127.0.0.1:7897"), "browser lock on");
            check(bl(true, false, false, true).Mark == Mark.Info && bl(true, false, false, true).Offer == BrowserLock.Offer.Off, "browser lock lifted with the core stopped");
            check(bl(true, false, true, true).Mark == Mark.Warn && bl(true, false, true, true).Offer == BrowserLock.Offer.Again, "browser lock missing while the core runs");
            const string lockJson = "{\"ProxyMode\":\"fixed_servers\",\"ProxyServer\":\"127.0.0.1:7897\",\"ProxyBypassList\":\"<local>;10.0.0.0/8\"}";
            check(BrowserLock.ChromiumValueOk(lockJson, "127.0.0.1:7897") && !BrowserLock.ChromiumValueOk(lockJson, "127.0.0.1:7890") &&
                  !BrowserLock.ChromiumValueOk("{\"ProxyMode\":\"system\"}", "127.0.0.1:7897") && !BrowserLock.ChromiumValueOk(null, "127.0.0.1:7897") &&
                  !BrowserLock.ChromiumValueOk("{\"ProxyMode\":\"fixed_servers\",\"ProxyServer\":\"127.0.0.1:78970\"}", "127.0.0.1:7897"), "browser lock policy value");

            // 换机迁移: the file opens with its password only, and holds what was put in
            var content = new BackupContent
            {
                App = "0.9.0", Created = "2026-12-09 10:00", Profile = "proxies:\n  - name: \"中文\"\n",
                DirectApps = new System.Collections.Generic.List<string> { @"C:\Program Files\ToDesk\ToDesk.exe" },
                ConfirmedIps = new System.Collections.Generic.List<string> { "203.0.113.1", "203.0.113.2" },
            };
            byte[] sealedFile = Backup.Encrypt(Backup.Pack(content), "correct horse");
            BackupContent back2 = Backup.Unpack(Backup.Decrypt(sealedFile, "correct horse"));
            check(back2.Profile == content.Profile && back2.App == "0.9.0" &&
                  back2.DirectApps.SequenceEqual(content.DirectApps) && back2.ConfirmedIps.SequenceEqual(content.ConfirmedIps), "backup round trip");
            bool refused = false;
            try { Backup.Decrypt(sealedFile, "wrong horse"); } catch (InvalidDataException) { refused = true; }
            check(refused, "backup wrong password refused");
            refused = false;
            byte[] tampered = (byte[])sealedFile.Clone();
            tampered[tampered.Length / 2] ^= 1;
            try { Backup.Decrypt(tampered, "correct horse"); } catch (InvalidDataException) { refused = true; }
            check(refused, "backup tampering refused");
            refused = false;
            try { Backup.Decrypt(Encoding.UTF8.GetBytes("proxies: []"), "x"); } catch (InvalidDataException) { refused = true; }
            check(refused, "backup not a migration file");
            check(Encoding.UTF8.GetString(sealedFile).IndexOf("ToDesk", StringComparison.Ordinal) < 0, "backup is not readable without the password");

            // line breaking (Wrap): at every width, no line starts with closing punctuation or ends with
            // an opening bracket, Latin words stay whole, the text is all there, and no last line is one character
            string[] samples =
            {
                "无法上网且托盘程序无法打开时，双击它并在管理员确认中选择「是」。",
                "本机 DNS 由内核接管（fake-ip），查询不会直接发给运营商。",
                "Newark, New Jersey · AS64500 Example Cable Communications",
                "界面语言，重新启动 ExitLock 后生效。「跟随系统」：Windows 为中文时显示中文，否则显示英文。",
                "海外出口 IP 已变为 203.0.113.88（US），确认之前 Claude 的连接被拒绝，其他网站不受影响。",
            };
            bool kinsoku = true, whole = true, words = true, widows = true;
            using (var f = new System.Drawing.Font("Microsoft YaHei UI", 9f))
                foreach (string t in samples)
                    for (int w = 60; w <= 700; w += 7)
                    {
                        System.Collections.Generic.List<string> lines = Wrap.Lines(t, f, w);
                        if (string.Concat(lines).Replace(" ", "") != t.Replace(" ", "")) whole = false;
                        Func<char, bool> latin = c => c < 128 && char.IsLetterOrDigit(c);
                        int pos = 0;
                        for (int i = 0; i < lines.Count; i++)
                        {
                            string l = lines[i];
                            if (l.Length == 0) continue;
                            if (w >= 100 && (i > 0 && "，。、；：！？）」』”’》".IndexOf(l[0]) >= 0) || w >= 100 && (i < lines.Count - 1 && "（「『“‘《".IndexOf(l[l.Length - 1]) >= 0))
                            {
                                if (kinsoku) bad.Add("wrap at " + w + ": " + string.Join(" | ", lines));
                                kinsoku = false;
                            }
                            // a line ending inside a Latin word or number (every word here fits a line of 140)
                            int at = t.IndexOf(l, pos, StringComparison.Ordinal);
                            if (at < 0) { whole = false; break; }
                            pos = at + l.Length;
                            if (i < lines.Count - 1 && pos < t.Length && w >= 140 && latin(t[pos - 1]) && latin(t[pos])) words = false;
                        }
                        if (lines.Count > 1 && w >= 120)
                        {
                            string tailLine = lines[lines.Count - 1].Trim();
                            int cjk = tailLine.Count(c => c >= 0x3400 && c <= 0x9FFF);
                            if (cjk == 1 && tailLine.All(c => (c >= 0x3400 && c <= 0x9FFF) || "，。、；：！？）」』”’》".IndexOf(c) >= 0)) widows = false;
                        }
                    }
            check(kinsoku, "wrap: no closing punctuation starts a line, no opening bracket ends one");
            check(whole, "wrap: every character kept");
            check(words, "wrap: Latin words not split");
            check(widows, "wrap: no last line of one character");

            // LogTail: a log read again gives only the lines added since; a rewritten one is read from the top
            {
                string ltFile = Path.Combine(Path.GetTempPath(), "exitlock-tail-" + Guid.NewGuid().ToString("N") + ".log");
                try
                {
                    var ltTail = new LogTail(ltFile);
                    bool ltAll;
                    File.WriteAllText(ltFile, "2026-01-01 a\r\n2026-01-01 b\n2026-01-01 c", new UTF8Encoding(true));
                    var ltR1 = ltTail.Read(out ltAll);
                    bool ltFirst = ltAll && ltR1.Count == 2 && ltR1[0] == "2026-01-01 a" && ltR1[1] == "2026-01-01 b";
                    File.AppendAllText(ltFile, "\n2026-01-02 d\n", new UTF8Encoding(false));
                    var ltR2 = ltTail.Read(out ltAll);
                    bool ltGrown = !ltAll && ltR2.Count == 2 && ltR2[0] == "2026-01-01 c" && ltR2[1] == "2026-01-02 d";
                    var ltR3 = ltTail.Read(out ltAll);
                    bool ltNone = !ltAll && ltR3.Count == 0;
                    File.WriteAllText(ltFile, "2026-01-02 d\n2026-01-02 e and some more to be longer than before\n", new UTF8Encoding(false));
                    var ltR4 = ltTail.Read(out ltAll);
                    bool ltRewritten = ltAll && ltR4.Count == 2 && ltR4[0] == "2026-01-02 d";
                    check(ltFirst && ltGrown && ltNone && ltRewritten, "log tail: new lines only, a rewritten log from the top (" + ltFirst + ltGrown + ltNone + ltRewritten + ")");
                }
                finally { try { File.Delete(ltFile); } catch { } }
            }

            // the watchdog's log parsed a few lines at a time: a repeat joins the event before it, without changing the one handed out
            {
                var wp = new Records.WatchdogParse();
                wp.Line("2026-01-01 10:00:01 WFP filters repaired (3 missing)");
                wp.Line("2026-01-01 10:01:01 WFP filters repaired (3 missing)");
                wp.Line("2026-01-01 10:01:30 all is well");
                List<RecordEvent> wpShown = wp.Events;
                string wpDetail = wpShown.Count == 1 ? wpShown[0].Detail : "";
                Records.WatchdogParse wp2 = wp.Continue();
                wp2.Line("2026-01-01 10:02:01 WFP filters repaired (3 missing)");
                wp2.Line("2026-01-01 10:20:00 FAIL: something");
                check(wpShown.Count == 1 && wpShown[0].Detail == wpDetail && wpDetail.Contains("2") &&
                      wp2.Events.Count == 2 && wp2.Events[0].Detail.Contains("3") && wp2.Events[1].Kind == "wd:fail", "watchdog log: repeats joined, parsed on without changing what was shown");
            }

            {
                // the orange shield tells the states apart: × held back by protection, ‖ paused, — off, ! the rest
                Func<Overall, bool, Glyph> wg = (st, pa) => TrayApp.WarnGlyph(new Verdict { State = st, Severity = Severity.Warn, Paused = pa });
                check(wg(Overall.TunDown, false) == Glyph.Cross && wg(Overall.AllDown, false) == Glyph.Cross && wg(Overall.OverseasDown, false) == Glyph.Cross &&
                      wg(Overall.Off, true) == Glyph.Pause && wg(Overall.Off, false) == Glyph.Dash && wg(Overall.Abnormal, false) == Glyph.Bang,
                      "tray glyph per state");
            }

            ExitChecks(check); // Program.ExitChecks.cs
            UpdateChecks(check); // Program.UpdateChecks.cs
            AcceptanceChecks(check); // Program.AcceptanceChecks.cs
            WizardChecks(check); // Program.WizardChecks.cs
            AfterUpdateChecks(check); // Program.AfterUpdateChecks.cs
            SubscriptionChecks(check); // Program.SubscriptionChecks.cs
            LedgerChecks(check); // Program.LedgerChecks.cs
            OneBoxChecks(check); // Program.OneBoxChecks.cs
            VpsChecks(check); // Program.VpsChecks.cs
            LookbackChecks(check); // Program.LookbackChecks.cs
            LanChecks(check); // Program.LanChecks.cs
            FriendChecks(check); // Program.FriendChecks.cs
            return (bad.Count == 0 ? "PASS " : "FAIL ") + n + " checks" + (bad.Count > 0 ? ": " + string.Join("; ", bad) : "");
        }

        static int ConnectionsTest(string output, string address)
        {
            var sb = new StringBuilder();
            ConnSnapshot s = Conns.Snapshot();
            sb.AppendLine("exit-group=" + (s.ExitGroup ?? "(unknown)") + " error=" + (s.Error ?? "") + " count=" + s.List.Count);
            foreach (IGrouping<string, Conn> g in s.List.GroupBy(c => c.Process).OrderByDescending(g => g.Count()))
                sb.AppendLine("app " + (g.Key.Length > 0 ? g.Key : "?") + " n=" + g.Count() + " ways=" +
                              string.Join(",", g.Select(c => Conns.Way(c, s.ExitGroup).ToString()).Distinct().OrderBy(x => x)));
            foreach (Conn c in s.List.Where(c => Conns.Way(c, s.ExitGroup) == ConnWay.AiOff))
                sb.AppendLine("ai-off " + c.Process + " " + c.Target + ":" + c.Port + " rule=" + Conns.RuleText(c) + " chain=" + Conns.ChainText(c));
            sb.AppendLine("ai-ok=" + s.List.Count(c => Conns.IsAi(c.Host) && Conns.Way(c, s.ExitGroup) == ConnWay.Proxy));
            foreach (Conn c in s.List.Where(c => c.Process.Length == 0))
                sb.AppendLine("unknown inbound=" + c.Inbound + " src=" + c.SourceIp + " net=" + c.Network + " to=" + c.Target + ":" + c.Port);
            foreach (Conn c in s.List.Where(c => Conns.IsAi(c.Host)))
                sb.AppendLine("ai " + c.Host + ":" + c.Port + " inbound=" + c.Inbound + " src-port=" + c.SourcePort + " net=" + c.Network);
            int rc = s.Error == null ? 0 : 1;
            if (!string.IsNullOrEmpty(address))
            {
                TraceResult t = Conns.Trace(address);
                sb.AppendLine("trace " + t.Host + ":" + t.Port + " error=" + (t.Error ?? "") +
                              (t.Conn != null ? " rule=" + Conns.RuleText(t.Conn) + " chain=" + Conns.ChainText(t.Conn) + " way=" + Conns.Way(t.Conn, t.ExitGroup) + " inbound=" + t.Conn.Inbound : ""));
                if (t.Conn == null) rc = 1;
            }
            File.WriteAllText(output, sb.ToString(), new UTF8Encoding(false));
            return rc;
        }

        static int UpdateSelfTest(string outDir)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                Release r = Updater.Latest();
                sb.AppendLine("tag=" + r.Tag + " version=" + r.Version + " newer=" + Updater.IsNewer(r));
                sb.AppendLine("zip=" + r.ZipName + " size=" + r.ZipSize + " sha256=" + (r.Sha256 ?? "(none)") + " signed=" + r.Signed);
                sb.AppendLine("summary:\n" + Updater.Summary(r));
                string why = Updater.CannotReplace();
                sb.AppendLine("cannotReplace=" + (why ?? "null"));
                string folder = Updater.Download(r, (got, total) => { }, () => false);
                sb.AppendLine("unpacked=" + folder);
                if (why == null) Updater.Apply(folder, r, "--preview-glyphs \"" + Path.Combine(outDir, "started.png") + "\"");
                sb.AppendLine("applied=" + (why == null));
                File.WriteAllText(Path.Combine(outDir, "selftest.txt"), sb.ToString(), new System.Text.UTF8Encoding(false));
                return 0;
            }
            catch (Exception e)
            {
                File.WriteAllText(Path.Combine(outDir, "selftest.txt"), sb + "\nERROR " + e, new System.Text.UTF8Encoding(false));
                return 1;
            }
        }

        /// <summary>
        /// The first start after an update is up: a moment after the tray's message loop runs (so what
        /// the tray posted at its start has run too), its version goes into the file apply.ps1 waits
        /// for, and from then on a crash shows its dialog again.
        /// </summary>
        static void MarkStartedAfterUpdate()
        {
            var t = new System.Windows.Forms.Timer { Interval = 2000 };
            int tries = 0;
            t.Tick += (s, e) =>
            {
                string marker = _afterUpdate;
                if (marker == null) { t.Stop(); t.Dispose(); return; }
                try
                {
                    File.WriteAllText(marker, App.Version, new UTF8Encoding(false));
                    _probationUntil = DateTime.Now.AddSeconds(Updater.ProbationSeconds - 15);
                    App.Log("update: started " + App.Version + " (" + marker + ")");
                    _afterUpdate = null;
                    t.Stop();
                    t.Dispose();
                }
                catch (Exception x)
                {
                    App.Log("update: could not write " + marker + ": " + x.Message);
                    // tried again a few times (a scanner holding the file); then crashes show their dialog
                    // again, as apply.ps1 will have given up and put the old version back by then
                    if (++tries >= 5) { _afterUpdate = null; t.Stop(); t.Dispose(); }
                }
            };
            t.Start();
        }

        static void Crash(Exception e)
        {
            App.Log("crash: " + e);
            // The first start after an update, before it is up: no dialog, which would keep this process
            // running so the update counted as done. Exit with an error, and apply.ps1 puts the old
            // version back. (From 0.15.0's apply.ps1 on: 0.14.0's does not pass --after-update.)
            if (_afterUpdate != null)
            {
                App.Log("crash during the first start after an update: exit 3, the update is rolled back");
                Environment.Exit(3);
            }
            // Just updated, and apply.ps1 still watching: the version from before can come back.
            if (DateTime.Now < _probationUntil)
            {
                try
                {
                    if (Dialog.Show((e == null ? L.T("未知错误", "Unknown error") : e.Message) + L.T("\n\n详情记录于 ", "\n\nDetails are in ") + App.LogPath +
                            L.T("\n\n这是刚更新的版本。可以退回到更新前的版本（节点和设置都保留），也可以继续使用新版本。断网保护不受影响。",
                                "\n\nThis version was just installed. You can go back to the version from before (nodes and settings are kept) or keep this one. Protection is not affected."),
                            L.T("ExitLock · 新版本出错", "ExitLock · The new version ran into an error"), MessageBoxButtons.YesNo, MessageBoxIcon.Error,
                            MessageBoxDefaultButton.Button1, L.T("退回到更新前的版本", "Go back to the previous version"), L.T("继续使用新版本", "Keep this version")) == DialogResult.Yes)
                    {
                        App.Log("crash right after an update: going back to the previous version (exit " + Updater.ProbationExitCode + ")");
                        Environment.Exit(Updater.ProbationExitCode);
                    }
                    _probationUntil = DateTime.MinValue; // asked once
                }
                catch { }
                return;
            }
            try
            {
                Dialog.Show((e == null ? L.T("未知错误", "Unknown error") : e.Message) + L.T("\n\n详情记录于 ", "\n\nDetails are in ") + App.LogPath +
                                L.T("\n断网保护本身不受影响（它由系统计划任务维持）。", "\nProtection itself is not affected (a system task keeps it in place)."),
                    L.T("ExitLock · 程序出错", "ExitLock · Something went wrong"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }
}
