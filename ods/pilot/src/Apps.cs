// The apps on this PC, found by the name the owner says or speech recognition writes: "Hermes Agent" is Hermes, "Grokbot" is Grok Bot.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WindowFall.Pilot
{
    public class InstalledApp { public string Name = "", Id = ""; }

    public static class Apps
    {
        // Words people add to a name or leave out of it.
        static readonly HashSet<string> Extra = new HashSet<string> { "app", "apps", "application", "program", "software", "desktop", "client", "agent", "bot", "ai", "assistant", "the", "my", "for", "windows" };
        static readonly HashSet<string> Browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "arc", "iexplore", "zen" };
        static readonly Dictionary<string, string> Usual = new Dictionary<string, string> { { "explorer", "file explorer" }, { "windows explorer", "file explorer" }, { "edge", "microsoft edge" }, { "chrome", "google chrome" } };
        static readonly object gate = new object(); static List<InstalledApp> list; static DateTime read;

        static List<InstalledApp> All(bool again)
        {
            lock (gate)
            {
                if (list != null && !(again && (DateTime.Now - read).TotalSeconds > 20)) return list;
                var found = new List<InstalledApp>(); dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items()) found.Add(new InstalledApp { Name = (string)item.Name, Id = (string)item.Path });
                read = DateTime.Now; return list = found;
            }
        }
        public static List<string> Names() { return All(false).Select(a => a.Name).Where(Real).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList(); }
        public static InstalledApp Find(string said)
        {
            for (int i = 0; i < 2; i++) // the second time with a fresh list, for an app that was just installed
            {
                var all = All(i == 1); string name = Match(said, all.Select(a => a.Name)); if (name != null) return all.First(a => a.Name == name);
            }
            return null;
        }

        static bool Real(string name) { return !Regex.IsMatch(name, @"\buninstall|\b(readme|release notes|documentation|website|manual)\b", RegexOptions.IgnoreCase); }
        public static string Flat(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), @"[^\p{L}\p{Nd}+#]", ""); }
        static string Core(string s) { return string.Concat(Regex.Split(s.ToLowerInvariant(), @"[^\p{L}\p{Nd}+#]+").Where(w => !Extra.Contains(w))); }
        static bool HasWords(string text, string words) { return words.Length > 0 && Regex.IsMatch(text, @"(?<![\p{L}\p{Nd}])" + Regex.Escape(words) + @"(?![\p{L}\p{Nd}])", RegexOptions.IgnoreCase); }

        // From sure to likely. Null when nothing fits, or when two apps fit a misspelling equally well.
        public static string Match(string said, IEnumerable<string> installed)
        {
            string q = said.Trim().ToLowerInvariant(), usual; if (q.EndsWith(".exe")) q = q.Substring(0, q.Length - 4); if (Usual.TryGetValue(q, out usual)) q = usual;
            string flat = Flat(q), core = Core(q); if (flat.Length == 0) return null; var names = installed.ToList(); var real = names.Where(Real).ToList();
            Func<IEnumerable<string>, string> shortest = hits => hits.OrderBy(n => n.Length).FirstOrDefault();
            return shortest(names.Where(n => Flat(n) == flat))
                ?? shortest(real.Where(n => core.Length > 1 && Core(n) == core))
                ?? shortest(real.Where(n => flat.Length > 1 && Flat(n).StartsWith(flat)))
                ?? shortest(real.Where(n => HasWords(n, q)))
                ?? shortest(real.Where(n => core.Length > 2 && core != flat && Flat(n).StartsWith(core)))
                ?? Near(core, flat, real);
        }
        // Short names are left to Claude: "world" is not Word.
        static int Apart(string a, string b) { int far = Math.Max(a.Length, b.Length) < 6 || a.Length == 0 || b.Length == 0 ? 9 : Ears.Far(a, b); return far <= (Math.Min(a.Length, b.Length) >= 8 ? 2 : 1) ? far : 9; }
        static string Near(string core, string flat, List<string> names)
        {
            var near = names.Select(n => new { n, far = Math.Min(Apart(Core(n), core), Apart(Flat(n), flat)) }).Where(x => x.far < 9).OrderBy(x => x.far).ToList();
            return near.Count == 0 || (near.Count > 1 && near[1].far == near[0].far && Flat(near[1].n) != Flat(near[0].n)) ? null : near[0].n;
        }

        // An open window that belongs to this app. A browser tab that only mentions the name is not the app.
        // Speech recognition can split a name into other words: "what sap" is WhatsApp.
        public static string Heard(string task, IEnumerable<string> installed)
        {
            var words = Regex.Matches(task ?? "", @"[\p{L}\p{Nd}+#]+").Cast<Match>().Select(m => m.Value).ToList(); var notes = new List<string>();
            foreach (string name in installed)
            {
                string flat = Flat(name); if (flat.Length < 6) continue;
                for (int i = 0; i < words.Count; i++) for (int n = 2; n <= 4 && i + n <= words.Count; n++)
                {
                    string said = string.Join(" ", words.Skip(i).Take(n)); string s = Flat(said); if (said.Equals(name, StringComparison.OrdinalIgnoreCase) || s != flat && (flat.Length < 7 || s[0] != flat[0] || Ears.Far(s, flat) > 1)) continue; notes.Add("\"" + said + "\" may be the app " + name + ".");
                }
            }
            return notes.Count == 0 ? "" : "(Heard: " + string.Join(" ", notes.Take(3)) + ")";
        }
        public static int WindowOf(string said, string app, List<WindowInfo> windows)
        {
            string flat = Flat(said), name = app == null ? flat : Flat(app), core = app == null ? "" : Core(app);
            int i = windows.FindIndex(w => { string p = Flat(w.Process); return p == flat || p == name || (core.Length > 2 && p == core); });
            if (i < 0 && app != null) i = windows.FindIndex(w => Regex.IsMatch(w.Title.Replace("\u200B", "").TrimEnd(), @"(?<![\p{L}\p{Nd}])" + Regex.Escape(app) + "$", RegexOptions.IgnoreCase));
            return i >= 0 ? i : windows.FindIndex(w => !Browsers.Contains(w.Process) && HasWords(w.Title, said.Trim()));
        }
        // The last resort: a window or tab whose title has the words.
        public static int Mentions(string said, List<WindowInfo> windows) { return windows.FindIndex(w => HasWords(w.Title, said.Trim())); }

        // Starts the app and brings its window to the front. False when no window has shown up yet.
        public static bool Start(InstalledApp app)
        {
            var before = Desktop.Windows(); IntPtr front = Native.GetForegroundWindow(); bool running = WindowOf(app.Name, app.Name, before) >= 0;
            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + app.Id) { UseShellExecute = true })) { }
            for (int i = 0; i < 160; i++) // about 12 seconds: some apps are slow the first time
            {
                System.Threading.Thread.Sleep(60); var windows = Desktop.Windows(); int at = WindowOf(app.Name, app.Name, windows); if (at < 0) continue;
                // An app that already runs may open another window or only show the one it has. It gets a moment to decide.
                bool reacted = !running || Native.GetForegroundWindow() != front || windows.Any(w => before.All(o => o.Handle != w.Handle)); if (!reacted && i < 9) continue;
                if (Native.Pid(Native.GetForegroundWindow()) != windows[at].Pid) Native.Activate(windows[at].Handle);
                System.Threading.Thread.Sleep(80); return true;
            }
            return false;
        }
    }
}
