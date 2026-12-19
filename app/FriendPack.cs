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
        /// <summary>给朋友-先看这里.txt, the note next to ExitLock.exe in the zip.</summary>
        public const string NoteFile = "\u7ed9\u670b\u53cb-\u5148\u770b\u8fd9\u91cc.txt";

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
                   "1. 把整个 ExitLock 文件夹解压到一个固定的位置（例如 D:\\ExitLock），不要直接在压缩包里运行。\r\n" +
                   "2. 双击 ExitLock.exe，部署向导会打开。\r\n" +
                   "3. 在填写节点的一步，点「导入朋友给的节点…」，输入朋友另外告诉你的密码，然后按向导一步步完成。\r\n\r\n" +
                   "节点文件 " + NodesFile + " 里有账号密码，已加密；没有密码打不开。用完可以删掉它。\r\n\r\n" +
                   "1. Unzip the whole ExitLock folder to a place it can stay (such as D:\\ExitLock); do not run it from inside the zip.\r\n" +
                   "2. Double-click ExitLock.exe; the setup wizard opens.\r\n" +
                   "3. On the step for the nodes, click Import the nodes from your friend…, type the password your friend told you separately, and follow the wizard.\r\n\r\n" +
                   "The node file " + NodesFile + " holds credentials, encrypted; it does not open without the password. You may delete it afterwards.\r\n";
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
                L.T("将生成一个压缩包，里面是这个版本的 ExitLock 和你现在的节点（" + Backup.Summary(c) + "），节点用你设的密码加密。\n\n", "This makes a zip with this version of ExitLock and your nodes now (" + Backup.Summary(c) + "), the nodes encrypted with a password you set.\n\n") +
                L.T("不会放进去：直连程序、确认过的出口 IP、日志和设置。\n\n", "Left out: direct programs, confirmed exit IPs, logs and settings.\n\n") +
                (ed.Exits.Count > 0
                    ? L.T("朋友会和你用同一个住宅出口：AI 服务会看到两个人在用同一个 IP。最好给朋友另买一个住宅，装好后在「管理节点」里换掉。\n\n", "Your friend will use the same residential exit as you: AI services see two people on one IP. Better to get your friend a residential of their own and swap it in under Nodes after the install.\n\n")
                    : "") +
                L.T("密码请用电话或当面告诉朋友，不要和压缩包一起发。", "Tell your friend the password by phone or in person, not with the zip."),
                L.T("ExitLock · 给朋友的安装包", "ExitLock · Package for a friend"), MessageBoxButtons.OKCancel, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1,
                L.T("继续", "Continue"), L.T("取消", "Cancel"));
            if (go != DialogResult.OK) return null;
            string pw = PasswordForm.Ask(owner, L.T("给节点设一个密码", "A password for the nodes"),
                L.T("朋友在部署向导里输入同一密码才能导入节点。", "Your friend types the same password in the setup wizard to import the nodes."), true);
            if (pw == null) return null;
            using (var d = new SaveFileDialog
            {
                Title = L.T("保存安装包", "Save the package"),
                Filter = L.T("压缩包", "Zip file") + " (*.zip)|*.zip",
                FileName = "ExitLock-" + L.T("给朋友", "for-a-friend") + "-" + DateTime.Now.ToString("yyyyMMdd") + ".zip",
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
                    L.T("把压缩包发给朋友，密码另外告诉他。朋友解压后运行 ExitLock.exe，在部署向导里点「导入朋友给的节点…」并输入密码。", "Send the zip to your friend and tell them the password separately. They unzip it, run ExitLock.exe and click Import the nodes from your friend… in the setup wizard, then type the password."),
                    L.T("ExitLock · 安装包已生成", "ExitLock · Package made"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return d.FileName;
            }
        }
    }
}
