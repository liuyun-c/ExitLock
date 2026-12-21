using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>
    /// After 恢复到部署前: what the restore leaves (start at login, the desktop shortcut whose
    /// off.ps1 is gone) is removed, and ExitLock's own folders can be deleted too ("卸载").
    /// Only these known paths are ever deleted; the backup from before the install stays.
    /// </summary>
    static class Uninstall
    {
        /// <summary>Start at login off and the "ExitLock 恢复网络" shortcut deleted (off.ps1 is gone after a restore).</summary>
        public static void AfterRestore()
        {
            try { Shell.SetAutostart(false); App.Log("restore: autostart off"); }
            catch (Exception e) { App.Log("restore: autostart: " + e.Message); }
            try
            {
                string lnk = Shell.EmergencyShortcutPath;
                if (File.Exists(lnk)) { File.Delete(lnk); App.Log("restore: desktop shortcut removed"); }
            }
            catch (Exception e) { App.Log("restore: shortcut: " + e.Message); }
        }

        /// <summary>The program folder is deleted only when it is ExitLock's own (see <see cref="Relocate.OwnFolder"/>).</summary>
        static bool ExeDirIsOurs
        {
            get
            {
                try
                {
                    // and nothing loose at its top but the release's own files: no user file is deleted with it
                    return Relocate.OwnFolder(Paths.ExeDir) &&
                           Directory.GetFiles(Paths.ExeDir).All(f => Relocate.ReleaseFiles.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase));
                }
                catch (Exception) { return false; }
            }
        }

        /// <summary>What a 卸载 deletes, existing folders only.</summary>
        public static List<string> Targets()
        {
            var list = new List<string> { CoreHost.BuiltinHome.Substring(0, CoreHost.BuiltinHome.LastIndexOf('\\')), Paths.GuardDir, Paths.DataDir };
            if (ExeDirIsOurs) list.Add(Paths.ExeDir);
            return list.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d))
                .Select(d => Path.GetFullPath(d).TrimEnd('\\'))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string ConfirmText(List<string> targets)
        {
            var sb = new StringBuilder();
            sb.Append(L.T("恢复已完成，开机自启和桌面的「ExitLock 恢复网络」快捷方式已移除。\n\n要同时卸载 ExitLock 吗？将删除：\n\n",
                "The restore is done; start at login and the \"ExitLock 恢复网络\" desktop shortcut are removed.\n\nUninstall ExitLock as well? This deletes:\n\n"));
            foreach (string d in targets) sb.Append("• ").Append(d).Append('\n');
            sb.Append(L.T("\n其中包括节点配置（含密码）、设置和保护记录。部署前的备份（", "\nThat includes the node profile (with passwords), the settings and the protection record. The backup from before the install ("))
              .Append(Paths.BackupRoot)
              .Append(L.T("）保留。", ") stays."));
            if (!ExeDirIsOurs)
                sb.Append(L.T("\n程序所在的文件夹（", "\nThe folder the program is in (")).Append(Paths.ExeDir)
                  .Append(L.T("）可能还包含其他文件，不予删除，请在 ExitLock 退出后手动删除。", ") may hold other files and is not deleted; delete it by hand once ExitLock has quit."));
            sb.Append(L.T("\n\n删除需要管理员确认（UAC），ExitLock 随后退出。", "\n\nDeleting needs administrator approval (UAC); ExitLock quits afterwards."));
            return sb.ToString();
        }

        /// <summary>The script that waits for this process to end and deletes <paramref name="targets"/>.</summary>
        internal static string Script(int pid, List<string> targets)
        {
            var sb = new StringBuilder();
            sb.Append("$ErrorActionPreference = 'SilentlyContinue'\r\n");
            sb.Append("Wait-Process -Id ").Append(pid).Append(" -Timeout 60\r\n");
            // ExitLock did not quit after all: nothing is deleted
            sb.Append("if (Get-Process -Id ").Append(pid).Append(" -ErrorAction SilentlyContinue) { Remove-Item -LiteralPath $PSCommandPath -Force; exit 1 }\r\n");
            sb.Append("Start-Sleep -Seconds 1\r\n");
            foreach (string d in targets)
                sb.Append("Remove-Item -LiteralPath '").Append(d.Replace("'", "''")).Append("' -Recurse -Force\r\n");
            sb.Append("Remove-Item -LiteralPath $PSCommandPath -Force\r\n");
            return sb.ToString();
        }

        /// <summary>
        /// Starts the elevated delete, which runs once this process has ended. False when Windows'
        /// approval was declined or the script could not start (nothing deleted then).
        /// </summary>
        public static bool Start(List<string> targets)
        {
            string script = Path.Combine(Path.GetTempPath(), "exitlock-uninstall-" + Process.GetCurrentProcess().Id + ".ps1");
            try
            {
                File.WriteAllText(script, Script(Process.GetCurrentProcess().Id, targets), new UTF8Encoding(true));
                var psi = new ProcessStartInfo(Paths.PowerShellExe, "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetTempPath(),
                };
                Process.Start(psi);
                App.Log("uninstall: started for " + string.Join(", ", targets));
                return true;
            }
            catch (Win32Exception e) { App.Log("uninstall: not approved: " + e.Message); }
            catch (Exception e) { App.Log("uninstall: " + e.Message); }
            try { File.Delete(script); } catch (Exception) { }
            return false;
        }
    }
}
