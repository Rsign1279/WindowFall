// The loop: read the screen, get a few steps, check each one, do it, look again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;

namespace WindowFall.Pilot
{
    // What the loop needs from the app around it. Approve and Ask wait for the owner.
    public interface IHost
    {
        void Status(string text);
        void Say(string text);
        void StepDone(string what, string result, bool ok);
        bool Approve(string what, string reason);
        string Ask(string question);
        List<string> Added();                  // what the owner said since the last call
        void MoveTo(int x, int y);             // glide Pilot's own cursor there and wait for it
        void Clicked();
        void Typing(string text, int ms);      // show these words next to the cursor while they are typed
        void PointOut(Rect box, string note);
        void ClearPoint();
        void MakeRoom();                       // Pilot's own window covers the spot
        void WaitForOwner();                   // returns once the owner is not using the mouse or keyboard
    }

    public class Agent
    {
        const int MaxTurns = 60;
        readonly IBrain brain; readonly Settings settings; readonly IHost host;
        readonly StringBuilder news = new StringBuilder(); string earlier = "", written = "", wanted = "";
        byte[] picture; Native.RECT area; IntPtr pictured;
        public Agent(Settings s, IBrain b, IHost h) { settings = s; brain = b; host = h; }
        public void Forget() { earlier = ""; }
        public bool WasQuick { get; private set; } bool failed; string lastScroll; DateTime scrolled;

        public string Run(string task, CancellationToken ct)
        {
            news.Clear(); written = ""; wanted = task; picture = null; WasQuick = false;
            var quick = Quick.Parse(task); string pointing = Regex.IsMatch(task, @"\b(this|that|here|these|those)\b", RegexOptions.IgnoreCase) ? UnderPointer() : "";
            if (quick != null) { string done = RunQuick(task, quick, ct); if (done != null) return done; }
            brain.Reset(); news.Append(pointing);
            var seen = new Dictionary<string, int>(); int unusable = 0; string before = null; bool acted = false;
            for (int turn = 1; turn <= MaxTurns; turn++)
            {
                ct.ThrowIfCancellationRequested();
                var snap = Desktop.Observe(6000);
                if (picture != null && (snap.Active == null || snap.Active.Handle != pictured)) picture = null;
                if (picture == null && snap.Active != null && snap.Elements.Count < 4 && !snap.Locked) TryPicture(snap.Active);
                if (acted && before == snap.Screen) news.AppendLine("(The screen looks the same as before these steps.)");
                TakeAdded(); host.Status("Thinking");
                var plan = Plan.Parse(brain.Ask(Message(turn == 1 ? task : null, snap), picture, ct));
                news.Clear(); before = snap.Screen; acted = false;
                if (plan == null)
                {
                    if (++unusable == 3) return Finish(task, "I stopped because the answers I got were not usable. Try again, or pick another model in Settings.");
                    news.AppendLine("(Your last reply was not a valid JSON object with 1 to 6 steps. Reply with only that.)"); continue;
                }
                string signature = string.Join(";", plan.Steps.Select(s => s.Action + "|" + s.Target + "|" + s.Text)) + snap.Screen; int times;
                seen.TryGetValue(signature, out times); seen[signature] = ++times;
                if (times == 3) return Finish(task, "I stopped because I kept going in circles. The last thing I tried was: " + plan.Say);
                if (times == 2) news.AppendLine("(You already did exactly this on the same screen. Do something different.)");

                if (plan.Steps.Count == 1 && plan.Steps[0].Action == "done")
                {
                    if (!TakeAdded()) return Finish(task, plan.Steps[0].Text.Length > 0 ? plan.Steps[0].Text : plan.Say);
                    continue; // the owner added something while Pilot was finishing
                }
                if (plan.Steps.Count == 1 && plan.Steps[0].Action == "ask")
                {
                    string q = plan.Steps[0].Text.Length > 0 ? plan.Steps[0].Text : plan.Say, answer = host.Ask(q); ct.ThrowIfCancellationRequested();
                    news.AppendLine("You asked: " + Desktop.Short(q, 300)).AppendLine("OWNER: " + Desktop.Short(answer, 2000)); continue;
                }
                if (plan.Say.Length > 0) host.Say(plan.Say);
                acted = RunSteps(task, plan, snap, false, ct);
            }
            return Finish(task, "I stopped after " + MaxTurns + " rounds. Tell me to continue if it was going well.");
        }

        // True when something was done that should have changed the screen.
        bool RunSteps(string task, Plan plan, Snapshot snap, bool own, CancellationToken ct)
        {
            failed = false; bool acted = false, hadPicture = picture != null, looked = false, unseen = false;
            for (int i = 0; i < plan.Steps.Count; i++)
            {
                var step = plan.Steps[i];
                if (step.Action == "done" || step.Action == "ask") { news.AppendLine("(" + step.Action + " was skipped: check the screen first, then use it as the only step.)"); break; }
                if (i > 0 && TakeAdded()) { news.AppendLine("(The remaining steps were skipped because the owner said something.)"); break; }
                if (i > 0)
                {
                    var front = Desktop.Front();
                    if (front != null && (snap.Active == null || front.Handle != snap.Active.Handle))
                    {
                        if (NeedsTarget(step) || Spots(step)) { news.AppendLine("(The remaining steps were skipped because another window opened.)"); break; }
                        snap = new Snapshot { Windows = snap.Windows, Active = front }; unseen = true;
                    }
                    // An app that was just opened may show the owner's old file. Claude has not seen it, so it must look first.
                    if (unseen && AtCursor(step) && HoldsText(snap.Active)) { news.AppendLine("(The remaining steps were skipped because this window already holds text. If it is not the place you want, make a new file or tab first.)"); break; }
                }
                var c = Context(task, step, snap, hadPicture); c.Own = own; string what = Policy.Describe(step, c), result; bool ok = true;
                try { result = Do(step, c, snap, hadPicture, what, ct); looked |= step.Action == "look"; }
                catch (PilotException e) { result = "failed: " + e.Message; ok = false; }
                news.AppendLine(Desktop.Short(what, 200) + " -> " + result);
                host.StepDone(what, result, ok);
                failed |= !ok; acted |= ok && Changes(step.Action);
                if (!ok) { if (i < plan.Steps.Count - 1) news.AppendLine("(The remaining steps were skipped.)"); break; }
                if (step.Action == "look") break;
            }
            if (!looked) picture = null;
            if (acted && !own) ct.WaitHandle.WaitOne(settings.SettleMs);
            return acted;
        }

        static bool HoldsText(WindowInfo w)
        {
            if (w == null || !Native.Activate(w.Handle)) return false;
            for (int i = 0; i < 10; i++) { string t = Desktop.FocusedText(); if (t != null) { if (t.Trim().Length > 0) return true; if (i > 2) return false; } Thread.Sleep(100); } // a restored file can appear a moment later
            return false;
        }

        // Null hands the task to Claude, together with what was tried.
        string RunQuick(string task, Quick q, CancellationToken ct)
        {
            var steps = q.Steps; var windows = Desktop.Windows(); var snap = new Snapshot { Windows = windows, Active = Desktop.Front() }; string done = q.Done;
            if (q.Again) { if (lastScroll == null || (DateTime.Now - scrolled).TotalSeconds > 15) return null; steps = new List<Step> { new Step { Action = "scroll", Text = lastScroll } }; }
            if (q.KeepScrolling != 0) return KeepScrolling(q, snap.Active, ct);
            if (q.Window != null)
            {
                string name = q.Window.ToLowerInvariant(); int i = windows.FindIndex(w => w.Process.ToLowerInvariant() == name || (" " + w.Title.ToLowerInvariant() + " ").Contains(" " + name + " "));
                if (i >= 0) { steps = new List<Step> { new Step { Action = "switch", Target = i + 1 } }; done = "Switched to " + q.Window + "."; }
            }
            if (q.App != null && steps.Count == 0)
            {
                var app = Desktop.FindApp(q.App); string site = Quick.SiteNamed(q.App); bool exact = app != null && app.Value.Key.Equals(q.App, StringComparison.OrdinalIgnoreCase);
                if (app == null && site == null) return null;
                steps = new List<Step> { new Step { Action = "open", Text = site != null && !exact ? site : app.Value.Key } }; done = "Opened " + (site != null && !exact ? q.App : app.Value.Key) + ".";
            }
            if (q.Click != null)
            {
                snap = Desktop.Observe(6000); var hits = snap.Elements.Where(e => Quick.Bare(e.Name).Equals(q.Click, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count != 1) return null; // none or several: Claude picks
                steps = new List<Step> { new Step { Action = "click", Target = hits[0].Id } }; done = "Clicked " + hits[0].Name + ".";
            }
            host.Say(done == "Done." ? "On it" : done.TrimEnd('.')); RunSteps(task, new Plan { Steps = steps }, snap, true, ct); if (failed) return null;
            if (steps[0].Action == "scroll") { lastScroll = steps[0].Text; scrolled = DateTime.Now; }
            news.Clear(); WasQuick = true; return Finish(task, done);
        }
        string KeepScrolling(Quick q, WindowInfo w, CancellationToken ct)
        {
            if (w == null) return null;
            host.Say("Scrolling until you say stop"); Native.RECT r; Native.GetWindowRect(w.Handle, out r); Native.Activate(w.Handle);
            while (!ct.WaitHandle.WaitOne(q.Slowly ? 900 : 350))
            {
                var said = host.Added(); if (said.Count > 0) return Run(string.Join(". ", said), ct); // the owner wants something else
                host.WaitForOwner(); if (!ct.IsCancellationRequested) Native.WheelOver(r, q.KeepScrolling);
            }
            ct.ThrowIfCancellationRequested(); return null;
        }
        static string UnderPointer()
        {
            Native.POINT p; Native.GetCursorPos(out p); if (Native.Pid(Native.RootAt(p.X, p.Y)) == Native.OwnPid) return "";
            try { var e = Desktop.At(p.X, p.Y); return "The owner's mouse pointer is on: " + e.Kind + " \"" + e.Label + "\" in \"" + Desktop.Short(Native.Title(Native.RootAt(p.X, p.Y)), 80) + "\". Words like this and here can mean that.\n"; }
            catch (System.Windows.Automation.ElementNotAvailableException) { return ""; } // it went away just now
        }

        bool TakeAdded()
        {
            var said = host.Added(); foreach (var s in said) { news.AppendLine("OWNER: " + Desktop.Short(s, 2000)); wanted += "\n" + s; }
            return said.Count > 0;
        }
        void TryPicture(WindowInfo w)
        {
            try { Native.GetWindowRect(w.Handle, out area); picture = Native.Picture(w.Handle, 1280); pictured = w.Handle; }
            catch (PilotException) { picture = null; } // some windows cannot be captured; the text still works
        }
        string Finish(string task, string result)
        {
            earlier = Desktop.Short(earlier + "\nEarlier task: " + Desktop.Short(task, 300) + ". Its result: " + Desktop.Short(result, 600), 3000).Replace("\\n", "\n");
            return result;
        }

        string Message(string task, Snapshot s)
        {
            var b = new StringBuilder();
            if (task != null)
            {
                b.AppendLine("Now: " + DateTime.Now.ToString("dddd d MMMM yyyy HH:mm", CultureInfo.InvariantCulture) + ". Home folder: " + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                if (earlier.Length > 0) b.AppendLine(earlier);
                b.AppendLine().AppendLine("TASK: " + task);
            }
            if (news.Length > 0) b.AppendLine("SINCE LAST TIME:").Append(news);
            b.AppendLine().AppendLine("WINDOWS:").AppendLine(s.WindowList()).AppendLine();
            b.AppendLine("SCREEN: " + (s.Active == null ? "desktop" : "\"" + Desktop.Short(s.Active.Title, 100) + "\" (" + s.Active.Process + ")")).AppendLine(s.Screen);
            if (picture != null) b.AppendLine().AppendLine("A picture of this window is attached. click_at, drag and point_at work now.");
            return b.ToString();
        }

        static bool Changes(string a) { return a != "look" && a != "wait" && a != "powershell" && a != "files" && a != "switch" && a != "point" && a != "point_at"; }
        static bool Clicks(string a) { return a == "click" || a == "double_click" || a == "right_click" || a == "hover" || a == "point"; }
        static bool Writes(string a) { return a == "type" || a == "append"; }
        static bool AtCursor(Step s) { return s.Target == 0 && Writes(s.Action); }
        static bool NeedsTarget(Step s) { return Clicks(s.Action) || (Writes(s.Action) && !AtCursor(s)); }
        static bool Spots(Step s) { return s.Action == "click_at" || s.Action == "drag" || s.Action == "point_at"; }

        StepContext Context(string task, Step step, Snapshot snap, bool hasPicture)
        {
            var c = new StepContext { Task = wanted, Written = written };
            if (snap.Active != null) { c.Process = snap.Active.Process; c.WindowTitle = snap.Active.Title; }
            if (NeedsTarget(step)) c.Target = snap.Find(step.Target);
            if (Spots(step) && hasPicture) { int x, y; if (Spot(step.Text.Split(' ')[0], area, out x, out y)) c.Target = Desktop.At(x, y); }
            if ((step.Action == "key" || AtCursor(step)) && snap.Active != null) { Native.Activate(snap.Active.Handle); c.Focus = Desktop.Focused(); }
            return c;
        }

        public static bool Spot(string text, Native.RECT r, out int x, out int y)
        {
            x = y = 0; double a, b; var p = text.Split(',');
            if (p.Length != 2 || !double.TryParse(p[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a) || !double.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out b)) return false;
            if (a < 0 || a > 1000 || b < 0 || b > 1000) return false;
            x = r.Left + (int)((r.Right - r.Left) * a / 1000); y = r.Top + (int)((r.Bottom - r.Top) * b / 1000);
            return true;
        }

        string Do(Step step, StepContext c, Snapshot snap, bool hasPicture, string what, CancellationToken ct)
        {
            if (NeedsTarget(step) && c.Target == null) throw new PilotException("there is no element " + step.Target + " on screen. Use a number from SCREEN.");
            if (Spots(step) && !hasPicture) throw new PilotException("use look first, then give positions in the next reply.");
            var rule = Policy.Check(step, c);
            if (rule.Verdict == Verdict.Refuse) throw new PilotException(rule.Reason);
            if (rule.Verdict == Verdict.Ask || (settings.AskEveryStep && Changes(step.Action)))
            {
                bool yes = host.Approve(what, rule.Reason); ct.ThrowIfCancellationRequested();
                if (!yes) throw new PilotException("the owner said no to this. Do not do it in any other way either. Go on without it, or finish and say what was not done.");
            }
            ct.ThrowIfCancellationRequested(); host.Status(what);
            switch (step.Action)
            {
                case "files": return "found: " + Files.Search(step.Text, ct);
                case "powershell": return Command(step.Text, ct);
                case "wait": ct.WaitHandle.WaitOne(1500); return "ok";
                case "look":
                    if (snap.Active == null) throw new PilotException("no window is open.");
                    TryPicture(snap.Active); if (picture == null) throw new PilotException("Windows could not capture this window.");
                    return "ok, the picture is attached";
                case "point": host.PointOut(c.Target.Box, step.Text); return "ok, the owner sees it";
                case "point_at":
                    int px, py; var bits = step.Text.Split(new[] { ' ' }, 2);
                    if (!Spot(bits[0], area, out px, out py)) throw new PilotException("give text as x,y and a note, with numbers from 0 to 1000.");
                    host.PointOut(new Rect(px - 26, py - 26, 52, 52), bits.Length > 1 ? bits[1] : ""); return "ok, the owner sees it";
            }
            host.WaitForOwner(); ct.ThrowIfCancellationRequested(); host.ClearPoint();
            if (step.Action == "open") return Open(step.Text.Trim());
            if (step.Action == "switch")
            {
                if (step.Target < 1 || step.Target > snap.Windows.Count) throw new PilotException("there is no window " + step.Target + ".");
                if (!Native.Activate(snap.Windows[step.Target - 1].Handle)) throw new PilotException("Windows did not bring it to the front.");
                return "ok";
            }
            var w = snap.Active; if (w == null) throw new PilotException("no window is open.");
            if (!Native.Activate(w.Handle)) throw new PilotException("\"" + Desktop.Short(w.Title, 60) + "\" could not be brought to the front.");
            if (step.Action == "key") { Native.Press(step.Text); Thread.Sleep(90); return "ok"; }
            if (AtCursor(step)) { int cx, cy; if (Native.Caret(out cx, out cy) || Middle(c.Focus, out cx, out cy)) host.MoveTo(cx, cy); string old = Desktop.FocusedText(); return Write(step.Text, c, w, ct, old != null && old.Trim().Length == 0, old ?? ""); }
            int x, y;
            if (step.Action == "click_at")
            {
                if (!Spot(step.Text, area, out x, out y)) throw new PilotException("give text as x,y with numbers from 0 to 1000.");
                Aim(x, y, w); Native.ClickAt(x, y, false, 1); host.Clicked(); return "ok";
            }
            if (step.Action == "drag")
            {
                int x2, y2; var ends = step.Text.Trim().Split(' ');
                if (ends.Length != 2 || !Spot(ends[0], area, out x, out y) || !Spot(ends[1], area, out x2, out y2)) throw new PilotException("give text as x1,y1 x2,y2 with numbers from 0 to 1000.");
                Aim(x2, y2, w); Aim(x, y, w); Native.Drag(x, y, x2, y2); host.MoveTo(x2, y2); return "ok";
            }
            if (step.Action == "scroll")
            {
                var t = snap.Find(step.Target); Native.RECT r; Native.GetWindowRect(w.Handle, out r);
                var p = t != null ? Desktop.PointOf(t) : new Point((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
                Aim((int)p.X, (int)p.Y, w); Native.WheelAt((int)p.X, (int)p.Y, (step.Text.ToLowerInvariant().Contains("up") ? 1 : -1) * (step.Text.Contains("far") ? 15 : step.Text.Contains("little") ? 2 : 5)); return "ok";
            }
            var at = Desktop.PointOf(c.Target); x = (int)at.X; y = (int)at.Y; Aim(x, y, w);
            if (step.Action == "hover") { Native.Hover(x, y); return "ok"; }
            Native.ClickAt(x, y, step.Action == "right_click", step.Action == "double_click" ? 2 : 1); host.Clicked();
            return Writes(step.Action) ? TypeInto(step, c, w, ct) : "ok";
        }

        static bool Middle(Element e, out int x, out int y) { x = y = 0; if (e == null || e.Box.IsEmpty || e.Box.Width < 4) return false; x = (int)(e.Box.X + Math.Min(60, e.Box.Width / 2)); y = (int)(e.Box.Y + Math.Min(30, e.Box.Height / 2)); return true; }
        // The click must land in the window that was read, never in another app or in Pilot.
        void Aim(int x, int y, WindowInfo w)
        {
            host.MoveTo(x, y);
            if (Native.Pid(Native.RootAt(x, y)) == Native.OwnPid) { host.MakeRoom(); Thread.Sleep(60); }
            if (Native.Pid(Native.RootAt(x, y)) != w.Pid) throw new PilotException("another window covers this spot.");
        }
        string TypeInto(Step step, StepContext c, WindowInfo w, CancellationToken ct)
        {
            Thread.Sleep(110); var focus = Desktop.Focused();
            if (focus != null && focus.Password) throw new PilotException("Pilot never types into password fields. The owner has to do this part.");
            Native.Press(step.Action == "type" ? "Ctrl+A" : "Ctrl+End");
            return Write(step.Text, c, w, ct, step.Action == "type", c.Target.Value);
        }
        // alone: nothing else is in the field, so it can be written again when it went wrong.
        string Write(string text, StepContext c, WindowInfo w, CancellationToken ct, bool alone, string old)
        {
            Func<bool> go = delegate { ct.ThrowIfCancellationRequested(); return Native.Pid(Native.GetForegroundWindow()) == w.Pid; };
            // Digits already on the display would join the new sum: 11 then 23*19= gives 1123*19.
            if (Policy.IsWholeSum(text, c.Process)) { Native.Press("Esc"); Thread.Sleep(120); }
            host.Typing(text, text.Length * 9); Native.TypeText(text, Policy.SoftBreaks(c.Process), go); bool right = Arrived(text);
            if (!right && alone && c.Process != "CalculatorApp" && go())
            {
                Native.Press("Ctrl+A"); Thread.Sleep(60); Native.TypeText(text, Policy.SoftBreaks(c.Process), go, true); right = Arrived(text);
            }
            string now = Desktop.FocusedText(); written = alone ? now ?? text : old + text; // this text is Pilot's own, so it may change it later without asking
            return right ? "ok" : "ok, but the field does not show exactly this text. Check it.";
        }
        // True as well when the field cannot be read or is empty again, for example after Enter sent it.
        static bool Arrived(string text)
        {
            for (int i = 0; i < 8; i++)
            {
                string now = Desktop.FocusedText(); if (string.IsNullOrWhiteSpace(now) || Plain(now).Contains(Plain(text))) return true;
                Thread.Sleep(80);
            }
            return false;
        }

        static string Plain(string s) { return Regex.Replace(s, @"\s+", ""); }

        static string Open(string text)
        {
            if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { Desktop.Launch(new Uri(text).AbsoluteUri, ""); return "ok"; }
            if (text.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)) { Desktop.Launch(text, ""); return "ok"; }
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
