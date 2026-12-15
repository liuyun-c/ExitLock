using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ExitLock
{
    /// <summary>
    /// An install of 0.15.0 or earlier that guards Clash Verge's core (no core-host.txt) or another
    /// client's (kind=client), moved to the built-in core, which is the only one from 0.16.0 on
    /// (改用内置内核 on the overview). Clash Verge's profile is ExitLock's own (the wizard wrote it), so its
    /// nodes go to the built-in core as they are: its config is composed from it (on Clash Verge's proxy
    /// port, so programs set to use that port keep working) and scripts\setup_builtin.ps1 -Move installs the
    /// core and turns protection on again, in one administrator run. The filters let the new core out as
    /// soon as it is recorded, so the network never goes direct meanwhile. Another client's nodes are in
    /// that client, so there the setup wizard takes them again. Nothing here changes Clash Verge's files.
    /// </summary>
    static class LegacyCore
    {
        /// <summary>Set up, with core-host.txt not naming the built-in core: an older version's core to move from.</summary>
        public static bool Needed(LocalState l)
        {
            return l != null && l.Deployed && !CoreHost.Current.Installed && CoreHost.Override == null;
        }

        /// <summary>What core-host.txt names: "client" for another client's core, else "verge" (no file: Clash Verge).</summary>
        public static string Kind()
        {
            try
            {
                if (!File.Exists(CoreHost.FilePath)) return "verge";
                foreach (string raw in File.ReadAllLines(CoreHost.FilePath, Encoding.UTF8))
                {
                    Match m = Regex.Match(raw ?? "", @"^\s*kind\s*=\s*(\S+)\s*$");
                    if (m.Success) return m.Groups[1].Value == "client" ? "client" : "verge";
                }
            }
            catch { }
            return "verge";
        }

        /// <summary>Clash Verge Rev's data folder (this user's).</summary>
        public static string VergeDataDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "io.github.clash-verge-rev.clash-verge-rev");
            }
        }

        /// <summary>The local profile Clash Verge uses (profiles.yaml "current"), or null with a reason.</summary>
        public static string VergeProfilePath(out string error)
        {
            error = null;
            string py = Path.Combine(VergeDataDir, "profiles.yaml");
            if (!File.Exists(py)) { error = L.T("未找到 Clash Verge 的配置列表（profiles.yaml）。", "Clash Verge's profile list (profiles.yaml) was not found."); return null; }
            string current = null, uid = null, file = null, type = null, foundFile = null, foundType = null;
            bool found = false;
            foreach (string raw in File.ReadAllLines(py, Encoding.UTF8).Concat(new[] { "- uid: " }))
            {
                Match m;
                if ((m = Regex.Match(raw, @"^current:\s*(.*)$")).Success) { current = ProfileEditor.Scalar(m.Groups[1].Value); continue; }
                if ((m = Regex.Match(raw, @"^\s*-\s*uid:\s*(.*)$")).Success)
                {
                    if (!found && uid != null && uid == current) { found = true; foundFile = file; foundType = type; }
                    uid = ProfileEditor.Scalar(m.Groups[1].Value); file = null; type = null;
                    continue;
                }
                if ((m = Regex.Match(raw, @"^\s+file:\s*(.*)$")).Success) file = ProfileEditor.Scalar(m.Groups[1].Value);
                else if ((m = Regex.Match(raw, @"^\s+type:\s*(.*)$")).Success) type = ProfileEditor.Scalar(m.Groups[1].Value);
            }
            if (string.IsNullOrEmpty(current) || !found || string.IsNullOrEmpty(foundFile))
            {
                error = L.T("Clash Verge 中没有选中的配置。", "No profile is selected in Clash Verge.");
                return null;
            }
            if (foundType != "local")
            {
                error = L.T("Clash Verge 当前使用的是订阅配置，不是 ExitLock 写入的配置。", "Clash Verge uses a subscription profile, not the one ExitLock wrote.");
                return null;
            }
            string path = Path.Combine(VergeDataDir, "profiles", foundFile);
            if (!File.Exists(path)) { error = L.T("配置文件不存在：", "The profile file is gone: ") + foundFile; return null; }
            return path;
        }

        /// <summary>Clash Verge's proxy port: verge_mixed_port in its settings, else the config it runs, else 7897.</summary>
        public static int VergePort()
        {
            string[,] where = { { Path.Combine(VergeDataDir, "verge.yaml"), "verge_mixed_port" }, { Path.Combine(VergeDataDir, "clash-verge.yaml"), "mixed-port" } };
            for (int i = 0; i < where.GetLength(0); i++)
            {
                try
                {
                    Match m = Regex.Match(File.ReadAllText(where[i, 0], Encoding.UTF8), "(?m)^" + where[i, 1] + @":\s*(\d+)\s*$");
                    int port;
                    if (m.Success && int.TryParse(m.Groups[1].Value, out port) && port > 0 && port < 65536) return port;
                }
                catch { }
            }
            return 7897;
        }

        /// <summary>
        /// The move's two files in ExitLock's data folder: Clash Verge's profile as it is, and the built-in
        /// core's config composed from it. False with a reason when there is no profile of ExitLock's to move
        /// (another client's core, a subscription profile in Clash Verge, ...): the setup wizard then.
        /// </summary>
        public static bool Prepare(out string profileFile, out string configFile, out string error)
        {
            profileFile = configFile = null;
            if (Kind() == "client")
            {
                error = L.T("此前使用的是其他客户端的内核，节点保存在该客户端中。", "The core used so far was another client's, and the nodes are in that client.");
                return false;
            }
            string path = VergeProfilePath(out error);
            if (path == null) return false;
            string text;
            try { text = File.ReadAllText(path, Encoding.UTF8).TrimStart('﻿'); }
            catch (Exception e) { error = e.Message; return false; }
            if (!ProfileBuilder.IsGenerated(text))
            {
                error = L.T("Clash Verge 当前使用的配置不是 ExitLock 写入的。", "The profile Clash Verge uses is not the one ExitLock wrote.");
                return false;
            }
            try
            {
                profileFile = Path.Combine(Paths.DataDir, "guard-move-profile.yaml");
                configFile = Path.Combine(Paths.DataDir, "guard-move-core.yaml");
                File.WriteAllText(profileFile, text, new UTF8Encoding(false));
                File.WriteAllText(configFile, CoreHost.ComposeBuiltin(text, CoreHost.NewSecret(), VergePort()), new UTF8Encoding(false));
                return true;
            }
            catch (Exception e)
            {
                Clean();
                error = L.T("无法写入内置内核的配置：", "Could not write the built-in core's config: ") + e.Message;
                return false;
            }
        }

        /// <summary>The move's files, once it ran (or could not start).</summary>
        public static void Clean()
        {
            foreach (string n in new[] { "guard-move-profile.yaml", "guard-move-core.yaml" })
            {
                try { File.Delete(Path.Combine(Paths.DataDir, n)); } catch { }
            }
        }
    }
}
