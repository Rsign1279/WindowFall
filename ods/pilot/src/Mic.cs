// The microphone. It is opened ahead of time but only runs while Pilot listens, so it starts within a few milliseconds.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace WindowFall.Pilot
{
    public class Mic : IDisposable
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out ICollection list); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device); [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDevice device); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice { [PreserveSig] int Activate(ref Guid id, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int access, out IStore store); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IStore { int GetCount(); int GetAt(); [PreserveSig] int GetValue(ref Key k, out Value v); }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Key { public Guid Id; public int Pid; }
        [StructLayout(LayoutKind.Sequential)] struct Value { public short Type, A, B, C; public IntPtr Text, More; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value v);
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient
        {
            [PreserveSig] int Initialize(int mode, uint flags, long buffer, long period, ref Format f, IntPtr session); [PreserveSig] int GetBufferSize(out int frames); [PreserveSig] int GetStreamLatency(out long t); [PreserveSig] int GetCurrentPadding(out int n);
            [PreserveSig] int IsFormatSupported(int mode, ref Format f, out IntPtr closest); [PreserveSig] int GetMixFormat(out IntPtr f); [PreserveSig] int GetDevicePeriod(out long usual, out long least); [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr h); [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICapture { [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long at, out long clock); [PreserveSig] int ReleaseBuffer(int frames); [PreserveSig] int GetNextPacketSize(out int n); }
        [StructLayout(LayoutKind.Sequential, Pack = 2)] struct Format { public short Tag, Channels; public int Rate, BytesPerSecond; public short Block, Bits, Extra; }
        static readonly Key NameKey = new Key { Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };

        class Line : IDisposable
        {
            public string Id; public IClient Client; public ICapture Capture; public readonly AutoResetEvent Ready = new AutoResetEvent(false); public bool Alive; public float Floor = 1, Top; public readonly List<float[]> Held = new List<float[]>();
            public void Dispose() { if (Client != null) { Client.Stop(); Marshal.ReleaseComObject(Capture); Marshal.ReleaseComObject(Client); Client = null; } Ready.Dispose(); }
        }
        public class Device { public string Id, Name; }

        // Both come from the capture thread. Trouble: no microphone could be opened.
        public event Action<float[]> Sound; public event Action<string> Trouble;
        public volatile string Choice; public string Using { get; private set; } public volatile float Level; public volatile bool Silent; // Choice: the id of a microphone, or empty for the one Windows uses
        readonly Thread thread; readonly AutoResetEvent wake = new AutoResetEvent(false); volatile bool on, quit; string deaf; // deaf: a microphone that sent nothing at all, such as one with its mute button on
        public Mic(string choice) { Choice = choice ?? ""; thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest }; thread.SetApartmentState(ApartmentState.MTA); thread.Start(); }
        public void Start() { on = true; wake.Set(); }
        public void Stop() { on = false; Level = 0; wake.Set(); }
        public void Dispose() { quit = true; on = false; wake.Set(); thread.Join(1000); }

        static string IdOf(IDevice d) { string id; return d != null && d.GetId(out id) == 0 ? id : null; }
        static string NameOf(IDevice d) { IStore s; Value v; Key k = NameKey; if (d == null || d.OpenPropertyStore(0, out s) != 0 || s.GetValue(ref k, out v) != 0) return "Microphone"; string n = Marshal.PtrToStringUni(v.Text); PropVariantClear(ref v); return n; }
        static List<IDevice> Devices(IEnumerator e) { var l = new List<IDevice>(); ICollection c; int n; if (e.EnumAudioEndpoints(1, 1, out c) != 0) return l; c.GetCount(out n); for (int i = 0; i < n; i++) { IDevice d; if (c.Item(i, out d) == 0) l.Add(d); } return l; }
        public static List<Device> All() { var l = new List<Device>(); foreach (var d in Devices((IEnumerator)new Enumerator())) l.Add(new Device { Id = IdOf(d), Name = NameOf(d) }); return l; }

        static Line Open(IDevice d)
        {
            object o; Guid id = typeof(IClient).GUID; if (d == null || d.Activate(ref id, 23, IntPtr.Zero, out o) != 0) return null; var line = new Line { Id = IdOf(d), Client = (IClient)o };
            var f = new Format { Tag = 3, Channels = 1, Rate = SpeechModel.Rate, Bits = 32, Block = 4, BytesPerSecond = SpeechModel.Rate * 4 }; Guid capture = typeof(ICapture).GUID;
            // Windows converts to the format above (0x88000000) and says when there is new sound (0x40000).
            if (line.Client.Initialize(0, 0x88040000, 2000000, 0, ref f, IntPtr.Zero) != 0 || line.Client.SetEventHandle(line.Ready.SafeWaitHandle.DangerousGetHandle()) != 0 || line.Client.GetService(ref capture, out o) != 0) { Marshal.ReleaseComObject(line.Client); line.Client = null; line.Ready.Dispose(); return null; }
            line.Capture = (ICapture)o; return line;
        }

        void Run()
        {
            var list = (IEnumerator)new Enumerator(); Line main = null, spare = null;
            while (!quit)
            {
                IDevice d = null; if (Choice.Length > 0) list.GetDevice(Choice, out d); if (d == null) list.GetDefaultAudioEndpoint(1, 0, out d);
                string id = IdOf(d); if (main == null || main.Id != id) { if (main != null) main.Dispose(); main = Open(d); }
                if (!on) { wake.WaitOne(3000); if (!on) continue; if (main == null) main = Open(d); }
                if (main == null) { on = false; Tell("Pilot cannot hear you. Check your microphone in Windows Settings, under Privacy, Microphone."); continue; }
                Using = NameOf(d); Silent = false; bool lost = main.Client.Start() != 0; int began = Environment.TickCount; main.Alive = false; main.Held.Clear(); bool looked = false; Line talking = main;
                if (Choice.Length == 0 && deaf == main.Id) { spare = Spare(list, main.Id); looked = true; }
                while (on && !quit && !lost)
                {
                    if (spare == null) main.Ready.WaitOne(100); else WaitHandle.WaitAny(new WaitHandle[] { main.Ready, spare.Ready }, 100);
                    lost = !Take(main, talking == main);
                    if (main.Alive && deaf == main.Id) deaf = null;
                    if (spare != null && !Take(spare, talking == spare)) { spare.Dispose(); spare = null; talking = main; }
                    if (main.Alive || Choice.Length > 0) { if (spare != null && talking == main) { spare.Dispose(); spare = null; } }
                    else if (!looked && unchecked(Environment.TickCount - began) > 220) { looked = true; deaf = main.Id; spare = Spare(list, main.Id); } // pure zeros: this microphone is muted, so try another one
                    if (spare != null && talking == main && !main.Alive && spare.Top > 0.0008f && spare.Top > spare.Floor * 8) { // someone talks, and only the other one hears it
                        talking = spare; Using = Name(list, spare.Id); foreach (var s in spare.Held) Give(s); spare.Held.Clear(); }
                    Silent = !main.Alive && (spare == null || !spare.Alive) && unchecked(Environment.TickCount - began) > 900;
                }
                Level = 0; main.Client.Stop(); main.Client.Reset(); if (spare != null) { spare.Dispose(); spare = null; }
                if (lost) { main.Dispose(); main = null; Thread.Sleep(60); } // unplugged, or Windows changed the format: open it again and go on
            }
            if (main != null) main.Dispose();
        }
        static string Name(IEnumerator list, string id) { IDevice d; list.GetDevice(id, out d); return NameOf(d); }
        static Line Spare(IEnumerator list, string not) { foreach (var d in Devices(list)) if (IdOf(d) != not) { var l = Open(d); if (l != null && l.Client.Start() == 0) return l; if (l != null) l.Dispose(); } return null; }
        // False when the microphone is gone.
        bool Take(Line l, bool give)
        {
            while (true)
            {
                int n, flags; IntPtr p; long a, b; int r = l.Capture.GetNextPacketSize(out n); if (r != 0) return false; if (n == 0) return true;
                if (l.Capture.GetBuffer(out p, out n, out flags, out a, out b) != 0) return false; var s = new float[n]; if ((flags & 2) == 0) Marshal.Copy(p, s, 0, n); l.Capture.ReleaseBuffer(n);
                float top = 0; foreach (float v in s) top = Math.Max(top, Math.Abs(v)); if (top > 1e-7f) { l.Alive = true; l.Top = top; l.Floor = Math.Min(l.Floor * 1.002f, Math.Max(top, 1e-5f)); }
                if (give) Give(s); else { l.Held.Add(s); if (l.Held.Count > 200) l.Held.RemoveAt(0); }
            }
        }
        void Give(float[] s) { float top = 0; foreach (float v in s) top = Math.Max(top, Math.Abs(v)); Level = Math.Max(top, Level * 0.86f); var h = Sound; if (h != null) h(s); }
        void Tell(string t) { var h = Trouble; if (h != null) h(t); }
    }
}
