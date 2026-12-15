using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>
        /// Part of --logic-selftest: a provider's subscription-userinfo header (traffic and end date), the
        /// reminders it gives (once a day each), and its place in subscriptions.json (older files read too).
        /// </summary>
        static void SubscriptionChecks(Action<bool, string> check)
        {
            const long G = 1024L * 1024 * 1024;
            SubscriptionUsage u = SubscriptionUsage.Parse("upload=123; download=456; total=789; expire=1735689600");
            check(u != null && u.Upload == 123 && u.Download == 456 && u.Total == 789 && u.Expire == 1735689600 && u.Used == 579, "userinfo standard");
            check(u != null && u.ExpiresUtc == new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "userinfo expire is Unix seconds");
            SubscriptionUsage any = SubscriptionUsage.Parse("total=107374182400;Download = 5 ;upload=1e3");
            check(any != null && any.Total == 100 * G && any.Download == 5 && any.Upload == 1000 && any.Expire == 0 && any.ExpiresUtc == null, "userinfo any order, missing expire");
            check(SubscriptionUsage.Parse(null) == null && SubscriptionUsage.Parse("") == null && SubscriptionUsage.Parse("hello; a=1") == null, "userinfo none");
            SubscriptionUsage bad = SubscriptionUsage.Parse("upload=abc; download=-5; total=10; expire=0");
            check(bad != null && bad.Upload == 0 && bad.Download == 0 && bad.Total == 10 && bad.ExpiresUtc == null, "userinfo bad values ignored, expire 0 is none");
            SubscriptionUsage ms = SubscriptionUsage.Parse("expire=1735689600000");
            check(ms != null && ms.Expire == 1735689600, "userinfo expire in milliseconds");
            check(SubscriptionUsage.Gb(100 * G) == "100 GB" && SubscriptionUsage.Gb(12 * G + G / 2) == "12.5 GB" && SubscriptionUsage.Gb(0) == "0 GB" &&
                  SubscriptionUsage.Gb(1536 * G) == "1.5 TB" && SubscriptionUsage.Gb(G / 4) == "0.25 GB", "userinfo in GB");

            // reminders: the plan ends within 3 days (or ended less than a week ago), or 90% of its traffic is used
            DateTime now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            Func<double, long> inDays = d => (long)(now.AddDays(d) - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            check(new SubscriptionUsage { Expire = inDays(2) }.EndsSoon(now) && !new SubscriptionUsage { Expire = inDays(2) }.Ended(now), "ends in 2 days");
            check(!new SubscriptionUsage { Expire = inDays(4) }.EndsSoon(now) && !new SubscriptionUsage().EndsSoon(now), "ends in 4 days, or never");
            check(new SubscriptionUsage { Expire = inDays(-1) }.EndsSoon(now) && new SubscriptionUsage { Expire = inDays(-1) }.Ended(now) &&
                  !new SubscriptionUsage { Expire = inDays(-8) }.EndsSoon(now), "ended a day ago, or long ago");
            check(new SubscriptionUsage { Download = 90 * G, Total = 100 * G }.TrafficLow && !new SubscriptionUsage { Download = 89 * G, Total = 100 * G }.TrafficLow &&
                  !new SubscriptionUsage { Download = 500 * G }.TrafficLow, "traffic 90%, 89%, no limit");
            var sub = new SubscriptionEntry { Url = "https://sub.example.com/api?token=x", Usage = new SubscriptionUsage { Upload = 10 * G, Download = 85 * G, Total = 100 * G, Expire = inDays(1) } };
            sub.Nodes.Add(new KeyValuePair<string, string>("HK 01", "HK 01"));
            sub.UsageAt = now.AddDays(-4).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            check(SubscriptionSync.DueReminders(sub, now).Count == 0, "no reminder from a reading 4 days old");
            sub.UsageAt = now.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            List<string> first = SubscriptionSync.DueReminders(sub, now);
            List<string> again = SubscriptionSync.DueReminders(sub, now.AddMinutes(1));
            List<string> nextDay = SubscriptionSync.DueReminders(sub, now.AddDays(1));
            check(first.SequenceEqual(new[] { "end", "traffic" }) && again.Count == 0 && nextDay.SequenceEqual(new[] { "end", "traffic" }), "reminders once a day " + string.Join(",", first) + "/" + again.Count + "/" + nextDay.Count);
            check(SubscriptionSync.DueReminders(new SubscriptionEntry { Url = sub.Url }, now).Count == 0 &&
                  SubscriptionSync.DueReminders(new SubscriptionEntry { Url = sub.Url, UsageAt = sub.UsageAt, Usage = new SubscriptionUsage { Download = G, Total = 100 * G, Expire = inDays(30) } }, now).Count == 0, "no reminder");
            KeyValuePair<string, string> said = SubscriptionSync.Reminder(sub, "traffic", now);
            check(said.Key.Length > 0 && said.Value.Contains("sub.example.com") && said.Value.Contains("95 GB / 100 GB") && said.Value.Contains("95%") && !said.Value.Contains("token"), "traffic reminder text " + said.Value);
            check(SubscriptionSync.Reminder(sub, "end", now).Value.Contains("sub.example.com"), "end reminder text");

            // subscriptions.json: kept with the entry, read back; a file written before has none
            sub.UsageAt = "2026-06-01 12:00";
            List<SubscriptionEntry> back = SubscriptionSync.FromJson(SubscriptionSync.ToJson(new List<SubscriptionEntry> { sub }));
            check(back.Count == 1 && back[0].Usage != null && back[0].Usage.Upload == 10 * G && back[0].Usage.Download == 85 * G && back[0].Usage.Total == 100 * G &&
                  back[0].Usage.Expire == sub.Usage.Expire && back[0].UsageAt == sub.UsageAt && back[0].ToldEnd == sub.ToldEnd && back[0].ToldTraffic == sub.ToldTraffic &&
                  back[0].Nodes.Count == 1, "userinfo json round trip");
            List<SubscriptionEntry> old = SubscriptionSync.FromJson("[{\"url\":\"https://sub.example.com/a\",\"checked\":\"2026-01-01 10:00\",\"nodes\":[{\"name\":\"A\",\"source\":\"A\"}]}]");
            check(old.Count == 1 && old[0].Usage == null && old[0].ToldEnd == "" && old[0].Nodes.Count == 1 && !SubscriptionSync.ToJson(old).Contains("usage"), "userinfo json older file");
            // merged: the newer of the two kept, an entry without one keeps what it had
            var into = new List<SubscriptionEntry> { back[0] };
            SubscriptionSync.Merge(into, new[] { new SubscriptionEntry { Url = sub.Url, Nodes = back[0].Nodes } });
            check(into[0].Usage != null && into[0].Usage.Total == 100 * G, "userinfo kept by a merge without one");
            SubscriptionSync.Merge(into, new[] { new SubscriptionEntry { Url = sub.Url, Nodes = back[0].Nodes, Usage = new SubscriptionUsage { Total = 200 * G }, UsageAt = "2026-06-02 08:00" } });
            check(into[0].Usage.Total == 200 * G && into[0].UsageAt == "2026-06-02 08:00", "userinfo newer merged");
            SubscriptionSync.Merge(into, new[] { new SubscriptionEntry { Url = sub.Url, Nodes = back[0].Nodes, Usage = new SubscriptionUsage { Total = 300 * G }, UsageAt = "2026-05-01 08:00" } });
            check(into[0].Usage.Total == 200 * G, "userinfo older not merged");
        }
    }
}
