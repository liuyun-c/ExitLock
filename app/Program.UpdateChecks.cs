using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>
        /// Part of --logic-selftest: update.log's result lines (rolled back included) and the order of
        /// the steps in apply.ps1 (backup, copy, start check, restore).
        /// </summary>
        static void UpdateChecks(Action<bool, string> check)
        {
            const string t = "2026-12-12 10:00:0";
            Func<string[], bool, Updater.UpdateResult> parse = (l, fresh) => Updater.ParseResult(l, fresh);

            Updater.UpdateResult r = parse(new[]
            {
                t + "0 update 0.13.1 -> v0.13.2: waiting for ExitLock to exit",
                t + "1 update 0.13.1 -> v0.13.2: backed up v0.13.1 to C:\\Users\\x\\AppData\\Roaming\\ExitLock\\update-backup\\v0.13.1",
                t + "2 update 0.13.1 -> v0.13.2: OK (robocopy 1)",
                t + "3 update 0.13.1 -> v0.13.2: ROLLED BACK to v0.13.1 (exited with code -532462766 within 20 s)",
            }, false);
            check(r != null && r.RolledBack && r.RolledBackTo == "v0.13.1" && !r.Ok && !r.Done && r.From == "0.13.1" && r.To == "v0.13.2" &&
                  r.Detail == "exited with code -532462766 within 20 s", "update result: rolled back after the start check");
            check(r != null && r.Title.Contains("v0.13.1") && r.Text.Contains("v0.13.1") && r.Text.Contains("-532462766"), "update result: rolled back title and text name the old version");

            r = parse(new[] { t + "2 update 0.13.1 -> v0.13.2: ROLLED BACK to v0.13.1 (robocopy 8)" }, false);
            check(r != null && r.RolledBack && r.Detail == "robocopy 8" && r.Text.Contains("robocopy 8"), "update result: rolled back after a failed copy");

            // the new version started, reported OK ("result seen by"), then quit: the rollback after it counts
            r = parse(new[]
            {
                t + "2 update 0.13.1 -> v0.13.2: OK (robocopy 1)",
                t + "4 result seen by 0.13.2",
                t + "5 update 0.13.1 -> v0.13.2: ROLLED BACK to v0.13.1 (exited with code 1 within 20 s)",
            }, false);
            check(r != null && r.RolledBack, "update result: a rollback after the new version's seen mark");

            // the new version did not come up (no started mark within the time) and was ended (since 0.15.0)
            r = parse(new[]
            {
                t + "2 update 0.15.0 -> v0.15.1: OK (robocopy 1)",
                t + "4 result seen by 0.15.1",
                t + "5 update 0.15.0 -> v0.15.1: ROLLED BACK to v0.15.0 (did not finish starting within 60 s)",
            }, false);
            check(r != null && r.RolledBack && r.RolledBackTo == "v0.15.0" && r.Detail == "did not finish starting within 60 s" && r.Text.Contains("v0.15.0"),
                "update result: rolled back when the new version did not finish starting");
            // ... and its started line after the OK is no result of its own
            r = parse(new[] { t + "2 update 0.15.0 -> v0.15.1: OK (robocopy 1)", t + "4 update 0.15.0 -> v0.15.1: started" }, false);
            check(r != null && r.Ok && !r.RolledBack, "update result: the started line keeps the OK");

            r = parse(new[] { t + "2 update 0.13.1 -> v0.13.2: OK (robocopy 1)" }, false);
            check(r != null && r.Ok && !r.RolledBack && r.RolledBackTo == "" && r.Detail == "robocopy 1", "update result: ok");

            r = parse(new[] { t + "3 update 0.13.1 -> v0.13.2: FAILED (exited with code 3 within 20 s; restoring v0.13.1 failed: robocopy 8)" }, false);
            check(r != null && !r.Ok && !r.RolledBack && r.Detail.Contains("; restoring "), "update result: rollback that could not copy back");

            r = parse(new[] { t + "1 update 0.13.1 -> v0.13.2: FAILED (backup robocopy 16; nothing was copied)" }, false);
            check(r != null && !r.Ok && !r.RolledBack && r.Detail.StartsWith("backup "), "update result: backup failed");

            check(parse(new[] { t + "3 update 0.13.1 -> v0.13.2: ROLLED BACK to v0.13.1 (robocopy 8)", t + "4 result seen by 0.13.1" }, false) == null,
                "update result: reported once");
            check(parse(new[] { t + "1 update 0.13.1 -> v0.13.2: backed up v0.13.1 to D:\\x" }, false) == null, "update result: the backup line is no result");
            check(parse(new[] { t + "1 updated 0.9.0 -> v0.9.1 (robocopy 1)" }, false) == null &&
                  (parse(new[] { t + "1 updated 0.9.0 -> v0.9.1 (robocopy 1)" }, true)?.Ok ?? false), "update result: an earlier version's line only when fresh");

            // apply.ps1: backup, then the copy, the start check and the restore, in that order
            string s = Updater.ApplyScript(@"C:\Temp\ExitLock-update\v0.13.2\ExitLock", @"D:\ExitLock", @"C:\Users\x\AppData\Roaming\ExitLock",
                "0.13.1", "v0.13.2", 1234, "--preview-glyphs \"C:\\o\\started.png\"");
            int clear = s.IndexOf("Remove-Item -LiteralPath $bakRoot -Recurse", StringComparison.Ordinal);
            int backup = s.IndexOf("& robocopy.exe $dst $bak /E /XD (Join-Path $dst 'data') $bakRoot", StringComparison.Ordinal);
            int copy = s.IndexOf("& robocopy.exe $src $dst /E", StringComparison.Ordinal);
            int wait = s.IndexOf("$until = (Get-Date).AddSeconds(" + Updater.StartGraceSeconds + ")", StringComparison.Ordinal);
            int restore = s.IndexOf("& robocopy.exe $bak $dst /E", StringComparison.Ordinal);
            int rolled = s.IndexOf("': ROLLED BACK to ' + $old", StringComparison.Ordinal);
            check(s.IndexOf("Wait-Process -Id 1234", StringComparison.Ordinal) < clear && clear < backup && backup < copy && copy < wait && wait < restore && restore < rolled &&
                  s.IndexOf("Wait-Process", StringComparison.Ordinal) > 0, "apply.ps1: wait, backup, copy, start check, restore in order");
            check(s.Contains("$bakRoot = 'C:\\Users\\x\\AppData\\Roaming\\ExitLock\\update-backup'") && s.Contains("$old = 'v0.13.1'") &&
                  s.Contains("$log = 'C:\\Users\\x\\AppData\\Roaming\\ExitLock\\update.log'"), "apply.ps1: backup folder, old version and log");
            check(s.Split(new[] { "-ArgumentList '--preview-glyphs \"C:\\o\\started.png\"'" }, StringSplitOptions.None).Length == 3, "apply.ps1: both starts pass the start arguments");
            check(s.All(c => c < 128), "apply.ps1 is ASCII");
            // the tray's update: only the new version gets --after-update with the started mark's path, and
            // the script waits for that version in it; one that does not come up is ended and rolled back
            string tray = Updater.ApplyScript("a", "b", @"C:\d", "1.0.0", "v1.0.1", 1, null);
            check(tray.Split(new[] { "-ArgumentList " }, StringSplitOptions.None).Length == 3 &&
                  tray.Contains("-ArgumentList '" + Updater.AfterUpdateSwitch + " \"C:\\d\\" + Updater.StartedMarker + "\"' -PassThru") &&
                  tray.Contains("$started = 'C:\\d\\" + Updater.StartedMarker + "'") && tray.Contains("$want = '1.0.1'"),
                "apply.ps1: the tray's update starts the new version with --after-update and waits for its version");
            check(tray.Contains("$why = 'did not finish starting within " + Updater.StartGraceSeconds + " s'") && tray.IndexOf("$p.Kill()", StringComparison.Ordinal) > 0 &&
                  tray.IndexOf("Remove-Item -LiteralPath $started", StringComparison.Ordinal) < tray.IndexOf("-ArgumentList '" + Updater.AfterUpdateSwitch, StringComparison.Ordinal),
                "apply.ps1: an old started mark is removed first; a new version that does not come up is ended");
            // the new version's self-test runs after the copy and before its start; once up, it is watched a while
            int selfAt = tray.IndexOf("-ArgumentList '--logic-selftest \"C:\\d\\" + Updater.SelfTestFile + "\"' -WindowStyle Hidden", StringComparison.Ordinal);
            check(selfAt > tray.IndexOf("& robocopy.exe $src $dst /E", StringComparison.Ordinal) && selfAt < tray.IndexOf("-ArgumentList '" + Updater.AfterUpdateSwitch, StringComparison.Ordinal) &&
                  tray.Contains("WaitForExit(" + (Updater.SelfTestSeconds * 1000) + ")") && tray.Contains("$why = 'self-test failed: exit '") &&
                  !s.Contains("--logic-selftest") && !Updater.ApplyScript("a", "b", @"C:\d", "1.0.0", "v1.0.1", 1, null, 60, "-").Contains("self-test"),
                "apply.ps1: the tray's update self-tests the new version between the copy and its start (one-off jobs do not)");
            check(tray.Contains("$watchUntil = (Get-Date).AddSeconds(" + Updater.ProbationSeconds + ")") &&
                  tray.Contains("'quit with code ' + $p.ExitCode + ' within " + Updater.ProbationSeconds + " s of starting'") &&
                  tray.IndexOf("$watchUntil", StringComparison.Ordinal) > tray.IndexOf("': started')", StringComparison.Ordinal) &&
                  !Updater.ApplyScript("a", "b", @"C:\d", "1.0.0", "v1.0.1", 1, null, 60, null, 0).Contains("$watchUntil"),
                "apply.ps1: once up, the new version is watched; a non-zero exit then rolls back too");
            r = parse(new[] { t + "5 update 0.16.0 -> v0.16.1: ROLLED BACK to v0.16.0 (self-test failed: exit 1, FAIL x)" }, false);
            check(r != null && r.RolledBack && r.Text.Contains(L.T("自检", "self-test")) && r.Text.Contains("v0.16.0"), "update result: a failed self-test");
            r = parse(new[] { t + "5 update 0.16.0 -> v0.16.1: ROLLED BACK to v0.16.0 (quit with code -532462766 within 600 s of starting)" }, false);
            check(r != null && r.RolledBack && r.Text.Contains("10") && r.Text.Contains("-532462766"), "update result: quit within the watch");
            r = parse(new[] { t + "5 update 0.16.0 -> v0.16.1: ROLLED BACK to v0.16.0 (quit with code " + Updater.ProbationExitCode + " within 600 s of starting)" }, false);
            check(r != null && r.RolledBack && !r.Text.Contains(Updater.ProbationExitCode.ToString()), "update result: gone back from the crash dialog");
            r = parse(new[] { t + "5 update 0.16.1 -> v0.16.0: OK (robocopy 1)" }, false);
            check(r != null && r.Downgrade && !parse(new[] { t + "5 update 0.16.0 -> v0.16.1: OK (robocopy 1)" }, false).Downgrade, "update result: going back to an older version reads as such");
            // 退回到上一版: the one backup apply.ps1 left, older than this version, with its ExitLock.exe
            Version pv;
            Version cur = new Version(0, 16, 1);
            check(Updater.PickPrevious(new[] { "v0.16.0" }, cur, n => true, out pv) == "v0.16.0" && pv == new Version(0, 16, 0) &&
                  Updater.PickPrevious(new[] { "v0.16.1" }, cur, n => true, out pv) == null && Updater.PickPrevious(new[] { "v0.17.0" }, cur, n => true, out pv) == null &&
                  Updater.PickPrevious(new[] { "v0.16.0" }, cur, n => false, out pv) == null && Updater.PickPrevious(new[] { "v0.15.0", "v0.16.0" }, cur, n => true, out pv) == null &&
                  Updater.PickPrevious(new string[0], cur, n => true, out pv) == null && Updater.PickPrevious(new[] { "junk" }, cur, n => true, out pv) == null && pv == null,
                "go back: only the one older backup with its program");

            // the latest release is offered only with its <zip>.sig, from this repo's own release files
            string dl = Paths.RepoUrl + "/releases/download/v99.0.0/";
            Func<string, string> release = sig => "{\"tag_name\":\"v99.0.0\",\"html_url\":\"" + Paths.RepoUrl + "/releases/tag/v99.0.0\",\"body\":\"- x\",\"assets\":[" +
                "{\"name\":\"ExitLock-v99.0.0.zip\",\"browser_download_url\":\"" + dl + "ExitLock-v99.0.0.zip\",\"size\":5,\"digest\":\"sha256:" + new string('a', 64) + "\"}" +
                (sig == null ? "" : ",{\"name\":\"ExitLock-v99.0.0.zip.sig\",\"browser_download_url\":\"" + sig + "\",\"size\":512}") + "]}";
            Release signedRel = Updater.Parse(release(dl + "ExitLock-v99.0.0.zip.sig"));
            Release unsignedRel = Updater.Parse(release(null));
            Release elsewhere = Updater.Parse(release("https://example.com/ExitLock-v99.0.0.zip.sig"));
            check(signedRel.Signed && Updater.IsNewer(signedRel) && signedRel.ZipName == "ExitLock-v99.0.0.zip" && signedRel.Sha256 == new string('a', 64),
                "update check: a newer release with its .sig is offered");
            check(!unsignedRel.Signed && !Updater.IsNewer(unsignedRel) && !elsewhere.Signed && !Updater.IsNewer(elsewhere),
                "update check: a release without its .sig (or with one from elsewhere) is not offered");
        }

        /// <summary>
        /// --apply-script &lt;out.ps1&gt; &lt;src&gt; &lt;dst&gt; &lt;dataDir&gt; &lt;from&gt; &lt;tag&gt; &lt;pid&gt; [startArgs [startSeconds [checkArgs [watchSeconds]]]]:
        /// writes the update's apply.ps1 (startSeconds: how long the new version has to come up, default <see cref="Updater.StartGraceSeconds"/>;
        /// checkArgs: its self-test's arguments, "-" for none; watchSeconds: how long it is watched once up, default <see cref="Updater.ProbationSeconds"/>).
        /// </summary>
        static int ApplyScriptTest(string[] a)
        {
            int pid, seconds = Updater.StartGraceSeconds, watch = Updater.ProbationSeconds;
            if (!int.TryParse(a[7], out pid)) return 2;
            if (a.Length >= 10 && !int.TryParse(a[9], out seconds)) return 2;
            if (a.Length >= 12 && !int.TryParse(a[11], out watch)) return 2;
            string check = a.Length >= 11 && a[10].Length > 0 ? a[10] : null;
            string text = Updater.ApplyScript(a[2], a[3], a[4], a[5], a[6], pid, a.Length >= 9 && a[8].Length > 0 ? a[8] : null, seconds, check, watch);
            File.WriteAllText(a[1], text, new UTF8Encoding(true));
            return 0;
        }

        /// <summary>--update-result &lt;update.log&gt; &lt;out&gt;: what the next start would report about the last update.</summary>
        static int UpdateResultTest(string log, string output)
        {
            Updater.UpdateResult r = Updater.ParseResult(File.ReadAllLines(log), false);
            string text = r == null ? "none" :
                "ok=" + r.Ok + " rolledBack=" + r.RolledBack + " to=" + r.RolledBackTo + " from=" + r.From + " target=" + r.To +
                " detail=" + r.Detail + " named=" + (r.Title.Contains(r.RolledBackTo) && r.Text.Contains(r.RolledBackTo));
            File.WriteAllText(output, text, new UTF8Encoding(false));
            return r == null ? 1 : 0;
        }
    }
}
