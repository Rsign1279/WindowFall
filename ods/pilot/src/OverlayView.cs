// The bar at the top of the screen: type or talk, watch, approve, stop.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowFall.Pilot
{
    enum Face { Input, Working, Approval, Question, Answer }

    class OverlayView
    {
        readonly Window win; readonly Controller app; readonly Pulse pulse = new Pulse(); IntPtr handle; bool low; Face face; public bool Shown; volatile bool writing; public bool Writing { get { return writing; } } // Writing: a change is half typed
        T Get<T>(string n) where T : class { return (T)win.FindName(n); }
        TextBox Input { get { return Get<TextBox>("Input"); } } TextBox Steer { get { return Get<TextBox>("Steer"); } }

        public OverlayView(Controller c)
        {
            app = c; win = (Window)Look.Load("Overlay.xaml"); pulse.Level = delegate { return app.Voice.Level; }; Get<ContentControl>("PulseSlot").Content = pulse;
            win.SourceInitialized += delegate { handle = new System.Windows.Interop.WindowInteropHelper(win).Handle; Native.SetWindowLong(handle, -20, Native.GetWindowLong(handle, -20) | 0x80); };
            win.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e) { e.Cancel = true; Hide(); };
            Get<Button>("Close").Click += delegate { Hide(); }; Get<Button>("Expand").Click += delegate { Hide(); app.Main.Open(); };
            Get<Button>("Mic").Click += delegate { app.ToggleVoice(); }; Get<Button>("StopButton").Click += delegate { app.Stop(); };
            Get<Button>("Yes").Click += delegate { app.Decide(true); }; Get<Button>("No").Click += delegate { app.Decide(false); };
            Get<Grid>("Bar").MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) { win.DragMove(); Snap(); } };
            Action look = delegate { writing = win.IsActive && Steer.Text.Length > 0; }; Steer.TextChanged += delegate { look(); }; win.Activated += delegate { look(); }; win.Deactivated += delegate { look(); };
            Wire(Input, Get<TextBlock>("Hint")); Wire(Steer, Get<TextBlock>("SteerHint"));
            win.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Escape && !app.Busy) { e.Handled = true; Hide(); } };
            new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle(); Set(Face.Input, "");
        }
        void Wire(TextBox box, TextBlock hint)
        {
            box.TextChanged += delegate { hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; app.Warm(); };
            box.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key != Key.Enter) return; e.Handled = true; string t = box.Text.Trim(); if (t.Length == 0) return; box.Text = ""; app.Submit(t, false); };
        }

        // The owner drags the bar; it settles in the nearest of three places.
        void Snap()
        {
            var a = SystemParameters.WorkArea; double middle = win.Left + win.Width / 2 - a.Left; low = false;
            app.Settings.Place = middle < a.Width / 3 ? "left" : middle > a.Width * 2 / 3 ? "right" : "center"; app.Settings.Save(); Place();
        }
        public void Place()
        {
            var a = SystemParameters.WorkArea; string p = app.Settings.Place;
            win.Left = p == "left" ? a.Left - 12 : p == "right" ? a.Right - win.Width + 12 : a.Left + (a.Width - win.Width) / 2;
            win.Top = low ? a.Bottom - win.Height : a.Top; Get<Grid>("Host").VerticalAlignment = low ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        }
        public void MoveAside() { low = !low; Place(); }

        public void Open(bool keyboard)
        {
            if (!Shown)
            {
                Shown = true; low = false; Place(); win.ShowActivated = keyboard; win.Show();
                var slide = Get<TranslateTransform>("Slide"); var host = Get<Grid>("Host"); slide.BeginAnimation(TranslateTransform.YProperty, null); slide.Y = -26; host.BeginAnimation(UIElement.OpacityProperty, null); host.Opacity = 0;
                Look.To(slide, TranslateTransform.YProperty, 0, 260); Look.To(host, UIElement.OpacityProperty, 1, 180);
            }
            if (keyboard) { win.Activate(); Box.Focus(); }
        }
        TextBox Box { get { return face == Face.Working || face == Face.Approval ? Steer : Input; } }
        public void Hide()
        {
            if (!Shown) return; Shown = false; if (!app.Busy) app.Voice.Stop();
            Look.To(Get<TranslateTransform>("Slide"), TranslateTransform.YProperty, -20, 150); Look.To(Get<Grid>("Host"), UIElement.OpacityProperty, 0, 150, delegate { if (!Shown) { win.Hide(); if (face == Face.Answer) Set(Face.Input, ""); } });
        }
        public bool HasKeyboard { get { return win.IsActive; } }
        public void Partial(string t) { if (face == Face.Working) { Steer.Text = t; } else Input.Text = t; }

        static void See(UIElement e, bool on) { e.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        public void Hint(string t) { if (face == Face.Working) Doing(t); else Get<TextBlock>("Hint").Text = t; }
        public void Think() { if (Get<TextBlock>("Doing").Text.StartsWith("Waiting while")) Doing("Thinking"); }
        public void Doing(string t) { Get<TextBlock>("Doing").Text = t; }
        public void Approval(string what, string why) { Get<TextBlock>("ApprovalWhat").Text = what; Get<TextBlock>("ApprovalReason").Text = why; Set(Face.Approval, "Allow this step?"); }
        public void Set(Face f, string text)
        {
            var from = Box; face = f; if (Box != from && from.Text.Length > 0) { string t = from.Text; from.Text = ""; Box.Text = t; Box.CaretIndex = t.Length; } // a sentence being typed moves along whole
            bool input = f == Face.Input || f == Face.Question || f == Face.Answer, body = f != Face.Input;
            See(Get<Grid>("InputRow"), input); See(Get<TextBlock>("Doing"), !input); See(Get<Button>("StopButton"), !input || f == Face.Question);
            See(Get<StackPanel>("ApprovalCard"), f == Face.Approval); See(Get<ScrollViewer>("AnswerCard"), f == Face.Answer || f == Face.Question); See(Get<Grid>("SteerRow"), f == Face.Working || f == Face.Approval); Get<TextBlock>("SteerHint").Text = f == Face.Approval ? "Or type what to do instead" : "Add or change something while Pilot works";
            if (f == Face.Answer || f == Face.Question) { Get<TextBox>("Answer").Text = text; Get<ScrollViewer>("AnswerCard").ScrollToTop(); } else Get<TextBlock>("Doing").Text = text;
            Get<TextBlock>("Hint").Text = f == Face.Question ? "Your answer" : f == Face.Answer ? "What next?" : "Tell Pilot what to do"; Refresh(); Morph(body); if (win.IsActive && !Box.IsKeyboardFocused) Box.Focus(); // keep typing without a click; never on the Allow button
        }
        public void Refresh()
        {
            bool on = app.Voice.On; pulse.Mode = face == Face.Approval || face == Face.Question ? PulseMode.Wait : face == Face.Working ? PulseMode.Work : on ? PulseMode.Listen : PulseMode.Rest; pulse.InvalidateVisual();
            var m = Get<Button>("Mic"); m.SetResourceReference(Control.BackgroundProperty, on ? "Pilot" : "Panel"); m.SetResourceReference(Control.ForegroundProperty, on ? "OnPilot" : "Text"); m.ToolTip = on ? "Stop listening" : "Talk to Pilot"; AutomationProperties.SetName(m, (string)m.ToolTip);
            if (face == Face.Input && on && Input.Text.Length == 0) Get<TextBlock>("Hint").Text = app.Voice.Ready ? "Listening" : "One moment"; else if (face == Face.Input) Get<TextBlock>("Hint").Text = "Tell Pilot what to do";
        }
        void Morph(bool open)
        {
            var body = Get<Border>("Body"); var inner = Get<StackPanel>("BodyContent"); double h = 0;
            if (open) { win.UpdateLayout(); inner.Measure(new Size(602, double.PositiveInfinity)); h = Math.Ceiling(inner.DesiredSize.Height); }
            if (double.IsNaN(body.Height)) body.Height = 0; Look.To(body, FrameworkElement.HeightProperty, h, 240);
        }
    }
}
