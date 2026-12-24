// The bar at the top of the screen. It is always there: small while it rests, wide while the owner talks or types, and live while Pilot works.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace WindowFall.Pilot
{
    enum Face { Input, Working, Approval, Question, Answer }

    class OverlayView
    {
        const double Small = 104, Peek = 372, Busy = 484, Wide = 604;
        readonly Window win; readonly Controller app; readonly Pulse pulse = new Pulse(); readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        IntPtr handle, before; bool low, over, thinking, streaming; Face face; DateTime began, restAt = DateTime.MaxValue; Forms.Screen screen = Forms.Screen.PrimaryScreen;
        public bool Shown { get; private set; } volatile bool writing; public bool Writing { get { return writing; } } // Shown: open, not resting. Writing: a change is half typed
        T Get<T>(string n) where T : class { return (T)win.FindName(n); }
        TextBox Input { get { return Get<TextBox>("Input"); } } TextBox Steer { get { return Get<TextBox>("Steer"); } }

        public OverlayView(Controller c)
        {
            app = c; win = (Window)Look.Load("Overlay.xaml"); pulse.Level = delegate { return app.Voice.Level; }; Get<ContentControl>("PulseSlot").Content = pulse;
            win.ShowActivated = false; new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle(); handle = new System.Windows.Interop.WindowInteropHelper(win).Handle; Native.SetWindowLong(handle, -20, Native.GetWindowLong(handle, -20) | 0x80); // not in Alt+Tab, and on every virtual desktop
            win.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e) { e.Cancel = true; app.Quit(); };
            Get<Button>("Close").Click += delegate { app.Quit(); }; Get<Button>("Expand").Click += delegate { Hide(); app.Main.Open(); };
            Get<Button>("Mic").Click += delegate { app.ToggleVoice(); }; Get<Button>("StopButton").Click += delegate { app.Stop(); };
            Get<Button>("Yes").Click += delegate { app.Decide(true); }; Get<Button>("No").Click += delegate { app.Decide(false); };
            Get<Grid>("Bar").MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e)
            {
                if (e.ButtonState != MouseButtonState.Pressed) return; double x = win.Left, y = win.Top; win.DragMove();
                if (Math.Abs(win.Left - x) + Math.Abs(win.Top - y) > 6) Snap(); else { Place(); if (!Shown) { Open(true); app.Warm(); } }
            };
            var host = Get<Grid>("Host"); host.MouseEnter += delegate { over = true; Layout(); }; host.MouseLeave += delegate { over = false; Layout(); if (face == Face.Answer) RestIn(6); };
            Action look = delegate { writing = win.IsActive && Steer.Text.Length > 0; Layout(); }; Steer.TextChanged += delegate { look(); }; win.Activated += delegate { look(); }; win.Deactivated += delegate { look(); if (Shown && face == Face.Input && Input.Text.Length == 0 && !app.Voice.On) RestIn(4); };
            Wire(Input, Get<TextBlock>("Hint")); Wire(Steer, Get<TextBlock>("SteerHint"));
            win.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Escape && !app.Busy) { e.Handled = true; Hide(); } };
            tick.Tick += delegate { Keep(); }; Set(Face.Input, "");
        }
        public void Begin() { tick.Start(); if (app.Settings.KeepBar) { win.Show(); Place(); } Layout(); }
        void Wire(TextBox box, TextBlock hint)
        {
            box.TextChanged += delegate { hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; app.Warm(); };
            box.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key != Key.Enter) return; e.Handled = true; string t = box.Text.Trim(); if (t.Length == 0) return; box.Text = ""; app.Submit(t, false); };
        }

        // ---- where it is ----
        // Four times a second: stay above every window, follow the owner to another screen, keep the clock, and rest when nothing is left to do.
        void Keep()
        {
            IntPtr front = Native.GetForegroundWindow(); if (front != IntPtr.Zero && Native.Pid(front) != Native.OwnPid) before = front; if (!win.IsVisible) return;
            if (!over && !win.IsActive && front != IntPtr.Zero && Native.Pid(front) != Native.OwnPid) { var s = Forms.Screen.FromHandle(front); if (s.DeviceName != screen.DeviceName || s.WorkingArea != screen.WorkingArea) { screen = s; Place(); } }
            Native.SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x413); app.CursorOnTop();
            if (app.Busy) Get<TextBlock>("Clock").Text = Spent((int)(DateTime.Now - began).TotalSeconds);
            if (Shown && DateTime.Now > restAt && !over && !win.IsActive && !app.Busy && !app.Voice.On) Hide();
        }
        static string Spent(int s) { return s < 1 ? "" : s < 60 ? s + "s" : s / 60 + ":" + (s % 60).ToString("00"); }
        public void RestIn(int seconds) { restAt = DateTime.Now.AddSeconds(seconds); }

        // The owner drags the bar; it settles in the nearest of three places.
        void Snap()
        {
            Native.RECT r; Native.GetWindowRect(handle, out r); int middle = (r.Left + r.Right) / 2; if (app.Settings.Place != "center" && !Shown) { Native.POINT p; Native.GetCursorPos(out p); middle = p.X; }
            screen = Forms.Screen.FromPoint(new System.Drawing.Point(middle, r.Top + 30)); var a = screen.WorkingArea; low = false; middle -= a.Left;
            app.Settings.Place = middle < a.Width / 3 ? "left" : middle > a.Width * 2 / 3 ? "right" : "center"; app.Settings.Save(); Place();
        }
        public void Place() // on the right it leaves room for the close button of a maximised window
        {
            var a = screen.WorkingArea; string p = app.Settings.Place; var host = Get<Grid>("Host");
            host.HorizontalAlignment = p == "left" ? HorizontalAlignment.Left : p == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center; host.VerticalAlignment = low ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            for (int i = 0; i < 2; i++) // moving to a screen with another scale changes the size of the window, so its place is set again
            {
                var m = PresentationSource.FromVisual(win) == null ? Matrix.Identity : PresentationSource.FromVisual(win).CompositionTarget.TransformToDevice; int w = (int)(win.Width * m.M11), h = (int)(win.Height * m.M22), edge = (int)(14 * m.M11);
                Native.SetWindowPos(handle, new IntPtr(-1), p == "left" ? a.Left - edge : p == "right" ? a.Right - w + edge - (low ? 0 : (int)(146 * m.M11)) : a.Left + (a.Width - w) / 2, low ? a.Bottom - h : a.Top, 0, 0, 0x11);
            }
        }
        public void MoveAside() { low = !low; Place(); }

        // ---- open and rest ----
        public void Open(bool keyboard)
        {
            restAt = DateTime.MaxValue; if (!win.IsVisible) { win.Show(); Place(); }
            if (!Shown) { Shown = true; Layout(); }
            if (keyboard) { win.Activate(); Box.Focus(); Layout(); }
        }
        TextBox Box { get { return face == Face.Working || face == Face.Approval ? Steer : Input; } }
        public void Hide()
        {
            if (!Shown) return; if (!app.Busy) app.Voice.Stop(); Shown = false; restAt = DateTime.MaxValue; if (low) { low = false; Place(); }
            if (face == Face.Answer) Set(Face.Input, ""); Layout(); if (win.IsActive) Native.Activate(before);
            if (!app.Settings.KeepBar) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) }; t.Tick += delegate { t.Stop(); if (!Shown && !app.Settings.KeepBar) win.Hide(); }; t.Start(); }
        }
        public void Gone() { tick.Stop(); win.Hide(); }
        public void SettingChanged() { if (app.Settings.KeepBar) { if (!win.IsVisible) win.Show(); } else if (!Shown) win.Hide(); Place(); Layout(); }
        public bool HasKeyboard { get { return win.IsActive; } }
        public void Partial(string t) { Box.Text = t; Box.CaretIndex = t.Length; }

        // ---- what it says ----
        static void See(UIElement e, bool on) { e.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        public void Hint(string t) { if (face == Face.Working) Doing(t); else Get<TextBlock>("Hint").Text = t; }
        // Claude is thinking. The text shimmers until its first words arrive.
        public void Think() { thinking = true; streaming = false; Step("\uE945", "Working out the next step"); if (Get<TextBlock>("Doing").Text.StartsWith("Waiting while") || Get<TextBlock>("Doing").Text.Length == 0) Doing("Thinking"); Shimmer(true); pulse.Mode = PulseMode.Think; }
        // Claude's sentence as it writes it.
        public void Stream(string t) { if (face != Face.Working || t.Length == 0) return; if (!streaming) { streaming = true; Shimmer(false); Rise(); } Get<TextBlock>("Doing").Text = t; }
        public void Doing(string t) { var d = Get<TextBlock>("Doing"); if (d.Text == t) return; d.Text = t; if (!streaming) Rise(); }
        public void Step(string icon, string t) { Get<TextBlock>("StepIcon").Text = icon; Get<TextBlock>("Step").Text = t; See(Get<FrameworkElement>("StepRow"), t.Length > 0); }
        public void Act(string what) { thinking = streaming = false; Shimmer(false); pulse.Mode = PulseMode.Work; Step(Words.Icon(what), Words.Now(what)); }
        void Rise() { var l = Get<TranslateTransform>("Lift"); var b = Get<Grid>("Busy"); l.BeginAnimation(TranslateTransform.YProperty, null); l.Y = Look.Motion ? 7 : 0; b.BeginAnimation(UIElement.OpacityProperty, null); b.Opacity = 0.25; Look.To(l, TranslateTransform.YProperty, 0, 190); Look.To(b, UIElement.OpacityProperty, 1, 190); }
        void Shimmer(bool on)
        {
            var d = Get<TextBlock>("Doing"); if (!on || !Look.Motion) { d.SetResourceReference(TextBlock.ForegroundProperty, "Text"); return; }
            Color dim = ((SolidColorBrush)Look.Brush("Muted")).Color, bright = ((SolidColorBrush)Look.Brush("Text")).Color; dim.A = 150; var move = new TranslateTransform(-1, 0);
            d.Foreground = new LinearGradientBrush(new GradientStopCollection { new GradientStop(dim, 0.2), new GradientStop(bright, 0.5), new GradientStop(dim, 0.8) }, new Point(0, 0), new Point(1, 0)) { RelativeTransform = move };
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(1300)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        public void Approval(string what, string why) { Get<TextBlock>("ApprovalWhat").Text = what; Get<TextBlock>("ApprovalReason").Text = why; Set(Face.Approval, "Allow this step?"); }
        public void Started() { began = DateTime.Now; Get<TextBlock>("Clock").Text = ""; Step("", ""); }
        public void Set(Face f, string text)
        {
            var from = Box; face = f; if (Box != from && from.Text.Length > 0) { string t = from.Text; from.Text = ""; Box.Text = t; Box.CaretIndex = t.Length; } // a sentence being typed moves along whole
            Get<TextBlock>("SteerHint").Text = f == Face.Approval ? "Or type what to do instead" : "Add or change something while Pilot works";
            if (f == Face.Answer || f == Face.Question) { Get<TextBox>("Answer").Text = text; Get<ScrollViewer>("AnswerCard").ScrollToTop(); } else { thinking = false; Shimmer(false); if (f != Face.Working) Step("", ""); Doing(text); }
            Get<TextBlock>("Hint").Text = f == Face.Question ? "Your answer" : f == Face.Answer ? "What next?" : "Tell Pilot what to do"; Refresh(); if (win.IsActive && !Box.IsKeyboardFocused) Box.Focus(); // keep typing without a click; never on the Allow button
        }
        public void Refresh()
        {
            bool on = app.Voice.On; pulse.Mode = face == Face.Approval || face == Face.Question ? PulseMode.Wait : face == Face.Working ? (thinking ? PulseMode.Think : PulseMode.Work) : on ? PulseMode.Listen : PulseMode.Rest; pulse.InvalidateVisual();
            var m = Get<Button>("Mic"); m.SetResourceReference(Control.BackgroundProperty, on ? "Pilot" : "Panel"); m.SetResourceReference(Control.ForegroundProperty, on ? "OnPilot" : "Text"); m.ToolTip = on ? "Stop listening" : "Talk to Pilot"; AutomationProperties.SetName(m, (string)m.ToolTip);
            if (face == Face.Input) Get<TextBlock>("Hint").Text = on ? "Listening" : "Tell Pilot what to do"; Layout();
        }

        // Decides what is visible and how big the bar is. Everything grows out of the same small pill.
        void Layout()
        {
            if (Get<Grid>("Host") == null) return; bool open = Shown, work = open && (face == Face.Working || face == Face.Approval), input = open && !work, peek = !open && over, steer = work && (face == Face.Approval || over || win.IsActive || Steer.Text.Length > 0);
            See(Get<TextBlock>("Rest"), !open); Get<TextBlock>("Rest").Text = app.Voice.On ? "Listening" : peek ? app.TalkHint : "Pilot"; See(Get<Grid>("InputRow"), input); See(Get<Grid>("Busy"), work); See(Get<TextBlock>("Clock"), work);
            See(Get<Button>("StopButton"), work || (open && face == Face.Question)); See(Get<Button>("Mic"), open); See(Get<Button>("Expand"), input || steer); See(Get<Button>("Close"), open); // closing is always one click away
            See(Get<StackPanel>("ApprovalCard"), face == Face.Approval); See(Get<ScrollViewer>("AnswerCard"), face == Face.Answer || face == Face.Question); See(Get<Grid>("SteerRow"), steer);
            double width = !open ? (peek ? Peek : app.Voice.On ? 136 : Small) : work && face == Face.Working ? Busy + 40 + (steer ? 60 : 0) : Wide; bool body = open && (face == Face.Answer || face == Face.Question || face == Face.Approval || steer);
            var bar = Get<Grid>("Bar"); bar.Margin = new Thickness(open ? 18 : 13, 0, open ? 10 : 13, 0); Get<ContentControl>("PulseSlot").Margin = new Thickness(0, 0, open ? 14 : 9, 0);
            Size(Get<Grid>("Host"), FrameworkElement.WidthProperty, width, ref wide); Size(bar, FrameworkElement.HeightProperty, open ? 58 : 34, ref tall);
            double h = 0; if (body) { var inner = Get<StackPanel>("BodyContent"); inner.Measure(new Size(width - 2, double.PositiveInfinity)); h = Math.Ceiling(inner.DesiredSize.Height); } Size(Get<Border>("Body"), FrameworkElement.HeightProperty, h, ref deep);
            Get<System.Windows.Media.Effects.DropShadowEffect>("Shade").BlurRadius = open ? 26 : 9;
        }
        double wide = Wide, tall = 58, deep;
        static void Size(FrameworkElement e, DependencyProperty p, double to, ref double now) { if (Math.Abs(now - to) < 0.5) return; now = to; Look.To(e, p, to, 230); }
    }

    // Says what a step is doing right now: "Click "Save" in notepad" becomes "Clicking "Save" in notepad".
    static class Words
    {
        static readonly string[,] Verbs = { { "Double-click", "Double-clicking", "\uE8B0" }, { "Right-click", "Right-clicking", "\uE8B0" }, { "Click", "Clicking", "\uE8B0" }, { "Type into", "Typing into", "\uE765" }, { "Add to", "Adding to", "\uE765" }, { "Press", "Pressing", "\uE765" },
            { "Open", "Opening", "\uE8A7" }, { "Switch to", "Switching to", "\uE8AB" }, { "Scroll", "Scrolling", "\uE8CB" }, { "Move over", "Moving over", "\uE8B0" }, { "Drag from", "Dragging from", "\uE7C2" }, { "Point at", "Pointing at", "\uE707" },
            { "Look at", "Looking at", "\uE7B3" }, { "Run:", "Running:", "\uE756" }, { "Search files:", "Searching files:", "\uE721" }, { "Wait a", "Waiting a", "\uE823" } };
        static int Find(string t) { for (int i = 0; i < Verbs.GetLength(0); i++) if (t.StartsWith(Verbs[i, 0], StringComparison.Ordinal)) return i; return -1; }
        public static string Now(string t) { int i = Find(t); t = i < 0 ? t : Verbs[i, 1] + t.Substring(Verbs[i, 0].Length); return Desktop.Short(t, 90).Replace("\\n", " "); }
        public static string Icon(string t) { int i = Find(t); return i < 0 ? "\uE945" : Verbs[i, 2]; }
    }
}
