// Safety rules, reply parsing, and real control of a small test window.
// "PilotTests.exe run <model> <task>" drives real apps and approves only steps that start with the texts after <task>.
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
            foreach (var t in new[] { "Hey Pilot, open Notepad", "pilot open notepad", "OK, Pilot. Open Notepad", "Hey pylot open notepad", "Hi pilots, open notepad" }) Is(true, Quick.Named(t), "hears its name: " + t);
            foreach (var t in new[] { "The pilot is late", "Autopilot on", "Hey there" }) Is(false, Quick.Named(t), "not its name: " + t);
            Is("Play a song on Spotify.", Ears.Tidy("Play a song on Spatify."), "corrects the name of an app");
            Is("Meet me at 3:30", Ears.Tidy("Meet me at 3.30"), "writes a time");
            Is("It costs 3.30 dollars", Ears.Tidy("It costs 3.30 dollars"), "leaves a number alone");
            Is("Keyboard under $50", Ears.Tidy("Keyboard under$50"), "puts a space before a price");
            Is("", Ears.Tidy("..."), "ignores a reading without words");
            Is(true, Ears.Patience("Stop.") < Ears.Patience("Open Notepad.") && Ears.Patience("Open Notepad.") < Ears.Patience("Write an email to"), "waits longer for an unfinished sentence");
            Is("Writing \"hi\" to", Claude.Sentence("{\"say\":\"Writing \\\"hi\\\" to"), "shows Claude's sentence while it is written");
            Is("", Claude.Sentence("{\"sa"), "waits for the sentence to begin");
            Is("a\nb", Claude.Delta("{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"a\\nb\"}}}"), "reads a piece of a reply");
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
            Is(Verdict.Allow, Rule("key", "Ctrl+C", "notepad"), "allows Ctrl+C");
            Is(Verdict.Allow, Rule("open", "Notepad", ""), "opens an app");
            Is(Verdict.Ask, Rule("open", "Windows PowerShell", ""), "asks before opening a system tool");
            Is(Verdict.Allow, Rule("open", "https://www.example.com/", "", null, null, "open example.com please"), "opens a named site");
            Is(Verdict.Ask, Rule("open", "https://example.com.evil.test/", "", null, null, "open example.com please"), "asks for a lookalike site");
            Is(Verdict.Ask, Rule("open", "https://ample.com/", "", null, null, "open example.com please"), "asks for a partial match");
            Is(Verdict.Ask, Rule("open", "https://example.com/?q=secret", "", null, null, "open example.com please"), "asks when the address carries data");
            Is(Verdict.Refuse, Rule("open", "javascript:alert(1)", ""), "refuses other address types");
            Is(Verdict.Refuse, Rule("open", "example-app:start", ""), "refuses app links");
            var plain = new StepContext { Task = "write a poem", Process = "Notepad" }; var asked = new StepContext { Task = "write a poem and save it", Process = "Notepad" };
            Is(Verdict.Ask, Policy.Check(new Step { Action = "key", Text = "Ctrl+S" }, plain).Verdict, "asks before saving when nobody asked for it"); Is(Verdict.Allow, Policy.Check(new Step { Action = "key", Text = "Ctrl+S" }, asked).Verdict, "saves when asked to");
            plain.Target = asked.Target = new Element { Kind = "Button", Name = "Save" }; Is(Verdict.Ask, Policy.Check(new Step { Action = "click" }, plain).Verdict, "asks before a Save button"); Is(Verdict.Allow, Policy.Check(new Step { Action = "click" }, asked).Verdict, "clicks Save when asked to");
            Is(Verdict.Ask, Rule("open", @"C:\Users\me\setup.exe", ""), "asks before running a file");
            Is(Verdict.Ask, Rule("open", @"\\server\share", ""), "asks for a network location");
            Is(Verdict.Refuse, Rule("fly", "", ""), "refuses unknown actions");
            Is(Verdict.Allow, Rule("open", "https://www.google.com/search?q=weather+today", ""), "searches the web");
            Is(Verdict.Ask, Rule("open", "https://www.google.com.evil.test/search?q=x", ""), "asks for a lookalike search");
            Is(Verdict.Allow, Rule("point", "Here", "msedge", El("Button", "Delete")), "points at anything");
            Is(Verdict.Ask, Rule("drag", "1,1 2,2", "explorer", El("ListItem", "photo.jpg")), "asks before dragging files");
            Is(Verdict.Allow, Rule("drag", "1,1 2,2", "mspaint", El("Pane", "Canvas")), "draws in Paint");
        }

        static void Replies()
        {
            Is(null, Plan.Parse("hello"), "rejects text");
            Is(null, Plan.Parse("{\"steps\":[]}"), "rejects an empty plan");
            Is(null, Plan.Parse("{\"steps\":[{\"action\":\"explode\"}]}"), "rejects unknown steps");
            Is(null, Plan.Parse("{\"steps\":[" + string.Join(",", Enumerable.Repeat("{\"action\":\"wait\"}", 7)) + "]}"), "rejects a long plan");
            var p = Plan.Parse("```json\n{\"say\":\"Hi\",\"steps\":[{\"action\":\"click\",\"target\":3},{\"action\":\"key\",\"text\":\"Enter\"}]}\n```");
            Is("Hi 3 Enter", p.Say + " " + p.Steps[0].Target + " " + p.Steps[1].Text, "reads a fenced plan");
            string answer; bool bad;
            Is(false, Claude.Result("{\"type\":\"assistant\"}", out answer, out bad), "waits for the end of a reply");
            Is(true, Claude.Result("{\"type\":\"result\",\"is_error\":false,\"result\":\"ok\"}", out answer, out bad) && answer == "ok" && !bad, "reads a reply");
            Is(true, Claude.Problem("Not logged in · Please run /login") is SignInException, "notices a missing sign-in");
            Is(false, Claude.Problem("You have hit your limit") is SignInException, "passes on a usage limit");
            var old = Settings.Clean(new Settings { Model = "bonsai-2:27b", Color = "red", Speed = 9 });
            Is("sonnet #FFB000 1", old.Model + " " + old.Color + " " + old.Speed, "repairs old settings");
            int x, y; var r = new Native.RECT { Left = 100, Top = 200, Right = 1100, Bottom = 700 };
            Is(true, Agent.Spot("500,1000", r, out x, out y) && x == 600 && y == 700, "turns picture positions into screen positions");
            Is(false, Agent.Spot("1200,5", r, out x, out y), "rejects positions outside the picture");
        }

        static void FindFiles()
        {
            string d = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pilot-files-" + Guid.NewGuid().ToString("N")), sub = System.IO.Path.Combine(d, "a b", "deep"); System.IO.Directory.CreateDirectory(sub);
            try
            {
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(d, "small.txt"), new byte[10]); System.IO.File.WriteAllBytes(System.IO.Path.Combine(sub, "big report.pdf"), new byte[3 * 1024 * 1024]); System.IO.File.WriteAllBytes(System.IO.Path.Combine(d, "a b", "mid.bin"), new byte[2048]);
                System.IO.File.SetLastWriteTime(System.IO.Path.Combine(d, "small.txt"), DateTime.Now.AddDays(1));
                using (var j = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + System.IO.Path.Combine(sub, "loop") + "\" \"" + d + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) j.WaitForExit();
                var lines = Files.Search("largest in " + d, CancellationToken.None).Split('\n');
                Is(true, lines[0].StartsWith("3 files, 3 MB in total"), "counts every file once, links left out: " + lines[0]); Is(true, lines[1].StartsWith("3 MB") && lines[1].EndsWith("big report.pdf"), "finds the largest in a subfolder: " + lines[1]);
                Is(true, Files.Search("newest in " + d, CancellationToken.None).Split('\n')[1].EndsWith("small.txt"), "finds the newest"); Is(true, Files.Search("find *.pdf in " + d, CancellationToken.None).StartsWith("1 files match"), "finds by pattern"); Is(true, Files.Search("find report in " + d, CancellationToken.None).Contains("big report.pdf"), "finds by part of a name");
                bool no = false; try { Files.Search("largest in " + d + "-none", CancellationToken.None); } catch (PilotException) { no = true; } Is(true, no, "says when a folder is missing"); Is(false, Files.Understands(@"largest in \\server\share"), "stays on this PC");
            }
            finally { string loop = System.IO.Path.Combine(sub, "loop"); if (System.IO.Directory.Exists(loop)) System.IO.Directory.Delete(loop); System.IO.Directory.Delete(d, true); }
            Is(Verdict.Allow, Policy.Check(new Step { Action = "open", Text = "ms-settings:display" }, new StepContext()).Verdict, "opens a Settings page"); Is(Verdict.Refuse, Policy.Check(new Step { Action = "open", Text = "ms-settings:display?x=1" }, new StepContext()).Verdict, "opens only plain Settings pages");
        }

        static string Q(string t) { var q = Quick.Parse(t); return q == null ? "ask" : q.Click != null ? "click " + q.Click : q.Window != null ? "window " + q.Window : q.App != null ? "app " + q.App : q.KeepScrolling != 0 ? "keep " + q.KeepScrolling + (q.Slowly ? " slowly" : "") : q.Again ? "again" : q.Steps[0].Action + " " + q.Steps[0].Text; }
        static void QuickCommands()
        {
            foreach (var p in new[] { "Open Notepad.|app Notepad", "Pilot, please open the Calculator app|app Calculator", "scroll down|scroll down", "Scroll up a little.|scroll up little", "scroll down a lot|scroll down far", "keep scrolling|keep -1", "keep scrolling up slowly|keep 1 slowly", "scroll slowly|keep -1 slowly", "again|again",
                "Search YouTube for lo-fi jazz|open https://www.youtube.com/results?search_query=lo-fi%20jazz", "google weather|open https://www.google.com/search?q=weather", "search Coldplay on Spotify|open https://open.spotify.com/search/Coldplay", "search for cats & dogs|open https://www.google.com/search?q=cats%20%26%20dogs",
                "Type hello world|type hello world", "press escape|key escape", "press Control Shift T|key Control+Shift+T", "press Send|click Send", "click the Save button|click Save", "switch to Chrome|window Chrome", "new tab|key Ctrl+T", "Copy that.|key Ctrl+C",
                "open Notepad and write a poem|ask", "click this|ask", "click the first result|ask", "what is on my screen?|ask", "type a note in the Notes app|ask", "scroll until you see the price|ask", "search my files on Tuesday|ask", "open|ask", "delete everything|ask" })
            { var x = p.Split(new[] { '|' }, 2); Is(x[1], Q(x[0]), "\"" + x[0] + "\""); }
            var own = new StepContext { Own = true, Task = "open youtube" }; Is(Verdict.Allow, Policy.Check(new Step { Action = "open", Text = "https://www.youtube.com/" }, own).Verdict, "opens a site from its own list");
            Is(Verdict.Ask, Policy.Check(new Step { Action = "key", Text = "Alt+F4" }, own).Verdict, "still asks for risky keys");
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
            public List<string> Log = new List<string>(), AllowList = new List<string>(), Later = new List<string>(); public bool Print;
            void Add(string s) { Log.Add(s); if (Print) Console.WriteLine(s); }
            public void Status(string t) { }
            public void Say(string t) { Add("> " + t); }
            public void StepDone(string what, string r, bool ok) { Add((ok ? "  ok   " : "  FAIL ") + Desktop.Short(what, 200) + " -> " + Desktop.Short(r, 260)); }
            public bool Approve(string what, string reason) { bool y = AllowList.Any(a => what.StartsWith(a)); Add("  APPROVAL " + what + " (" + reason + ") -> " + (y ? "yes" : "no")); return y; }
            public string Ask(string q) { Add("  QUESTION " + q); return "I cannot help now. Stop here."; }
            public List<string> Added() { var l = Later; Later = new List<string>(); return l; }
            public void MoveTo(int x, int y) { }
            public void Clicked() { }
            public void Typing(string text, int ms) { }
            public void PointOut(System.Windows.Rect r, string note) { Add("  POINT " + note); }
            public void ClearPoint() { }
            public void MakeRoom() { }
            public void WaitForOwner() { }
        }

        // Answers with prepared plans and keeps what it was told.
        class Prepared : IBrain
        {
            public List<string> Heard = new List<string>(); public Func<string, int, string> Next;
            public void Warm() { } public void Reset() { }
            public string Ask(string text, byte[] picture, CancellationToken ct) { Heard.Add(text); return Next(text, Heard.Count); }
        }
        static int Number(string screen, string name)
        {
            return int.Parse(System.Text.RegularExpressions.Regex.Match(screen, @"\[(\d+)\] \w+ """ + name + "\"").Groups[1].Value);
        }

        // The whole loop on the test window: several steps in one reply, a refused password, and a change of mind.
        static void Loop()
        {
            Native.POINT before, after; Native.GetCursorPos(out before);
            var h = new Script(); h.AllowList.Add("Type into \"Note\"");
            var b = new Prepared(); b.Next = delegate(string t, int n)
            {
                if (n == 1) return "{\"say\":\"Filling in\",\"steps\":[{\"action\":\"type\",\"target\":" + Number(t, "Note") + ",\"text\":\"seven77\"},{\"action\":\"click\",\"target\":" + Number(t, "Count") + "}]}";
                if (n == 2) { h.Later.Add("also try the secret"); return "{\"steps\":[{\"action\":\"done\",\"text\":\"early\"}]}"; }
                if (n == 3) return "{\"steps\":[{\"action\":\"type\",\"target\":" + Number(t, "Secret") + ",\"text\":\"x\"},{\"action\":\"key\",\"text\":\"Enter\"}]}";
                return "{\"steps\":[{\"action\":\"done\",\"text\":\"finished\"}]}";
            };
            Is("finished", new Agent(new Settings(), b, h).Run("count it", CancellationToken.None), "finishes a task");
            Is(true, b.Heard[1].Contains("Result: 7 letters"), "does several steps from one reply: " + string.Join("\n", h.Log));
            Is(true, b.Heard[2].Contains("OWNER: also try the secret"), "hears the owner before finishing");
            Is(true, b.Heard[3].Contains("never types into password fields") && b.Heard[3].Contains("remaining steps were skipped"), "refuses a password and stops the group");
            Is(false, b.Heard[1].Contains("TASK:"), "sends the task once");
            var none = new Prepared(); none.Next = delegate { throw new InvalidOperationException("asked the model"); };
            var q = new Agent(new Settings(), none, h); Is("Clicked Count.", q.Run("click count", CancellationToken.None), "clicks by name without the model"); Is(true, q.WasQuick, "reports an instant command");
            Is(true, Desktop.Windows().First(x => x.Title == "Pilot test window").Place().Contains("in the middle"), "knows where a window is");
            Native.GetCursorPos(out after); Is(before.X + "," + before.Y, after.X + "," + after.Y, "gives the mouse back");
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
                    var at = Desktop.PointOf(note); Native.ClickAt((int)at.X, (int)at.Y, false, 1); Thread.Sleep(150);
                    Native.Press("Ctrl+A"); Native.TypeText("Hello,\nWörld ✓", false, delegate { return true; }); Thread.Sleep(300);
                    s = Desktop.Observe(8000);
                    Is(true, s.Screen.Contains("Hello,\\nWörld ✓"), "types text, lines and symbols: " + s.Screen);
                    at = Desktop.PointOf(s.Elements.First(e => e.Name == "Count")); Native.ClickAt((int)at.X, (int)at.Y, false, 1); Thread.Sleep(300);
                    Is(true, Desktop.Observe(8000).Screen.Contains("Result: 15 letters"), "clicks a button");
                    Is(true, Native.Picture(w.Handle, 1280).Length > 2000, "takes a picture");
                    bool refused = false; try { Desktop.PointOf(s.Elements.First(e => e.Name == "Off")); } catch (PilotException) { refused = true; }
                    Is(true, refused, "does not click a disabled button");
                    Loop();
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
                var o = Settings.Clean(new Settings { Model = a[1] }); using (var c = new Claude(o)) {
                var t = Stopwatch.StartNew(); var stop = new CancellationTokenSource(TimeSpan.FromSeconds(100));
                Console.WriteLine("RESULT: " + new Agent(o, c, h).Run(a[2], stop.Token) + "\n(" + (int)t.Elapsed.TotalSeconds + " s)"); }
                return 0;
            }
            if (a.Length > 0 && a[0] == "account") { var c = Claude.Check(); Console.WriteLine("installed " + c.Installed + ", signed in " + c.SignedIn + ", plan " + c.Plan); return 0; }
            Rules(); Replies(); QuickCommands(); FindFiles(); Control();
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
