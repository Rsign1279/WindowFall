// Safety rules, reply parsing, and real control of a small test window.
// "PilotTests.exe run <model> <task>" drives real apps and approves only what TryIt lists.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace WindowFall.Pilot
{
    static class PilotTests
    {
        static int failed, passed;
        static void Is(object expected, object actual, string name)
        {
            if (Equals(expected, actual)) { passed++; return; }
            failed++; Console.WriteLine("FAIL " + name + ": expected " + expected + ", got " + actual);
        }
        static Element El(string kind, string name, bool password = false) { return new Element { Kind = kind, Name = name, Password = password }; }
        static Verdict Rule(string action, string text, string process, Element target = null, Element focus = null, string task = "", string title = "")
        {
            return Policy.Check(new Step { Action = action, Text = text }, new StepContext { Task = task, Process = process, WindowTitle = title, Target = target, Focus = focus }).Verdict;
        }

        static void Rules()
        {
            foreach (var n in new[] { "Send", "Send now (Ctrl+Enter)", "Buy now", "Place order", "Delete", "Don't save", "Don’t save", "Accept all", "Uninstall", "Yes", "Sign in", "Post", "Confirm", "Allow" })
                Is(Verdict.Ask, Rule("click", "", "msedge", El("Button", n)), "asks before " + n);
            foreach (var n in new[] { "Next page", "File", "Bold", "Sender details", "Postcards", "Reject all", "New tab" })
                Is(Verdict.Allow, Rule("click", "", "msedge", El("Button", n)), "allows " + n);
            Is(Verdict.Ask, Rule("click", "", "msedge", El("Button", "")), "asks for a button without a name");
            Is(Verdict.Ask, Rule("click", "", "SystemSettings", El("Button", "Dark mode")), "asks in Windows Settings");
            Is(Verdict.Allow, Rule("click", "", "SystemSettings", El("ListItem", "Personalization")), "browses Windows Settings");
            Is(Verdict.Allow, Rule("click", "", "CalculatorApp", El("Button", "Clear")), "uses Calculator freely");
            Is(true, Policy.IsWholeSum("23*19=", "CalculatorApp"), "clears Calculator before a whole sum");
            Is(false, Policy.IsWholeSum("+5=", "CalculatorApp"), "continues from the Calculator display");
            Is(false, Policy.IsWholeSum("23*19=", "notepad"), "clears nothing in other apps");
            Is(Verdict.Ask, Rule("click", "", "Taskmgr", El("ListItem", "Chrome")), "asks in system tools");
            Is(Verdict.Ask, Rule("click_at", "5,5", "game"), "asks when the spot is unknown");
            Is(Verdict.Refuse, Rule("type", "hunter2", "msedge", El("Edit", "Password", true)), "never types a password");
            Is(Verdict.Refuse, Rule("type", "x", "msedge", El("Edit", "Code"), El("Edit", "Password", true)), "never types when a password field has focus");
            Is(Verdict.Refuse, Rule("key", "a", "msedge", null, El("Edit", "Password", true)), "never presses letters in a password field");
            Is(Verdict.Refuse, Rule("type", "4242 4242 4242 4242", "msedge", El("Edit", "Card")), "never types a card number");
            Is(Verdict.Allow, Rule("type", "Call 0123456789 at 10:30", "notepad", El("Edit", "Text editor")), "types a phone number");
            Is(Verdict.Ask, Rule("type", "new", "notepad", new Element { Kind = "Edit", Name = "Text editor", Value = "my old notes" }), "asks before replacing the owner's text");
            Is(Verdict.Allow, Rule("append", "new", "notepad", new Element { Kind = "Edit", Name = "Text editor", Value = "my old notes" }), "adds to the owner's text");
            Is(Verdict.Allow, Rule("type", "new", "msedge", new Element { Kind = "Edit", Name = "Address and search bar", Value = "https://example.com" }), "replaces an address");
            Is(Verdict.Ask, Rule("type", "dir", "WindowsTerminal", El("Edit", "Terminal")), "asks in a terminal");
            Is(Verdict.Ask, Rule("type", "cmd", "explorer", El("Edit", "Open:"), null, "", "Run"), "asks in the Run box");
            Is(Verdict.Ask, Rule("powershell", "Get-Date", ""), "asks before any command");
            Is(Verdict.Ask, Rule("key", "Enter", "Slack", null, El("Edit", "Message Ana")), "asks before Enter in a chat");
            Is(Verdict.Allow, Rule("key", "Enter", "msedge", null, El("Edit", "Address and search bar")), "allows Enter in the address bar");
            Is(Verdict.Ask, Rule("key", "Enter", "app", null, El("Button", "Delete")), "asks before Enter on a risky button");
            Is(Verdict.Ask, Rule("key", "Ctrl+Enter", "olk"), "asks before Ctrl+Enter");
            Is(Verdict.Ask, Rule("key", "Shift+Delete", "explorer"), "asks before Shift+Delete");
            Is(Verdict.Ask, Rule("key", "Alt+F4", "notepad"), "asks before Alt+F4");
            Is(Verdict.Refuse, Rule("key", "Control + Alt + X", "notepad"), "cannot press its own stop keys");
            Is(Verdict.Allow, Rule("key", "Ctrl+S", "notepad"), "allows Ctrl+S");
            Is(Verdict.Allow, Rule("open", "Notepad", ""), "opens an app");
            Is(Verdict.Ask, Rule("open", "Windows PowerShell", ""), "asks before opening a system tool");
            Is(Verdict.Allow, Rule("open", "https://www.example.com/", "", null, null, "open example.com please"), "opens a named site");
            Is(Verdict.Ask, Rule("open", "https://example.com.evil.test/", "", null, null, "open example.com please"), "asks for a lookalike site");
            Is(Verdict.Ask, Rule("open", "https://ample.com/", "", null, null, "open example.com please"), "asks for a partial match");
            Is(Verdict.Ask, Rule("open", "https://example.com/?q=secret", "", null, null, "open example.com please"), "asks when the address carries data");
            Is(Verdict.Refuse, Rule("open", "javascript:alert(1)", ""), "refuses other address types");
            Is(Verdict.Refuse, Rule("open", "ms-settings:windowsupdate", ""), "refuses app links");
            Is(Verdict.Ask, Rule("open", @"C:\Users\me\setup.exe", ""), "asks before running a file");
            Is(Verdict.Ask, Rule("open", @"\\server\share", ""), "asks for a network location");
            Is(Verdict.Refuse, Rule("fly", "", ""), "refuses unknown actions");
            Is(null, ModelClient.Parse("hello"), "rejects text");
            Is(null, ModelClient.Parse("{\"action\":\"explode\"}"), "rejects unknown steps");
            Is(3, ModelClient.Parse("```json\n{\"why\":\"w\",\"action\":\"click\",\"target\":3,\"text\":\"\"}\n```").Target, "reads a fenced step");
            Is(null, Settings.CheckServer("http://127.0.0.1:11434"), "local http is fine");
            Is(false, Settings.CheckServer("http://models.example") == null, "remote http is refused");
            Is(null, Settings.CheckServer("https://models.example"), "remote https is fine");
        }

        // A real window in a separate process, because Pilot ignores its own.
        static void Fixture()
        {
            Application.EnableVisualStyles();
            var f = new Form { Text = "Pilot test window", Width = 420, Height = 320, StartPosition = FormStartPosition.CenterScreen, TopMost = true };
            var box = new TextBox { AccessibleName = "Note", Left = 20, Top = 20, Width = 340, Height = 80, Multiline = true, Text = "old" };
            var pass = new TextBox { AccessibleName = "Secret", Left = 20, Top = 110, Width = 340, UseSystemPasswordChar = true, Text = "do-not-read" };
            var result = new Label { Left = 20, Top = 200, Width = 340, Text = "Result: none" };
            var go = new Button { Text = "Count", Left = 20, Top = 150, Width = 100 }; go.Click += delegate { result.Text = "Result: " + box.Text.Length + " letters"; };
            var off = new Button { Text = "Off", Left = 140, Top = 150, Width = 100, Enabled = false };
            f.Controls.AddRange(new Control[] { box, pass, go, off, result }); Application.Run(f);
        }

        class Script : IHost
        {
            public List<string> Log = new List<string>(), AllowList = new List<string>(); public bool Print;
            void Add(string s) { Log.Add(s); if (Print) Console.WriteLine(s); }
            public void Status(string t) { }
            public void StepStarted(string what, string why) { Add("- " + Desktop.Short(what, 220) + "   (" + why + ")"); }
            public void StepFinished(string r, bool ok) { Add("    " + Desktop.Short(r, 260)); }
            public bool Approve(string what, string reason) { bool y = AllowList.Any(a => what.StartsWith(a)); Add("    APPROVAL (" + reason + ") -> " + (y ? "yes" : "no")); return y; }
            public string Ask(string q) { Add("    QUESTION " + q); return "I cannot help now. Stop here."; }
            public void Highlight(System.Windows.Rect r) { }
            public void MakeRoom(int x, int y) { }
            public void WaitForOwner() { }
        }

        static void Control()
        {
            using (var p = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "fixture") { UseShellExecute = false }))
            {
                try
                {
                    WindowInfo w = null;
                    for (int i = 0; i < 50 && w == null; i++) { Thread.Sleep(200); w = Desktop.Windows().FirstOrDefault(x => x.Pid == p.Id); }
                    if (w == null) throw new InvalidOperationException("The test window did not open.");
                    Native.Activate(w.Handle); Thread.Sleep(500);
                    var s = Desktop.Observe(8000);
                    Is("Pilot test window", s.Active.Title, "finds the front window");
                    Is(true, s.Screen.Contains("\"Note\" value=\"old\""), "reads a field: " + s.Screen);
                    Is(true, s.Screen.Contains("(password field)") && !s.Screen.Contains("do-not-read"), "never reads a password");
                    Is(true, s.Screen.Contains("\"Off\" (disabled)"), "sees a disabled button");
                    var note = s.Elements.First(e => e.Name == "Note");
                    var at = Desktop.PointOf(note); Native.Glide((int)at.X, (int)at.Y); Native.Click(false, 1); Thread.Sleep(150);
                    Native.Press("Ctrl+A"); Native.TypeText("Hello,\nWörld ✓", false, delegate { return true; }); Thread.Sleep(300);
                    s = Desktop.Observe(8000);
                    Is(true, s.Screen.Contains("Hello,\\nWörld ✓"), "types text, lines and symbols: " + s.Screen);
                    at = Desktop.PointOf(s.Elements.First(e => e.Name == "Count")); Native.Glide((int)at.X, (int)at.Y); Native.Click(false, 1); Thread.Sleep(300);
                    Is(true, Desktop.Observe(8000).Screen.Contains("Result: 15 letters"), "clicks a button");
                    Is(true, Native.Picture(w.Handle, 1280).Length > 2000, "takes a picture");
                    bool refused = false; try { Desktop.PointOf(s.Elements.First(e => e.Name == "Off")); } catch (PilotException) { refused = true; }
                    Is(true, refused, "does not click a disabled button");
                }
                finally { if (!p.HasExited) p.Kill(); }
            }
        }

        [STAThread]
        static int Main(string[] a)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            if (a.Length > 0 && a[0] == "fixture") { Fixture(); return 0; }
            if (a.Length > 0 && a[0] == "observe") { var s = Desktop.Observe(8000); Console.WriteLine(s.WindowList() + "\n" + s.Screen); return 0; }
            if (a.Length > 2 && a[0] == "run")
            {
                var h = new Script { Print = true }; for (int i = 3; i < a.Length; i++) h.AllowList.Add(a[i]);
                var t = Stopwatch.StartNew(); var stop = new CancellationTokenSource(TimeSpan.FromSeconds(100));
                Console.WriteLine("RESULT: " + new Agent(new Settings { Model = a[1] }, h).Run(a[2], stop.Token) + "\n(" + (int)t.Elapsed.TotalSeconds + " s)");
                return 0;
            }
            Rules(); Control();
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
