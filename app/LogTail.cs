using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ExitLock
{
    /// <summary>
    /// A log that grows at its end (exit-quality.log, blocked.log): each read returns only the whole
    /// lines added since the last one, instead of the whole file again. When the file was rewritten
    /// (trimmed, replaced, shorter, another start) or is read for the first time, it is read from the
    /// top and <c>all</c> says so: the caller starts over. Not thread safe: callers hold their own lock.
    /// </summary>
    sealed class LogTail
    {
        const int HeadBytes = 64;
        readonly string _path;
        long _pos = -1;          // where the next read starts (after the last whole line); -1: never read
        byte[] _head = new byte[0];

        public LogTail(string path) { _path = path; }

        /// <summary>Starts over at the next read (after the caller dropped what it had).</summary>
        public void Reset() { _pos = -1; _head = new byte[0]; }

        /// <param name="all">true: the lines are the whole file (the caller drops what it had)</param>
        /// <returns>the new whole lines, without line ends; empty when none (or no file)</returns>
        public List<string> Read(out bool all)
        {
            var lines = new List<string>();
            all = false;
            if (!File.Exists(_path))
            {
                all = _pos != 0;
                _pos = 0;
                _head = new byte[0];
                return lines;
            }
            using (var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long len = fs.Length;
                var head = new byte[(int)Math.Min(HeadBytes, len)];
                int got = 0;
                while (got < head.Length)
                {
                    int n = fs.Read(head, got, head.Length - got);
                    if (n <= 0) break;
                    got += n;
                }
                if (got < head.Length) Array.Resize(ref head, got);
                // the same file grown at its end: its first bytes are as before (all of them once there were 64)
                bool grown = _pos >= 0 && len >= _pos && head.Length >= _head.Length && SamePrefix(head, _head);
                if (!grown) { all = true; _pos = 0; }
                if (head.Length > _head.Length) _head = head;
                if (len <= _pos) return lines;
                fs.Position = _pos;
                var buf = new byte[len - _pos];
                got = 0;
                while (got < buf.Length)
                {
                    int n = fs.Read(buf, got, buf.Length - got);
                    if (n <= 0) break;
                    got += n;
                }
                // a line still being written (no line end yet) is read next time
                if (got == 0) return lines;
                int end = Array.LastIndexOf(buf, (byte)'\n', got - 1);
                if (end < 0) return lines;
                int start = _pos == 0 && end >= 2 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF ? 3 : 0;
                string text = Encoding.UTF8.GetString(buf, start, end + 1 - start);
                _pos += end + 1;
                foreach (string l in text.Split('\n'))
                {
                    string line = l.EndsWith("\r", StringComparison.Ordinal) ? l.Substring(0, l.Length - 1) : l;
                    if (line.Length > 0) lines.Add(line);
                }
            }
            return lines;
        }

        static bool SamePrefix(byte[] now, byte[] before)
        {
            for (int i = 0; i < before.Length; i++) if (now[i] != before[i]) return false;
            return true;
        }
    }
}
