// Reads the active window through Windows UI Automation and finds apps.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace WindowFall.Pilot
{
    public class WindowInfo { public IntPtr Handle; public string Title, Process; public int Pid; public bool Minimized;
        // "on the left": how people talk about where a window is.
        public string Place()
        {
            Native.RECT r; Native.GetWindowRect(Handle, out r); var s = System.Windows.Forms.Screen.FromHandle(Handle); var a = s.WorkingArea; double w = r.Right - r.Left, h = r.Bottom - r.Top;
            double x = ((r.Left + r.Right) / 2.0 - a.Left) / a.Width, y = ((r.Top + r.Bottom) / 2.0 - a.Top) / a.Height; string side = x < 0.4 ? "left" : x > 0.6 ? "right" : "", level = y < 0.4 ? "top" : y > 0.6 ? "bottom" : "";
            string at = w * h > 0.85 * a.Width * a.Height ? "fills the screen" : (level + " " + side).Trim().Length > 0 ? "at the " + (level + " " + side).Trim() : "in the middle";
            return at + (System.Windows.Forms.Screen.AllScreens.Length > 1 ? " of screen " + (Array.IndexOf(System.Windows.Forms.Screen.AllScreens, s) + 1) : "");
        }
    }

    public class Element
    {
        public int Id; public AutomationElement Node; public IntPtr Window;
        public string Kind = "", Name = "", Value = ""; public bool Password, Enabled = true; public System.Windows.Rect Box;
        public string Label { get { return string.IsNullOrWhiteSpace(Name) ? "unnamed " + Kind.ToLowerInvariant() : Name; } }
    }

    public class Snapshot
    {
        public List<WindowInfo> Windows = new List<WindowInfo>();
        public WindowInfo Active; public List<Element> Elements = new List<Element>();
        public string Screen = ""; public bool Locked; // Locked: runs as administrator
        public Element Find(int id) { return Elements.FirstOrDefault(e => e.Id == id); }
        public string WindowList()
        {
            var s = new StringBuilder();
            for (int i = 0; i < Windows.Count; i++) s.AppendLine("w" + (i + 1) + " \"" + Desktop.Short(Windows[i].Title, 80) + "\" (" + Windows[i].Process + ")" + ", " + (Windows[i].Minimized ? "minimized" : Windows[i].Place()));
            return s.Length == 0 ? "(no open windows)" : s.ToString().TrimEnd();
        }
    }

    public static class Desktop
    {
        const int MaxElements = 130, MaxChars = 9000;
        static readonly HashSet<string> Ignored = new HashSet<string> { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };
        static readonly HashSet<ControlType> Actionable = new HashSet<ControlType> {
            ControlType.Button, ControlType.CheckBox, ControlType.ComboBox, ControlType.Edit, ControlType.Hyperlink, ControlType.ListItem, ControlType.MenuItem,
            ControlType.RadioButton, ControlType.Slider, ControlType.Spinner, ControlType.SplitButton, ControlType.TabItem, ControlType.TreeItem, ControlType.DataItem, ControlType.HeaderItem };

        public static string Short(string s, int n)
        {
            s = (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim().Replace("\n", "\\n").Replace("\"", "'");
            return s.Length <= n ? s : s.Substring(0, n) + "...";
        }
        static string ProcessName(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) return p.ProcessName; }
            catch (ArgumentException) { return "closed"; } // the process ended meanwhile
        }

        public static List<WindowInfo> Windows()
        {
            var list = new List<WindowInfo>();
            foreach (var h in Native.TopWindows())
            {
                if (!Native.IsWindowVisible(h) || Native.Cloaked(h)) continue;
                int pid = Native.Pid(h);
                if (pid == Native.OwnPid) continue; // Pilot never sees or controls itself
                string title = Native.Title(h);
                if (title.Length == 0 || title == "Pop-upHost" || Ignored.Contains(Native.Class(h)) || (Native.GetWindowLong(h, -20) & 0x80) != 0) continue; // Pop-upHost: a tooltip or menu of a newer Windows app
                Native.RECT r; Native.GetWindowRect(h, out r);
                bool min = Native.IsIconic(h);
                if (!min && (r.Right - r.Left < 40 || r.Bottom - r.Top < 40)) continue;
                list.Add(new WindowInfo { Handle = h, Title = title, Pid = pid, Process = ProcessName(Native.AppPid(h)), Minimized = min });
            }
            return list;
        }

        // The window the owner was using: the front one that is not Pilot.
        static WindowInfo FrontWindow(List<WindowInfo> all)
        {
            IntPtr f = Native.GetForegroundWindow();
            return all.FirstOrDefault(w => w.Handle == f && !w.Minimized) ?? all.FirstOrDefault(w => !w.Minimized);
        }

        public static WindowInfo Front() { return FrontWindow(Windows()); }

        public static Snapshot Observe(int timeoutMs)
        {
            var all = Windows(); var active = FrontWindow(all);
            if (active == null) return new Snapshot { Windows = all, Screen = "(the desktop; no window is open)" };
            if (Native.Elevated(active.Pid) && !Native.Elevated(Native.OwnPid))
                return new Snapshot { Windows = all, Active = active, Locked = true, Screen = "(This window runs as administrator, so Windows does not let Pilot read or control it. Switch to another window or ask the owner.)" };
            // Some apps answer slowly or never, so read on a side thread with a limit.
            Snapshot done = null; Exception error = null;
            var t = new Thread(delegate() { try { done = Read(all, active); } catch (Exception e) { error = e; } });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.MTA); t.Start();
            if (!t.Join(timeoutMs)) return new Snapshot { Windows = all, Active = active, Screen = "(this window did not answer in time; use look to see a picture)" };
            if (error is ElementNotAvailableException || error is COMException)
                return new Snapshot { Windows = all, Active = active, Screen = "(the window changed while it was being read; use wait)" };
            if (error != null) throw new InvalidOperationException("Reading the window failed", error);
            return done;
        }

        // The active window plus its open menus and drop-downs, which are separate windows in front of it.
        static List<IntPtr> Group(WindowInfo active)
        {
            var roots = new List<IntPtr>();
            foreach (var h in Native.TopWindows())
            {
                if (h == active.Handle) break;
                if (Native.IsWindowVisible(h) && !Native.Cloaked(h) && Native.Pid(h) == active.Pid
                    && (Native.Class(h) == "#32768" || Native.Title(h).Length == 0 || Native.Owner(h) == active.Handle)) roots.Add(h);
            }
            roots.Add(active.Handle);
            return roots;
        }

        static CacheRequest Cache()
        {
            var cr = new CacheRequest { AutomationElementMode = AutomationElementMode.Full, TreeScope = TreeScope.Element };
            foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsPasswordProperty,
                AutomationElement.IsEnabledProperty, AutomationElement.HasKeyboardFocusProperty, AutomationElement.IsKeyboardFocusableProperty, AutomationElement.HelpTextProperty,
                TogglePattern.ToggleStateProperty, SelectionItemPattern.IsSelectedProperty, ExpandCollapsePattern.ExpandCollapseStateProperty }) cr.Add(p);
            foreach (var p in new[] { TogglePattern.Pattern, SelectionItemPattern.Pattern, ExpandCollapsePattern.Pattern, ValuePattern.Pattern, TextPattern.Pattern, InvokePattern.Pattern }) cr.Add(p);
            return cr;
        }

        static Snapshot Read(List<WindowInfo> all, WindowInfo active)
        {
            var snap = new Snapshot { Windows = all, Active = active };
            var cr = Cache(); var text = new StringBuilder(); bool cut = false;
            var cond = new AndCondition(Automation.ControlViewCondition, new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
            foreach (var hwnd in Group(active))
            {
                AutomationElementCollection nodes;
                using (cr.Activate()) nodes = AutomationElement.FromHandle(hwnd).FindAll(TreeScope.Descendants, cond);
                foreach (AutomationElement n in nodes)
                {
                    if (snap.Elements.Count >= MaxElements || text.Length > MaxChars) { cut = true; break; }
                    string line = ReadElement(n, hwnd, snap);
                    if (line != null) text.AppendLine(line);
                }
            }
            if (cut) text.AppendLine("(more is not shown; scroll or use look)");
            snap.Screen = text.Length == 0 ? "(nothing readable here; use look to see a picture)" : text.ToString().TrimEnd();
            return snap;
        }

        static string ReadElement(AutomationElement n, IntPtr hwnd, Snapshot snap)
        {
            var c = n.Cached; var box = c.BoundingRectangle; object pat;
            if (box.IsEmpty || box.Width < 3 || box.Height < 3) return null;
            string name = Short(c.Name, 140); var type = c.ControlType;
            bool editable = type == ControlType.Document && c.IsKeyboardFocusable && (!n.TryGetCachedPattern(ValuePattern.Pattern, out pat) || !((ValuePattern)pat).Current.IsReadOnly);
            bool custom = (type == ControlType.Custom || type == ControlType.Group || type == ControlType.Image) && name.Length > 0 && n.TryGetCachedPattern(InvokePattern.Pattern, out pat);
            if (!Actionable.Contains(type) && !editable && !custom)
            {
                if (type != ControlType.Text || name.Length == 0 || snap.Elements.Any(e => e.Name.Contains(name) && e.Box.Contains(box))) return null;
                return "Text \"" + Short(c.Name, 300) + "\"";
            }
            var el = new Element { Id = snap.Elements.Count + 1, Node = n, Window = hwnd, Name = name, Box = box, Password = c.IsPassword, Enabled = c.IsEnabled,
                Kind = editable ? "Edit" : Kind(type) };
            var line = new StringBuilder("[" + el.Id + "] " + el.Kind + " \"" + name + "\"");
            if (name.Length == 0 && c.HelpText.Length > 0) line.Append(" hint=\"" + Short(c.HelpText, 60) + "\"");
            if (el.Password) line.Append(" (password field)");
            else if (el.Kind == "Edit" || el.Kind == "ComboBox") { el.Value = ReadValue(n); line.Append(" value=\"" + Short(el.Value, 500) + "\""); }
            if (n.TryGetCachedPattern(TogglePattern.Pattern, out pat)) line.Append(((TogglePattern)pat).Cached.ToggleState == ToggleState.On ? " (on)" : " (off)");
            if (n.TryGetCachedPattern(SelectionItemPattern.Pattern, out pat) && ((SelectionItemPattern)pat).Cached.IsSelected) line.Append(" (selected)");
            if (n.TryGetCachedPattern(ExpandCollapsePattern.Pattern, out pat) && ((ExpandCollapsePattern)pat).Cached.ExpandCollapseState == ExpandCollapseState.Expanded) line.Append(" (open)");
            if (!el.Enabled) line.Append(" (disabled)");
            if (c.HasKeyboardFocus) line.Append(" (focused)");
            snap.Elements.Add(el);
            return line.ToString();
        }

        static string Kind(ControlType t) { return t.ProgrammaticName.Replace("ControlType.", ""); }

        static string ReadValue(AutomationElement n, int most = 2000)
        {
            object p;
            if (n.TryGetCurrentPattern(TextPattern.Pattern, out p)) return (((TextPattern)p).DocumentRange.GetText(most) ?? "").Replace("\uFFFC", ""); // browsers put this in empty fields
            if (n.TryGetCurrentPattern(ValuePattern.Pattern, out p)) return ((ValuePattern)p).Current.Value ?? "";
            return "";
        }

        // The text in the field that has the keyboard, or null when it is not a readable text field.
        public static string FocusedText()
        {
            try
            {
                var n = AutomationElement.FocusedElement; if (n == null || n.Current.IsPassword) return null;
                var t = n.Current.ControlType; return t == ControlType.Edit || t == ControlType.Document ? ReadValue(n, -1) : null;
            }
            catch (ElementNotAvailableException) { return null; }
            catch (COMException) { return null; } // the app is busy or closing
        }
        public static Element Focused()
        {
            try { var n = AutomationElement.FocusedElement; return n == null ? null : Describe(n); }
            catch (ElementNotAvailableException) { return null; } // focus moved while it was being read
        }
        public static Element At(int x, int y) { return Describe(AutomationElement.FromPoint(new System.Windows.Point(x, y))); }
        static Element Describe(AutomationElement n)
        {
            var c = n.Current;
            return new Element { Node = n, Name = Short(c.Name, 140), Kind = Kind(c.ControlType), Password = c.IsPassword, Enabled = c.IsEnabled, Box = c.BoundingRectangle };
        }

        // Where to click now. The element may have moved or changed since it was read.
        public static System.Windows.Point PointOf(Element e)
        {
            object p;
            try
            {
                if (e.Node.Current.IsOffscreen && e.Node.TryGetCurrentPattern(ScrollItemPattern.Pattern, out p)) { ((ScrollItemPattern)p).ScrollIntoView(); Thread.Sleep(150); }
                if (Short(e.Node.Current.Name, 140) != e.Name) throw new PilotException("The screen changed, so nothing was clicked.");
                if (!e.Node.Current.IsEnabled) throw new PilotException("\"" + e.Label + "\" is disabled.");
                var b = e.Node.Current.BoundingRectangle;
                if (b.IsEmpty) throw new PilotException("\"" + e.Label + "\" is no longer visible.");
                return new System.Windows.Point(b.Left + b.Width / 2, b.Top + b.Height / 2);
            }
            catch (ElementNotAvailableException) { throw new PilotException("\"" + e.Label + "\" is no longer on screen."); }
        }

        static List<KeyValuePair<string, string>> apps;
        static List<KeyValuePair<string, string>> Apps()
        {
            if (apps != null) return apps;
            var found = new List<KeyValuePair<string, string>>();
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items()) found.Add(new KeyValuePair<string, string>((string)item.Name, (string)item.Path));
            return apps = found;
        }
        // Finds an installed app by name: exact, then starts with, then a whole word.
        public static KeyValuePair<string, string>? FindApp(string name)
        {
            string q = name.Trim().ToLowerInvariant();
            if (q.EndsWith(".exe")) q = q.Substring(0, q.Length - 4);
            if (q == "explorer" || q == "windows explorer") q = "file explorer";
            if (q == "edge") q = "microsoft edge";
            if (q == "chrome") q = "google chrome";
            if (q.Length == 0) return null;
            var hits = Apps().Where(a => a.Key.ToLowerInvariant() == q).ToList();
            if (hits.Count == 0) hits = Apps().Where(a => a.Key.ToLowerInvariant().StartsWith(q)).ToList();
            if (hits.Count == 0) hits = Apps().Where(a => (" " + a.Key.ToLowerInvariant() + " ").Contains(" " + q + " ")).ToList();
            if (hits.Count == 0) return null;
            return hits.OrderBy(a => a.Key.Length).First();
        }
        public static void Launch(string file, string args)
        {
            IntPtr before = Native.GetForegroundWindow(); int count = Windows().Count;
            using (Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true })) { }
            for (int i = 0; i < 40; i++) // up to 6 seconds for a new window
            {
                Thread.Sleep(150);
                IntPtr f = Native.GetForegroundWindow();
                if (Windows().Count > count || (f != before && Native.Pid(f) != Native.OwnPid && Native.Title(f).Length > 0)) { Thread.Sleep(600); return; }
            }
        }
    }
}
