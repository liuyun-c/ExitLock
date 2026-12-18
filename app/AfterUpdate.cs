using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ExitLock
{
    /// <summary>
    /// What is left to finish by hand after ExitLock was updated (or found at any start): 更新自愈任务
    /// (the guard dir's helper scripts are an older version's), 补全浏览器设置 (a browser policy the new
    /// version sets is missing) and the profile (管理节点 → 保存并生效: changes the page would add by
    /// itself, and the built-in core's TUN mtu). 一键补齐 does them all: the first two in one
    /// administrator run, then the profile without one.
    /// </summary>
    sealed class AfterUpdateNeeds
    {
        public bool Helpers;     // pause.ps1 -Helpers (elevated)
        public bool Browsers;    // browsers_fix.ps1 (elevated)
        public bool TimeZone;    // timezone_fix.ps1 -AutoOnly (elevated): on Taipei time with 自动设置时区 on
        public List<string> Profile = new List<string>(); // the profile's pending changes, as 管理节点 lists them
        public bool Mtu;         // the built-in core's config composed without the TUN mtu: composed again

        /// <summary>The profile is written or the core's config composed again: the network drops for a few seconds.</summary>
        public bool ProfileStep { get { return Profile.Count > 0 || Mtu; } }
        public bool NeedsAdmin { get { return Helpers || Browsers || TimeZone; } }
        public int Count { get { return (Helpers ? 1 : 0) + (Browsers ? 1 : 0) + (TimeZone ? 1 : 0) + (ProfileStep ? 1 : 0); } }

        /// <summary>Which items, and the profile's changes: the same key means the same offer (told once, hidden by 稍后).</summary>
        public string Key
        {
            get { return (Helpers ? "h" : "") + (Browsers ? "b" : "") + (TimeZone ? "t" : "") + (Mtu ? "m" : "") + "|" + string.Join("|", Profile); }
        }

        /// <summary>One line per item, for the overview's banner.</summary>
        public List<string> Lines()
        {
            var lines = new List<string>();
            if (Helpers) lines.Add(L.T("更新自愈任务：系统计划任务改用本版本的脚本", "Update the watchdog: the scheduled tasks run this version's scripts"));
            if (Browsers) lines.Add(L.T("补全浏览器设置：Chrome、Edge 的新策略（关闭 QUIC 等）", "Fix the browser settings: the new Chrome and Edge policies (QUIC off and others)"));
            if (TimeZone) lines.Add(L.T("关闭 Windows 的自动设置时区：以免自动改回北京时间", "Turn off Windows' automatic time zone, so Beijing time does not come back by itself"));
            if (ProfileStep)
            {
                var items = new List<string>(Profile.Take(2));
                if (Profile.Count > 2) items.Add(L.T("等 " + Profile.Count + " 项", "and " + (Profile.Count - 2) + " more"));
                if (Mtu) items.Add(L.T("内置内核的虚拟网卡 MTU 设为 1500", "the built-in core's virtual adapter MTU set to 1500"));
                lines.Add(L.T("应用新配置（同「管理节点 → 保存并生效」）：", "Apply the new profile (as Nodes → Save and apply does): ") + string.Join(L.T("；", "; "), items));
            }
            return lines;
        }
    }

    /// <summary>The banner as the overview draws it: what is left, and how 一键补齐 is going.</summary>
    sealed class AfterUpdateView
    {
        public AfterUpdateNeeds Needs;  // null: nothing left (a result may still show)
        public bool Busy;
        public string Status = "";      // while busy: the step under way
        public string Result;           // the last run's outcome, until dismissed; null for none
        public bool ResultOk;
        public string Updated;          // "v0.14.1" on the first start after an update; else null

        public bool Shown { get { return Needs != null || Busy || Result != null; } }
    }

    static class AfterUpdate
    {
        /// <summary>
        /// The browsers' leak settings are not all in place: WebRTC limited in every browser found and QUIC
        /// off in Chrome, Edge and Brave (the WebRTC row's 补全浏览器设置: StatusForm.SetWebRtcRow's allSet).
        /// Only once installed: until then the install makes them.
        /// </summary>
        public static bool BrowsersIncomplete(LocalState l)
        {
            if (l == null || !l.Deployed) return false;
            bool policyOk = true, quicOk = true;
            if (l.ChromeInstalled || l.ChromeWebRtc != null)
            {
                policyOk &= l.ChromeWebRtc == ExitLock.Browsers.Wanted;
                quicOk &= l.ChromeQuic == ExitLock.Browsers.QuicWanted;
            }
            if (l.EdgeInstalled || l.EdgeWebRtc != null)
            {
                policyOk &= l.EdgeWebRtc == ExitLock.Browsers.Wanted;
                quicOk &= l.EdgeQuic == ExitLock.Browsers.QuicWanted;
            }
            if (l.BraveInstalled || l.BraveWebRtc != null)
            {
                policyOk &= l.BraveWebRtc == ExitLock.Browsers.Wanted;
                quicOk &= l.BraveQuic == ExitLock.Browsers.QuicWanted;
            }
            if (l.FirefoxProfiles > 0) policyOk &= l.FirefoxRelayOnly == l.FirefoxProfiles;
            return !(policyOk && quicOk);
        }

        /// <summary>
        /// What 一键补齐 would do now, or null: nothing to do, or not now. Only while protection is on with
        /// the filters in place (set up by the wizard, not off, not paused) and the built-in core installed
        /// (改用内置内核 brings an older version's install up to date itself); the scripts' steps only with
        /// the release's scripts at hand; the profile only while the core runs with its TUN.
        /// </summary>
        public static AfterUpdateNeeds Decide(LocalState l, bool scripts, bool canEditProfile, bool builtin)
        {
            if (l == null || !l.Deployed || l.OffFlag || l.Paused || l.NeedsBuiltin || !l.KillSwitchOn) return null;
            var n = new AfterUpdateNeeds
            {
                Helpers = scripts && l.HelpersOutdated,
                Browsers = scripts && BrowsersIncomplete(l),
                TimeZone = scripts && l.TaipeiAutoZone,
            };
            if (canEditProfile && l.TunUp && l.ServiceRunning)
            {
                if (l.PendingProfile != null) n.Profile.AddRange(l.PendingProfile);
                n.Mtu = builtin && l.BuiltinMtuMissing;
            }
            return n.Count > 0 ? n : null;
        }

        /// <summary>
        /// What a profile made by an earlier version lacks, added as pending changes (as 管理节点 does when it
        /// reads the profile): the UDP rules (without them UDP to overseas sites, QUIC and WebRTC, leaves
        /// DIRECT), the STUN rule (UDP to STUN ports in China refused but for ExitLock's own check), the narrower NTP rule (only time servers on port 123), the sniffer block, and with AI 闸门 on the groups it switches. Each one on its own; one
        /// that fails is logged and left out.
        /// </summary>
        public static void AddPendingFixes(ProfileEditor ed)
        {
            if (ed == null) return;
            if (ed.Problem == null && ed.UdpGuardMissing)
            {
                try { ed.AddUdpGuard(); }
                catch (Exception e) { App.Log("udp guard: " + e.Message); }
            }
            if (ed.Problem == null && ed.StunOpen)
            {
                try { ed.AddStunGuard(); }
                catch (Exception e) { App.Log("stun rule: " + e.Message); }
            }
            if (ed.Problem == null && ed.WideNtp)
            {
                try { ed.NarrowNtp(); }
                catch (Exception e) { App.Log("ntp rule: " + e.Message); }
            }
            if (ed.Problem == null && ed.SnifferMissing)
            {
                try { ed.AddSniffer(); }
                catch (Exception e) { App.Log("sniffer: " + e.Message); }
            }
            // (the services keep going through the same exit until the gate acts)
            if (ed.Problem == null && AiGate.Enabled && ed.AiGateMissing)
            {
                try { ed.AddAiGates(); }
                catch (Exception e) { App.Log("ai gate groups: " + e.Message); }
            }
        }

        /// <summary>
        /// The profile at <paramref name="path"/> with every change 管理节点 would make on its own: <see cref="AddPendingFixes"/>,
        /// then the subscription rules for the subscriptions as saved. Null when it cannot be read or 管理节点 could not edit it.
        /// </summary>
        static ProfileEditor WithPending(string path)
        {
            ProfileEditor ed;
            try { ed = ProfileEditor.Load(path); }
            catch (Exception e) { App.Log("after update: profile: " + e.Message); return null; }
            if (ed.Problem != null) return null;
            AddPendingFixes(ed);
            try { ed.SetSubscriptionRoutes(SubscriptionSync.Hosts(SubscriptionSync.Read(), null, ed)); }
            catch (Exception e) { App.Log("subscription routes: " + e.Message); }
            return ed;
        }

        /// <summary>The profile at <paramref name="path"/> as it is; null when it cannot be read or 管理节点 could not edit it.</summary>
        static ProfileEditor Plain(string path)
        {
            try
            {
                ProfileEditor ed = ProfileEditor.Load(path);
                return ed.Problem == null ? ed : null;
            }
            catch (Exception e) { App.Log("profile: " + e.Message); return null; }
        }

        /// <summary>A file of its own for each core check of a new profile (管理节点 and 一键补齐 / 订阅更新 alike), deleted after it.</summary>
        internal static string PendingPath()
        {
            return Path.Combine(Paths.DataDir, "nodes-pending-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".yaml");
        }

        /// <summary>
        /// The profile 订阅更新 last applied on its own that then went back (a hash of it): the same change is not
        /// applied on its own again, which would drop the network and go back every few hours. Another change, or
        /// the user applying it in 管理节点, is not held back.
        /// </summary>
        static string RolledBackPath { get { return Path.Combine(Paths.DataDir, "subscription-rolled-back.txt"); } }

        internal static string Fingerprint(byte[] profile)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return string.Concat(sha.ComputeHash(profile ?? new byte[0]).Select(b => b.ToString("x2")));
        }

        static string RolledBack()
        {
            try { return File.Exists(RolledBackPath) ? File.ReadAllText(RolledBackPath, Encoding.ASCII).Trim() : null; }
            catch { return null; }
        }

        static void SetRolledBack(string print)
        {
            try { File.WriteAllText(RolledBackPath, print, Encoding.ASCII); }
            catch (Exception e) { App.Log("subscription-rolled-back.txt: " + e.Message); }
        }

        static readonly object Gate = new object();
        static string _key;
        static List<string> _changes = new List<string>();
        static bool _mtu;

        static string Stamp(string file)
        {
            try
            {
                var fi = new FileInfo(file);
                return fi.Exists ? fi.Length + ":" + fi.LastWriteTimeUtc.Ticks : "-";
            }
            catch { return "?"; }
        }

        static bool BuiltinMtuMissing()
        {
            try { return File.Exists(CoreHost.BuiltinConfigPath) && CoreHost.TunMtuMissing(File.ReadAllText(CoreHost.BuiltinConfigPath, Encoding.UTF8)); }
            catch { return false; }
        }

        /// <summary>
        /// The changes 管理节点 would list as pending on its own for the current profile, and whether the built-in
        /// core's config lacks the TUN mtu (<paramref name="mtu"/>). Nothing is written. Read again only when
        /// the profile, subscriptions.json, the built-in core's config or the core in use changes. For the tray's
        /// background check (LocalState.PendingProfile).
        /// </summary>
        public static List<string> PendingProfile(out bool mtu)
        {
            mtu = false;
            CoreHost h = CoreHost.Current;
            if (!h.Installed) return new List<string>();
            string err;
            string path = ProfileEditor.CurrentProfilePath(out err);
            if (path == null) return new List<string>();
            string key = path + "|" + Stamp(path) + "|" + Stamp(SubscriptionSync.FilePath) + "|" +
                         Stamp(CoreHost.BuiltinConfigPath) + "|" + AiGate.Enabled;
            lock (Gate)
            {
                if (key != _key)
                {
                    ProfileEditor ed = WithPending(path);
                    _changes = ed != null ? new List<string>(ed.Changes) : new List<string>();
                    _mtu = BuiltinMtuMissing();
                    _key = key;
                    if (_changes.Count > 0 || _mtu)
                        App.Log("after update: " + _changes.Count + " pending profile change(s)" + (_mtu ? ", the built-in core's config has no TUN mtu" : ""));
                }
                mtu = _mtu;
                return new List<string>(_changes);
            }
        }

        /// <summary>
        /// 一键补齐's profile step: what 管理节点 → 保存并生效 does with the changes the page would make on its
        /// own, without the page. The new profile is checked by the core first (nothing is written if that
        /// fails), the old one backed up next to it, the new one written and loaded: the built-in core has
        /// its config composed again (with the TUN mtu) and reloads it, which makes its TUN anew. The
        /// network drops for a few seconds. Then up to 90 s for the core to run
        /// it with overseas access; if it does not, what was there before goes back (the recommended answer
        /// in 管理节点). The built-in core with nothing to change but the mtu: its config is composed again
        /// from the profile as it is. Runs off the UI thread; <paramref name="progress"/> gets each step.
        /// Returns true when done; <paramref name="message"/> says what changed, or why not.
        /// </summary>
        public static bool ApplyProfile(Action<string> progress, out string message)
        {
            return ApplyProfile(progress, null, null, "after update", false, out message);
        }

        /// <summary>
        /// As <see cref="ApplyProfile(Action{string}, out string)"/>, with the changes <paramref name="edit"/> makes
        /// (on the profile as read, without 一键补齐's own) in place of 一键补齐's: 订阅更新 applying a refreshed
        /// subscription on its own. <paramref name="subs"/>: the subscriptions as they are after those changes,
        /// kept for 订阅更新 once the profile is written (as 管理节点 keeps them). <paramref name="tag"/>: for the log.
        /// <paramref name="unattended"/>: nobody started it (订阅更新's own run): a profile that went back once
        /// is not tried again (<see cref="RolledBackPath"/>) until the change is another one.
        /// </summary>
        internal static bool ApplyProfile(Action<string> progress, Action<ProfileEditor> edit, List<SubscriptionEntry> subs, string tag, bool unattended, out string message)
        {
            if (progress == null) progress = _ => { };
            CoreHost h = CoreHost.Current;
            string err = null;
            string path = ProfileEditor.CurrentProfilePath(out err);
            if (path == null)
            {
                message = L.T("未应用新配置：", "The new profile was not applied: ") + err;
                return false;
            }
            ProfileEditor ed = edit == null ? WithPending(path) : Plain(path);
            if (ed != null && edit != null)
            {
                try { edit(ed); }
                catch (Exception e) { App.Log(tag + ": " + e.Message); ed = null; }
            }
            if (ed == null)
            {
                message = L.T("无法读取配置文件，新配置未应用。请打开「管理节点」查看。", "The profile could not be read, so the new profile was not applied. Open Nodes to see why.");
                return false;
            }
            bool mtu = edit == null && BuiltinMtuMissing();
            var items = new List<string>(ed.Changes);
            if (mtu) items.Add(L.T("内置内核的虚拟网卡 MTU 设为 1500", "the built-in core's virtual adapter MTU set to 1500"));
            if (items.Count == 0)
            {
                message = L.T("配置无需更改。", "The profile needs no change.");
                return true;
            }
            byte[] next = ed.ToBytes(), prev = ed.OriginalBytes;
            string print = Fingerprint(next);
            if (unattended && ed.Dirty && print == RolledBack())
            {
                App.Log(tag + ": the same profile went back before; not applied again on its own");
                message = L.T("同样的更改上次自动应用后未能生效，已恢复原配置，因此不再自动应用。", "The same change was applied on its own before, did not work and went back, so it is not applied on its own again.");
                return false;
            }
            string prevConfig = null;
            try { if (File.Exists(CoreHost.BuiltinConfigPath)) prevConfig = File.ReadAllText(CoreHost.BuiltinConfigPath, Encoding.UTF8); }
            catch (Exception e) { App.Log(tag + ": built-in config not read: " + e.Message); }
            string backup = null;
            SubscriptionSync.Saved prevSubs = null;
            if (ed.Dirty)
            {
                // 1. Checked by the core first: nothing on disk changes if it fails (as 管理节点).
                progress(L.T("正在校验新配置…", "Checking the new profile…"));
                string pending = PendingPath();
                string bad = null;
                try
                {
                    File.WriteAllBytes(pending, next);
                    bad = CoreCheck.Validate(pending);
                }
                catch (Exception e) { App.Log(tag + ": no core check: " + e.Message); }
                finally { try { File.Delete(pending); } catch { } }
                if (bad != null)
                {
                    message = L.T("内核校验未通过，配置未写入，没有任何更改：", "The core check failed. The profile was not written, and nothing changed: ") + bad;
                    return false;
                }
                // 2. Backed up and written; the subscriptions kept for 订阅更新 as 管理节点 keeps them.
                backup = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try
                {
                    File.Copy(path, backup, true);
                    AtomicFile.WriteAllBytes(path, next);
                }
                catch (Exception e)
                {
                    message = L.T("写入配置失败（未作更改）：", "Writing the profile failed (nothing changed): ") + e.Message;
                    return false;
                }
                OldFiles.PruneBackups(path);
                prevSubs = SubscriptionSync.Snapshot(); // put back with the profile
                try
                {
                    List<SubscriptionEntry> kept = SubscriptionSync.Read();
                    if (subs != null) SubscriptionSync.Merge(kept, subs);
                    SubscriptionSync.Prune(kept, ed);
                    SubscriptionSync.Write(kept);
                }
                catch (Exception e) { App.Log("subscriptions: " + e.Message); }
            }
            App.Log(tag + ": profile " + (ed.Dirty ? "written (" + ed.Changes.Count + " changes)" : "unchanged") +
                    (mtu ? ", the built-in core's config composed again for the TUN mtu" : "") + "; loading it into the built-in core");

            // 3. Loaded into the core, then overseas access checked.
            progress(L.T("正在加载新配置，网络会中断几秒…", "Loading the new profile; the network drops for a few seconds…"));
            DateTime t0 = DateTime.Now;
            string applyErr = CoreHost.ApplyProfile(path, progress);
            string what;
            bool deadEgress = false; // loaded, but no overseas access: the change itself is suspect
            if (applyErr == null)
            {
                progress(L.T("正在测试外网…", "Testing overseas access…"));
                NodesForm.Outcome o = NodesForm.WaitLive(t0, ed.Needles(), null);
                if (o.Loaded && o.Egress)
                {
                    App.Log(tag + ": profile applied");
                    message = L.T("已生效：", "Applied: ") + string.Join(L.T("；", "; "), items);
                    return true;
                }
                deadEgress = o.Loaded && !o.Egress;
                what = !o.Loaded
                    ? h.DisplayStart + L.T("未能加载新配置。", " did not load the new profile.")
                    : L.T("新配置已加载，但无法访问外网（", "The new profile loaded, but overseas access stayed down (") + o.Detail + L.T("）。", ").");
                App.Log(tag + ": profile not live (loaded=" + o.Loaded + " egress=" + o.Egress + "), going back");
            }
            else
            {
                // (the built-in core's config is replaced already)
                string why = applyErr.TrimEnd();
                what = L.T("新配置未能加载：", "The new profile did not load: ") + why + (why.EndsWith("\u3002", StringComparison.Ordinal) || why.EndsWith(".", StringComparison.Ordinal) ? "" : L.T("。", "."));
                App.Log(tag + ": profile not loaded (" + why.Split('\n')[0] + "), going back");
            }

            // 4. Not loaded, or not running with overseas access: what was there before goes back, the subscriptions too.
            // Not tried again on its own only when it loaded and overseas access stayed down: a load that failed
            // (the core restarting meanwhile) may well work next time.
            if (unattended && ed.Dirty && deadEgress) SetRolledBack(print);
            progress(L.T("正在恢复修改前的配置…", "Putting back the previous profile…"));
            try
            {
                if (ed.Dirty) AtomicFile.WriteAllBytes(path, prev);
                if (prevSubs != null) SubscriptionSync.Restore(prevSubs);
                DateTime t1 = DateTime.Now;
                string back;
                if (prevConfig != null)
                {
                    // the config as it ran before (without the mtu, too): composing it again would add the mtu back
                    lock (CoreHost.ConfigGate)
                    {
                        if (ed.Dirty && !string.Equals(Path.GetFullPath(path), Path.GetFullPath(CoreHost.BuiltinProfilePath), StringComparison.OrdinalIgnoreCase))
                            AtomicFile.WriteAllBytes(CoreHost.BuiltinProfilePath, prev);
                        AtomicFile.WriteAllText(CoreHost.BuiltinConfigPath, prevConfig, new UTF8Encoding(false));
                    }
                    back = CoreApi.ReloadConfig(CoreHost.BuiltinConfigPath);
                }
                else back = CoreHost.ApplyProfile(path, progress);
                if (back != null) message = what + L.T("已恢复修改前的配置，但：", " The previous profile is back, but: ") + back;
                else
                {
                    NodesForm.Outcome b = NodesForm.WaitLive(t1, new List<string>(), null);
                    message = what + (b.Egress
                        ? L.T("已恢复修改前的配置，本次未作更改。可打开「管理节点」点击「保存并生效」重试。", " The previous profile is back, so nothing changed. Open Nodes and click Save and apply to try again.")
                        : L.T("已恢复修改前的配置，但仍无法访问外网（", " The previous profile is back, but overseas access is still down (") + b.Detail + L.T("）。排查步骤见「遇到问题」页。", "). See the Help page for what to try."));
                }
            }
            catch (Exception e)
            {
                message = what + L.T("恢复失败：", " Going back failed: ") + e.Message + (backup != null ? L.T("。备份位于 ", ". The backup is at ") + backup : "");
            }
            return false;
        }
    }
}
