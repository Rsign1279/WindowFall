// Win32 calls: windows, mouse, keyboard and window pictures.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WindowFall.Pilot
{
    // An expected failure with a message the owner and the model can read.
    public class PilotException : Exception { public PilotException(string m) : base(m) { } }

    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
        delegate bool EnumProc(IntPtr hwnd, IntPtr l);

        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanEx(char c, IntPtr layout);
        [DllImport("user32.dll")] static extern uint MapVirtualKeyEx(uint code, uint kind, IntPtr layout);
        [DllImport("user32.dll")] static extern short GetKeyState(int key);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flag);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr t, int cls, out int v, int size, out int ret);

        [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)] struct FINDDATA { public uint attributes; public long created, read, written; public uint sizeHigh, sizeLow, tag, other; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string shortName; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindFirstFile(string path, out FINDDATA d);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
        // What kind of link a folder is; 0 when it cannot be read.
        public static uint LinkTag(string path) { FINDDATA d; IntPtr h = FindFirstFile(path, out d); if (h == new IntPtr(-1)) return 0; FindClose(h); return d.tag; }

        public static readonly int OwnPid = Process.GetCurrentProcess().Id;

        public static List<IntPtr> TopWindows()
        {
            var list = new List<IntPtr>();
            EnumWindows(delegate(IntPtr h, IntPtr l) { list.Add(h); return true; }, IntPtr.Zero);
            return list; // front to back
        }
        public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
        public static string Class(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
        public static int Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return (int)p; }
        // Store apps such as Settings sit inside a shared frame; this finds the app itself.
        public static int AppPid(IntPtr h)
        {
            int frame = Pid(h), app = frame;
            if (Class(h) == "ApplicationFrameWindow") EnumChildWindows(h, delegate(IntPtr c, IntPtr l) { if (Pid(c) != frame) app = Pid(c); return app == frame; }, IntPtr.Zero);
            return app;
        }
        public static IntPtr Root(IntPtr h) { return GetAncestor(h, 2); }
        public static IntPtr Owner(IntPtr h) { return GetWindow(h, 4); }
        public static bool Cloaked(IntPtr h) { int v; return DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0; }
        public static IntPtr RootAt(int x, int y) { return Root(WindowFromPoint(new POINT { X = x, Y = y })); }

        // True when the window belongs to an administrator program that a
        // normal-user process cannot control. Unreadable counts as elevated.
        public static bool Elevated(int pid)
        {
            IntPtr p = OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return true;
            try
            {
                IntPtr t;
                if (!OpenProcessToken(p, 8, out t)) return true;
                try { int v, n; return !GetTokenInformation(t, 20, out v, 4, out n) || v != 0; }
                finally { CloseHandle(t); }
            }
            finally { CloseHandle(p); }
        }

        public static bool Activate(IntPtr h)
        {
            if (IsIconic(h)) ShowWindow(h, 9);
            for (int i = 0; i < 6; i++)
            {
                if (GetForegroundWindow() == h) return true;
                // An unassigned key: Windows lets the last input's process set the foreground.
                if (i > 0) Send(KeyInput(0xE8, 0), KeyInput(0xE8, 2));
                SetForegroundWindow(h);
                Thread.Sleep(70);
            }
            IntPtr f = GetForegroundWindow();
            return f == h || Owner(f) == h;
        }

        static void Send(params INPUT[] inputs)
        {
            if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT))) != inputs.Length)
                throw new PilotException(GetForegroundWindow() == IntPtr.Zero ? "The PC is locked, so Windows does not let Pilot do anything." : "Windows blocked the input.");
        }
        static INPUT MouseFlag(uint flags, int data)
        {
            var i = new INPUT { type = 0 };
            i.u.mi = new MOUSEINPUT { dwFlags = flags, mouseData = unchecked((uint)data) };
            return i;
        }
        static INPUT KeyInput(ushort vk, uint flags)
        {
            var i = new INPUT { type = 1 };
            i.u.ki = new KEYBDINPUT { vk = vk, flags = flags };
            return i;
        }

        // Uses the real mouse for an instant and then puts it back where the owner had it.
        static void Borrow(int x, int y, Action act)
        {
            POINT p; GetCursorPos(out p); Hover(x, y); Thread.Sleep(18);
            try { act(); Thread.Sleep(30); } finally { SetCursorPos(p.X, p.Y); }
        }
        public static void Hover(int x, int y) { SetCursorPos(x, y); Send(MouseFlag(1, 0)); } // a real move event, so hover states update
        public static void ClickAt(int x, int y, bool right, int count)
        {
            uint down = right ? 8u : 2u, up = right ? 16u : 4u;
            Borrow(x, y, delegate { for (int i = 0; i < count; i++) { Send(MouseFlag(down, 0)); Thread.Sleep(18); Send(MouseFlag(up, 0)); Thread.Sleep(count > 1 ? 40 : 15); } });
        }
        public static void WheelAt(int x, int y, int clicks) { Borrow(x, y, delegate { Send(MouseFlag(0x800, clicks * 120)); Thread.Sleep(60); }); }
        // Leaves the mouse alone when it is already over the window.
        public static void WheelOver(RECT r, int clicks)
        {
            POINT p; GetCursorPos(out p);
            if (p.X > r.Left && p.X < r.Right && p.Y > r.Top && p.Y < r.Bottom) Send(MouseFlag(0x800, clicks * 120)); else WheelAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2, clicks);
        }
        public static void Drag(int x, int y, int x2, int y2)
        {
            Borrow(x, y, delegate
            {
                Send(MouseFlag(2, 0));
                try { for (int i = 1; i <= 24; i++) { Thread.Sleep(12); Hover(x + (x2 - x) * i / 24, y + (y2 - y) * i / 24); } Thread.Sleep(60); }
                finally { Send(MouseFlag(4, 0)); }
            });
        }

        // keepGoing is checked before every character, so typing stops at once
        // when the owner stops Pilot or another window comes to the front.
        public static void TypeText(string text, bool softBreaks, Func<bool> keepGoing, bool slowly = false)
        {
            if (Insert(text, keepGoing)) return;
            uint pid; IntPtr h = GetForegroundWindow(), layout = GetKeyboardLayout(GetWindowThreadProcessId(h, out pid)); WaitUntilReady(h, 5000);
            foreach (char c in text.Replace("\r\n", "\n"))
            {
                if (!keepGoing()) throw new PilotException("Typing stopped because another window came to the front.");
                if (c == '\n') Press(softBreaks ? "Shift+Enter" : "Enter");
                else if (c == '\t') Press("Tab");
                else if (!RealKey(c, layout))
                {
                    WaitUntilReady(h, 1000); // an app that lags behind repeats the newest of these characters and drops the others
                    var d = new INPUT { type = 1 }; d.u.ki = new KEYBDINPUT { scan = c, flags = 4 };
                    var u = new INPUT { type = 1 }; u.u.ki = new KEYBDINPUT { scan = c, flags = 6 };
                    Send(d, u);
                }
                Thread.Sleep(slowly ? 30 : text.Length > 400 ? 3 : 8);
            }
        }
        [StructLayout(LayoutKind.Sequential)] struct GUITHREAD { public int size, flags; public IntPtr active, focus, capture, menu, move, caret; public RECT box; }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREAD g);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] static extern IntPtr SendText(IntPtr h, uint msg, IntPtr undo, string text, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        // Where the text cursor blinks, for apps that tell Windows.
        public static bool Caret(out int x, out int y)
        {
            uint pid; x = y = 0; var g = new GUITHREAD { size = Marshal.SizeOf(typeof(GUITHREAD)) }; if (!GetGUIThreadInfo(GetWindowThreadProcessId(GetForegroundWindow(), out pid), ref g) || g.caret == IntPtr.Zero) return false;
            var p = new POINT { X = g.box.Left, Y = (g.box.Top + g.box.Bottom) / 2 }; if (!ClientToScreen(g.caret, ref p)) return false; x = p.X; y = p.Y; return true;
        }
        // Windows' own text boxes, Notepad's too, take text directly. Key presses can get lost there when they come fast.
        static bool Insert(string text, Func<bool> keepGoing)
        {
            uint pid; var g = new GUITHREAD { size = Marshal.SizeOf(typeof(GUITHREAD)) }; IntPtr r;
            if (!GetGUIThreadInfo(GetWindowThreadProcessId(GetForegroundWindow(), out pid), ref g) || g.focus == IntPtr.Zero) return false;
            string kind = Class(g.focus).ToLowerInvariant(); int style = GetWindowLong(g.focus, -16);
            if (!(kind == "edit" || kind.StartsWith("richedit") || kind.Contains(".edit.") || kind.Contains(".richedit")) || (style & 0x800) != 0) return false; // 0x800: read-only
            text = text.Replace("\r\n", "\n"); if ((style & 4) == 0 && text.IndexOfAny(new[] { '\n', '\t' }) >= 0) return false; // one line only: Enter and Tab must do what they do there
            WaitUntilReady(g.focus, 3000); Thread.Sleep(70); // keys pressed just before, such as Ctrl+A, take another way and must arrive first
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\S+\s*|\s+"))
            {
                if (!keepGoing()) throw new PilotException("Typing stopped because another window came to the front.");
                if (SendText(g.focus, 0xC2, new IntPtr(1), m.Value.Replace("\n", "\r\n"), 2, 5000, out r) == IntPtr.Zero) throw new PilotException("The app stopped answering while Pilot was typing.");
                Thread.Sleep(text.Length > 400 ? 1 : text.Length > 120 ? 6 : 14); // word by word, so the owner can follow it
            }
            return true;
        }
        // Returns once the app answers, which it does not while it is starting or busy.
        static void WaitUntilReady(IntPtr h, uint ms) { IntPtr r; SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 2, ms, out r); }
        // Presses the key that makes this character. Unlike the made-up key above it keeps its meaning while an app is busy.
        static bool RealKey(char c, IntPtr layout)
        {
            int language = (int)(layout.ToInt64() & 0x3FF); if (language == 0x04 || language == 0x11 || language == 0x12) return false; // Chinese, Japanese and Korean input would convert it
            short k = VkKeyScanEx(c, layout); int vk = k & 0xFF, mods = (k >> 8) & 0xFF;
            if (k == -1 || mods > 1 || (MapVirtualKeyEx((uint)vk, 2, layout) & 0x80000000) != 0) return false; // no key, needs AltGr, or an accent key
            if (char.IsLetter(c) && (GetKeyState(0x14) & 1) != 0) return false; // Caps Lock is on
            INPUT d = KeyInput((ushort)vk, 0), u = KeyInput((ushort)vk, 2); d.u.ki.scan = u.u.ki.scan = (ushort)MapVirtualKeyEx((uint)vk, 0, layout);
            if (mods == 1) Send(KeyInput(0x10, 0), d, u, KeyInput(0x10, 2)); else Send(d, u);
            return true;
        }

        static readonly Dictionary<string, ushort> Keys = new Dictionary<string, ushort> {
            {"enter",0x0D},{"tab",9},{"esc",0x1B},{"space",0x20},{"backspace",8},{"delete",0x2E},{"insert",0x2D},{"home",0x24},{"end",0x23},
            {"pageup",0x21},{"pagedown",0x22},{"left",0x25},{"up",0x26},{"right",0x27},{"down",0x28},{"ctrl",0x11},{"shift",0x10},{"alt",0x12},{"win",0x5B},
            {"plus",0xBB},{"=",0xBB},{"minus",0xBD},{"-",0xBD},{"comma",0xBC},{"period",0xBE}
        };
        static readonly HashSet<ushort> Extended = new HashSet<ushort> { 0x2E, 0x2D, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28, 0x5B };
        static readonly Dictionary<string, string> Aliases = new Dictionary<string, string> {
            {"control","ctrl"},{"windows","win"},{"return","enter"},{"del","delete"},{"escape","esc"},{"arrowleft","left"},{"arrowright","right"},{"arrowup","up"},{"arrowdown","down"}
        };

        public static List<string> SplitKeys(string combo)
        {
            var parts = new List<string>();
            foreach (var p in (combo ?? "").Split('+'))
            {
                string k = p.Trim().Replace(" ", "").ToLowerInvariant(), a;
                if (Aliases.TryGetValue(k, out a)) k = a;
                if (k.Length > 0) parts.Add(k);
            }
            return parts;
        }
        static ushort Vk(string k)
        {
            ushort v; int f;
            if (Keys.TryGetValue(k, out v)) return v;
            if (k.Length == 1 && (char.IsDigit(k[0]) || (k[0] >= 'a' && k[0] <= 'z'))) return char.ToUpperInvariant(k[0]);
            if (k.Length > 1 && k[0] == 'f' && int.TryParse(k.Substring(1), out f) && f >= 1 && f <= 12) return (ushort)(0x6F + f);
            throw new PilotException("Unknown key: " + k + ". Use type for text.");
        }
        public static bool AreKeys(string combo)
        {
            try { return SplitKeys(combo).Select(Vk).Count() > 0; } catch (PilotException) { return false; } // Vk names the unknown key for the model; here the answer is simply no
        }
        public static void Media(ushort key) { Send(KeyInput(key, 1), KeyInput(key, 3)); }
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        // Asks the window to close, like its X button. False when it is still there, for example because it asks about unsaved work.
        public static bool Close(IntPtr h)
        {
            PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); for (int i = 0; i < 40; i++) { Thread.Sleep(50); if (!IsWindow(h) || !IsWindowVisible(h) || Cloaked(h)) return true; } return false;
        }
        [DllImport("winmm.dll")] public static extern int timeBeginPeriod(int ms);
        [DllImport("winmm.dll")] public static extern int timeEndPeriod(int ms);

        // A coarse picture of the front window, to notice when it changes and when it stands still.
        public class Look
        {
            public IntPtr Window; public int[] Dots = new int[0];
            public static bool Same(Look a, Look b)
            {
                if (a == null || b == null || a.Window != b.Window || a.Dots.Length != b.Dots.Length) return false; int off = 0;
                for (int i = 0; i < a.Dots.Length; i++) { int p = a.Dots[i], q = b.Dots[i]; if (Math.Abs((p & 255) - (q & 255)) > 20 || Math.Abs((p >> 8 & 255) - (q >> 8 & 255)) > 20 || Math.Abs((p >> 16 & 255) - (q >> 16 & 255)) > 20) off++; }
                return off <= a.Dots.Length / 900; // a blinking text cursor or a running clock does not count
            }
        }
        public static Look Glance()
        {
            var h = GetForegroundWindow(); var look = new Look { Window = h }; RECT r; if (h == IntPtr.Zero || !GetWindowRect(h, out r)) return look; int w = r.Right - r.Left, hh = r.Bottom - r.Top; if (w < 8 || hh < 8) return look;
            using (var b = new Bitmap(w, hh, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(b)) { IntPtr dc = g.GetHdc(); try { PrintWindow(h, dc, 2); } finally { g.ReleaseHdc(dc); } }
                var data = b.LockBits(new Rectangle(0, 0, w, hh), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try { const int X = 120, Y = 75; look.Dots = new int[X * Y]; for (int y = 0; y < Y; y++) for (int x = 0; x < X; x++) look.Dots[y * X + x] = Marshal.ReadInt32(data.Scan0, (hh * (2 * y + 1) / (2 * Y)) * data.Stride + (w * (2 * x + 1) / (2 * X)) * 4); }
                finally { b.UnlockBits(data); }
            }
            return look;
        }

        public static void Press(string combo)
        {
            var codes = new List<ushort>();
            foreach (var k in SplitKeys(combo)) codes.Add(Vk(k));
            if (codes.Count == 0) throw new PilotException("No key was given.");
            var list = new List<INPUT>();
            foreach (var c in codes) list.Add(KeyInput(c, Extended.Contains(c) ? 1u : 0u));
            for (int i = codes.Count - 1; i >= 0; i--) list.Add(KeyInput(codes[i], (Extended.Contains(codes[i]) ? 1u : 0u) | 2u));
            Send(list.ToArray());
        }

        // A picture of one window, even when another window covers it.
        public static byte[] Picture(IntPtr h, int maxSide)
        {
            RECT r; GetWindowRect(h, out r);
            int w = r.Right - r.Left, hh = r.Bottom - r.Top;
            if (w < 2 || hh < 2) throw new PilotException("The window has no visible area.");
            using (var full = new Bitmap(w, hh, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(full))
                {
                    IntPtr dc = g.GetHdc(); bool ok;
                    try { ok = PrintWindow(h, dc, 2); }
                    finally { g.ReleaseHdc(dc); }
                    if (!ok) throw new PilotException("Windows could not capture this window.");
                }
                double s = Math.Min(1.0, (double)maxSide / Math.Max(w, hh));
                using (var small = new Bitmap(full, Math.Max(1, (int)(w * s)), Math.Max(1, (int)(hh * s))))
                using (var ms = new MemoryStream()) { small.Save(ms, ImageFormat.Jpeg); return ms.ToArray(); }
            }
        }
    }
}
