using System;
using System.IO;
using System.Text;
using System.Threading;

namespace ExitLock
{
    /// <summary>
    /// A file written whole or not at all: to &lt;file&gt;.new first, then swapped in with File.Replace (which
    /// keeps the file's attributes and permissions), as the built-in core's config and the traffic counts
    /// always were. A crash, a full disk or a power cut mid-write leaves the old file, not half a new one.
    /// Where the swap is refused twice (a program holds the file open without letting it be replaced), the
    /// file is written in place as before. The new file is flushed to the disk before the swap, so a power
    /// cut just after it cannot leave an empty or zeroed file in the old one's place.
    /// </summary>
    static class AtomicFile
    {
        public static void WriteAllBytes(string path, byte[] bytes)
        {
            string tmp = path + ".new";
            WriteFlushed(tmp, bytes);
            Swap(tmp, path);
        }

        public static void WriteAllText(string path, string text, Encoding encoding)
        {
            string tmp = path + ".new";
            byte[] pre = encoding.GetPreamble(), body = encoding.GetBytes(text ?? "");
            var bytes = new byte[pre.Length + body.Length];
            Buffer.BlockCopy(pre, 0, bytes, 0, pre.Length);
            Buffer.BlockCopy(body, 0, bytes, pre.Length, body.Length);
            WriteFlushed(tmp, bytes);
            Swap(tmp, path);
        }

        /// <summary>As File.Copy(<paramref name="from"/>, <paramref name="to"/>, true).</summary>
        public static void Copy(string from, string to)
        {
            string tmp = to + ".new";
            File.Copy(from, tmp, true);
            try { using (var fs = new FileStream(tmp, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) fs.Flush(true); } catch (IOException) { }
            Swap(tmp, to);
        }

        static void WriteFlushed(string tmp, byte[] bytes)
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
        }

        static void Swap(string tmp, string path)
        {
            try
            {
                if (!File.Exists(path)) { File.Move(tmp, path); return; }
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        File.Replace(tmp, path, null);
                        return;
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        if (attempt == 0) { Thread.Sleep(250); continue; }
                        App.Log("write " + Path.GetFileName(path) + ": not swapped in (" + e.Message + "), written in place");
                    }
                }
                File.Copy(tmp, path, true);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }
    }
}
