// The loop: read the screen, get one step, check it, do it, repeat.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace WindowFall.Pilot
{
    // What the loop needs from the app around it. Approve and Ask wait for the owner.
    public interface IHost
    {
        void Status(string text);
        void StepStarted(string what, string why);
        void StepFinished(string result, bool ok);
        bool Approve(string what, string reason);
        string Ask(string question);
        void Highlight(System.Windows.Rect box);
        void MakeRoom(int x, int y);  // move Pilot's own window away from this point
        void WaitForOwner();          // returns once the owner is not using the mouse
    }

    public class Agent
    {
        const int MaxSteps = 40;
        readonly ModelClient model; readonly Settings settings; readonly IHost host;
        readonly List<string> history = new List<string>();
        string earlier = "", written = "";
        public Agent(Settings s, IHost h) { settings = s; host = h; model = new ModelClient(s); }

        public string Run(string task, CancellationToken ct)
        {
            history.Clear(); written = "";
            byte[] picture = null; Native.RECT pictureArea = new Native.RECT(); IntPtr pictured = IntPtr.Zero;
            var seen = new Dictionary<string, int>(); int unusable = 0;
            for (int n = 1; n <= MaxSteps; n++)
            {
                ct.ThrowIfCancellationRequested();
                host.Status("Reading the screen");
                var snap = Desktop.Observe(8000);
                if (picture != null && (snap.Active == null || snap.Active.Handle != pictured)) picture = null;
                host.Status("Thinking");
                var step = model.Next(BuildPrompt(task, snap, picture != null), picture, ct);
                if (step == null)
                {
                    if (++unusable == 3) return Finish(task, "Stopped: the model did not answer in a usable form. Try another model in Settings.");
                    history.Add("(your last reply was not a valid step)"); continue;
                }
                if (step.Action == "done") return Finish(task, step.Text.Length > 0 ? step.Text : step.Why);

                string signature = step.Action + "|" + step.Target + "|" + step.Text + "|" + snap.Screen;
                // The same step on the same screen means Pilot is going in circles, even with other steps in between.
                int times; seen.TryGetValue(signature, out times); seen[signature] = ++times;
                if (times == 4) return Finish(task, "Stopped: I kept going in circles. The last step was: " + step.Why);

                if (step.Action == "ask") { Ask(step.Text.Length > 0 ? step.Text : step.Why, ct); picture = null; continue; }

                var c = Context(task, step, snap, pictureArea, picture != null);
                string what = Policy.Describe(step, c);
                host.StepStarted(what, step.Why);
                string result; bool ok = true;
                try
                {
                    result = Do(step, c, snap, pictureArea, picture != null, what, ct);
                    if (step.Action == "look") { Native.GetWindowRect(snap.Active.Handle, out pictureArea); pictured = snap.Active.Handle; picture = Native.Picture(pictured, 1280); }
                    else picture = null;
                }
                catch (PilotException e) { result = "failed: " + e.Message; ok = false; picture = null; }
                if (ok && Changes(step.Action) && Desktop.Observe(8000).Screen == snap.Screen) result += ", but nothing visible changed";
                if (times > 1) result += ". You already did this on the same screen and it did not help, so do something different next";
                history.Add(Desktop.Short(what, 160) + " -> " + result);
                host.StepFinished(result, ok);
            }
            return Finish(task, "Stopped after " + MaxSteps + " steps. Tell me to continue if it was going well.");
        }

        static bool Changes(string action) { return action != "look" && action != "wait" && action != "powershell" && action != "switch"; }

        void Ask(string question, CancellationToken ct)
        {
            host.Status("Waiting for you");
            string answer = host.Ask(question); ct.ThrowIfCancellationRequested();
            history.Add("You asked: " + Desktop.Short(question, 200)); history.Add("OWNER: " + Desktop.Short(answer, 1000));
        }

        string Finish(string task, string result)
        {
            earlier = "Earlier task: " + Desktop.Short(task, 300) + "\nIts result: " + Desktop.Short(result, 600);
            return result;
        }

        string BuildPrompt(string task, Snapshot s, bool picture)
        {
            var b = new StringBuilder();
            b.AppendLine("Now: " + DateTime.Now.ToString("dddd d MMMM yyyy HH:mm", CultureInfo.InvariantCulture) + ". Home folder: " + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            if (earlier.Length > 0) b.AppendLine(earlier);
            b.AppendLine().AppendLine("TASK: " + task).AppendLine().AppendLine("STEPS SO FAR:");
            if (history.Count == 0) b.AppendLine("(none)");
            int from = Math.Max(0, history.Count - 14);
            for (int i = from; i < history.Count; i++) b.AppendLine((i + 1) + ". " + history[i]);
            b.AppendLine().AppendLine("WINDOWS:").AppendLine(s.WindowList()).AppendLine();
            b.AppendLine("SCREEN: " + (s.Active == null ? "desktop" : "\"" + Desktop.Short(s.Active.Title, 100) + "\" (" + s.Active.Process + ")")).AppendLine(s.Screen);
            if (picture) b.AppendLine().AppendLine("A picture of this window is attached. click_at works now.");
            return b.ToString();
        }

        static bool NeedsTarget(string a) { return a == "click" || a == "double_click" || a == "right_click" || a == "type" || a == "append"; }

        static bool AtCursor(Step s) { return s.Target == 0 && (s.Action == "type" || s.Action == "append"); }

        StepContext Context(string task, Step step, Snapshot snap, Native.RECT area, bool picture)
        {
            var c = new StepContext { Task = task, Written = written };
            if (snap.Active != null) { c.Process = snap.Active.Process; c.WindowTitle = snap.Active.Title; }
            if (NeedsTarget(step.Action)) c.Target = snap.Find(step.Target);
            if (step.Action == "click_at" && picture) { int x, y; if (Spot(step.Text, area, out x, out y)) c.Target = Desktop.At(x, y); }
            if ((step.Action == "key" || AtCursor(step)) && snap.Active != null) { Native.Activate(snap.Active.Handle); c.Focus = Desktop.Focused(); }
            return c;
        }

        static bool Spot(string text, Native.RECT r, out int x, out int y)
        {
            x = y = 0; double a, b; var p = text.Split(',');
            if (p.Length != 2 || !double.TryParse(p[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a) || !double.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out b)) return false;
            if (a < 0 || a > 1000 || b < 0 || b > 1000) return false;
            x = r.Left + (int)((r.Right - r.Left) * a / 1000); y = r.Top + (int)((r.Bottom - r.Top) * b / 1000);
            return true;
        }

        string Do(Step step, StepContext c, Snapshot snap, Native.RECT area, bool picture, string what, CancellationToken ct)
        {
            if (NeedsTarget(step.Action) && !AtCursor(step) && c.Target == null) throw new PilotException("there is no element " + step.Target + " on screen. Use a number from SCREEN.");
            var rule = Policy.Check(step, c);
            if (rule.Verdict == Verdict.Refuse) throw new PilotException(rule.Reason);
            if (rule.Verdict == Verdict.Ask || (settings.AskEveryStep && step.Action != "look" && step.Action != "wait"))
            {
                host.Status("Waiting for your OK");
                bool yes = host.Approve(what, rule.Reason); ct.ThrowIfCancellationRequested();
                if (!yes) throw new PilotException("the owner said no to this step. Do not try it again; find another way, or ask.");
            }
            host.WaitForOwner(); ct.ThrowIfCancellationRequested();
            host.Status("Working");
            switch (step.Action)
            {
                case "open": return Open(step.Text.Trim());
                case "switch":
                    if (step.Target < 1 || step.Target > snap.Windows.Count) throw new PilotException("there is no window " + step.Target + ".");
                    if (!Native.Activate(snap.Windows[step.Target - 1].Handle)) throw new PilotException("Windows did not bring it to the front.");
                    return "ok";
                case "wait": ct.WaitHandle.WaitOne(1500); return "ok";
                case "look": if (snap.Active == null) throw new PilotException("no window is open."); return "ok, the picture is attached";
                case "powershell": return Command(step.Text, ct);
            }
            if (snap.Active == null) throw new PilotException("no window is open.");
            Front(snap.Active);
            if (step.Action == "key") { Native.Press(step.Text); Settle(); return "ok"; }
            if (AtCursor(step)) { Write(step.Text, c, snap.Active, ct); Settle(); return "ok"; }
            if (step.Action == "click_at")
            {
                int x, y; if (!picture) throw new PilotException("use look first.");
                if (!Spot(step.Text, area, out x, out y)) throw new PilotException("give text as x,y with numbers from 0 to 1000.");
                ClickPoint(x, y, snap.Active, false, 1); Settle(); return "ok";
            }
            if (step.Action == "scroll")
            {
                var t = snap.Find(step.Target); Native.RECT r; Native.GetWindowRect(snap.Active.Handle, out r);
                var p = t != null ? Desktop.PointOf(t) : new System.Windows.Point((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
                CheckSpot((int)p.X, (int)p.Y, snap.Active); Native.Glide((int)p.X, (int)p.Y);
                Native.Wheel(step.Text.ToLowerInvariant().Contains("up") ? 5 : -5); Settle(); return "ok";
            }
            var at = Desktop.PointOf(c.Target);
            host.Highlight(c.Target.Box);
            ClickPoint((int)at.X, (int)at.Y, snap.Active, step.Action == "right_click", step.Action == "double_click" ? 2 : 1);
            if (step.Action == "type" || step.Action == "append") TypeInto(step, c, snap.Active, ct);
            Settle();
            return "ok";
        }

        static void Front(WindowInfo w) { if (!Native.Activate(w.Handle)) throw new PilotException("\"" + Desktop.Short(w.Title, 60) + "\" could not be brought to the front."); }

        // The click must land in the window that was read, never in another app or in Pilot.
        void CheckSpot(int x, int y, WindowInfo w)
        {
            if (Native.Pid(Native.RootAt(x, y)) == Native.OwnPid) { host.MakeRoom(x, y); Thread.Sleep(120); }
            if (Native.Pid(Native.RootAt(x, y)) != w.Pid) throw new PilotException("another window covers this spot.");
        }
        void ClickPoint(int x, int y, WindowInfo w, bool right, int count)
        {
            CheckSpot(x, y, w); Native.Glide(x, y); CheckSpot(x, y, w); Native.Click(right, count);
        }

        void TypeInto(Step step, StepContext c, WindowInfo w, CancellationToken ct)
        {
            Thread.Sleep(120);
            var focus = Desktop.Focused();
            if (focus != null && focus.Password) throw new PilotException("Pilot never types into password fields. The owner has to do this part.");
            Native.Press(step.Action == "type" ? "Ctrl+A" : "Ctrl+End");
            written = step.Action == "type" ? step.Text : c.Target.Value + step.Text;
            Write(step.Text, c, w, ct);
        }
        static void Write(string text, StepContext c, WindowInfo w, CancellationToken ct)
        {
            // Digits already on the display would join the new sum: 11 then 23*19= gives 1123*19.
            if (Policy.IsWholeSum(text, c.Process)) { Native.Press("Esc"); Thread.Sleep(120); }
            Native.TypeText(text, Policy.SoftBreaks(c.Process), delegate { ct.ThrowIfCancellationRequested(); return Native.Pid(Native.GetForegroundWindow()) == w.Pid; });
        }

        static void Settle() { Thread.Sleep(550); }

        static string Open(string text)
        {
            if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { Desktop.Launch(new Uri(text).AbsoluteUri, ""); return "ok"; }
            if (Path.IsPathRooted(text))
            {
                if (!File.Exists(text) && !Directory.Exists(text)) throw new PilotException("nothing exists at " + text);
                Desktop.Launch(text, ""); return "ok";
            }
            var app = Desktop.FindApp(text);
            if (app == null) throw new PilotException("no installed app is called \"" + text + "\".");
            Desktop.Launch("explorer.exe", "shell:AppsFolder\\" + app.Value.Value);
            return "ok, opened " + app.Value.Key;
        }

        static string Command(string command, CancellationToken ct)
        {
            string script = "$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " + command;
            var info = new ProcessStartInfo("powershell.exe", "-NoLogo -NoProfile -NonInteractive -OutputFormat Text -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
            using (var p = Process.Start(info))
            {
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                var clock = Stopwatch.StartNew();
                while (!p.WaitForExit(100))
                {
                    if (!ct.IsCancellationRequested && clock.Elapsed.TotalSeconds < 90) continue;
                    // Stop the command and anything it started.
                    using (var k = Process.Start(new ProcessStartInfo("taskkill.exe", "/T /F /PID " + p.Id) { UseShellExecute = false, CreateNoWindow = true })) k.WaitForExit();
                    ct.ThrowIfCancellationRequested();
                    throw new PilotException("the command took longer than 90 seconds and was stopped.");
                }
                p.WaitForExit();
                string text = (o.Result.Trim() + (e.Result.Trim().Length > 0 ? "\nErrors: " + e.Result.Trim() : "")).Trim();
                return (p.ExitCode == 0 ? "output: " : "exit code " + p.ExitCode + ", output: ") + (text.Length == 0 ? "(none)" : Desktop.Short(text, 2500));
            }
        }
    }
}
