using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>
    /// The program folder in a poor place: the Desktop, Downloads, a temporary folder (a zip opened
    /// without unpacking it), or one that 收紧权限 would leave alone (FolderAcl.WhyNot: the root of a drive,
    /// a name not starting with ExitLock, other programs' folders in it). Antivirus boxes in programs on
    /// the Desktop, and the folder's permissions cannot be tightened there, so the kill switch's scripts
    /// are less protected. Before the first deployment the tray offers to move it to X:\ExitLock: the
    /// release's own files are copied, the copy is started, and the copy then removes from the old place
    /// only the release files it holds identical copies of (nothing else there is touched), and the old
    /// folder itself only when that leaves it empty. Asked once per folder; nothing needs admin rights.
    /// </summary>
    static class Relocate
    {
        // what the release zip holds (app\build.ps1), and data\ (the fallback data folder)
        internal static readonly string[] ReleaseFiles =
        {
            "ExitLock.exe", "ExitLock.exe.config", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll",
            "README.md", "README.en.md", "LICENSE", "\u5148\u770B\u8FD9\u91CC.txt", // (the file name of README-first.txt in the zip)
        };
        internal static readonly string[] ReleaseDirs = { "config", "core", "docs", "runtimes", "scripts", "data" };

        static string AskedPath { get { return Path.Combine(Paths.DataDir, "location-asked.txt"); } }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        /// <summary>The user's Downloads folder (wherever it was moved to).</summary>
        static string Downloads
        {
            get
            {
                IntPtr p = IntPtr.Zero;
                try
                {
                    if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0)
                        return System.Runtime.InteropServices.Marshal.PtrToStringUni(p);
                }
                catch (Exception) { }
                finally { if (p != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p); }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }

        static bool Under(string dir, string parent)
        {
            if (string.IsNullOrEmpty(parent)) return false;
            return (dir.TrimEnd('\\') + "\\").StartsWith(parent.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Why <paramref name="dir"/> is a poor place for the program; null when it is fine.</summary>
        public static string Why(string dir, string desktop, string downloads, string temp)
        {
            if (Under(dir, temp)) return L.T("ExitLock 在临时文件夹中运行（可能是直接在压缩包里双击打开的）", "ExitLock is running from a temporary folder (perhaps opened inside the zip without unpacking it)");
            if (Under(dir, desktop)) return L.T("ExitLock 放在了桌面上", "ExitLock is on the Desktop");
            if (Under(dir, downloads)) return L.T("ExitLock 放在了「下载」文件夹中", "ExitLock is in the Downloads folder");
            return null;
        }

        /// <summary>This exe's folder: why it is a poor place, or null (a dev build is fine anywhere).</summary>
        public static string WhyHere()
        {
            string dir = Paths.ExeDir;
            string why = Why(dir, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Downloads, Path.GetTempPath());
            if (why != null) return why;
            if (FolderAcl.ReleaseDir == null) return null;
            string acl = FolderAcl.WhyNot(dir);
            return acl == null ? null : L.T("程序文件夹的位置不合适：", "The program folder is in a poor place: ") + acl;
        }

        /// <summary>
        /// Where to move to: X:\ExitLock on the first fixed drive other than the system's with room
        /// (1 GB), else on the system drive; null when no drive qualifies.
        /// </summary>
        public static string Target()
        {
            string sys = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            var drives = new List<DriveInfo>();
            try { drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).ToList(); }
            catch (Exception) { }
            Func<DriveInfo, bool> room = d => { try { return d.AvailableFreeSpace > 1L << 30; } catch { return false; } };
            DriveInfo pick = drives.FirstOrDefault(d => !string.Equals(d.Name, sys, StringComparison.OrdinalIgnoreCase) && room(d))
                          ?? drives.FirstOrDefault(d => string.Equals(d.Name, sys, StringComparison.OrdinalIgnoreCase) && room(d));
            return pick == null ? null : Path.Combine(pick.Name, "ExitLock");
        }

        /// <summary>The release items present in <paramref name="src"/>: relative paths of files, folders walked.</summary>
        internal static List<string> Items(string src)
        {
            var list = new List<string>();
            foreach (string f in ReleaseFiles)
                if (File.Exists(Path.Combine(src, f))) list.Add(f);
            foreach (string d in ReleaseDirs)
            {
                string full = Path.Combine(src, d);
                if (!Directory.Exists(full)) continue;
                foreach (string f in Directory.GetFiles(full, "*", SearchOption.AllDirectories))
                    list.Add(f.Substring(src.TrimEnd('\\').Length + 1));
            }
            return list;
        }

        /// <summary>Copies the release's files from <paramref name="src"/> into <paramref name="dst"/> (new or empty); throws on failure.</summary>
        internal static void Copy(string src, string dst)
        {
            if (Directory.Exists(dst) && Directory.EnumerateFileSystemEntries(dst).Any())
                throw new IOException(L.T(dst + " 已存在且不是空文件夹", dst + " exists and is not empty"));
            List<string> items = Items(src);
            if (!items.Contains("ExitLock.exe") || !items.Any(i => i.StartsWith("scripts\\", StringComparison.OrdinalIgnoreCase)))
                throw new IOException(L.T("这里没有完整的 ExitLock（缺少 ExitLock.exe 或 scripts 文件夹）", "this is not a whole ExitLock folder (ExitLock.exe or the scripts folder is missing)"));
            Directory.CreateDirectory(dst);
            foreach (string rel in items)
            {
                string to = Path.Combine(dst, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(Path.Combine(src, rel), to, false);
            }
        }

        static bool Same(string a, string b)
        {
            if (!File.Exists(a) || !File.Exists(b)) return false;
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            using (var fa = File.OpenRead(a))
            using (var fb = File.OpenRead(b))
            {
                var ba = new byte[64 * 1024];
                var bb = new byte[64 * 1024];
                int na;
                while ((na = fa.Read(ba, 0, ba.Length)) > 0)
                {
                    int nb = 0;
                    while (nb < na)
                    {
                        int r = fb.Read(bb, nb, na - nb);
                        if (r <= 0) return false;
                        nb += r;
                    }
                    for (int i = 0; i < na; i++) if (ba[i] != bb[i]) return false;
                }
            }
            return true;
        }

        /// <summary>
        /// After the copy started: removes from <paramref name="old"/> each release file that
        /// <paramref name="now"/> holds an identical copy of, then the folders left empty, the old folder
        /// itself last (never the Desktop, Downloads, a temporary folder or a drive's root). What it
        /// left behind is returned (0: the old folder is gone).
        /// </summary>
        internal static int CleanOld(string old, string now)
        {
            old = Path.GetFullPath(old).TrimEnd('\\');
            now = Path.GetFullPath(now).TrimEnd('\\');
            if (string.Equals(old, now, StringComparison.OrdinalIgnoreCase) || Under(now, old) || !Directory.Exists(old)) return -1;
            int kept = 0;
            foreach (string rel in Items(old))
            {
                string f = Path.Combine(old, rel);
                try
                {
                    if (Same(f, Path.Combine(now, rel))) File.Delete(f);
                    else kept++;
                }
                catch (Exception) { kept++; }
            }
            foreach (string d in ReleaseDirs)
            {
                string full = Path.Combine(old, d);
                if (!Directory.Exists(full)) continue;
                foreach (string sub in Directory.GetDirectories(full, "*", SearchOption.AllDirectories).OrderByDescending(s => s.Length).Concat(new[] { full }))
                    try { if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub); } catch (Exception) { }
            }
            var keep = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Downloads, Path.GetTempPath(),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            bool special = string.Equals(Path.GetPathRoot(old).TrimEnd('\\'), old, StringComparison.OrdinalIgnoreCase) ||
                           keep.Any(k => !string.IsNullOrEmpty(k) && string.Equals(k.TrimEnd('\\'), old, StringComparison.OrdinalIgnoreCase));
            int left = Directory.EnumerateFileSystemEntries(old).Count();
            if (!special && left == 0)
            {
                try
                {
                    Directory.Delete(old);
                    // the zip's own folder around it (ExitLock-v0.14.0\ExitLock), left empty: that too
                    string parent = Path.GetDirectoryName(old);
                    if (parent != null && Path.GetFileName(parent).StartsWith("ExitLock", StringComparison.OrdinalIgnoreCase) &&
                        !keep.Any(k => !string.IsNullOrEmpty(k) && string.Equals(k.TrimEnd('\\'), parent.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) &&
                        !Directory.EnumerateFileSystemEntries(parent).Any())
                        Directory.Delete(parent);
                    return 0;
                }
                catch (Exception) { }
            }
            return Math.Max(1, left);
        }

        /// <summary>
        /// The folder is ExitLock's own (its name starts with ExitLock, no folders but the release's): only
        /// then is it moved. Loose in Downloads or a drive's root, a docs\ or data\ there may be the user's.
        /// </summary>
        internal static bool OwnFolder(string dir)
        {
            string full = Path.GetFullPath(dir).TrimEnd('\\');
            if (string.Equals(Path.GetPathRoot(full).TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)) return false;
            if (!Path.GetFileName(full).StartsWith("ExitLock", StringComparison.OrdinalIgnoreCase)) return false;
            return new DirectoryInfo(full).GetDirectories().All(d => ReleaseDirs.Contains(d.Name, StringComparer.OrdinalIgnoreCase));
        }

        static bool Asked(string dir)
        {
            try { return File.Exists(AskedPath) && File.ReadAllLines(AskedPath).Any(l => string.Equals(l.Trim(), dir, StringComparison.OrdinalIgnoreCase)); }
            catch (Exception) { return false; }
        }

        static void RememberAsked(string dir)
        {
            try { File.AppendAllText(AskedPath, dir + Environment.NewLine); } catch (Exception e) { App.Log("location: " + e.Message); }
        }

        /// <summary>
        /// At the tray's start, before the first deployment: a poor place is offered a move (once per
        /// folder). True when the copy was started and this instance should exit.
        /// </summary>
        public static bool OfferMove()
        {
            string dir = Paths.ExeDir;
            string why;
            try
            {
                if (File.Exists(Paths.OffScript)) return false; // deployed: moving now is for 恢复到部署前 first
                why = WhyHere();
                if (why == null || Asked(dir)) return false;
            }
            catch (Exception e) { App.Log("location: " + e.Message); return false; }
            App.Log("location: " + dir + ": " + why);
            bool whole = File.Exists(Path.Combine(dir, "scripts", "deploy.ps1"));
            if (whole && !OwnFolder(dir))
            {
                // loose among other files: moving could take some of the user's along
                RememberAsked(dir);
                Dialog.Show(why + L.T("。\n\n请新建 D:\\ExitLock 文件夹，把 ExitLock.exe 以及 scripts、config、core、docs、runtimes 等一起移进去，再运行那里的 ExitLock.exe。",
                                      ".\n\nMake a folder D:\\ExitLock, move ExitLock.exe with scripts, config, core, docs, runtimes and the rest into it, then run the ExitLock.exe there."),
                    L.T("ExitLock · 位置不合适", "ExitLock · Poor location"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (!whole)
            {
                RememberAsked(dir);
                Dialog.Show(why + L.T("，而且旁边没有 scripts 等文件夹。\n\n请先把下载的压缩包全部解压（右键 →「全部解压缩」），把解压出的 ExitLock 文件夹放到 D:\\ExitLock 这类位置，再运行里面的 ExitLock.exe。",
                                      ", and the scripts and other folders are not next to it.\n\nUnpack the whole zip first (right-click → Extract All), put the ExitLock folder somewhere like D:\\ExitLock, then run the ExitLock.exe in it."),
                    L.T("ExitLock · 请先解压", "ExitLock · Unpack it first"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            string target = Target();
            if (target == null) { RememberAsked(dir); return false; }
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                RememberAsked(dir);
                bool other = File.Exists(Path.Combine(target, "ExitLock.exe"));
                Dialog.Show(why + L.T("。\n\n", ".\n\n") + (other
                        ? L.T(target + " 里已经有一份 ExitLock：请直接运行那里的 ExitLock.exe（更新请在「设置」中检查更新），这份可以删除。", "There is an ExitLock in " + target + " already: run the ExitLock.exe there (updates: Settings → check for updates); this copy can be deleted.")
                        : L.T("请将整个 ExitLock 文件夹移动到 D:\\ExitLock 这类位置（文件夹名以 ExitLock 开头，仅存放 ExitLock），再重新打开。", "Move the whole ExitLock folder somewhere like D:\\ExitLock (a name starting with ExitLock, holding only ExitLock), then open it again.")),
                    L.T("ExitLock · 位置不合适", "ExitLock · Poor location"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            DialogResult a = Dialog.Show(why + L.T("。\n\n放在这里，部分安全软件会拦截它启动的脚本，程序文件夹的权限也无法收紧，断网保护会变弱。\n\n要把 ExitLock 搬到 ", ".\n\nHere, some antivirus blocks the scripts it starts, and the program folder's permissions cannot be tightened, so the kill switch is weaker.\n\nMove ExitLock to ") + target +
                    L.T("？将复制到该位置并从新位置重新打开，然后删除此处的程序文件（仅删除复制过去的文件，其他文件不受影响）。", "? It is copied there and opened from there, then the program files here are deleted (only those copied; nothing else is touched)."),
                L.T("ExitLock · 位置不合适", "ExitLock · Poor location"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1,
                L.T("搬到 ", "Move to ") + target, L.T("留在这里", "Keep it here"));
            RememberAsked(dir);
            if (a != DialogResult.Yes) { App.Log("location: kept"); return false; }
            try
            {
                Copy(dir, target);
                Process.Start(new ProcessStartInfo(Path.Combine(target, "ExitLock.exe"), "--moved-from \"" + dir + "\" " + Process.GetCurrentProcess().Id)
                {
                    UseShellExecute = false,
                    WorkingDirectory = target,
                });
                App.Log("location: copied to " + target + ", started there");
                return true;
            }
            catch (Exception e)
            {
                App.Log("location: move failed: " + e);
                Dialog.Show(L.T("没能搬过去：", "Could not move it: ") + e.Message + L.T("\n\n此份 ExitLock 可照常运行；也可手动将整个文件夹移动到 D:\\ExitLock。", "\n\nThis ExitLock runs as usual; you can also move the whole folder to D:\\ExitLock by hand."),
                    L.T("ExitLock · 搬移失败", "ExitLock · Move failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        /// <summary>
        /// The copy's first start (--moved-from &lt;old folder&gt; &lt;pid&gt;), before it runs as the tray: waits for
        /// the old instance to exit (it holds the tray's mutex).
        /// </summary>
        public static void WaitFor(string pid)
        {
            int id;
            if (int.TryParse(pid, out id))
            {
                try { using (Process p = Process.GetProcessById(id)) p.WaitForExit(15000); }
                catch (ArgumentException) { } // gone already
            }
            Thread.Sleep(500); // the exe's lock goes a little after the process
        }

        /// <summary>Then, as the tray starts: the old folder's release files removed (a note when some stay).</summary>
        public static void FinishMove(string old)
        {
            int left;
            try { left = CleanOld(old, Paths.ExeDir); }
            catch (Exception e) { App.Log("location: clean: " + e.Message); left = -1; }
            App.Log("location: moved from " + old + " (left there: " + left + ")");
            if (left != 0)
                Dialog.Show(L.T("ExitLock 已搬到 ", "ExitLock moved to ") + Paths.ExeDir + L.T("。原来的位置还留有一些文件（", ". Some files stay in the old place (") + old +
                    L.T("），确认不需要后可以手动删除。", "); delete them by hand once you are sure they are not needed."), "ExitLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
