using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>A published release, as GitHub's latest-release API gives it.</summary>
    sealed class Release
    {
        public string Tag = "";      // v0.4.2
        public Version Version;
        public string Page = "";     // the release page
        public string Notes = "";    // its text (markdown)
        public string ZipName = "", ZipUrl = "";
        public string Sha256;        // from GitHub's asset digest; null when it lists none
        public long ZipSize;
        public bool Signed;          // <zip>.sig is on the release too: only then is it offered
    }

    /// <summary>
    /// 检查更新 and 更新. Asks GitHub for the latest release (at most once a day on its own, any
    /// time when asked), and replaces this folder with it: the zip is checked against the size
    /// and SHA-256 GitHub lists for it and against the release signature (<zip>.sig, see
    /// <see cref="ReleaseSignature"/>; a release without one is not offered), and unpacked under
    /// %TEMP%; then a short PowerShell script waits for ExitLock to exit, copies the new files
    /// over this folder and starts the new ExitLock. The kill switch is the system's (WFP filters
    /// and scheduled tasks), so the network stays protected while the tray app is away.
    /// Only GitHub is contacted, with a "ExitLock/版本" user agent and nothing else about the PC.
    /// </summary>
    static class Updater
    {
        const string Api = "https://api.github.com/repos/liuyun-c/ExitLock/releases/latest";
        const string Downloads = Paths.RepoUrl + "/releases/download/";
        public const string ReleasesPage = Paths.RepoUrl + "/releases/latest";

        static string OffPath { get { return Path.Combine(Paths.DataDir, "update-check.off"); } }
        static string CachePath { get { return Path.Combine(Paths.DataDir, "update.txt"); } }
        static string NotifiedPath { get { return Path.Combine(Paths.DataDir, "update-notified.txt"); } }
        public static string LogPath { get { return Path.Combine(Paths.DataDir, "update.log"); } }

        /// <summary>Checks once a day on its own (设置 → 自动检查更新; on by default).</summary>
        public static bool AutoCheck { get { return !File.Exists(OffPath); } }

        public static void SetAutoCheck(bool on)
        {
            if (on) File.Delete(OffPath);
            else File.WriteAllText(OffPath, "");
        }

        public static Version Current { get { return ParseVersion(App.Version); } }

        public static Version ParseVersion(string s)
        {
            s = (s ?? "").Trim().TrimStart('v', 'V');
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) s = s.Substring(0, cut);
            Version v;
            if (!Version.TryParse(s, out v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); // 0.4 == 0.4.0
        }

        /// <summary>
        /// A release to offer: newer than this version, and with its signature file. One without
        /// &lt;zip&gt;.sig cannot be installed (the signature check refuses it), so it is not offered
        /// at all: no balloon, no 更新 button.
        /// </summary>
        public static bool IsNewer(Release r)
        {
            Version cur = Current;
            return r != null && r.Version != null && cur != null && r.Version > cur && r.Signed;
        }

        static string _unsignedLogged; // the unsigned release last logged, so each is logged once

        // ------------------------------------------------------------ checking

        /// <summary>The latest release (network; throws on failure). Remembered for <see cref="Cached"/>.</summary>
        public static Release Latest()
        {
            Release r = Parse(Get(Api, 15000));
            Version cur = Current;
            if (!r.Signed && cur != null && r.Version > cur && _unsignedLogged != r.Tag)
            {
                _unsignedLogged = r.Tag;
                App.Log("update: " + r.Tag + " has no signature file (" + (r.ZipName.Length > 0 ? r.ZipName : "ExitLock-" + r.Tag + ".zip") + ".sig): not offered");
            }
            Save(r);
            return r;
        }

        /// <summary>The release in GitHub's latest-release answer (throws when its version cannot be read).</summary>
        internal static Release Parse(string json)
        {
            var d = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.Deserialize<Dictionary<string, object>>(json);
            var r = new Release { Tag = Str(d, "tag_name"), Page = Str(d, "html_url"), Notes = Str(d, "body") };
            r.Version = ParseVersion(r.Tag);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object assets;
            if (d.TryGetValue("assets", out assets) && assets is IEnumerable && !(assets is string))
            {
                foreach (object o in (IEnumerable)assets)
                {
                    var a = o as Dictionary<string, object>;
                    if (a == null) continue;
                    string name = Str(a, "name"), url = Str(a, "browser_download_url");
                    // only this repo's own release files
                    if (!url.StartsWith(Downloads, StringComparison.OrdinalIgnoreCase)) continue;
                    names.Add(name);
                    if (r.ZipName.Length > 0 || !name.StartsWith("ExitLock-", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    r.ZipName = name;
                    r.ZipUrl = url;
                    object size;
                    if (a.TryGetValue("size", out size) && size != null) { try { r.ZipSize = Convert.ToInt64(size); } catch { } }
                    string digest = Str(a, "digest");
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) r.Sha256 = digest.Substring(7).Trim().ToLowerInvariant();
                }
            }
            r.Signed = r.ZipName.Length > 0 && names.Contains(r.ZipName + ".sig");
            if (r.Version == null) throw new InvalidDataException(L.T("无法识别 GitHub 返回的版本号：", "GitHub returned a version number that cannot be read: ") + r.Tag);
            // this repo's pages only (the "/": not a repo whose name starts the same)
            if (!r.Page.StartsWith(Paths.RepoUrl + "/", StringComparison.OrdinalIgnoreCase)) r.Page = ReleasesPage;
            return r;
        }

        /// <summary>The release found by the last check, and when that was; null before the first.</summary>
        public static Release Cached(out DateTime checkedAt)
        {
            checkedAt = DateTime.MinValue;
            try
            {
                if (!File.Exists(CachePath)) return null;
                string[] l = File.ReadAllLines(CachePath, Encoding.UTF8);
                if (l.Length < 8) return null;
                DateTime.TryParse(l[0], null, System.Globalization.DateTimeStyles.RoundtripKind, out checkedAt);
                var r = new Release { Tag = l[1], Page = l[2], ZipName = l[3], ZipUrl = l[4], Sha256 = l[5].Length > 0 ? l[5] : null };
                long.TryParse(l[6], out r.ZipSize);
                r.Notes = Encoding.UTF8.GetString(Convert.FromBase64String(l[7]));
                r.Signed = l.Length >= 9 && l[8] == "signed"; // (not known from before 0.15.0: not offered until the next check)
                r.Version = ParseVersion(r.Tag);
                return r.Version == null ? null : r;
            }
            catch { return null; }
        }

        static void Save(Release r)
        {
            try
            {
                File.WriteAllLines(CachePath, new[]
                {
                    DateTime.Now.ToString("o"), r.Tag, r.Page, r.ZipName, r.ZipUrl, r.Sha256 ?? "", r.ZipSize.ToString(),
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(r.Notes ?? "")), r.Signed ? "signed" : "",
                }, new UTF8Encoding(false));
            }
            catch (Exception e) { App.Log("update cache: " + e.Message); }
        }

        /// <summary>Time for the daily check: on, and the last one is more than 20 hours old.</summary>
        public static bool Due
        {
            get
            {
                if (!AutoCheck) return false;
                DateTime at;
                Cached(out at);
                return (DateTime.Now - at).TotalHours >= 20 || at > DateTime.Now;
            }
        }

        /// <summary>True the first time it is asked about <paramref name="r"/> (one balloon per version).</summary>
        public static bool FirstNotice(Release r)
        {
            try
            {
                if (File.Exists(NotifiedPath) && File.ReadAllText(NotifiedPath).Trim() == r.Tag) return false;
                File.WriteAllText(NotifiedPath, r.Tag);
            }
            catch { }
            return true;
        }

        /// <summary>The release notes as a few short "• " lines for a dialog (markdown list items; headings and links dropped).</summary>
        public static string Summary(Release r, int max = 6)
        {
            var lines = new List<string>();
            foreach (string raw in (r.Notes ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                string s = raw.Trim();
                if (!(s.StartsWith("- ") || s.StartsWith("* "))) continue;
                s = s.Substring(2).Replace("**", "").Replace("`", "").Trim();
                if (s.Length == 0) continue;
                if (s.Length > 70) s = s.Substring(0, 68) + "…";
                if (lines.Count == max) { lines.Add("……"); break; }
                lines.Add("• " + s);
            }
            return string.Join("\n", lines);
        }

        // ------------------------------------------------------------ updating

        static string WorkDir { get { return Path.Combine(Path.GetTempPath(), "ExitLock-update"); } }

        /// <summary>
        /// Downloads and checks the zip, unpacks it, and returns the folder holding the new
        /// ExitLock.exe. <paramref name="progress"/> gets (bytes so far, total or 0).
        /// Throws on failure, or <see cref="OperationCanceledException"/> once <paramref name="cancel"/> is set.
        /// </summary>
        public static string Download(Release r, Action<long, long> progress, Func<bool> cancel)
        {
            if (r.ZipUrl.Length == 0) throw new InvalidDataException(L.T("该版本未附带 ExitLock 的 zip", "This release has no ExitLock zip"));
            // The signature covers the file name, and the name carries the version.
            string expected = "ExitLock-" + r.Tag + ".zip";
            if (!string.Equals(r.ZipName, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("发布页上的文件名（", "The file name on the release page (") + r.ZipName + L.T("）和版本号 ", ") does not match the version ") + r.Tag + L.T(" 不一致，已停止更新", "; the update was stopped"));
            Directory.CreateDirectory(WorkDir);
            string zip = Path.Combine(WorkDir, expected);
            var req = (HttpWebRequest)WebRequest.Create(r.ZipUrl);
            req.Proxy = null; // TUN carries everything, as for the exit checks
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.UserAgent = "ExitLock/" + App.Version;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (FileStream f = File.Create(zip))
            {
                long total = resp.ContentLength > 0 ? resp.ContentLength : r.ZipSize, got = 0;
                var buf = new byte[64 * 1024];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    if (cancel()) throw new OperationCanceledException();
                    f.Write(buf, 0, n);
                    got += n;
                    progress(got, total);
                }
            }

            long len = new FileInfo(zip).Length;
            if (r.ZipSize > 0 && len != r.ZipSize)
                throw new InvalidDataException(L.T("下载不完整（", "The download is incomplete (") + len + L.T(" / ", " / ") + r.ZipSize + L.T(" 字节），请重试", " bytes). Try again"));
            string hash = ReleaseSignature.Sha256File(zip);
            if (r.Sha256 != null && hash != r.Sha256)
            {
                File.Delete(zip);
                throw new InvalidDataException(L.T("下载的文件与发布页登记的校验值不一致，已丢弃", "The downloaded file does not match the checksum on the release page and was discarded"));
            }
            string sig = DownloadSignature(r);
            if (!ReleaseSignature.Verify(expected, hash, sig))
            {
                File.Delete(zip);
                App.Log("update: signature check failed for " + expected + " sha256=" + hash);
                throw new InvalidDataException(L.T("签名校验未通过：下载的文件不是 ExitLock 发布者签名的版本，可能已被替换，已丢弃", "The signature check failed: the download was not signed by ExitLock's publisher and may have been replaced. It was discarded"));
            }

            string dir = Path.Combine(WorkDir, r.Tag);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            ZipFile.ExtractToDirectory(zip, dir); // refuses entries that point outside dir
            File.Delete(zip);
            string[] exes = Directory.GetFiles(dir, "ExitLock.exe", SearchOption.AllDirectories);
            if (exes.Length != 1) throw new InvalidDataException(L.T("压缩包中未找到 ExitLock.exe", "ExitLock.exe was not found in the zip"));
            Version v = ParseVersion(FileVersionInfo.GetVersionInfo(exes[0]).ProductVersion);
            if (v == null || v != r.Version)
                throw new InvalidDataException(L.T("压缩包中的程序版本（", "The program version in the zip (") + v + L.T("）与发布的版本（", ") does not match the release (") + r.Tag + L.T("）不一致", ")"));
            string src = Path.GetDirectoryName(exes[0]);
            if (!File.Exists(Path.Combine(src, "scripts", "deploy.ps1"))) throw new InvalidDataException(L.T("压缩包中缺少 scripts 文件夹", "The zip has no scripts folder"));
            return src;
        }

        /// <summary>The release's signature file (<zip>.sig next to the zip), as text.</summary>
        static string DownloadSignature(Release r)
        {
            for (int attempt = 1; ; attempt++)
            {
                var req = (HttpWebRequest)WebRequest.Create(r.ZipUrl + ".sig");
                req.Proxy = null;
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;
                req.UserAgent = "ExitLock/" + App.Version;
                // A fresh connection: the one to github.com from the zip's first request has sat idle
                // through the whole download, and GitHub may have closed it ("connection closed unexpectedly").
                req.KeepAlive = false;
                try
                {
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (Stream s = resp.GetResponseStream())
                    {
                        var buf = new byte[8192];
                        int got = 0, n;
                        while (got < buf.Length && (n = s.Read(buf, got, buf.Length - got)) > 0) got += n;
                        if (got == buf.Length) throw new InvalidDataException(L.T("签名文件格式有误，已停止更新", "The signature file is malformed; the update was stopped"));
                        return Encoding.ASCII.GetString(buf, 0, got);
                    }
                }
                catch (WebException e)
                {
                    var resp = e.Response as HttpWebResponse;
                    if (resp != null && (int)resp.StatusCode == 404)
                        throw new InvalidDataException(L.T("该版本未附带签名文件，无法确认其出自 ExitLock 的发布者，已停止更新", "This release has no signature file, so it cannot be confirmed to come from ExitLock's publisher. The update was stopped"));
                    if (attempt >= 2 || e.Status == WebExceptionStatus.ProtocolError) throw;
                    App.Log("update: signature download, try again: " + e.Message);
                }
            }
        }

        /// <summary>Null when this folder can take the new files; otherwise why not.</summary>
        public static string CannotReplace()
        {
            string dir = Paths.ExeDir;
            if (Paths.ScriptsDir == null || !string.Equals(Path.GetDirectoryName(Paths.ScriptsDir), dir, StringComparison.OrdinalIgnoreCase))
                return L.T("当前不是发布包解压出的文件夹（开发版本），请手动更新。", "This folder is not an unpacked release (a development build). Update it by hand.");
            try
            {
                string probe = Path.Combine(dir, ".update-write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return null;
            }
            catch (Exception e)
            {
                App.Log("update: folder not writable: " + e.Message);
                return L.T("程序所在的文件夹（", "The program's folder (") + dir + L.T("）没有写入权限。请将整个 ExitLock 文件夹移到 D:\\ExitLock 等位置，或手动下载新版本解压覆盖。", ") cannot be written to. Move the whole ExitLock folder somewhere like D:\\ExitLock, or download the new version and unpack it over the old one yourself.");
            }
        }

        /// <summary>The single-instance mutex ExitLock holds while it runs (Program.Main); the update waits for it.</summary>
        public const string InstanceMutex = @"Local\ExitLockTray";

        /// <summary>
        /// How long the new ExitLock has to finish starting: to write <see cref="StartedMarker"/> with its
        /// version (Program.Main, once the tray is up) or to exit with 0. A non-zero exit before that,
        /// or neither within this time, rolls the update back.
        /// </summary>
        public const int StartGraceSeconds = 60;

        /// <summary>
        /// How long apply.ps1 keeps watching the new ExitLock once it is up: a non-zero exit within this
        /// time (a crash that ends the process, or 退回 in the crash dialog, <see cref="ProbationExitCode"/>)
        /// puts the old version back too.
        /// </summary>
        public const int ProbationSeconds = 600;

        /// <summary>The exit code of 退回到更新前的版本 in the crash dialog during the probation.</summary>
        public const int ProbationExitCode = 70;

        /// <summary>How long the new version's own self-test (--logic-selftest) may take before it counts as failed.</summary>
        public const int SelfTestSeconds = 90;

        /// <summary>The file the new version's self-test writes its result into (in the data folder).</summary>
        public const string SelfTestFile = "update-selftest.txt";

        /// <summary>
        /// The switch apply.ps1 starts the new ExitLock with: <c>--after-update "&lt;dataDir&gt;\update-started.txt"</c>.
        /// That start writes its version into the file once the tray is up, and until then a crash
        /// exits with a non-zero code instead of showing its dialog (which would keep the process
        /// alive, so the update would count as done).
        /// </summary>
        public const string AfterUpdateSwitch = "--after-update";

        /// <summary>The file the new ExitLock writes its version into once it is up (see <see cref="AfterUpdateSwitch"/>).</summary>
        public const string StartedMarker = "update-started.txt";

        /// <summary>
        /// Starts the script that waits for this process to exit (its single-instance mutex let go,
        /// 3 minutes at most), backs this folder up, copies <paramref name="src"/> over it and starts
        /// the new ExitLock; when the copy fails or the new ExitLock quits with an error or does not
        /// finish starting, it puts the backup back and starts this version again. It writes what came
        /// of it to update.log, which the next start reports (<see cref="TakeLastResult"/>). The caller
        /// makes sure it can exit, then exits right after.
        /// </summary>
        public static void Apply(string src, Release r, string startArgs = null)
        {
            string text = ApplyScript(src, Paths.ExeDir, Paths.DataDir, App.Version, r.Tag, Process.GetCurrentProcess().Id, startArgs);
            string ps = Path.Combine(WorkDir, "apply.ps1");
            File.WriteAllText(ps, text, new UTF8Encoding(true)); // with a BOM: Windows PowerShell reads non-ASCII paths right
            var psi = new ProcessStartInfo(Paths.PowerShellExe,
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = WorkDir,
            };
            Process.Start(psi).Dispose();
            App.Log("update: applying " + r.Tag + " from " + src);
        }

        /// <summary>
        /// The version the last update came from, kept in &lt;dataDir&gt;\update-backup\v&lt;version&gt; with its
        /// ExitLock.exe: 设置 → 关于 offers 退回 to it while it is older than this version. Null when there is none.
        /// </summary>
        public static string PreviousFolder(out Version version)
        {
            version = null;
            try
            {
                string root = Path.Combine(Paths.DataDir, "update-backup");
                if (!Directory.Exists(root)) return null;
                var names = new List<string>();
                foreach (string d in Directory.GetDirectories(root)) names.Add(Path.GetFileName(d));
                string pick = PickPrevious(names, Current, n => File.Exists(Path.Combine(root, n, "ExitLock.exe")), out version);
                return pick == null ? null : Path.Combine(root, pick);
            }
            catch (Exception e)
            {
                App.Log("update backup: " + e.Message);
                return null;
            }
        }

        /// <summary>Of the backup folders' <paramref name="names"/> ("v0.15.0"), the one apply.ps1 left: exactly one, older than <paramref name="current"/>, with its ExitLock.exe.</summary>
        internal static string PickPrevious(IList<string> names, Version current, Func<string, bool> hasExe, out Version version)
        {
            version = null;
            if (names == null || names.Count != 1 || current == null) return null;
            string n = names[0];
            if (!n.StartsWith("v", StringComparison.OrdinalIgnoreCase)) return null;
            Version v = ParseVersion(n);
            if (v == null || v >= current || !hasExe(n)) return null;
            version = v;
            return n;
        }

        /// <summary>
        /// 退回到上一版: the backup copied out first (apply.ps1 replaces the backup with this version
        /// before it copies), then handed to <see cref="Apply"/> like a release: the same self-test,
        /// start check, watch and rollback. The caller exits right after.
        /// </summary>
        public static void RollBack(string backup, Version version)
        {
            string src = Path.Combine(WorkDir, "previous-v" + version, "ExitLock");
            if (Directory.Exists(src)) Directory.Delete(src, true);
            CopyTree(backup, src);
            if (!File.Exists(Path.Combine(src, "ExitLock.exe"))) throw new IOException(L.T("备份里没有 ExitLock.exe", "the backup has no ExitLock.exe"));
            Apply(src, new Release { Tag = "v" + version });
        }

        static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        }

        /// <summary>
        /// The text of apply.ps1 (ASCII apart from the paths in it): waits for ExitLock <paramref name="pid"/>
        /// to exit, backs up <paramref name="dst"/> (without its data\ folder) to
        /// &lt;<paramref name="dataDir"/>&gt;\update-backup\v&lt;from&gt;, copies <paramref name="src"/> over
        /// <paramref name="dst"/> and starts the new ExitLock; rolls back to the backup when the copy
        /// fails, or the new ExitLock exits with a non-zero code before it is up, or within
        /// <paramref name="startSeconds"/> neither writes its version into
        /// &lt;<paramref name="dataDir"/>&gt;\<see cref="StartedMarker"/> nor exits with 0 (it is ended then).
        /// Without <paramref name="startArgs"/> (the tray's update) the new ExitLock gets
        /// <see cref="AfterUpdateSwitch"/>; with them (one-off jobs, tests) both starts get them instead.
        /// Logs to &lt;<paramref name="dataDir"/>&gt;\update.log.
        /// </summary>
        internal static string ApplyScript(string src, string dst, string dataDir, string fromVersion, string tag, int pid, string startArgs, int startSeconds = StartGraceSeconds,
            string checkArgs = null, int probationSeconds = ProbationSeconds)
        {
            // The new version's self-test before it starts: the tray's update runs --logic-selftest; one-off
            // jobs and tests run none unless they pass checkArgs ("-": none).
            string selfTestOut = Path.Combine(dataDir, SelfTestFile);
            if (checkArgs == null) checkArgs = string.IsNullOrEmpty(startArgs) ? "--logic-selftest \"" + selfTestOut + "\"" : "";
            if (checkArgs == "-") checkArgs = "";
            string step = "update " + fromVersion + " -> " + tag;
            string old = "v" + fromVersion;
            string marker = Path.Combine(dataDir, StartedMarker);
            string args = string.IsNullOrEmpty(startArgs) ? "" : " -ArgumentList " + Q(startArgs);
            string newArgs = string.IsNullOrEmpty(startArgs) ? " -ArgumentList " + Q(AfterUpdateSwitch + " \"" + marker + "\"") : args;
            var sb = new StringBuilder();
            sb.AppendLine("# ExitLock " + fromVersion + " -> " + tag + ": waits for ExitLock to exit, backs up the program folder, copies the new release over it");
            sb.AppendLine("# and starts it; puts the backup back when the copy fails or the new version quits with an error or does not finish starting.");
            sb.AppendLine("$ErrorActionPreference = 'Continue'");
            sb.AppendLine("$log = " + Q(Path.Combine(dataDir, "update.log")));
            sb.AppendLine("function Write-UpdateLog($m) { Add-Content -LiteralPath $log -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m) -Encoding UTF8 }");
            sb.AppendLine("$src = " + Q(src));
            sb.AppendLine("$dst = " + Q(dst));
            sb.AppendLine("$step = " + Q(step));
            sb.AppendLine("$old = " + Q(old));
            sb.AppendLine("$bakRoot = " + Q(Path.Combine(dataDir, "update-backup")));
            sb.AppendLine("$bak = Join-Path $bakRoot $old");
            sb.AppendLine("$exe = Join-Path $dst 'ExitLock.exe'");
            sb.AppendLine("$started = " + Q(marker));
            sb.AppendLine("$want = " + Q(tag.TrimStart('v', 'V')));
            // versions compared as such: "0.15" and "0.15.0" are the same
            sb.AppendLine("function Norm-Version([string]$v) { $v = $v.Trim().TrimStart('v', 'V'); try { $x = [version]$v; return ('{0}.{1}.{2}' -f $x.Major, $x.Minor, [Math]::Max($x.Build, 0)) } catch { return $v } }");
            sb.AppendLine("function Start-ExitLock {");
            sb.AppendLine("    try { Start-Process -FilePath $exe -WorkingDirectory $dst" + args + " -ErrorAction Stop }");
            sb.AppendLine("    catch { Write-UpdateLog ('could not start ExitLock: ' + $_.Exception.Message) }");
            sb.AppendLine("}");
            sb.AppendLine("Write-UpdateLog ($step + ': waiting for ExitLock to exit')");
            // ExitLock holds its single-instance mutex for as long as it runs: wait until it lets go.
            // (Abandoned, when the process ended without letting go, counts as let go too.)
            sb.AppendLine("$deadline = (Get-Date).AddMinutes(3)");
            sb.AppendLine("$free = $false");
            sb.AppendLine("while (-not $free -and (Get-Date) -lt $deadline) {");
            sb.AppendLine("    $m = $null");
            sb.AppendLine("    try { $m = [System.Threading.Mutex]::OpenExisting(" + Q(InstanceMutex) + ") }");
            sb.AppendLine("    catch {");
            sb.AppendLine("        $e = $_.Exception");
            sb.AppendLine("        while ($e.InnerException) { $e = $e.InnerException }");
            sb.AppendLine("        if ($e -is [System.Threading.WaitHandleCannotBeOpenedException]) { $free = $true } else { Start-Sleep -Seconds 1 }");
            sb.AppendLine("        continue");
            sb.AppendLine("    }");
            sb.AppendLine("    try { if ($m.WaitOne(5000)) { $free = $true; try { $m.ReleaseMutex() } catch { } } }");
            sb.AppendLine("    catch { $free = $true; try { $m.ReleaseMutex() } catch { } }");
            sb.AppendLine("    finally { $m.Dispose() }");
            sb.AppendLine("}");
            sb.AppendLine("if (-not $free) {");
            sb.AppendLine("    Write-UpdateLog ($step + ': FAILED (ExitLock did not exit within 3 minutes; nothing was copied)')");
            sb.AppendLine("    exit 1");
            sb.AppendLine("}");
            // the mutex goes a moment before the process (and its lock on the exe)
            sb.AppendLine("Wait-Process -Id " + pid + " -Timeout 30 -ErrorAction SilentlyContinue");
            sb.AppendLine("Start-Sleep -Milliseconds 800");
            // 1. The backup: this folder as it is, without data\ (the fallback data folder, which may
            // hold the backup itself) and the backup folder. Only the latest backup is kept.
            sb.AppendLine("if (Test-Path -LiteralPath $bakRoot) { Remove-Item -LiteralPath $bakRoot -Recurse -Force -ErrorAction SilentlyContinue }");
            sb.AppendLine("$global:LASTEXITCODE = $null");
            sb.AppendLine("& robocopy.exe $dst $bak /E /XD (Join-Path $dst 'data') $bakRoot /R:2 /W:1 /NP /NFL /NDL /NJH /NJS | Out-Null");
            sb.AppendLine("$bcode = $LASTEXITCODE");
            sb.AppendLine("if ($null -eq $bcode -or $bcode -ge 8) {");
            sb.AppendLine("    Write-UpdateLog ($step + ': FAILED (backup robocopy ' + $bcode + '; nothing was copied)')");
            sb.AppendLine("    Start-ExitLock");
            sb.AppendLine("    exit 1");
            sb.AppendLine("}");
            sb.AppendLine("Write-UpdateLog ($step + ': backed up ' + $old + ' to ' + $bak)");
            // 2. The new version. robocopy: 0-7 copied (or nothing to copy), 8 and up some files failed.
            sb.AppendLine("$why = $null");
            sb.AppendLine("$global:LASTEXITCODE = $null");
            sb.AppendLine("& robocopy.exe $src $dst /E /R:10 /W:1 /NP /NFL /NDL /NJH /NJS | Out-Null");
            sb.AppendLine("$code = $LASTEXITCODE");
            sb.AppendLine("if ($null -ne $code -and $code -lt 8) { Write-UpdateLog ($step + ': OK (robocopy ' + $code + ')') }");
            sb.AppendLine("else { $why = 'robocopy ' + $code }");
            // 2b. The new version checks itself on this PC before it is started: its pure logic (no network,
            // nothing changed), so a build that cannot run here goes back before the tray is even tried.
            if (checkArgs.Length > 0)
            {
                sb.AppendLine("$selfOut = " + Q(selfTestOut));
                sb.AppendLine("if ($null -eq $why) {");
                sb.AppendLine("    Remove-Item -LiteralPath $selfOut -Force -ErrorAction SilentlyContinue");
                sb.AppendLine("    $c = $null");
                sb.AppendLine("    try { $c = Start-Process -FilePath $exe -WorkingDirectory $dst -ArgumentList " + Q(checkArgs) + " -WindowStyle Hidden -PassThru -ErrorAction Stop; $null = $c.Handle }");
                sb.AppendLine("    catch { $why = 'self-test could not start: ' + ($_.Exception.Message -replace '[\\r\\n]+', ' ') }");
                sb.AppendLine("    if ($null -ne $c) {");
                sb.AppendLine("        if (-not $c.WaitForExit(" + (SelfTestSeconds * 1000) + ")) { try { $c.Kill() } catch { }; $why = 'self-test did not finish within " + SelfTestSeconds + " s' }");
                sb.AppendLine("        elseif ($c.ExitCode -ne 0) {");
                sb.AppendLine("            $said = ''");
                sb.AppendLine("            try { $said = ((Get-Content -LiteralPath $selfOut -TotalCount 1 -ErrorAction Stop) -replace '[()]', ' ').Trim() } catch { }");
                sb.AppendLine("            if ($said.Length -gt 100) { $said = $said.Substring(0, 100) }");
                sb.AppendLine("            $why = 'self-test failed: exit ' + $c.ExitCode + $(if ($said) { ', ' + $said } else { '' })");
                sb.AppendLine("        }");
                sb.AppendLine("        else { Write-UpdateLog ($step + ': self-test passed') }");
                sb.AppendLine("    }");
                sb.AppendLine("}");
            }
            // 3. It must finish starting: write its version into $started once the tray is up (until then
            // a crash exits with an error instead of showing a dialog), or exit with 0 (another ExitLock
            // was already running, or startArgs asked for a one-off job). An error exit before that, or
            // neither within startSeconds, is a failure; a new ExitLock that hangs is ended.
            // Only updates from a version with this script are guarded so: the update from 0.14.0 to
            // 0.15.0 still runs 0.14.0's apply.ps1, which rolls back only an error exit within 20 s.
            sb.AppendLine("if ($null -eq $why) {");
            sb.AppendLine("    Remove-Item -LiteralPath $started -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("    $p = $null");
            sb.AppendLine("    try { $p = Start-Process -FilePath $exe -WorkingDirectory $dst" + newArgs + " -PassThru -ErrorAction Stop; $null = $p.Handle }");
            sb.AppendLine("    catch { $why = 'could not start: ' + ($_.Exception.Message -replace '[\\r\\n]+', ' ') }");
            sb.AppendLine("    if ($null -ne $p) {");
            sb.AppendLine("        $until = (Get-Date).AddSeconds(" + startSeconds + ")");
            sb.AppendLine("        while ($true) {");
            sb.AppendLine("            if ($p.WaitForExit(500)) {");
            sb.AppendLine("                if ($p.ExitCode -ne 0) { $why = 'exited with code ' + $p.ExitCode + ' within " + startSeconds + " s' }");
            sb.AppendLine("                break");
            sb.AppendLine("            }");
            sb.AppendLine("            $seen = ''");
            sb.AppendLine("            try { $seen = ([System.IO.File]::ReadAllText($started)).Trim() } catch { }");
            sb.AppendLine("            if ($seen -and (Norm-Version $seen) -eq (Norm-Version $want)) {");
            sb.AppendLine("                Write-UpdateLog ($step + ': started')");
            // 3b. Up: watched a while longer. A non-zero exit now (a crash that ends it, or 退回 in its
            // crash dialog) is a failure too; a normal exit (0) or the end of the watch keeps it.
            if (probationSeconds > 0)
            {
                sb.AppendLine("                $watchUntil = (Get-Date).AddSeconds(" + probationSeconds + ")");
                sb.AppendLine("                while ((Get-Date) -lt $watchUntil) {");
                sb.AppendLine("                    if ($p.WaitForExit(1000)) {");
                sb.AppendLine("                        if ($p.ExitCode -ne 0) { $why = 'quit with code ' + $p.ExitCode + ' within " + probationSeconds + " s of starting' }");
                sb.AppendLine("                        break");
                sb.AppendLine("                    }");
                sb.AppendLine("                }");
            }
            sb.AppendLine("                break");
            sb.AppendLine("            }");
            sb.AppendLine("            if ((Get-Date) -gt $until) {");
            sb.AppendLine("                $why = 'did not finish starting within " + startSeconds + " s'");
            sb.AppendLine("                try { $p.Kill(); $null = $p.WaitForExit(10000) } catch { }");
            sb.AppendLine("                break");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            // 4. Roll back: the backup over the folder, then the old version started again.
            sb.AppendLine("if ($null -ne $why) {");
            sb.AppendLine("    $global:LASTEXITCODE = $null");
            sb.AppendLine("    & robocopy.exe $bak $dst /E /R:10 /W:1 /NP /NFL /NDL /NJH /NJS | Out-Null");
            sb.AppendLine("    $rcode = $LASTEXITCODE");
            sb.AppendLine("    if ($null -ne $rcode -and $rcode -lt 8) { Write-UpdateLog ($step + ': ROLLED BACK to ' + $old + ' (' + $why + ')') }");
            sb.AppendLine("    else { Write-UpdateLog ($step + ': FAILED (' + $why + '; restoring ' + $old + ' failed: robocopy ' + $rcode + ')') }");
            sb.AppendLine("    Start-ExitLock");
            sb.AppendLine("    exit 1");
            sb.AppendLine("}");
            sb.AppendLine("exit 0");
            return sb.ToString();
        }

        /// <summary>What the last update did, as apply.ps1 wrote it in update.log.</summary>
        public sealed class UpdateResult
        {
            public bool Ok;
            /// <summary>The new version failed and the old one was put back (<see cref="RolledBackTo"/>, "v0.13.1").</summary>
            public bool RolledBack;
            public string From = "", To = "", RolledBackTo = "", Detail = "", Line = "";

            /// <summary>This program is the version the update was going to.</summary>
            public bool Arrived
            {
                get
                {
                    Version cur = Current, to = ParseVersion(To);
                    return cur != null && to != null && cur == to;
                }
            }

            /// <summary>Done: the copy went through and this is the new version.</summary>
            public bool Done { get { return Ok && Arrived; } }

            /// <summary>To an older version: 退回到上一版 in 设置 → 关于.</summary>
            public bool Downgrade
            {
                get
                {
                    Version from = ParseVersion(From), to = ParseVersion(To);
                    return from != null && to != null && to < from;
                }
            }

            public string Title
            {
                get
                {
                    if (RolledBack) return L.T("更新未成功，已还原到 ", "The update did not succeed; restored ") + RolledBackTo;
                    if (Done && Downgrade) return L.T("已退回到 ", "Went back to ") + To;
                    if (Done) return L.T("已更新到 ", "Updated to ") + To;
                    if (Arrived) return L.T("更新到 " + To + " 未完全完成", "The update to " + To + " did not fully finish");
                    return L.T("更新未完成，仍为 v", "The update did not finish; still v") + App.Version;
                }
            }

            public string Text
            {
                get
                {
                    if (Done) return L.T("ExitLock 已重新启动，节点和设置均已保留。", "ExitLock started again; nodes and settings are kept.");
                    string why;
                    Match m = Regex.Match(Detail, @"^robocopy (-?\d+)");
                    Match exited = Regex.Match(Detail, @"^exited with code (-?\d+)");
                    Match quit = Regex.Match(Detail, @"^quit with code (-?\d+) within (\d+) s");
                    if (Detail.StartsWith("ExitLock did not exit", StringComparison.Ordinal))
                        why = L.T("ExitLock 未能在 3 分钟内退出，没有复制任何文件。", "ExitLock did not exit within 3 minutes, so nothing was copied.");
                    else if (Detail.StartsWith("backup ", StringComparison.Ordinal))
                        why = L.T("无法备份当前版本，没有复制任何文件。", "The current version could not be backed up, so nothing was copied.");
                    else if (!RolledBack && Detail.Contains("; restoring "))
                        why = L.T("新版本未能正常运行，还原旧版本时也有文件未能复制。", "The new version did not run properly, and some files could not be copied back when restoring the old version.");
                    else if (m.Success)
                        why = L.T("部分文件未能复制（robocopy " + m.Groups[1].Value + "），可能正被其他程序占用。", "Some files could not be copied (robocopy " + m.Groups[1].Value + "); another program may have had them open.");
                    else if (Detail.StartsWith("self-test ", StringComparison.Ordinal))
                        why = L.T("新版本在这台电脑上没有通过自检，没有启用。", "The new version did not pass its self-test on this PC, so it was not used.");
                    else if (quit.Success && quit.Groups[1].Value == ProbationExitCode.ToString())
                        why = L.T("新版本启动后出错，已按所选方式退回。", "The new version ran into an error right after it started, and you chose to go back.");
                    else if (quit.Success)
                        why = L.T("新版本启动后 " + Math.Max(1, (int.Parse(quit.Groups[2].Value) + 59) / 60) + " 分钟内意外退出（退出代码 " + quit.Groups[1].Value + "）。",
                            "The new version quit unexpectedly within " + Math.Max(1, (int.Parse(quit.Groups[2].Value) + 59) / 60) + " minutes of starting (exit code " + quit.Groups[1].Value + ").");
                    else if (exited.Success)
                        why = L.T("新版本启动后很快退出（退出代码 " + exited.Groups[1].Value + "）。", "The new version quit right after it started (exit code " + exited.Groups[1].Value + ").");
                    else if (Detail.StartsWith("did not finish starting", StringComparison.Ordinal))
                        why = L.T("新版本启动后没能正常运行起来（可能停在了错误上），已被结束。", "The new version did not finish starting (it may have stopped on an error) and was ended.");
                    else if (Detail.StartsWith("could not start", StringComparison.Ordinal))
                        why = L.T("新版本无法启动。", "The new version could not be started.");
                    else if (RolledBack) why = L.T("新版本未能正常运行。", "The new version did not run properly.");
                    else if (Ok) why = L.T("程序仍是旧版本。", "The program is still the old version.");
                    else why = L.T("文件复制失败。", "Copying the files failed.");
                    if (RolledBack)
                        return why + L.T("已还原到 " + RolledBackTo + "，节点和设置均已保留。点击打开发布页，可查看说明或手动下载新版本。",
                            " " + RolledBackTo + " was put back; nodes and settings are kept. Click to open the release page to read more or download the new version yourself.");
                    return why + L.T("点击打开发布页，可手动下载新版本并解压覆盖。", " Click to open the release page, download the new version and unpack it over this one.");
                }
            }
        }

        // update 0.9.1 -> v0.9.2: OK (robocopy 1)   /   ...: FAILED (robocopy 8)   (apply.ps1 since 0.9.2)
        // update 0.13.1 -> v0.13.2: ROLLED BACK to v0.13.1 (exited with code 3 within 20 s)   (since 0.13.2; since 0.15.0
        // "within 60 s", or "did not finish starting within 60 s")
        static readonly Regex ResultLine = new Regex(@"^\S+ \S+ update (\S+) -> (\S+): (OK|FAILED|ROLLED BACK to (\S+))(?: \((.*)\))?\s*$");
        // updated 0.9.0 -> v0.9.1 (robocopy 1)   /   update 0.9.0 -> v0.9.1 FAILED (robocopy 8)   (earlier versions' apply.ps1)
        static readonly Regex OldResultLine = new Regex(@"^\S+ \S+ (updated|update) (\S+) -> (\S+) (FAILED )?\((robocopy \d+)\)\s*$");
        const string SeenMark = "result seen by ";

        /// <summary>
        /// The last update's result in update.log's <paramref name="lines"/>; null when there is none,
        /// or a start has already reported it (a "result seen by" line after it). An earlier
        /// version's line counts only when <paramref name="fresh"/> (it left no such mark).
        /// </summary>
        internal static UpdateResult ParseResult(string[] lines, bool fresh)
        {
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string l = lines[i];
                if (l.Contains(SeenMark)) return null;
                Match m = ResultLine.Match(l);
                if (m.Success)
                {
                    string status = m.Groups[3].Value;
                    return new UpdateResult
                    {
                        From = m.Groups[1].Value, To = m.Groups[2].Value, Ok = status == "OK",
                        RolledBack = m.Groups[4].Success, RolledBackTo = m.Groups[4].Value, Detail = m.Groups[5].Value, Line = l,
                    };
                }
                m = OldResultLine.Match(l);
                if (m.Success)
                {
                    if (!fresh) return null;
                    return new UpdateResult { From = m.Groups[2].Value, To = m.Groups[3].Value, Ok = m.Groups[1].Value == "updated" && m.Groups[4].Value.Length == 0, Detail = m.Groups[5].Value, Line = l };
                }
            }
            return null;
        }

        /// <summary>
        /// What the last update did, once: read from update.log and marked as seen there, so the next
        /// start does not report it again. Null when there is nothing new.
        /// </summary>
        public static UpdateResult TakeLastResult()
        {
            try
            {
                if (!File.Exists(LogPath)) return null;
                var fi = new FileInfo(LogPath);
                if ((DateTime.Now - fi.LastWriteTime).TotalDays > 7) return null;
                // an earlier version's apply.ps1, which left no mark: only right after it ran
                UpdateResult r = ParseResult(File.ReadAllLines(LogPath), (DateTime.Now - fi.LastWriteTime).TotalMinutes <= 10);
                if (r == null) return null;
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + SeenMark + App.Version + "\r\n", new UTF8Encoding(false));
                return r;
            }
            catch (Exception e)
            {
                App.Log("update result: " + e.Message);
                return null;
            }
        }

        static string Q(string s) { return "'" + s.Replace("'", "''") + "'"; }

        internal static string Str(Dictionary<string, object> d, string key)
        {
            object o;
            return d != null && d.TryGetValue(key, out o) && o != null ? o.ToString() : "";
        }

        internal static string Get(string url, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Proxy = null;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "ExitLock/" + App.Version;
            req.Accept = "application/vnd.github+json";
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (var rd = new StreamReader(s, Encoding.UTF8))
                return rd.ReadToEnd();
        }

        /// <summary>A network failure in plain words.</summary>
        public static string Explain(Exception e)
        {
            var we = e as WebException;
            if (we != null)
            {
                var resp = we.Response as HttpWebResponse;
                if (resp != null && (int)resp.StatusCode == 404) return L.T("GitHub 上尚无发布版本", "There is no release on GitHub yet");
                if (resp != null && (int)resp.StatusCode == 403) return L.T("GitHub 暂时拒绝了请求（访问过于频繁），请稍后重试", "GitHub turned the request down for now (too many requests). Try again later");
                switch (we.Status)
                {
                    case WebExceptionStatus.Timeout: return L.T("连接 GitHub 超时", "Connecting to GitHub timed out");
                    case WebExceptionStatus.NameResolutionFailure: return L.T("无法解析 GitHub 的域名", "Cannot resolve GitHub's domain name");
                    case WebExceptionStatus.ConnectFailure: return L.T("无法连接 GitHub", "Cannot connect to GitHub");
                    case WebExceptionStatus.TrustFailure: return L.T("GitHub 的证书验证未通过", "GitHub's certificate did not verify");
                }
                return L.T("网络错误：", "Network error: ") + we.Message;
            }
            return e.Message;
        }
    }

    /// <summary>The download's progress: a bar, the size so far, and 取消.</summary>
    sealed class UpdateForm : Form
    {
        readonly Release _r;
        readonly Label _what;
        readonly ProgressStrip _bar;
        volatile bool _cancel;
        public string Folder;     // the unpacked release, once done
        public Exception Error;

        public UpdateForm(Release r)
        {
            _r = r;
            Theme.Window(this);
            Text = L.T("ExitLock · 更新", "ExitLock · Update");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterScreen;
            int pad = Ui.Px(24), w = Ui.Px(420);
            var title = new Label
            {
                Text = L.T("正在下载 ExitLock ", "Downloading ExitLock ") + r.Tag, Font = Ui.NewFont("Microsoft YaHei UI", 12f, FontStyle.Bold), AutoSize = true,
                Location = new Point(pad, pad), ForeColor = Theme.Text, BackColor = Color.Transparent,
            };
            _bar = new ProgressStrip { Location = new Point(pad, title.Bottom + Ui.Px(40)), Size = new Size(w - pad * 2, Ui.Px(6)) };
            _what = new Label
            {
                Text = L.T("正在连接 GitHub…", "Connecting to GitHub…"), AutoSize = true, Font = Theme.Small, ForeColor = Theme.Muted, BackColor = Color.Transparent,
                Location = new Point(pad, _bar.Bottom + Ui.Px(8)),
            };
            var body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            body.Controls.Add(title);
            body.Controls.Add(_bar);
            body.Controls.Add(_what);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Ui.Px(64), BackColor = Theme.Rail };
            var cancel = new FlatButton(L.T("取消", "Cancel")) { MinimumSize = new Size(Ui.Px(84), 0) };
            cancel.Size = cancel.GetPreferredSize(Size.Empty);
            cancel.Location = new Point(w - pad - cancel.Width, (bar.Height - cancel.Height) / 2);
            cancel.Click += (s, e) => { _cancel = true; cancel.Enabled = false; _what.Text = L.T("正在取消…", "Cancelling…"); };
            bar.Controls.Add(cancel);
            CancelButton = cancel;
            Controls.Add(body);
            Controls.Add(bar);
            ClientSize = new Size(w, _what.Bottom + pad + bar.Height);
            title.Top = pad;
            _bar.Top = title.Bottom + Ui.Px(18);
            _what.Top = _bar.Bottom + Ui.Px(8);
            ClientSize = new Size(w, _what.Bottom + pad + bar.Height);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var t = new Thread(() =>
            {
                try
                {
                    Folder = Updater.Download(_r, (got, total) => Post(() =>
                    {
                        _bar.Value = total > 0 ? (float)got / total : 0;
                        _what.Text = Mb(got) + (total > 0 ? L.T(" / ", " / ") + Mb(total) : "");
                    }), () => _cancel);
                    Post(() => { _what.Text = L.T("已下载，签名校验通过。", "Downloaded; the signature checks out."); DialogResult = DialogResult.OK; Close(); });
                }
                catch (Exception ex)
                {
                    Error = ex;
                    Post(() => { DialogResult = _cancel ? DialogResult.Cancel : DialogResult.Abort; Close(); });
                }
            }) { IsBackground = true, Name = "update download" };
            t.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // the × while downloading: stop it, and close once the thread notices
            if (DialogResult == DialogResult.None) { _cancel = true; e.Cancel = true; _what.Text = L.T("正在取消…", "Cancelling…"); return; }
            base.OnFormClosing(e);
        }

        void Post(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        static string Mb(long bytes) { return (bytes / 1048576.0).ToString("0.0") + " MB"; }

        /// <summary>A thin rounded bar filled to <see cref="Value"/> (0-1).</summary>
        sealed class ProgressStrip : Painted
        {
            float _v;
            public float Value { get { return _v; } set { _v = Math.Max(0, Math.Min(1, value)); Invalidate(); } }

            protected override void OnPaint(PaintEventArgs e)
            {
                ClearBack(e.Graphics);
                Theme.FillRound(e.Graphics, ClientRectangle, Height / 2, Theme.Hover);
                int fw = (int)(Width * _v);
                if (fw >= Height) Theme.FillRound(e.Graphics, new Rectangle(0, 0, fw, Height), Height / 2, Theme.Accent);
            }
        }
    }
}
