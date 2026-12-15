using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Web.Script.Serialization;

namespace ExitLock
{
    /// <summary>
    /// 设置 → 代理内核 → 检查更新 (内置内核 only): a mihomo build (MetaCubeX/mihomo,
    /// windows-amd64-compatible or windows-arm64) that ExitLock was tested with (<see cref="Tested"/>),
    /// checked against the SHA-256 compiled in here and unpacked under ExitLock's data folder.
    /// core_install.ps1 -Update then copies it into the admin-only folder, checks the hash again, tests
    /// the config with it, swaps it in and restarts the core, and puts the old one back if the new one
    /// does not come up. The core runs as SYSTEM, so whatever GitHub marks "latest" is not installed
    /// unless it is one of these: newer cores arrive with ExitLock releases.
    /// Only GitHub is contacted, with a "ExitLock/版本" user agent.
    /// </summary>
    static class CoreUpdate
    {
        const string Api = "https://api.github.com/repos/MetaCubeX/mihomo/releases/latest";
        const string Downloads = "https://github.com/MetaCubeX/mihomo/releases/download/";

        /// <summary>
        /// The tested core builds: zip name → its SHA-256 (lower-case hex). Only these are installed.
        /// The core the release bundles, app\fetch-core.ps1's pinned version and hashes, must be here
        /// (app\test.ps1 checks it): add the new version here whenever fetch-core.ps1 moves on.
        /// </summary>
        internal static readonly Dictionary<string, string> Tested = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "mihomo-windows-amd64-compatible-v1.19.34.zip", "cd6738d4648cc1a5f48049a1343b697ab510889d648f045c5c780fc1ab443a79" },
            { "mihomo-windows-arm64-v1.19.34.zip", "076cb04a21377675bcf009b8d1dd83006ce2464aa537e37bce1faf6d3504f554" },
        };

        public sealed class Build
        {
            public string Tag = "", Name = "", Url = "", Sha256 = "";
            public long Size;
            /// <summary>What GitHub marks latest ("v1.19.40"); newer than <see cref="Tag"/> when that one is not tested yet.</summary>
            public string Upstream = "";
        }

        static string Prefix(bool arm64) { return arm64 ? "mihomo-windows-arm64-" : "mihomo-windows-amd64-compatible-"; }

        /// <summary>The newest tested version ("v1.19.34") for that CPU; null when there is none.</summary>
        internal static string NewestTested(bool arm64)
        {
            string best = null;
            foreach (string name in Tested.Keys)
            {
                if (!name.StartsWith(Prefix(arm64), StringComparison.Ordinal) || !name.EndsWith(".zip", StringComparison.Ordinal)) continue;
                string tag = name.Substring(Prefix(arm64).Length, name.Length - Prefix(arm64).Length - 4);
                Version v = Updater.ParseVersion(tag);
                if (v != null && (best == null || v > Updater.ParseVersion(best))) best = tag;
            }
            return best;
        }

        /// <summary>
        /// The build to offer (network; throws on failure): GitHub's latest release when it is tested,
        /// else the newest tested build (<see cref="Build.Upstream"/> then names the untested latest).
        /// </summary>
        public static Build Latest()
        {
            string json = Updater.Get(Api, 15000);
            var d = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.Deserialize<Dictionary<string, object>>(json);
            string upstream = Updater.Str(d, "tag_name");
            if (Updater.ParseVersion(upstream) == null) throw new InvalidDataException(L.T("无法识别 GitHub 返回的版本号：", "GitHub returned a version number that cannot be read: ") + upstream);
            string want = Prefix(CoreCheck.Arm64) + upstream + ".zip";
            string pinned;
            if (!Tested.TryGetValue(want, out pinned))
            {
                // Not tested with ExitLock yet: the newest tested build, at GitHub's fixed download address.
                string tag = NewestTested(CoreCheck.Arm64);
                if (tag == null) throw new InvalidDataException(L.T("没有经过 ExitLock 测试的内核版本可供更新", "There is no core version tested with ExitLock to update to"));
                string name = Prefix(CoreCheck.Arm64) + tag + ".zip";
                App.Log("core update: GitHub's latest " + upstream + " is not among the tested cores; " + tag + " at most");
                return new Build { Tag = tag, Name = name, Url = Downloads + tag + "/" + name, Sha256 = Tested[name], Upstream = upstream };
            }
            var b = new Build { Tag = upstream, Upstream = upstream };
            object assets;
            if (d.TryGetValue("assets", out assets) && assets is IEnumerable && !(assets is string))
            {
                foreach (object o in (IEnumerable)assets)
                {
                    var a = o as Dictionary<string, object>;
                    if (a == null || !string.Equals(Updater.Str(a, "name"), want, StringComparison.Ordinal)) continue;
                    string url = Updater.Str(a, "browser_download_url");
                    if (!url.StartsWith(Downloads, StringComparison.OrdinalIgnoreCase)) continue;
                    b.Name = want;
                    b.Url = url;
                    // the tested hash counts; GitHub's digest, when it lists one, must agree with it
                    string digest = Updater.Str(a, "digest");
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Substring(7).Trim().ToLowerInvariant() != pinned)
                        throw new InvalidDataException(L.T("发布页登记的校验值与 ExitLock 测试过的不一致，已停止更新", "The checksum on the release page differs from the one ExitLock was tested with; the update was stopped"));
                    b.Sha256 = pinned;
                    object size;
                    if (a.TryGetValue("size", out size) && size != null) { try { b.Size = Convert.ToInt64(size); } catch { } }
                    break;
                }
            }
            if (b.Url.Length == 0) throw new InvalidDataException(L.T("该版本未附带 ", "This release has no ") + want);
            return b;
        }

        /// <summary>What 检查更新 says when <paramref name="b"/> is not newer than the core's version <paramref name="now"/>.</summary>
        public static string UpToDateText(Build b, string now)
        {
            string up = L.T("内置内核已是最新版本（", "The built-in core is up to date (") + now + L.T("）。", ").");
            if (b.Upstream.Length == 0 || b.Upstream == b.Tag || !IsNewer(new Build { Tag = b.Upstream }, now)) return up;
            return L.T("内置内核已是 ExitLock 测试过的最新版本（", "The built-in core is the newest version tested with ExitLock (") + now + L.T("）。", ").") +
                   L.T("\n\nGitHub 上的 " + b.Upstream + " 还没有经过 ExitLock 测试，暂不提供；更新的内核会随 ExitLock 的新版本一起提供。",
                       "\n\n" + b.Upstream + " on GitHub has not been tested with ExitLock yet, so it is not offered; newer cores come with ExitLock updates.");
        }

        /// <summary>Newer than the core's version now ("v1.19.34"; "" when unknown)?</summary>
        public static bool IsNewer(Build b, string current)
        {
            Version n = Updater.ParseVersion(b.Tag), c = Updater.ParseVersion(current);
            return n != null && (c == null || n > c);
        }

        /// <summary>The downloaded zip of <paramref name="b"/>, kept by <see cref="Download"/>.</summary>
        public static string ZipPath(Build b) { return Path.Combine(Paths.DataDir, "core-update", b.Name); }

        /// <summary>
        /// Downloads and checks the build; returns the unpacked core (its version checked), the zip kept next
        /// to it (<see cref="ZipPath"/>): core_install.ps1 checks that zip against the tested SHA-256 again once it is
        /// in the admin-only folder and unpacks it there, so nothing changed in the user's folder in between gets in.
        /// <paramref name="progress"/> gets (bytes so far, total or 0). Throws on failure.
        /// </summary>
        public static string Download(Build b, Action<long, long> progress)
        {
            string pinned;
            if (!Tested.TryGetValue(b.Name, out pinned) || pinned != b.Sha256)
                throw new InvalidDataException(L.T("该内核版本没有经过 ExitLock 测试，已停止更新", "This core version has not been tested with ExitLock; the update was stopped"));
            string dir = Path.Combine(Paths.DataDir, "core-update");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            string zip = Path.Combine(dir, b.Name);
            var req = (HttpWebRequest)WebRequest.Create(b.Url);
            req.Proxy = null; // TUN carries everything
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.UserAgent = "ExitLock/" + App.Version;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (FileStream f = File.Create(zip))
            {
                long total = resp.ContentLength > 0 ? resp.ContentLength : b.Size, got = 0;
                var buf = new byte[64 * 1024];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    f.Write(buf, 0, n);
                    got += n;
                    if (progress != null) progress(got, total);
                }
            }
            if (b.Size > 0 && new FileInfo(zip).Length != b.Size)
                throw new InvalidDataException(L.T("下载不完整，请重试", "The download is incomplete. Try again"));
            if (ReleaseSignature.Sha256File(zip) != b.Sha256)
            {
                File.Delete(zip);
                throw new InvalidDataException(L.T("下载的文件与发布页登记的校验值不一致，已丢弃", "The downloaded file does not match the checksum on the release page and was discarded"));
            }
            string unpack = Path.Combine(dir, "unpack");
            ZipFile.ExtractToDirectory(zip, unpack); // refuses entries that point outside the folder
            string[] exes = Directory.GetFiles(unpack, "*.exe", SearchOption.AllDirectories);
            if (exes.Length != 1) throw new InvalidDataException(L.T("压缩包中应只有一个内核程序", "The zip should hold exactly one core program"));
            string exe = Path.Combine(dir, CoreHost.BuiltinExe);
            File.Move(exes[0], exe);
            Directory.Delete(unpack, true);
            string v = CoreHost.CoreVersion(exe);
            if (!string.Equals(v, b.Tag, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("内核程序的版本（", "The core program's version (") + v + L.T("）与发布的版本（", ") does not match the release (") + b.Tag + L.T("）不一致", ")"));
            return exe;
        }
    }
}
