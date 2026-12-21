// The window, tray icon, hotkeys and approvals.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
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
                    MessageBox.Show("Please start Pilot normally, not as administrator. That way it can never change protected parts of Windows.", "WindowFall Pilot");
                    return;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var ui = new PilotWindow(app);
                ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(ui.Open)); }, null, -1, false);
                if (!args.Contains("--hidden")) ui.Open();
                app.Run();
                GC.KeepAlive(mutex);
            }
        }
    }

    // Notices when the owner moves the mouse, so Pilot can wait instead of fighting for it.
    class OwnerMouse : IDisposable
    {
        delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct Info { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Hook cb, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        readonly Hook callback; readonly Dispatcher thread; int last = Environment.TickCount - 60000;
        public OwnerMouse()
        {
            callback = OnMouse; Dispatcher d = null; int error = 0;
            using (var ready = new ManualResetEvent(false))
            {
                // Its own thread, so a busy window never makes the mouse feel slow.
                var t = new Thread(delegate()
                {
                    IntPtr h = SetWindowsHookEx(14, callback, GetModuleHandle(null), 0); if (h == IntPtr.Zero) error = Marshal.GetLastWin32Error();
                    d = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); UnhookWindowsHookEx(h);
                });
                t.IsBackground = true; t.Start(); ready.WaitOne();
            }
            thread = d;
            if (error != 0) { Dispose(); throw new System.ComponentModel.Win32Exception(error); }
        }
        IntPtr OnMouse(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && (((Info)Marshal.PtrToStructure(l, typeof(Info))).Flags & 1) == 0) last = Environment.TickCount; // flag 1 = sent by a program
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }
        public int IdleMs { get { return unchecked(Environment.TickCount - last); } }
        public void Dispose() { thread.BeginInvokeShutdown(DispatcherPriority.Send); }
    }

    class PilotWindow : IHost
    {
        const int HotShow = 1, HotStop = 2;
        readonly Application app; readonly Window win; readonly Settings settings; readonly Forms.NotifyIcon tray; readonly Window ring;
        Agent agent; CancellationTokenSource run; OwnerMouse mouse; IntPtr handle, ringHandle; TextBlock openResult; Ellipsis openMark;
        readonly ManualResetEvent answered = new ManualResetEvent(false); bool allowed, asking; string answer;
        class Ellipsis { public TextBlock Mark; }

        T Get<T>(string name) where T : class { return (T)win.FindName(name); }
        Brush Color(string key) { return (Brush)win.FindResource(key); }
        TextBox Input { get { return Get<TextBox>("Input"); } }

        public PilotWindow(Application a)
        {
            app = a; settings = Settings.Load();
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml")) win = (Window)XamlReader.Load(s);
            string exe = Assembly.GetExecutingAssembly().Location;
            var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
            win.Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());

            win.SourceInitialized += delegate
            {
                handle = new WindowInteropHelper(win).Handle;
                int round = 2, dark = 1; Native.DwmSetWindowAttribute(handle, 33, ref round, 4); Native.DwmSetWindowAttribute(handle, 20, ref dark, 4);
                HwndSource.FromHwnd(handle).AddHook(OnMessage);
                string show = Claim(HotShow, "Space", "P", "W"), stop = Claim(HotStop, "X", "Q", "S", "Z");
                Get<TextBlock>("Keys").Text = stop == null ? "Stop: use the button" : "Stop: " + stop;
                Get<Button>("HideButton").ToolTip = show == null ? "Hide (the tray icon shows Pilot again)" : "Hide (" + show + " shows Pilot again)";
            };
            win.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e) { e.Cancel = true; win.Hide(); };
            Get<Grid>("Header").MouseLeftButtonDown += delegate { win.DragMove(); };
            Get<Button>("HideButton").Click += delegate { win.Hide(); };
            Get<Button>("SettingsButton").Click += delegate { OpenSettings(); };
            Get<Button>("CancelSettings").Click += delegate { Show("SettingsPanel", false); };
            Get<Button>("SaveSettings").Click += delegate { SaveSettings(); };
            Get<Button>("YesButton").Click += delegate { Decide(true); };
            Get<Button>("NoButton").Click += delegate { Decide(false); };
            Get<Button>("GoButton").Click += delegate { Go(); };
            Get<Button>("MicButton").Click += delegate { Input.Focus(); Native.Press("Win+H"); };
            foreach (var n in new[] { "Idea1", "Idea2", "Idea3" }) { var b = Get<Button>(n); b.Click += delegate { Input.Text = (string)b.Content; Go(); }; }
            Input.TextChanged += delegate { Show("Hint", Input.Text.Length == 0); };
            Input.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; if (run == null || asking) Go(); } };

            // A click-through outline around the thing Pilot is about to use.
            ring = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false, Left = -9999, Top = -9999, Width = 10, Height = 10,
                Content = new Border { BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(8), BorderBrush = Color("AccentSoft") } };
            ring.SourceInitialized += delegate { ringHandle = new WindowInteropHelper(ring).Handle; Native.SetWindowLong(ringHandle, -20, Native.GetWindowLong(ringHandle, -20) | 0x80020 | 0x80 | 0x8000000); };

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open Pilot", null, delegate { Open(); });
            menu.Items.Add("Stop the current task", null, delegate { Stop(); });
            menu.Items.Add("Quit", null, delegate { Stop(); tray.Visible = false; app.Shutdown(); });
            tray = new Forms.NotifyIcon { Icon = icon, Text = "WindowFall Pilot", Visible = true, ContextMenuStrip = menu };
            tray.MouseClick += delegate(object o, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) Open(); };

            new WindowInteropHelper(win).EnsureHandle(); Place(true);
            agent = new Agent(settings, this);
            ShowWhere(); FindModel();
        }

        // Takes the first Ctrl+Alt shortcut that no other app uses.
        string Claim(int id, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (!Native.RegisterHotKey(handle, id, 0x4003, k == "Space" ? 0x20u : (uint)k[0])) continue;
                Policy.OwnKeys.Add("ctrl+alt+" + k.ToLowerInvariant()); return "Ctrl+Alt+" + k;
            }
            return null;
        }

        void Show(string name, bool on) { Get<UIElement>(name).Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        void Place(bool right) { var w = SystemParameters.WorkArea; win.Left = right ? w.Right - win.Width - 16 : w.Left + 16; win.Top = w.Bottom - win.Height - 16; }
        public void Open() { win.Show(); win.Activate(); Input.Focus(); }
        IntPtr OnMessage(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg != 0x0312) return IntPtr.Zero;
            handled = true;
            if ((int)w == HotStop) Stop(); else if (win.IsVisible && win.IsActive) win.Hide(); else Open();
            return IntPtr.Zero;
        }

        // ---- model and settings ----
        void ShowWhere()
        {
            Uri u; string host = Uri.TryCreate(settings.Server, UriKind.Absolute, out u) ? u.Host : settings.Server;
            Get<TextBlock>("Where").Text = (settings.IsLocal ? "On this PC" : "Sent to " + host) + (settings.Model.Length > 0 ? " · " + settings.Model : "");
        }
        async void FindModel()
        {
            if (settings.Model.Length > 0) return;
            SetStatus("Looking for a model", "Warn");
            var client = new ModelClient(settings);
            try
            {
                settings.Model = ModelClient.Choose(await Task.Run(delegate { return client.Models(CancellationToken.None); }));
                if (settings.Model.Length == 0) { SetStatus("No model found", "Bad"); AddNote("No model is installed. Add one in Ollama, for example bonsai-2:27b, then reopen Settings.", "Warn"); return; }
                settings.Save(); ShowWhere(); SetStatus("Ready", "Good");
            }
            catch (WebException e) { SetStatus("No model server", "Bad"); AddNote(Explain(e), "Bad"); }
        }
        string Explain(WebException e)
        {
            var r = e.Response as HttpWebResponse;
            if (r == null) return "Pilot cannot reach the model server at " + settings.Server + ". " + (settings.IsLocal ? "Open Ollama, then try again." : "Check the address in Settings.");
            using (var s = new StreamReader(r.GetResponseStream()))
                return "The model server answered with an error (" + (int)r.StatusCode + "): " + Desktop.Short(s.ReadToEnd(), 200) + ". Check the model in Settings.";
        }
        async void OpenSettings()
        {
            if (run != null) return;
            Get<TextBox>("ServerBox").Text = settings.Server; Get<ComboBox>("ModelBox").Text = settings.Model; Get<PasswordBox>("KeyBox").Password = settings.GetKey();
            Get<CheckBox>("EveryStep").IsChecked = settings.AskEveryStep; Get<CheckBox>("Startup").IsChecked = settings.StartWithWindows;
            Get<TextBlock>("SettingsNote").Text = "What Pilot reads on screen goes to this server. With a server on this PC, it stays here.";
            Show("SettingsPanel", true);
            var client = new ModelClient(settings);
            try { Get<ComboBox>("ModelBox").ItemsSource = await Task.Run(delegate { return client.Models(CancellationToken.None); }); Get<ComboBox>("ModelBox").Text = settings.Model; }
            catch (WebException e) { Get<TextBlock>("SettingsNote").Text = Explain(e); }
        }
        void SaveSettings()
        {
            string server = Get<TextBox>("ServerBox").Text.Trim(), bad = Settings.CheckServer(server);
            if (bad != null) { Get<TextBlock>("SettingsNote").Text = bad; Get<TextBox>("ServerBox").Focus(); return; }
            settings.Server = server; settings.Model = Get<ComboBox>("ModelBox").Text.Trim(); settings.SetKey(Get<PasswordBox>("KeyBox").Password);
            settings.AskEveryStep = Get<CheckBox>("EveryStep").IsChecked == true; settings.StartWithWindows = Get<CheckBox>("Startup").IsChecked == true;
            settings.Save();
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                if (settings.StartWithWindows) k.SetValue("WindowFall Pilot", "\"" + Assembly.GetExecutingAssembly().Location + "\" --hidden"); else k.DeleteValue("WindowFall Pilot", false);
            agent = new Agent(settings, this); Show("SettingsPanel", false); ShowWhere(); FindModel();
        }

        // ---- running a task ----
        async void Go()
        {
            string text = Input.Text.Trim();
            if (asking) { if (text.Length == 0) return; Input.Text = ""; Bubble(text); answer = text; answered.Set(); return; }
            if (run != null) { Stop(); return; }
            if (text.Length == 0) { Input.Focus(); return; }
            Input.Text = ""; Show("Empty", false); Bubble(text); Running(true);
            run = new CancellationTokenSource(); var ct = run.Token;
            try
            {
                mouse = new OwnerMouse(); ring.Show();
                AddNote(await Task.Run(delegate { return agent.Run(text, ct); }), "Text"); SetStatus("Ready", "Good");
            }
            catch (OperationCanceledException) { AddNote("Stopped.", "Muted"); SetStatus("Stopped", "Warn"); }
            catch (WebException e) { AddNote(Explain(e), "Bad"); SetStatus("Model problem", "Bad"); }
            catch (Exception e) // the window is the last stop: show it and keep the details
            {
                Directory.CreateDirectory(Settings.Folder); File.AppendAllText(Path.Combine(Settings.Folder, "errors.log"), DateTime.Now.ToString("s") + " " + e + "\r\n");
                AddNote("Something went wrong: " + e.Message + " Details are in " + Path.Combine(Settings.Folder, "errors.log"), "Bad"); SetStatus("Error", "Bad");
            }
            finally { if (mouse != null) mouse.Dispose(); mouse = null; ring.Hide(); run.Dispose(); run = null; asking = false; Show("ApprovalCard", false); Running(false); }
        }
        void Running(bool on)
        {
            var b = Get<Button>("GoButton"); b.Content = on ? "\uE71A" : "\uE724"; b.ToolTip = on ? "Stop" : "Start"; AutomationProperties.SetName(b, on ? "Stop" : "Start");
            Get<TextBlock>("Hint").Text = on ? "Pilot is working" : "Tell Pilot what to do"; Input.IsReadOnly = on; Get<Button>("SettingsButton").IsEnabled = !on;
        }
        void Stop() { if (run != null) { run.Cancel(); answered.Set(); } }
        void Decide(bool yes) { allowed = yes; Show("ApprovalCard", false); answered.Set(); }

        // ---- the conversation ----
        void Append(UIElement e) { Show("Empty", false); Get<StackPanel>("Log").Children.Add(e); Get<ScrollViewer>("Scroll").ScrollToEnd(); }
        void Bubble(string t) { Append(new Border { Background = Color("Accent"), CornerRadius = new CornerRadius(12, 12, 3, 12), Padding = new Thickness(13, 9, 13, 10), Margin = new Thickness(40, 12, 4, 10), HorizontalAlignment = HorizontalAlignment.Right, Child = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White } }); }
        void AddNote(string t, string color)
        {
            Append(new Border { Background = Color("Card"), BorderBrush = Color("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(13, 10, 13, 11), Margin = new Thickness(0, 8, 24, 8), HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBox { Text = t, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Foreground = Color(color) } });
        }
        void SetStatus(string t, string color) { Get<TextBlock>("Status").Text = t; Get<System.Windows.Shapes.Ellipse>("Dot").Fill = Color(color); }
        void Ui(Action a) { win.Dispatcher.Invoke(a); }

        // ---- IHost: called from the working thread ----
        public void Status(string t) { Ui(delegate { SetStatus(t, t.StartsWith("Waiting") ? "Warn" : "AccentSoft"); }); }
        public void StepStarted(string what, string why)
        {
            Ui(delegate
            {
                var g = new Grid { Margin = new Thickness(2, 5, 0, 5) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                openMark = new Ellipsis { Mark = new TextBlock { Text = "\uE712", FontFamily = (FontFamily)win.FindResource("Icons"), FontSize = 13, Foreground = Color("AccentSoft"), Margin = new Thickness(0, 3, 0, 0) } };
                var s = new StackPanel(); Grid.SetColumn(s, 1);
                s.Children.Add(new TextBlock { Text = why.Length > 0 ? why : what, TextWrapping = TextWrapping.Wrap });
                openResult = new TextBlock { Text = Desktop.Short(what, 160), TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Color("Muted"), Margin = new Thickness(0, 2, 0, 0) };
                s.Children.Add(openResult); g.Children.Add(openMark.Mark); g.Children.Add(s); Append(g);
            });
        }
        public void StepFinished(string result, bool ok)
        {
            Ui(delegate
            {
                openMark.Mark.Text = ok ? "\uE73E" : "\uE711"; openMark.Mark.Foreground = Color(ok ? "Good" : "Bad");
                if (!ok || result.StartsWith("output") || result.StartsWith("exit")) openResult.Text += "\n" + Desktop.Short(result, 300).Replace("\\n", "\n");
                Get<ScrollViewer>("Scroll").ScrollToEnd();
            });
        }
        public bool Approve(string what, string reason)
        {
            answered.Reset(); allowed = false;
            Ui(delegate
            {
                Get<TextBlock>("ApprovalWhat").Text = what; Get<TextBlock>("ApprovalReason").Text = reason.Length > 0 ? reason : "You chose to approve every step.";
                Show("ApprovalCard", true); Surface(); Get<ScrollViewer>("Scroll").ScrollToEnd();
            });
            answered.WaitOne(); return allowed;
        }
        public string Ask(string question)
        {
            answered.Reset(); answer = "";
            Ui(delegate { AddNote(question, "Warn"); asking = true; Input.IsReadOnly = false; Get<TextBlock>("Hint").Text = "Your answer"; Surface(); });
            answered.WaitOne();
            Ui(delegate { asking = false; Running(run != null); });
            return answer;
        }
        // Shows Pilot without taking the keyboard, so typing elsewhere can never approve a step.
        void Surface() { if (!win.IsVisible) { win.ShowActivated = false; win.Show(); win.ShowActivated = true; } System.Media.SystemSounds.Asterisk.Play(); }
        public void Highlight(Rect b)
        {
            Ui(delegate { Native.SetWindowPos(ringHandle, new IntPtr(-1), (int)b.X - 5, (int)b.Y - 5, (int)b.Width + 10, (int)b.Height + 10, 0x10); });
        }
        public void MakeRoom(int x, int y) { Ui(delegate { Native.RECT r; Native.GetWindowRect(handle, out r); Place((r.Left + r.Right) / 2 < SystemParameters.WorkArea.Width / 2); }); }
        public void WaitForOwner()
        {
            if (mouse.IdleMs < 900) Status("Waiting for you to finish with the mouse");
            while (mouse.IdleMs < 900 && !run.IsCancellationRequested) Thread.Sleep(60);
        }
    }
}
