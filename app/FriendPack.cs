using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>
    /// 给朋友的安装包: one zip with this version of ExitLock (only the files a release ships: the program,
    /// its libraries, scripts, docs, the built-in core) and this PC's nodes sealed with a passphrase the
    /// user tells the friend some other way (friend-nodes.cgbackup, the migration file's format and
    /// encryption). Nothing else of this PC goes in: no direct programs, no confirmed exit IPs, no logs,
    /// no data folder. On the friend's PC the setup wizard finds the file next to ExitLock.exe and asks
    /// only for the passphrase, instead of the links.
    /// </summary>
    static class FriendPack
    {
        public const string NodesFile = "friend-nodes" + Backup.Extension;
        public const string Folder = "ExitLock";
        /// <summary>分享说明.txt, the note next to ExitLock.exe in the zip.</summary>
        public const string NoteFile = "\u5206\u4eab\u8bf4\u660e.txt";

        /// <summary>The folders of a release, taken whole (scripts only as build.ps1 ships them).</summary>
        static readonly string[] Dirs = { "runtimes", "scripts", "config", "docs", "core" };
        static readonly string[] TopNames = { "README.md", "README.en.md", "LICENSE", "\u5148\u770b\u8fd9\u91cc.txt" }; // 先看这里.txt

        /// <summary>A file at the top of the program folder that a release ships.</summary>
        public static bool TopFileOk(string name)
        {
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".exe" || ext == ".dll") return true;
            if (ext == ".config") return name.EndsWith(".exe.config", StringComparison.OrdinalIgnoreCase);
            return TopNames.Contains(name, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>A file under one of <see cref="Dirs"/> that goes in (no logs, no leftovers of a run).</summary>
        public static bool InnerFileOk(string relative)
        {
            string[] parts = relative.Replace('/', '\\').Split('\\');
            if (parts.Length < 2 || !Dirs.Contains(parts[0], StringComparer.OrdinalIgnoreCase)) return false;
            string name = parts[parts.Length - 1], ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".log" || ext == ".tmp" || ext == ".new" || ext == Backup.Extension) return false;
            if (parts[0].Equals("scripts", StringComparison.OrdinalIgnoreCase))
                return parts.Length == 2 && (ext == ".ps1" || name == "wfp.cs" || name == "guard_service.cs" || name == "vps_jump.sh" || name == "lookback-worker.js");
            if (parts[0].Equals("config", StringComparison.OrdinalIgnoreCase))
                return parts.Length == 2 && name.EndsWith(".example.yaml", StringComparison.OrdinalIgnoreCase);
            return true;
        }

        /// <summary>The program folder's files that go in, as paths relative to it.</summary>
        public static List<string> Files(string root)
        {
            var list = new List<string>();
            foreach (string f in Directory.GetFiles(root))
                if (TopFileOk(Path.GetFileName(f))) list.Add(Path.GetFileName(f));
            foreach (string d in Dirs)
            {
                string dir = Path.Combine(root, d);
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(root.TrimEnd('\\', '/').Length + 1);
                    if (InnerFileOk(rel)) list.Add(rel);
                }
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>Only the nodes of this PC's backup: the friend gets no direct programs or confirmed IPs.</summary>
        public static BackupContent ForFriend(BackupContent mine)
        {
            return new BackupContent { App = mine.App, Created = mine.Created, Profile = mine.Profile ?? "" };
        }

        /// <summary>The note in the zip: what to do, in both languages.</summary>
        public static string Readme(string version)
        {
            return "ExitLock " + version + "\r\n\r\n" +
                   "1. 将整个 ExitLock 文件夹解压到固定位置（例如 D:\\ExitLock），请勿直接在压缩包内运行。\r\n" +
                   "2. 双击 ExitLock.exe，打开部署向导。\r\n" +
                   "3. 在填写节点的一步，点击「从安装包导入…」，输入另行收到的密码，然后按向导完成后续步骤。\r\n\r\n" +
                   "节点文件 " + NodesFile + " 包含账号密码，已加密，没有密码无法打开。导入后可删除该文件。\r\n\r\n" +
                   "1. Unzip the whole ExitLock folder to a permanent location (such as D:\\ExitLock); do not run it from inside the zip.\r\n" +
                   "2. Double-click ExitLock.exe to open the setup wizard.\r\n" +
                   "3. On the nodes step, click Import from the package…, enter the password you received separately, and follow the wizard.\r\n\r\n" +
                   "The node file " + NodesFile + " holds the credentials, encrypted; it cannot be opened without the password. You may delete it after importing.\r\n";
        }

        /// <summary>Writes the zip: the files under ExitLock\, the sealed nodes and the note next to the exe.</summary>
        public static void Write(string zipPath, string root, IEnumerable<string> files, byte[] sealedNodes, string readme)
        {
            string tmp = zipPath + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            using (FileStream fs = File.Create(tmp))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string rel in files)
                {
                    ZipArchiveEntry e = zip.CreateEntry(Folder + "/" + rel.Replace('\\', '/'), CompressionLevel.Optimal);
                    using (Stream w = e.Open())
                    using (FileStream r = File.OpenRead(Path.Combine(root, rel))) r.CopyTo(w);
                }
                using (Stream w = zip.CreateEntry(Folder + "/" + NodesFile, CompressionLevel.NoCompression).Open()) w.Write(sealedNodes, 0, sealedNodes.Length);
                byte[] note = new UTF8Encoding(true).GetBytes(readme);
                using (Stream w = zip.CreateEntry(Folder + "/" + NoteFile, CompressionLevel.Optimal).Open()) w.Write(note, 0, note.Length);
            }
            if (File.Exists(zipPath)) File.Delete(zipPath);
            File.Move(tmp, zipPath);
        }

        /// <summary>The friend's sealed nodes next to this ExitLock (in its folder or the release folder above it), or null.</summary>
        public static string Found()
        {
            foreach (string dir in new[] { Paths.ExeDir, Paths.RootDir })
            {
                if (string.IsNullOrEmpty(dir)) continue;
                string p = Path.Combine(dir, NodesFile);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        // ------------------------------------------------------------ the steps with the user

        /// <summary>设置 → 给朋友的安装包: what goes in, a passphrase twice, where to save. Returns the path, or null.</summary>
        public static string ExportInteractive(IWin32Window owner)
        {
            string root = Paths.RootDir;
            if (root == null || !File.Exists(Path.Combine(root, "ExitLock.exe")) && !File.Exists(Path.Combine(Paths.ExeDir, "ExitLock.exe")))
            {
                Dialog.Show(owner, L.T("找不到 ExitLock 的程序文件夹，无法打包。", "ExitLock's program folder was not found, so nothing can be packed."), "ExitLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            BackupContent c;
            try { c = ForFriend(Backup.Collect()); }
            catch (Exception e) { Dialog.Show(owner, e.Message, L.T("ExitLock · 无法打包", "ExitLock · Cannot pack"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return null; }
            ProfileEditor ed = c.Editor();
            DialogResult go = Dialog.Show(owner,
                L.T("将生成一个压缩包，包含当前版本的 ExitLock 与当前节点（" + Backup.Summary(c) + "），节点信息使用所设密码加密。\n\n", "This makes a zip with this version of ExitLock and the current nodes (" + Backup.Summary(c) + "), the nodes encrypted with a password you set.\n\n") +
                L.T("压缩包不包含直连程序、已确认的出口 IP、日志和设置。\n\n", "The zip leaves out direct programs, confirmed exit IPs, logs and settings.\n\n") +
                (ed.Exits.Count > 0
                    ? L.T("对方将与当前电脑使用同一个住宅出口，AI 服务会看到同一 IP 上有两人使用。建议为对方另行购买住宅出口，安装后在「管理节点」中更换。\n\n", "The recipient will use the same residential exit as this PC: AI services will see two people on one IP. Consider buying the recipient a residential exit of their own and swapping it in under Nodes after installation.\n\n")
                    : "") +
                L.T("请通过电话或当面告知对方密码，不要与压缩包一同发送。", "Tell the recipient the password by phone or in person, not together with the zip."),
                L.T("ExitLock · 分享安装包", "ExitLock · Share package"), MessageBoxButtons.OKCancel, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1,
                L.T("继续", "Continue"), L.T("取消", "Cancel"));
            if (go != DialogResult.OK) return null;
            string pw = PasswordForm.Ask(owner, L.T("设置节点密码", "Set a password for the nodes"),
                L.T("对方需在部署向导中输入同一密码方可导入节点。", "The recipient enters the same password in the setup wizard to import the nodes."), true);
            if (pw == null) return null;
            using (var d = new SaveFileDialog
            {
                Title = L.T("保存安装包", "Save the package"),
                Filter = L.T("压缩包", "Zip file") + " (*.zip)|*.zip",
                FileName = "ExitLock-" + L.T("分享", "share") + "-" + DateTime.Now.ToString("yyyyMMdd") + ".zip",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                OverwritePrompt = true,
            })
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return null;
                Cursor was = Cursor.Current;
                try
                {
                    Cursor.Current = Cursors.WaitCursor;
                    string from = File.Exists(Path.Combine(root, "ExitLock.exe")) ? root : Paths.ExeDir;
                    List<string> files = Files(from);
                    Write(d.FileName, from, files, Backup.Encrypt(Backup.Pack(c), pw), Readme(App.Version));
                    App.Log("friend package written: " + files.Count + " files");
                }
                catch (Exception e)
                {
                    Dialog.Show(owner, L.T("打包失败：", "Packing failed: ") + e.Message, "ExitLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return null;
                }
                finally { Cursor.Current = was; }
                Dialog.Show(owner, L.T("已保存：", "Saved: ") + d.FileName + "\n\n" +
                    L.T("将压缩包发送给对方，密码另行告知。对方解压后运行 ExitLock.exe，在部署向导中点击「从安装包导入…」并输入密码。", "Send the zip to the recipient and tell them the password separately. They unzip it, run ExitLock.exe, click Import from the package… in the setup wizard and enter the password."),
                    L.T("ExitLock · 安装包已生成", "ExitLock · Package created"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return d.FileName;
            }
        }
    }
}
