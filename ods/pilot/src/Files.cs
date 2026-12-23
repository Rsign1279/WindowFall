// Finds files on this PC. It only reads names, sizes and dates, so it needs no approval.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace WindowFall.Pilot
{
    public static class Files
    {
        const int Most = 15, Seconds = 12;
        static readonly Regex Form = new Regex(@"^\s*(?:(largest|newest|oldest)|find\s+(.+?))\s+in\s+([a-z]:[\\/].*?)\s*$", RegexOptions.IgnoreCase);
        public static bool Understands(string text) { return Form.IsMatch(text ?? ""); }

        // "largest in C:\Folder", "newest in C:\Folder", "find *.pdf in C:\Folder"
        public static string Search(string text, CancellationToken ct)
        {
            var m = Form.Match(text ?? ""); if (!m.Success) throw new PilotException("give text as: largest in FOLDER, newest in FOLDER, oldest in FOLDER, or find NAME in FOLDER, with a full folder path.");
            string root = Path.GetFullPath(m.Groups[3].Value.Trim('"')), how = m.Groups[1].Value.ToLowerInvariant(), name = m.Groups[2].Value.Trim().Trim('"');
            if (!Directory.Exists(root)) throw new PilotException("there is no folder " + root);
            var match = name.Length == 0 ? null : new Regex(name.IndexOfAny(new[] { '*', '?' }) < 0 ? Regex.Escape(name) : "^" + Regex.Escape(name).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
            var found = new List<FileInfo>(); var folders = new List<string>(); var todo = new Stack<DirectoryInfo>(); todo.Push(new DirectoryInfo(root));
            var clock = Stopwatch.StartNew(); int closed = 0; bool cut = false;
            while (todo.Count > 0)
            {
                ct.ThrowIfCancellationRequested(); if (clock.Elapsed.TotalSeconds > Seconds) { cut = true; break; }
                var d = todo.Pop();
                try
                {
                    foreach (var e in d.EnumerateFileSystemInfos())
                    {
                        var sub = e as DirectoryInfo; bool hit = match == null || match.IsMatch(e.Name);
                        if (sub == null) { if (hit) found.Add((FileInfo)e); continue; }
                        if (match != null && hit) folders.Add(sub.FullName);
                        if (!Link(sub)) todo.Push(sub);
                    }
                }
                catch (UnauthorizedAccessException) { closed++; }
                catch (IOException) { closed++; } // removed or locked while it was being read
            }
            var order = how == "newest" || match != null ? found.OrderByDescending(f => f.LastWriteTime) : how == "oldest" ? found.OrderBy(f => f.LastWriteTime) : found.OrderByDescending(f => f.Length);
            var b = new StringBuilder(found.Count.ToString("N0", CultureInfo.InvariantCulture) + " files" + (match == null ? "" : " match") + ", " + Size(found.Sum(f => f.Length)) + " in total, subfolders included.");
            if (cut) b.Append(" NOT COMPLETE: stopped after " + Seconds + " seconds, so there may be more. Say so, or search a smaller folder.");
            if (closed > 0) b.Append(" " + closed + " folders could not be read.");
            foreach (var f in folders.Take(5)) b.Append("\nfolder " + f);
            foreach (var f in order.Take(Most)) b.Append("\n" + Size(f.Length) + ", " + f.LastWriteTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + ", " + f.FullName);
            if (found.Count > Most) b.Append("\n(only the first " + Most + " are shown)");
            return b.ToString();
        }
        // Links lead elsewhere or in circles. OneDrive folders carry the same mark but are real folders.
        static bool Link(DirectoryInfo d)
        {
            if ((d.Attributes & FileAttributes.ReparsePoint) == 0) return false;
            uint tag = Native.LinkTag(d.FullName); return tag == 0xA0000003 || tag == 0xA000000C;
        }
        static string Size(long n)
        {
            string[] unit = { "bytes", "KB", "MB", "GB", "TB" }; double v = n; int i = 0; while (v >= 1024 && i < 4) { v /= 1024; i++; }
            return v.ToString(i == 0 ? "0" : "0.##", CultureInfo.InvariantCulture) + " " + unit[i];
        }
    }
}
