using System;
using System.Diagnostics;
using System.Threading;

namespace ExitLock
{
    /// <summary>
    /// One profile writer at a time. 管理节点 → 保存并生效, 一键补齐's profile step and 订阅更新 applying a
    /// changed subscription on its own each check the profile with the core, write it, load it and wait up
    /// to 90 s for overseas access, putting the old one back when it does not come. Two at once would each
    /// see the other's profile as their own failure, and one's rollback would silently undo the other's save.
    /// Each holds this for its whole run, rollback included; the others say so or try again later. Not bound
    /// to a thread (管理节点 takes it on the UI thread and gives it back when its background work ends), so a
    /// ticket says whose it is. A hold older than <see cref="StaleMinutes"/> (a window disposed mid-run) is
    /// taken over.
    /// </summary>
    static class ProfileApply
    {
        public const int StaleMinutes = 15;
        static readonly object Lock = new object();
        static int _ticket, _next;
        static string _who = "";
        static DateTime _since;

        /// <summary>Someone is writing or applying the profile now.</summary>
        public static bool Busy
        {
            get { lock (Lock) return _ticket != 0; }
        }

        /// <summary>
        /// Takes the gate for <paramref name="who"/> (for the log): a ticket for <see cref="Exit"/>, or 0 when
        /// another holds it.
        /// </summary>
        public static int TryEnter(string who)
        {
            lock (Lock)
            {
                if (_ticket != 0)
                {
                    if ((DateTime.Now - _since).TotalMinutes < StaleMinutes) return 0;
                    App.Log("profile apply: " + _who + " held it since " + _since.ToString("HH:mm:ss") + "; taken over by " + who);
                }
                if (++_next <= 0) _next = 1;
                _ticket = _next;
                _who = who ?? "";
                _since = DateTime.Now;
                return _ticket;
            }
        }

        /// <summary>Gives the gate back; a ticket that no longer holds it (taken over) changes nothing.</summary>
        public static void Exit(int ticket)
        {
            if (ticket == 0) return;
            lock (Lock)
            {
                if (_ticket == ticket) { _ticket = 0; _who = ""; }
            }
        }

        /// <summary>Waits up to <paramref name="ms"/> for the gate to be free; true when it is.</summary>
        public static bool WaitIdle(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (Busy && sw.ElapsedMilliseconds < ms) Thread.Sleep(100);
            return !Busy;
        }

        /// <summary>What to tell the user who wants to save, update or quit meanwhile.</summary>
        public static string BusyText
        {
            get
            {
                return L.T("订阅更新或另一项配置更改正在应用中（通常 1-2 分钟），请稍候约一分钟再试。",
                           "A subscription update or another profile change is being applied (usually 1-2 minutes). Try again in a minute.");
            }
        }
    }
}
