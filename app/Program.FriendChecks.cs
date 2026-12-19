using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>给朋友的安装包 (FriendPack.cs): what goes in the zip, what stays out, and the nodes open with the password only.</summary>
        static void FriendChecks(Action<bool, string> check)
        {
            check(FriendPack.TopFileOk("ExitLock.exe") && FriendPack.TopFileOk("Renci.SshNet.dll") && FriendPack.TopFileOk("ExitLock.exe.config") && FriendPack.TopFileOk("LICENSE") &&
                  FriendPack.TopFileOk("\u5148\u770b\u8fd9\u91cc.txt") && !FriendPack.TopFileOk("app.log") && !FriendPack.TopFileOk("profile.yaml") && !FriendPack.TopFileOk("notes.txt") &&
                  !FriendPack.TopFileOk(FriendPack.NodesFile) && !FriendPack.TopFileOk("x.config"), "friend package: top files a release ships");
            check(FriendPack.InnerFileOk(@"scripts\deploy.ps1") && FriendPack.InnerFileOk(@"scripts\wfp.cs") && FriendPack.InnerFileOk(@"core\exitlock-mihomo.exe") &&
                  FriendPack.InnerFileOk(@"core\arm64\exitlock-mihomo.exe") && FriendPack.InnerFileOk(@"runtimes\win-x64\native\WebView2Loader.dll") && FriendPack.InnerFileOk(@"config\guard.example.yaml") &&
                  !FriendPack.InnerFileOk(@"scripts\run.log") && !FriendPack.InnerFileOk(@"scripts\sub\x.ps1") && !FriendPack.InnerFileOk(@"config\guard.yaml") &&
                  !FriendPack.InnerFileOk(@"data\lookback.txt") && !FriendPack.InnerFileOk(@"docs\" + FriendPack.NodesFile) && !FriendPack.InnerFileOk("deploy.ps1"),
                  "friend package: folder files, not logs, the user's own profile or data");
            var mine = new BackupContent { App = "1.0", Created = "2026-12-19 10:00", Profile = "proxies: []\n", DirectApps = { @"C:\ToDesk\ToDesk.exe" }, ConfirmedIps = { "203.0.113.5" } };
            BackupContent f = FriendPack.ForFriend(mine);
            check(f.Profile == mine.Profile && f.DirectApps.Count == 0 && f.ConfirmedIps.Count == 0 && f.App == "1.0", "friend package: only the nodes, no direct programs or confirmed IPs");

            string root = Path.Combine(Path.GetTempPath(), "exitlock-friend-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string rel in new[] { "ExitLock.exe", "Renci.SshNet.dll", "app.log", @"scripts\deploy.ps1", @"scripts\old.log", @"core\exitlock-mihomo.exe", @"data\lookback.txt", @"config\guard.example.yaml", @"config\guard.yaml" })
                {
                    string p = Path.Combine(root, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(p));
                    File.WriteAllText(p, rel);
                }
                List<string> files = FriendPack.Files(root);
                check(string.Join("|", files) == @"config\guard.example.yaml|core\exitlock-mihomo.exe|ExitLock.exe|Renci.SshNet.dll|scripts\deploy.ps1", "friend package: the files picked from a program folder");
                byte[] sealedNodes = Backup.Encrypt(Backup.Pack(f), "friend-pass-1");
                string zip = Path.Combine(root, "out.zip");
                FriendPack.Write(zip, root, files, sealedNodes, FriendPack.Readme("1.0"));
                using (ZipArchive z = ZipFile.OpenRead(zip))
                {
                    var names = z.Entries.Select(e => e.FullName).ToList();
                    ZipArchiveEntry nodes = z.GetEntry("ExitLock/" + FriendPack.NodesFile);
                    byte[] got;
                    using (var ms = new MemoryStream()) { using (Stream s = nodes.Open()) s.CopyTo(ms); got = ms.ToArray(); }
                    BackupContent back = Backup.Unpack(Backup.Decrypt(got, "friend-pass-1"));
                    bool wrong = false;
                    try { Backup.Decrypt(got, "friend-pass-2"); } catch (InvalidDataException) { wrong = true; }
                    check(names.Contains("ExitLock/ExitLock.exe") && names.Contains("ExitLock/scripts/deploy.ps1") && names.Contains("ExitLock/" + FriendPack.NoteFile) &&
                          !names.Any(n => n.EndsWith(".log", StringComparison.Ordinal) || n.Contains("data/") || n.EndsWith("guard.yaml", StringComparison.Ordinal)) &&
                          names.Count == files.Count + 2 && back.Profile == f.Profile && back.DirectApps.Count == 0 && wrong && !File.Exists(zip + ".tmp"),
                          "friend package: the zip holds the program, the note and the sealed nodes, which open with the password only");
                }
            }
            finally { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }
}
