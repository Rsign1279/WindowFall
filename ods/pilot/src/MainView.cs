// The app window: start a task, follow it, look back at old ones, and change settings.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace WindowFall.Pilot
{
    class MainView
    {
        static readonly string[] Ideas = { "Summarise this window", "Find my biggest downloads", "Show me how to change my wallpaper" };
        readonly Window win; readonly Controller app; readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        IntPtr handle, thumb, source; bool settings, filling; TaskRecord shown;
        T Get<T>(string n) where T : class { return (T)win.FindName(n); }
        TextBox Input { get { return Get<TextBox>("Input"); } }

        [StructLayout(LayoutKind.Sequential)] struct Props { public int Flags; public Native.RECT Dest, Source; public byte Opacity; public int Visible, ClientOnly; }
        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr id);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr id);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr id, ref Props p);
        [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr id, out Native.POINT size);

        public MainView(Controller c, ImageSource icon)
        {
            app = c; win = (Window)Look.Load("Main.xaml"); win.Icon = icon;
            WindowChrome.SetWindowChrome(win, new WindowChrome { CaptionHeight = 48, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            foreach (Button b in Get<StackPanel>("Caption").Children) WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            win.SourceInitialized += delegate { handle = new WindowInteropHelper(win).Handle; Dress(); };
            win.StateChanged += delegate { Get<Grid>("Root").Margin = new Thickness(win.WindowState == WindowState.Maximized ? 7 : 0); Get<Button>("MaxButton").Content = win.WindowState == WindowState.Maximized ? "\uE923" : "\uE922"; };
            win.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e) { e.Cancel = true; win.Hide(); };
            Get<Button>("MinButton").Click += delegate { win.WindowState = WindowState.Minimized; }; Get<Button>("CloseButton").Click += delegate { win.Hide(); };
            Get<Button>("MaxButton").Click += delegate { win.WindowState = win.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };

            Get<Button>("NewTask").Click += delegate { if (!app.Busy) app.NewTask(); settings = false; Select(app.Busy ? app.Current : null); Input.Focus(); };
            Get<Button>("SettingsButton").Click += delegate { settings = !settings; if (settings) Fill(); Pages(); };
            Get<Button>("Go").Click += delegate { if (app.Busy && !app.Asking) app.Stop(); else Send(); }; Get<Button>("Mic").Click += delegate { app.ToggleVoice(); };
            Input.TextChanged += delegate { Get<TextBlock>("Hint").Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; if (Input.Text.Length > 0) app.Warm(); };
            Input.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Send(); } };
            Get<Button>("SignInButton").Click += delegate { app.SignIn(); }; Get<Button>("AccountButton").Click += delegate { app.SignIn(); };
            foreach (var text in Ideas)
            {
                string t = text; var b = new Button { Content = t, Height = 36, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 8) };
                AutomationProperties.SetName(b, t); b.Click += delegate { app.Submit(t, false); }; Get<WrapPanel>("Ideas").Children.Add(b);
            }
            Get<Border>("View").SizeChanged += delegate { Frame(); }; watch.Tick += delegate { Watch(); }; win.IsVisibleChanged += delegate { if (win.IsVisible) watch.Start(); else { watch.Stop(); Drop(); } };
            WireSettings(); Tasks(); Select(null);
        }

        public bool Visible { get { return win.IsVisible && win.WindowState != WindowState.Minimized; } }
        public bool HasKeyboard { get { return win.IsActive; } }
        public void Open() { win.Show(); if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal; win.Activate(); if (!settings) Input.Focus(); Watch(); }
        public void Hide() { win.Hide(); }
        public void Hint(string t) { Get<TextBlock>("Hint").Text = t; }
        public void Dress()
        {
            int round = 2, dark = Look.Dark ? 1 : 0; Native.DwmSetWindowAttribute(handle, 33, ref round, 4); Native.DwmSetWindowAttribute(handle, 20, ref dark, 4);
        }
        void Send() { string t = Input.Text.Trim(); if (t.Length == 0) { Input.Focus(); return; } Input.Text = ""; if (!app.Busy && shown != app.Current) app.NewTask(); // looking at an old task, or at the start page
            app.Submit(t, false); }
        public void Partial(string t) { Input.Text = t; Input.CaretIndex = t.Length; }
        public void Keys(string show, string talk)
        {
            string key = talk == "rightctrl" ? "right Ctrl" : talk == "rightshift" ? "right Shift" : "F8";
            Get<TextBlock>("KeyLine").Text = (talk == "off" ? "" : "Hold " + key + " and talk" + (show == null ? ". " : ", or press " + show + " to type. ")) + (talk == "off" && show != null ? "Press " + show + " to call Pilot from any app. " : "") + "Press Esc twice to stop it.";
        }

        // ---- a live view of the window Pilot would work in ----
        void Watch()
        {
            if (!Visible || Get<Grid>("Home").Visibility != Visibility.Visible || settings) { Drop(); return; }
            var w = Desktop.Windows().FirstOrDefault(x => !x.Minimized); IntPtr h = w == null ? IntPtr.Zero : w.Handle;
            Get<TextBlock>("ViewTitle").Text = w == null ? "No window is open. Pilot will start from the desktop." : "Pilot starts here: " + w.Title;
            if (h == source && thumb != IntPtr.Zero) { Frame(); return; }
            Drop(); if (h != IntPtr.Zero && DwmRegisterThumbnail(handle, h, out thumb) == 0) { source = h; Frame(); } else thumb = IntPtr.Zero;
        }
        void Drop() { if (thumb != IntPtr.Zero) DwmUnregisterThumbnail(thumb); thumb = source = IntPtr.Zero; }
        void Frame()
        {
            if (thumb == IntPtr.Zero) return; var v = Get<Border>("View"); Native.POINT size; if (v.ActualWidth < 40 || v.ActualHeight < 40 || DwmQueryThumbnailSourceSize(thumb, out size) != 0 || size.X < 1 || size.Y < 1) return;
            var m = PresentationSource.FromVisual(win).CompositionTarget.TransformToDevice; var at = v.TranslatePoint(new Point(0, 0), win); const double pad = 7;
            double w = v.ActualWidth - pad * 2, h = v.ActualHeight - pad * 2, scale = w / size.X; // fills the frame from the top of the window down
            if (scale > 1.15 || size.Y * scale < h) scale = Math.Min(w / size.X, h / size.Y); // small and very wide windows are shown whole
            double tw = size.X * scale, th = Math.Min(h, size.Y * scale), x = at.X + pad + (w - tw) / 2, y = at.Y + pad + (h - th) / 2;
            var p = new Props { Flags = 1 | 2 | 4 | 8, Source = new Native.RECT { Right = size.X, Bottom = (int)(th / scale) }, Opacity = 255, Visible = 1, Dest = new Native.RECT { Left = (int)(x * m.M11), Top = (int)(y * m.M22), Right = (int)((x + tw) * m.M11), Bottom = (int)((y + th) * m.M22) } };
            DwmUpdateThumbnailProperties(thumb, ref p);
        }

        // ---- tasks ----
        public void Tasks()
        {
            var list = Get<StackPanel>("Tasks"); list.Children.Clear(); var all = app.History.Tasks; Get<TextBlock>("NoHistory").Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            string day = null;
            foreach (var item in all)
            {
                var t = item; string d = t.Started.Date == DateTime.Today ? "Today" : t.Started.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : t.Started.ToString("d MMMM");
                if (d != day) { var head = new TextBlock { Text = d, FontSize = 12, Margin = new Thickness(12, day == null ? 0 : 16, 0, 4) }; head.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); list.Children.Add(head); day = d; }
                var b = new Button { Style = (Style)win.FindResource("Row"), Height = 36, Content = new TextBlock { Text = t.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = t == shown && !settings ? FontWeights.SemiBold : FontWeights.Normal } };
                if (t == shown && !settings) b.SetResourceReference(Control.BackgroundProperty, "Panel");
                AutomationProperties.SetName(b, t.Title); b.Click += delegate { settings = false; Select(t); }; list.Children.Add(b);
            }
        }
        public void Select(TaskRecord t)
        {
            shown = t; var log = Get<StackPanel>("Log"); log.Children.Clear(); if (t != null) foreach (var e in t.Items) Draw(e);
            Pages(); Tasks(); Get<ScrollViewer>("LogScroll").ScrollToEnd();
        }
        void Pages()
        {
            Get<Grid>("Work").Visibility = settings ? Visibility.Collapsed : Visibility.Visible; Get<ScrollViewer>("SettingsPage").Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Home").Visibility = shown == null ? Visibility.Visible : Visibility.Collapsed; Get<ScrollViewer>("LogScroll").Visibility = shown == null ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("Hint").Text = shown == null ? "Tell Pilot what to do" : app.Busy ? (app.Asking ? "Your answer" : "Add or change something while Pilot works") : shown == app.Current ? "Ask for something else" : "Start a new task"; Tasks(); if (settings || shown != null) Drop(); else win.Dispatcher.BeginInvoke(new Action(Watch), DispatcherPriority.Loaded);
        }
        public void Added(TaskRecord t, Entry e) { if (t == shown) { Draw(e); Get<ScrollViewer>("LogScroll").ScrollToEnd(); } }
        void Draw(Entry e)
        {
            var log = Get<StackPanel>("Log"); bool step = e.Kind == "step" || e.Kind == "failed";
            if (step)
            {
                var g = new Grid { Margin = new Thickness(0, 3, 0, 3) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                var mark = new TextBlock { Text = e.Kind == "step" ? "\uE73E" : "\uE711", FontFamily = (FontFamily)win.FindResource("Icons"), FontSize = 11, Margin = new Thickness(0, 5, 0, 0) }; mark.SetResourceReference(TextBlock.ForegroundProperty, e.Kind == "step" ? "Muted" : "Bad");
                var text = new TextBlock { Text = e.Text + (e.Note.Length > 0 ? "\n" + e.Note : ""), TextWrapping = TextWrapping.Wrap }; text.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Grid.SetColumn(text, 1); g.Children.Add(mark); g.Children.Add(text); log.Children.Add(g); return;
            }
            bool you = e.Kind == "you", say = e.Kind == "say";
            var box = new TextBox { Text = e.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = you ? 22 : say ? 14 : 16, Margin = new Thickness(-2, you ? (log.Children.Count == 0 ? 0 : 30) : say ? 12 : 16, 0, you ? 6 : say ? 2 : 8) };
            if (you) { box.FontFamily = (FontFamily)win.FindResource("Display"); box.FontWeight = FontWeights.SemiBold; TextOptions.SetTextFormattingMode(box, TextFormattingMode.Ideal); }
            if (e.Kind == "problem") box.SetResourceReference(Control.ForegroundProperty, "Bad"); log.Children.Add(box);
        }
        public void Refresh()
        {
            bool stop = app.Busy && !app.Asking; var go = Get<Button>("Go"); go.Content = stop ? "Stop" : app.Asking ? "Answer" : "Start"; var m = Get<Button>("Mic"); bool on = app.Voice.On;
            m.SetResourceReference(Control.BackgroundProperty, on ? "Pilot" : "Raised"); m.SetResourceReference(Control.ForegroundProperty, on ? "OnPilot" : "Text"); m.ToolTip = on ? "Stop listening" : "Talk to Pilot"; AutomationProperties.SetName(m, (string)m.ToolTip); Pages();
        }

        // ---- account and settings ----
        public void Account(Account a, bool waiting)
        {
            string plan = a.Plan.Length > 0 ? "Claude " + char.ToUpper(a.Plan[0]) + a.Plan.Substring(1) : "Claude";
            Get<TextBlock>("AccountLine").Text = a.SignedIn ? plan : a.Installed ? "Not signed in" : "Claude Code is missing";
            Get<TextBlock>("AccountText").Text = a.SignedIn ? "Signed in with " + plan + ". Pilot's work counts towards that plan's limits." : "Pilot thinks with your Claude subscription, through Claude Code on this PC.";
            Get<Border>("SignInCard").Visibility = a.SignedIn ? Visibility.Collapsed : Visibility.Visible; Get<Border>("Composer").Visibility = Get<WrapPanel>("Ideas").Visibility = a.SignedIn ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("SignInTitle").Text = waiting ? "Finish signing in in your browser" : a.Installed ? "Sign in to Claude" : "Install Claude Code";
            Get<TextBlock>("SignInText").Text = waiting ? "Pilot continues by itself when you are done." : a.Installed ? "Pilot uses your Claude subscription. You sign in once, on Claude's own page." : "Pilot reaches your Claude subscription through it. Install it, then open Pilot again.";
            string label = waiting ? "Open the page again" : a.Installed ? "Sign in" : "Get Claude Code"; Get<Button>("SignInButton").Content = label; Get<Button>("AccountButton").Content = a.SignedIn ? "Switch account" : label;
        }
        void Pick(string name, int count, Func<int> get, Action<int> set)
        {
            for (int i = 0; i < count; i++) { int n = i; Get<RadioButton>(name + i).Checked += delegate { if (!filling) { set(n); app.SettingsChanged(); } }; }
            fill.Add(delegate { Get<RadioButton>(name + Math.Max(0, get())).IsChecked = true; });
        }
        void Flip(string name, Func<bool> get, Action<bool> set)
        {
            var c = Get<CheckBox>(name); RoutedEventHandler h = delegate { if (!filling) { set(c.IsChecked == true); app.SettingsChanged(); } }; c.Checked += h; c.Unchecked += h; fill.Add(delegate { c.IsChecked = get(); });
        }
        readonly List<Action> fill = new List<Action>();
        void WireSettings()
        {
            var s = app.Settings; string[] themes = { "system", "light", "dark" }, places = { "left", "center", "right" }, names = { "Marigold", "Coral", "Sky", "Mint", "Orchid" };
            Pick("Model", 3, delegate { return Array.IndexOf(Settings.Models, s.Model); }, delegate(int i) { s.Model = Settings.Models[i]; }); Pick("Speed", 3, delegate { return s.Speed; }, delegate(int i) { s.Speed = i; });
            Pick("Theme", 3, delegate { return Array.IndexOf(themes, s.Theme); }, delegate(int i) { s.Theme = themes[i]; }); Pick("Place", 3, delegate { return Array.IndexOf(places, s.Place); }, delegate(int i) { s.Place = places[i]; });
            for (int i = 0; i < Settings.Colors.Length; i++)
            {
                string color = Settings.Colors[i]; var r = new RadioButton { GroupName = "c", Style = (Style)win.FindResource("Swatch"), Background = (Brush)new BrushConverter().ConvertFromString(color), ToolTip = names[i] }; AutomationProperties.SetName(r, names[i]);
                r.Checked += delegate { if (!filling) { s.Color = color; app.SettingsChanged(); } }; fill.Add(delegate { r.IsChecked = s.Color == color; }); Get<StackPanel>("Swatches").Children.Add(r);
            }
            Pick("Talk", 4, delegate { return Array.IndexOf(Settings.TalkKeys, s.Talk); }, delegate(int i) { s.Talk = Settings.TalkKeys[i]; }); Flip("OnlyByName", delegate { return s.OnlyByName; }, delegate(bool b) { s.OnlyByName = b; });
            Flip("Speak", delegate { return s.Speak; }, delegate(bool b) { s.Speak = b; }); Flip("EveryStep", delegate { return s.AskEveryStep; }, delegate(bool b) { s.AskEveryStep = b; if (b) { s.FullAccess = false; Refill(); } }); Flip("FullAccess", delegate { return s.FullAccess; }, delegate(bool b) { s.FullAccess = b; if (b) { s.AskEveryStep = false; Refill(); } }); Flip("Startup", delegate { return s.StartWithWindows; }, delegate(bool b) { s.StartWithWindows = b; });
            var text = Get<TextBox>("Instructions"); fill.Add(delegate { text.Text = s.Instructions; }); text.LostKeyboardFocus += delegate { if (text.Text != s.Instructions) { s.Instructions = text.Text; app.SettingsChanged(); } };
            Flip("KeepBar", delegate { return s.KeepBar; }, delegate(bool b) { s.KeepBar = b; });
            fill.Add(delegate // the microphones that are plugged in right now
            {
                var list = Get<StackPanel>("Microphones"); list.Children.Clear(); var all = Mic.All(); all.Insert(0, new Mic.Device { Id = "", Name = "Automatic: the one Windows uses, or another if it is muted" });
                foreach (var device in all) { string id = device.Id; var r = new RadioButton { GroupName = "mic", Style = (Style)win.FindResource("Choice"), Content = device.Name, IsChecked = id == s.Microphone || (id == "" && !all.Exists(d => d.Id == s.Microphone)) }; AutomationProperties.SetName(r, device.Name); r.Checked += delegate { if (!filling) { s.Microphone = id; app.SettingsChanged(); } }; list.Children.Add(r); }
            });
            var clear = Get<Button>("ClearHistory"); clear.Click += delegate
            {
                if ((string)clear.Content == "Delete all") { clear.Content = "Click again to delete"; return; } // no way back, so it takes two clicks
                clear.Content = "Delete all"; app.ClearHistory();
            }; clear.LostKeyboardFocus += delegate { clear.Content = "Delete all"; };
        }
        void Refill() { filling = true; try { foreach (var f in fill) f(); } finally { filling = false; } }
        void Fill() { Refill(); Get<ScrollViewer>("SettingsPage").ScrollToTop(); }
        public void ShowSettings() { settings = true; Fill(); Pages(); Open(); }
    }
}
