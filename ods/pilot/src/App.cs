// Starts Pilot and connects the agent, the bar, the window, the voice and the tray icon.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace WindowFall.Pilot
{
    static class Program
    {
        const string Id = "WindowFall.Pilot";
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, "Local\\" + Id, out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + Id + ".Show"))
            {
                if (!first) { show.Set(); return; } // already running: bring it up
                if (Native.Elevated(Native.OwnPid))
                {
                    MessageBox.Show("Start Pilot normally, not as administrator. That way it can never change protected parts of Windows.", "WindowFall Pilot");
                    return;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add((ResourceDictionary)Look.Load("Theme.xaml"));
                var c = new Controller(app);
                ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(c.Main.Open)); }, null, -1, false);
                if (!args.Contains("--hidden")) c.Main.Open();
                app.Run(); GC.KeepAlive(mutex);
            }
        }
    }

    // Notices the owner's own mouse and keyboard, so Pilot waits instead of fighting for them, and stops on Esc Esc.
    class Owner : IDisposable
    {
        delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Hook cb, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        readonly Hook onMouse, onKey; readonly Action stop; Dispatcher thread; int last = Environment.TickCount - 60000, lastEsc = Environment.TickCount - 60000;
        public Owner(Action stopNow)
        {
            stop = stopNow; onMouse = Mouse; onKey = Key; int error = 0;
            using (var ready = new ManualResetEvent(false))
            {
                // Its own thread, so a busy window never makes the mouse or keyboard feel slow.
                var t = new Thread(delegate()
                {
                    IntPtr m = SetWindowsHookEx(14, onMouse, GetModuleHandle(null), 0), k = SetWindowsHookEx(13, onKey, GetModuleHandle(null), 0); if (m == IntPtr.Zero || k == IntPtr.Zero) error = Marshal.GetLastWin32Error();
                    thread = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); UnhookWindowsHookEx(m); UnhookWindowsHookEx(k);
                });
                t.IsBackground = true; t.Start(); ready.WaitOne();
            }
            if (error != 0) { Dispose(); throw new System.ComponentModel.Win32Exception(error); }
        }
        IntPtr Mouse(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && (Marshal.ReadInt32(l, 12) & 1) == 0) last = Environment.TickCount; // flag 1 = sent by a program
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }
        IntPtr Key(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && (Marshal.ReadInt32(l, 8) & 0x10) == 0) // 0x10 = sent by a program
            {
                int now = Environment.TickCount; last = now;
                if (Marshal.ReadInt32(l) == 0x1B && ((int)w == 0x101 || (int)w == 0x105)) { if (unchecked(now - lastEsc) < 700) stop(); lastEsc = now; } // counted when the key comes up, so holding it does nothing
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }
        public int IdleMs { get { return unchecked(Environment.TickCount - last); } }
        public void Dispose() { thread.BeginInvokeShutdown(DispatcherPriority.Send); }
    }

    class Controller : IHost
    {
        const int HotShow = 1, HotStop = 2, OwnerPauseMs = 350;
        readonly Application app; readonly Forms.NotifyIcon tray; readonly HwndSource keys; readonly Claude claude; readonly Agent agent; readonly Ghost ghost; readonly Marker marker = new Marker();
        public readonly Settings Settings; public readonly History History; public readonly Voice Voice; public readonly MainView Main; public readonly OverlayView Bar;
        public TaskRecord Current; public bool Busy { get { return run != null; } } public bool Asking { get; private set; }
        CancellationTokenSource run; Owner owner; bool spoken, allowed, waitingForSignIn; string answer; Account account = new Account { Installed = true };
        readonly ManualResetEvent answered = new ManualResetEvent(false); readonly List<string> added = new List<string>();

        public Controller(Application a)
        {
            app = a; Settings = Settings.Load(); History = History.Load(); Look.Apply(Settings); Voice = new Voice(Settings.Microphone); claude = new Claude(Settings); agent = new Agent(Settings, claude, this); ghost = new Ghost();
            var icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            Bar = new OverlayView(this); Main = new MainView(this, Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()));

            keys = new HwndSource(new HwndSourceParameters("Pilot keys") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }); keys.AddHook(OnMessage);
            show = Claim(HotShow, "Space", "P", "W"); Claim(HotStop, "X", "Q", "S", "Z"); Main.Keys(show, Settings.Talk);

            Voice.Partial += delegate(string t) { Later(delegate { if (!Voice.On) return; if (!talking && Busy && !Asking && Quick.Bare(t).Equals("stop", StringComparison.OrdinalIgnoreCase)) { Voice.Forget(); Bar.Partial(""); Stop(); return; } if (Main.HasKeyboard && !talking) Main.Partial(t); else Bar.Partial(t); }); };
            Voice.Heard += delegate(string t) { Later(delegate { quietSince = DateTime.Now; if (Main.HasKeyboard) Main.Partial(""); else Bar.Partial(""); if (!Voice.On) return; bool one = once; if (one) Voice.Stop(); Heard(t, one); }); };
            Voice.Trouble += delegate(string t) { Later(delegate { Notice(t); }); }; Voice.Changed += delegate { Later(delegate { Bar.Refresh(); Main.Refresh(); }); };

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open the bar", null, delegate { Bar.Open(true); }); menu.Items.Add("Open the Pilot window", null, delegate { Main.Open(); }); menu.Items.Add("Settings", null, delegate { Main.ShowSettings(); });
            menu.Items.Add("Stop the current task", null, delegate { Stop(); }); menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit", null, delegate { Quit(); });
            tray = new Forms.NotifyIcon { Icon = icon, Text = "WindowFall Pilot", Visible = true, ContextMenuStrip = menu };
            tray.MouseClick += delegate(object o, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) Main.Open(); };
            talk = new TalkKey(Settings.Talk); talk.Down += delegate { Later(TalkDown); }; talk.Up += delegate { Later(TalkUp); }; talk.Cancel += delegate { Later(TalkCancel); };
            talk.DoubleTap += delegate { Later(delegate { if (!Settings.HandsFree && !Voice.On) return; ToggleVoice(); once = false; if (Voice.On) Bar.Open(false); else if (!Busy) Bar.RestIn(1); }); };
            SystemEvents.SessionSwitch += delegate(object o, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionLock) Later(delegate { Voice.Stop(); Stop(); }); };
            var quiet = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) }; quiet.Tick += delegate { if (Voice.On && !talking && !Busy && (DateTime.Now - quietSince).TotalMinutes > 5) Voice.Stop(); }; quiet.Start();
            SystemEvents.UserPreferenceChanged += delegate { Later(delegate { if (Settings.Theme == "system") Restyle(); }); };
            claude.Saying = delegate(string t) { Later(delegate { if (Busy) Bar.Stream(t); }); }; Bar.Begin();
            Main.Account(new Account { Installed = true, SignedIn = true }, false); CheckAccount(); ThreadPool.QueueUserWorkItem(delegate { Apps.Names(); });
        }

        // Takes the first Ctrl+Alt shortcut that no other app uses.
        string Claim(int id, params string[] names)
        {
            foreach (var k in names)
            {
                if (!Native.RegisterHotKey(keys.Handle, id, 0x4003, k == "Space" ? 0x20u : (uint)k[0])) continue;
                Policy.OwnKeys.Add("ctrl+alt+" + k.ToLowerInvariant()); return "Ctrl+Alt+" + k;
            }
            return null;
        }
        IntPtr OnMessage(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg != 0x0312) return IntPtr.Zero; handled = true;
            if ((int)w == HotStop) Stop(); else if (Bar.Shown && Bar.HasKeyboard) Bar.Hide(); else { Bar.Open(true); Warm(); }
            return IntPtr.Zero;
        }
        void Later(Action a) { app.Dispatcher.BeginInvoke(a); }
        void Ui(Action a) { app.Dispatcher.Invoke(a); }

        // ---- account ----
        async void CheckAccount() { account = await Task.Run(delegate { return Claude.Check(); }); if (!waitingForSignIn) Main.Account(account, false); Warm(); }
        public async void SignIn()
        {
            if (!account.Installed) { Process.Start("https://claude.com/claude-code"); return; }
            var p = Claude.SignIn(); if (waitingForSignIn) return; waitingForSignIn = true; Main.Account(new Account { Installed = true }, true);
            for (int i = 0; i < 150 && waitingForSignIn; i++) // five minutes
            {
                await Task.Delay(2000); account = await Task.Run(delegate { return Claude.Check(); });
                if (account.SignedIn && p.HasExited) break;
            }
            waitingForSignIn = false; p.Dispose(); claude.Dispose(); Main.Account(account, false); if (account.SignedIn) { Warm(); Main.Open(); }
        }
        public void Warm() { if (account.SignedIn && !Busy) ThreadPool.QueueUserWorkItem(delegate { claude.Warm(); }); }

        // ---- settings and history ----
        void Restyle() { Look.Apply(Settings); Main.Dress(); Bar.Refresh(); }
        public void SettingsChanged()
        {
            Settings.Save(); talk.Name = Settings.Talk; Voice.Mic.Choice = Settings.Microphone; Main.Keys(show, Settings.Talk); Restyle(); Bar.SettingChanged(); if (!Busy) { claude.Dispose(); Warm(); }
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                if (Settings.StartWithWindows) k.SetValue("WindowFall Pilot", "\"" + Assembly.GetExecutingAssembly().Location + "\" --hidden"); else k.DeleteValue("WindowFall Pilot", false);
        }
        public void ClearHistory() { if (Busy) return; History.Tasks.Clear(); History.Save(); NewTask(); Main.Select(null); Main.ShowSettings(); }
        public void NewTask() { Current = null; agent.Forget(); Bar.Set(Face.Input, ""); marker.Clear(); }
        void Note(string kind, string text, string note = "")
        {
            var e = new Entry { Kind = kind, Text = text, Note = note }; Current.Items.Add(e); Main.Added(Current, e);
        }
        void Notice(string text) { if (Main.Visible) MessageBox.Show(text, "Pilot"); else { Bar.Set(Face.Answer, text); Bar.Open(false); } }

        // ---- voice ----
        bool once; // the microphone button takes one request and then stops listening
        public void ToggleVoice() { once = true; if (Voice.On) Voice.Stop(); else { Voice.Quiet(); quietSince = DateTime.Now; Voice.Start(true); Warm(); CheckMicrophone(); } }
        public string TalkHint { get { return Settings.Talk == "off" ? "Click to type" : "Hold " + (Settings.Talk == "rightctrl" ? "right Ctrl" : Settings.Talk == "rightshift" ? "right Shift" : "F8") + " and talk, or click to type"; } }
        public void CursorOnTop() { ghost.Top(); }

        // Hold the key, talk, let go.
        readonly TalkKey talk; readonly string show; bool talking, openedByTalk; DateTime quietSince;
        async void TalkDown()
        {
            if (Voice.On) return; // hands-free already listens
            talking = true; Voice.Quiet(); Voice.Start(false); Warm();
            await Task.Delay(170); if (!talking) return; // it was a tap or a shortcut
            openedByTalk = !Bar.Shown; if (!Busy) Bar.Set(Face.Input, ""); Bar.Open(false); CheckMicrophone();
        }
        void TalkUp()
        {
            if (!talking) return;
            Voice.Finish(delegate(string t) { Later(delegate
            {
                if (!talking) return; talking = false; Bar.Partial("");
                if (t.Trim().Length > 0) Heard(t, true); else { Bar.Hint(Voice.Mic.Silent ? Silent : "I did not hear any words. Hold the key while you talk."); if (!Busy) Bar.RestIn(4); }
            }); });
        }
        void TalkCancel() { if (!talking) return; talking = false; Voice.Stop(); Bar.Partial(""); if (openedByTalk && !Busy) Bar.Hide(); openedByTalk = false; }
        // A muted microphone sends pure silence. Without this, Pilot would seem to ignore the owner.
        async void CheckMicrophone()
        {
            for (int i = 0; i < 30 && !Voice.Mic.Silent; i++) { await Task.Delay(100); if (!Voice.On) return; } if (!Voice.Mic.Silent) return;
            Bar.Hint(Silent); Main.Hint(Silent);
        }
        const string Silent = "Your microphone is silent. Is it muted?";
        void Heard(string t, bool byKey)
        {
            string plain = Quick.Bare(t).ToLowerInvariant(); bool named = Quick.Named(t);
            if (plain == "stop listening") { Voice.Stop(); return; }
            if (plain == "stop" || plain == "stop it" || plain == "cancel" || plain == "never mind") { if (Busy) Stop(); else Voice.Stop(); return; }
            if (plain.Length == 0 || (!byKey && !named)) return;
            if (approving) return; // a voice in the room must never approve a step
            Submit(named ? Quick.Bare(t) : t, true);
        }

        // ---- running a task ----
        bool approving;
        public async void Submit(string text, bool byVoice)
        {
            if (quitting) return;
            if (Asking) { Note("you", text); answer = text; answered.Set(); return; }
            if (Busy) { lock (added) added.Add(text); Note("you", text); if (approving) Decide(false); else Bar.Doing("Got it: " + text); return; } // something else instead of the step that waits for a yes
            if (!account.SignedIn && Quick.Parse(text) == null) { Main.Open(); return; }
            Voice.Quiet(); spoken = byVoice; marker.Clear(); lock (added) added.Clear();
            if (Current == null) { Current = new TaskRecord { Title = text.Length > 80 ? text.Substring(0, 80) : text, Started = DateTime.Now }; History.Tasks.Insert(0, Current); }
            doing = "Working"; run = new CancellationTokenSource(); var ct = run.Token; Note("you", text); Main.Select(Current); Main.Refresh();
            Main.Hide(); Bar.Started(); Bar.Set(Face.Working, Quick.Parse(text) == null ? "Looking at your screen" : "On it"); Bar.Open(false);
            string result, kind = "answer";
            Native.timeBeginPeriod(1); // short waits are really short
            try { owner = new Owner(delegate { Later(Stop); }); ghost.Show(); result = await Task.Run(delegate { return agent.Run(text, ct); }); }
            catch (OperationCanceledException) { result = "Stopped."; kind = "stopped"; }
            catch (SignInException) { result = "Pilot is not signed in to Claude. Open the Pilot window and choose Sign in."; kind = "problem"; CheckAccount(); }
            catch (PilotException e) { result = e.Message; kind = "problem"; }
            catch (Exception e) // the last stop: show it and keep the details
            {
                File.AppendAllText(Settings.FileIn("errors.log"), DateTime.Now.ToString("s") + " " + e + "\r\n");
                result = "Something went wrong: " + e.Message + " Details are in " + Settings.FileIn("errors.log"); kind = "problem";
            }
            if (owner != null) owner.Dispose(); owner = null; ghost.Hide(); run.Dispose(); run = null; Asking = approving = false; Native.timeEndPeriod(1); if (account.SignedIn && !quitting) { var renew = claude.Renewal(); ThreadPool.QueueUserWorkItem(delegate { try { renew(); } catch (PilotException) { } }); } // the next task reports a problem
            Note(kind, result); History.Save(); if (quitting) return; Bar.Set(Face.Answer, result); Bar.Open(false); Main.Refresh(); Bar.RestIn(10 + result.Length / 14);
            if (kind == "answer" && agent.WasQuick) { var record = Current; await Task.Delay(1500); if (!Busy && !Voice.On && !Bar.HasKeyboard && Current == record) Bar.Hide(); return; } // nothing to read, so it leaves by itself
            if (kind != "stopped" && spoken && Settings.Speak) Voice.Say(result);
        }
        public void Stop() { Voice.Quiet(); if (run != null) { run.Cancel(); answered.Set(); } }
        // Closing Pilot ends everything: the task, the microphone, the shortcuts, Claude and any command that still runs.
        bool quitting;
        public async void Quit()
        {
            if (quitting) return; quitting = true; allowed = false; Stop(); Voice.Stop(); tray.Visible = false; Main.Hide(); Bar.Gone(); ghost.Hide(); marker.Clear();
            for (int i = 0; i < 30 && Busy; i++) await Task.Delay(50); // a cancelled task tidies up after itself
            History.Save(); claude.Dispose(); tray.Dispose(); Process.GetCurrentProcess().Kill(); // at once: an orderly exit waits seconds for the speech engine, and nothing is left to save
        }
        public void Decide(bool yes) { allowed = yes; answered.Set(); }

        // ---- IHost: called from the working thread ----
        public void Status(string t) { Ui(delegate { if (t == "Thinking") { Bar.Think(); ghost.Think(true); } else { ghost.Think(false); Bar.Act(t); } }); }
        string doing = "Working";
        public void Say(string t) { Ui(delegate { doing = t; Bar.Set(Face.Working, t); Note("say", t); }); }
        public void StepDone(string what, string result, bool ok)
        {
            bool output = result.StartsWith("output: ") || result.StartsWith("exit code"); if (output && ok && result.StartsWith("output: ")) result = result.Substring(8); if (result.StartsWith("failed: ")) result = char.ToUpper(result[8]) + result.Substring(9);
            Ui(delegate { Note(ok ? "step" : "failed", Desktop.Short(what, 300).Replace("\\n", "\n"), !ok || output ? Desktop.Short(result, 400).Replace("\\\\n", "\n").Replace("\\n", "\n") : ""); });
        }
        public bool Approve(string what, string reason)
        {
            answered.Reset(); allowed = false;
            Ui(delegate { approving = true; Bar.Approval(what, reason.Length > 0 ? reason : "You chose to approve every step."); Bar.Open(false); System.Media.SystemSounds.Asterisk.Play(); }); // never takes the keyboard, so typing elsewhere cannot approve a step
            answered.WaitOne(); Ui(delegate { approving = false; Bar.Set(Face.Working, allowed ? doing : "OK, leaving that out"); }); return allowed;
        }
        public string Ask(string question)
        {
            answered.Reset(); answer = "";
            Ui(delegate { Asking = true; Note("answer", question); Bar.Set(Face.Question, question); Bar.Open(false); Main.Refresh(); if (spoken && Settings.Speak) Voice.Say(question); else System.Media.SystemSounds.Asterisk.Play(); });
            answered.WaitOne(); Ui(delegate { Asking = false; Bar.Set(Face.Working, "Working"); Main.Refresh(); }); return answer;
        }
        public List<string> Added() { lock (added) { var l = added.ToList(); added.Clear(); return l; } }
        public void MoveTo(int x, int y)
        {
            using (var there = new ManualResetEvent(false)) { Ui(delegate { ghost.MoveTo(x, y, Settings.GlideMs, there); }); there.WaitOne(3000); }
        }
        public void Typing(string text, int ms) { Ui(delegate { ghost.Type(text, ms); }); }
        public void Clicked() { Ui(delegate { ghost.Click(); }); }
        public void PointOut(Rect box, string note) { Ui(delegate { marker.Show(box, note); }); }
        public void ClearPoint() { Ui(delegate { marker.Clear(); }); }
        public void MakeRoom() { Ui(delegate { Bar.MoveAside(); }); }
        public void WaitForOwner()
        {
            Func<bool> wait = delegate { return owner.IdleMs < OwnerPauseMs || (owner.IdleMs < 15000 && Bar.Writing); }; // a half-written change must not end up in another app
            if (!wait()) return; Ui(delegate { Bar.Doing("Waiting while you use the mouse or keyboard"); });
            while (wait() && !run.IsCancellationRequested) Thread.Sleep(50);
        }
    }
}
