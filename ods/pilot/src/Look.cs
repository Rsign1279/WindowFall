// Colours, the moving bars, Pilot's own cursor and the notes it puts on screen.
using System;

using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace WindowFall.Pilot
{
    static class Look
    {
        public static readonly bool Motion = SystemParameters.ClientAreaAnimation; // off when the owner turned Windows animations off
        public static bool Dark;
        public static object Load(string name) { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(s); }
        public static Brush Brush(string key) { return (Brush)Application.Current.Resources[key]; }

        static bool WindowsIsDark() { return 0.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1)); }
        public static void Apply(Settings s)
        {
            Dark = s.Theme == "dark" || (s.Theme == "system" && WindowsIsDark());
            string[] names = { "Base", "Panel", "Raised", "Line", "Text", "Muted", "Bad" };
            string[] values = Dark ? new[] { "#0F1F29", "#162B37", "#1E3745", "#335062", "#EAF1F4", "#A3B8C3", "#FF9A94" }
                                   : new[] { "#E3EBEE", "#F6F9FA", "#FFFFFF", "#C6D4D9", "#10222E", "#4D626D", "#B3261E" };
            for (int i = 0; i < names.Length; i++) Set(names[i], values[i]);
            Set("Pilot", s.Color); Set("OnPilot", "#10222E");
        }
        static void Set(string key, string color) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); b.Freeze(); Application.Current.Resources[key] = b; }

        public static void To(IAnimatable what, DependencyProperty p, double to, int ms, Action done = null)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(Motion ? ms : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            if (done != null) a.Completed += delegate { done(); };
            what.BeginAnimation(p, a);
        }
        // Keeps a window out of Alt+Tab and never gives it the keyboard; optionally clicks pass through it.
        public static IntPtr Float(Window w, bool clickThrough)
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x80 | 0x8000000 | (clickThrough ? 0x80020 : 0)); return h;
        }
    }

    enum PulseMode { Rest, Listen, Think, Work, Wait }

    // Five bars: flat at rest, following the voice, breathing while Claude thinks, rolling while Pilot works, standing while it waits for the owner.
    class Pulse : FrameworkElement
    {
        const int Bars = 5; readonly double[] height = new double[Bars]; double time; TimeSpan last; bool running;
        public PulseMode Mode; public Func<float> Level = delegate { return 0; };
        public Pulse()
        {
            Width = 29; Height = 26;
            IsVisibleChanged += delegate { Watch(IsVisible); };
        }
        void Watch(bool on)
        {
            if (on == running) return; running = on;
            if (on) CompositionTarget.Rendering += Tick; else CompositionTarget.Rendering -= Tick;
        }
        void Tick(object o, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; double dt = Math.Min(0.05, (now - last).TotalSeconds); if (dt <= 0) return; last = now; time += dt;
            float level = Mode == PulseMode.Listen ? Level() : 0; bool moved = false;
            for (int i = 0; i < Bars; i++)
            {
                double goal = 5, side = 1 - Math.Abs(i - 2) * 0.22;
                if (Mode == PulseMode.Listen) goal = 6 + 20 * Math.Min(1, Math.Pow(level, 0.45) * 1.25) * side * (0.7 + 0.3 * Math.Sin(time * 11 + i * 1.7));
                else if (Mode == PulseMode.Think) goal = Look.Motion ? 8 + 7 * Math.Sin(time * 5.2 - Math.Abs(i - 2) * 1.1) : 11;
                else if (Mode == PulseMode.Work) goal = Look.Motion ? 6 + 14 * Math.Pow(Math.Max(0, Math.Sin(time * 4.2 - i * 0.75)), 2) : 14;
                else if (Mode == PulseMode.Wait) goal = 18 * side + 4;
                double next = height[i] + (goal - height[i]) * Math.Min(1, dt * 14); if (Math.Abs(next - height[i]) > 0.02) moved = true; height[i] = next;
            }
            if (moved) InvalidateVisual();
        }
        protected override void OnRender(DrawingContext d)
        {
            var b = Look.Brush(Mode == PulseMode.Rest ? "Muted" : "Pilot"); Pen edge = Mode == PulseMode.Rest || Look.Dark ? null : new Pen(Look.Brush("Text"), 0.8);
            for (int i = 0; i < Bars; i++) { double h = Math.Max(5, height[i]); d.DrawRoundedRectangle(b, edge, new Rect(i * 6 + 0.5, (Height - h) / 2, 4, h), 2, 2); }
        }
    }

    // Pilot's own cursor. It glides like a hand, leaves a short trail, and shows when it thinks and what it types, while the owner's pointer stays put.
    class Ghost
    {
        const double HalfX = 330, HalfY = 96, Reach = 84; const int Points = 12;
        readonly Window win; readonly RotateTransform lean = new RotateTransform(0); readonly ScaleTransform press = new ScaleTransform(1, 1); readonly TranslateTransform hover = new TranslateTransform(); readonly Ellipse ripple, glow; readonly Path arrow; readonly Polyline trail; readonly Border bubble; readonly TextBlock words; readonly StackPanel dots; readonly Rectangle caret;
        IntPtr handle; double x, y, vx, tilt, fromX, fromY, toX, toY, ms, spent, time, typedMs, typedAt, stay; TimeSpan last; bool running, thinking; string typing; ManualResetEvent arrived; readonly double[] tx = new double[Points], ty = new double[Points];
        public Ghost()
        {
            arrow = new Path { Data = Geometry.Parse("M0,0 L0,24 L6.6,17.8 L16.8,17.5 Z"), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, RenderTransform = new TransformGroup { Children = { press, lean, hover } }, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 9, ShadowDepth = 3, Direction = 270, Opacity = 0.4 } };
            arrow.SetResourceReference(Shape.FillProperty, "Pilot"); arrow.Stroke = new SolidColorBrush(Color.FromRgb(16, 34, 46)); At(arrow, 0, 0);
            ripple = new Ellipse { Width = 60, Height = 60, StrokeThickness = 4, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.2, 0.2) }; ripple.SetResourceReference(Shape.StrokeProperty, "Pilot"); At(ripple, -30, -30);
            glow = new Ellipse { Width = 72, Height = 72, Opacity = 0 }; At(glow, -28, -26);
            trail = new Polyline { StrokeThickness = 5, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0.45 }; trail.SetResourceReference(Shape.StrokeProperty, "Pilot");
            words = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, MaxWidth = 250, VerticalAlignment = VerticalAlignment.Center }; words.SetResourceReference(TextBlock.ForegroundProperty, "OnPilot");
            caret = new Rectangle { Width = 2, Height = 14, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; caret.SetResourceReference(Shape.FillProperty, "OnPilot");
            dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 0, 1, 0) }; for (int i = 0; i < 3; i++) { var d = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(i == 0 ? 0 : 5, 0, 0, 0), RenderTransform = new TranslateTransform() }; d.SetResourceReference(Shape.FillProperty, "OnPilot"); dots.Children.Add(d); }
            bubble = new Border { CornerRadius = new CornerRadius(4, 13, 13, 13), Height = 27, Padding = new Thickness(11, 0, 11, 1), Opacity = 0, Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dots, words, caret } } }; bubble.SetResourceReference(Border.BackgroundProperty, "Pilot"); At(bubble, 18, 26);
            win = new Window { Title = "Pilot cursor", Width = HalfX * 2, Height = HalfY * 2, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false, Left = -9999, Top = -9999, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Content = new Canvas { Children = { glow, trail, ripple, arrow, bubble } } };
            win.SourceInitialized += delegate { handle = Look.Float(win, true); };
        }
        static void At(UIElement e, double dx, double dy) { Canvas.SetLeft(e, HalfX + dx); Canvas.SetTop(e, HalfY + dy); }
        public void Show()
        {
            Native.POINT p; Native.GetCursorPos(out p); x = toX = p.X + 26; y = toY = p.Y + 20; vx = tilt = 0; lean.Angle = 0; thinking = false; typing = null; bubble.BeginAnimation(UIElement.OpacityProperty, null); bubble.Opacity = 0; for (int i = 0; i < Points; i++) { tx[i] = x; ty[i] = y; }
            var c = ((SolidColorBrush)Look.Brush("Pilot")).Color; glow.Fill = new RadialGradientBrush(Color.FromArgb(150, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
            win.Opacity = 0; win.Show(); Put(); Look.To(win, UIElement.OpacityProperty, 1, 160);
            if (!running) { running = true; last = TimeSpan.Zero; CompositionTarget.Rendering += Tick; }
        }
        public void Hide()
        {
            if (running) { running = false; CompositionTarget.Rendering -= Tick; }
            if (arrived != null) arrived.Set(); arrived = null;
            Look.To(win, UIElement.OpacityProperty, 0, 220, delegate { if (!running) win.Hide(); });
        }
        public void Top() { if (running) Native.SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x413); }
        public void Think(bool on) { if (thinking == on) return; thinking = on; if (on) typing = null; Bubble(); }
        // Shows this text as it is being typed. duration: about how long the typing takes.
        public void Type(string text, int duration) { thinking = false; typing = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim(); if (typing.Length == 0) typing = null; typedMs = Math.Max(140, duration); typedAt = 0; stay = 420; Bubble(); }
        void Bubble()
        {
            bool on = thinking || typing != null; dots.Visibility = thinking ? Visibility.Visible : Visibility.Collapsed; words.Visibility = caret.Visibility = typing != null ? Visibility.Visible : Visibility.Collapsed; if (typing != null) words.Text = "";
            Look.To(bubble, UIElement.OpacityProperty, on ? 1 : 0, on ? 130 : 200); Look.To(glow, UIElement.OpacityProperty, thinking ? 1 : 0, 260);
        }
        public void MoveTo(int gx, int gy, int duration, ManualResetEvent done)
        {
            fromX = x; fromY = y; toX = gx; toY = gy; spent = 0; arrived = done;
            double far = Math.Sqrt((gx - x) * (gx - x) + (gy - y) * (gy - y)); ms = far < 3 || !Look.Motion ? 1 : duration * (0.4 + 0.6 * Math.Min(1, far / 900));
        }
        void Tick(object o, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; double dt = last == TimeSpan.Zero ? 0.016 : (now - last).TotalSeconds; if (dt <= 0) return; last = now; time += dt;
            double before = x; var m = PresentationSource.FromVisual(win).CompositionTarget.TransformToDevice;
            if (arrived != null)
            {
                spent += dt * 1000; double t = Math.Min(1, spent / ms), s = t * t * t * (t * (t * 6 - 15) + 10); // starts and stops gently, like a hand
                double arc = Math.Sin(Math.PI * s) * Math.Min(46, Math.Abs(toX - fromX) * 0.07); x = fromX + (toX - fromX) * s; y = fromY + (toY - fromY) * s - arc;
                if (t >= 1) { arrived.Set(); arrived = null; }
                Put();
            }
            vx = (x - before) / dt; double goal = Look.Motion ? Math.Max(-16, Math.Min(16, vx / 150)) : 0; tilt += (goal - tilt) * Math.Min(1, dt * 12); lean.Angle = tilt;
            // The trail is where the cursor was in the last few frames. It catches up when the cursor stops.
            for (int i = Points - 1; i > 0; i--) { double k = Math.Min(1, dt * 34); tx[i] += (tx[i - 1] - tx[i]) * k; ty[i] += (ty[i - 1] - ty[i]) * k; } tx[0] = x; ty[0] = y;
            var line = new PointCollection(Points); if (Look.Motion) for (int i = 0; i < Points; i++) { double px = (tx[i] - x) / m.M11, py = (ty[i] - y) / m.M22, d = Math.Sqrt(px * px + py * py); if (d > Reach) { px *= Reach / d; py *= Reach / d; } line.Add(new Point(HalfX + px + 5, HalfY + py + 9)); if (d > Reach) break; } trail.Points = line; trail.Visibility = Math.Abs(tx[Points - 1] - x) + Math.Abs(ty[Points - 1] - y) > 3 ? Visibility.Visible : Visibility.Hidden;
            bool idle = arrived == null && Look.Motion; hover.Y = idle ? Math.Sin(time * 2.6) * 1.6 : 0; hover.X = idle ? Math.Cos(time * 1.7) * 1.1 : 0;
            if (thinking && Look.Motion) for (int i = 0; i < 3; i++) { double w = Math.Max(0, Math.Sin(time * 6.5 - i * 0.9)); ((TranslateTransform)dots.Children[i].RenderTransform).Y = -4 * w; dots.Children[i].Opacity = 0.45 + 0.55 * w; }
            if (typing != null)
            {
                typedAt += dt * 1000; int n = (int)Math.Min(typing.Length, Math.Ceiling(typing.Length * typedAt / typedMs)); string seen = typing.Substring(Math.Max(0, n - 30), n - Math.Max(0, n - 30)); if (words.Text != seen) words.Text = seen;
                caret.Opacity = n < typing.Length || time % 0.9 < 0.5 ? 1 : 0; if (typedAt > typedMs + stay) { typing = null; Look.To(bubble, UIElement.OpacityProperty, 0, 200); }
            }
            if (bubble.Opacity > 0) // near an edge it moves to the other side of the arrow
            {
                var a = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)x, (int)y)).Bounds; double wide = bubble.ActualWidth; Canvas.SetLeft(bubble, HalfX + (x + (24 + wide) * m.M11 > a.Right ? -wide - 8 : 18)); Canvas.SetTop(bubble, HalfY + (y + 58 * m.M22 > a.Bottom ? -36 : 26));
            }
        }
        void Put()
        {
            var m = PresentationSource.FromVisual(win).CompositionTarget.TransformToDevice;
            Native.SetWindowPos(handle, new IntPtr(-1), (int)Math.Round(x - HalfX * m.M11), (int)Math.Round(y - HalfY * m.M22), 0, 0, 0x11); // keep size, do not activate
        }
        public void Click()
        {
            var s = (ScaleTransform)ripple.RenderTransform; s.BeginAnimation(ScaleTransform.ScaleXProperty, null); s.BeginAnimation(ScaleTransform.ScaleYProperty, null); ripple.BeginAnimation(UIElement.OpacityProperty, null);
            ripple.Opacity = 0.9; Look.To(s, ScaleTransform.ScaleXProperty, 1, 380); Look.To(s, ScaleTransform.ScaleYProperty, 1, 380); Look.To(ripple, UIElement.OpacityProperty, 0, 420);
            press.BeginAnimation(ScaleTransform.ScaleXProperty, null); press.BeginAnimation(ScaleTransform.ScaleYProperty, null); press.ScaleX = press.ScaleY = 0.8; Look.To(press, ScaleTransform.ScaleXProperty, 1, 200); Look.To(press, ScaleTransform.ScaleYProperty, 1, 200);
        }
    }

    // A ring around something on screen with a short note, for "show me where".
    class Marker
    {
        Window win;
        public void Show(Rect box, string note)
        {
            Clear();
            var ring = new Border { BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left }; ring.SetResourceReference(Border.BorderBrushProperty, "Pilot");
            var close = new Button { Style = (Style)Application.Current.Resources["Icon"], Content = "\uE8BB", FontSize = 10, Width = 28, Height = 28, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, Foreground = Look.Brush("OnPilot") };
            System.Windows.Automation.AutomationProperties.SetName(close, "Remove this note"); close.Click += delegate { Clear(); };
            var row = new DockPanel(); DockPanel.SetDock(close, Dock.Right); row.Children.Add(close);
            row.Children.Add(new TextBlock { Text = note.Length > 0 ? note : "Here", TextWrapping = TextWrapping.Wrap, FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Brush("OnPilot") });
            var bubble = new Border { Child = row, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 8, 8, 9), MaxWidth = 330, HorizontalAlignment = HorizontalAlignment.Left }; bubble.SetResourceReference(Border.BackgroundProperty, "Pilot");
            var stack = new StackPanel();
            win = new Window { Title = "Pilot note", SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Left = -9999, Top = -9999, Content = stack, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Opacity = 0 };
            IntPtr h = IntPtr.Zero; win.SourceInitialized += delegate { h = Look.Float(win, false); }; win.Show();
            var m = PresentationSource.FromVisual(win).CompositionTarget.TransformToDevice; const double pad = 8;
            ring.Width = box.Width / m.M11 + pad * 2; ring.Height = box.Height / m.M22 + pad * 2;
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(box.X + box.Width / 2), (int)(box.Y + box.Height / 2))).WorkingArea;
            bubble.Measure(new Size(330, 400)); double noteW = bubble.DesiredSize.Width * m.M11, noteH = (bubble.DesiredSize.Height + pad) * m.M22, left = box.X - pad * m.M11, top = box.Y - pad * m.M22;
            bool above = box.Bottom + noteH + 20 > area.Bottom; double shift = Math.Max(0, left + noteW - area.Right); // near an edge the note moves, the ring does not
            if (above) { bubble.Margin = new Thickness(0, 0, 0, pad); stack.Children.Add(bubble); stack.Children.Add(ring); top -= noteH; } else { bubble.Margin = new Thickness(0, pad, 0, 0); stack.Children.Add(ring); stack.Children.Add(bubble); }
            ring.Margin = new Thickness(shift / m.M11, 0, 0, 0); win.UpdateLayout();
            Native.SetWindowPos(h, new IntPtr(-1), (int)(left - shift), (int)top, 0, 0, 0x11); Look.To(win, UIElement.OpacityProperty, 1, 180);
        }
        public void Clear() { if (win != null) { win.Close(); win = null; } }
    }
}
