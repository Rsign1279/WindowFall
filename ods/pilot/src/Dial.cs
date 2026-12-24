// Sound, music and brightness, set directly instead of by clicking through an app.
using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WindowFall.Pilot
{
    public static class Dial
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEnumerator { int EnumAudioEndpoints(); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice { [PreserveSig] int Activate(ref Guid id, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume
        {
            int Register(); int Unregister(); int GetChannelCount(); int SetLevel(); [PreserveSig] int SetScalar(float level, ref Guid context); int GetLevel(); [PreserveSig] int GetScalar(out float level);
            int SetChannelLevel(); int SetChannelScalar(); int GetChannelLevel(); int GetChannelScalar(); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool on, ref Guid context); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool on);
        }
        static IVolume Speakers()
        {
            IDevice d; object o; Guid id = typeof(IVolume).GUID;
            if (((IEnumerator)new Enumerator()).GetDefaultAudioEndpoint(0, 1, out d) != 0 || d.Activate(ref id, 23, IntPtr.Zero, out o) != 0) throw new PilotException("Windows has no speaker or headphones right now.");
            return (IVolume)o;
        }
        public static int Volume { get { float v; Speakers().GetScalar(out v); return (int)Math.Round(v * 100); } }

        static readonly Regex Form = new Regex(@"^\s*(?:(volume|brightness)\s+(?:(\d{1,3})\s*%?|(up|down))|(mute|unmute|play pause|next track|previous track))\s*$", RegexOptions.IgnoreCase);
        public static bool Understands(string text) { return Form.IsMatch(text ?? ""); }

        public static string Do(string text)
        {
            var m = Form.Match(text ?? ""); if (!m.Success) throw new PilotException("give text as volume 30, volume up, volume down, mute, unmute, play pause, next track, previous track or brightness 50.");
            Guid none = Guid.Empty; string what = m.Groups[1].Value.ToLowerInvariant(), key = m.Groups[4].Value.ToLowerInvariant();
            if (what == "volume")
            {
                var s = Speakers(); int level = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : Volume + (m.Groups[3].Value.ToLowerInvariant() == "up" ? 10 : -10); level = Math.Max(0, Math.Min(100, level));
                s.SetScalar(level / 100f, ref none); if (level > 0) s.SetMute(false, ref none);
                if (Math.Abs(Volume - level) > 1) throw new PilotException("Windows did not change the volume."); return "ok, the volume is " + level + "%";
            }
            if (what == "brightness") return Brightness(m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : -1, m.Groups[3].Value.ToLowerInvariant() == "up");
            if (key == "mute" || key == "unmute") { bool on; var s = Speakers(); s.SetMute(key == "mute", ref none); s.GetMute(out on); if (on != (key == "mute")) throw new PilotException("Windows did not change the sound."); return "ok"; }
            Native.Media(key == "play pause" ? (ushort)0xB3 : key == "next track" ? (ushort)0xB0 : (ushort)0xB1); return "ok";
        }
        static string Brightness(int level, bool up)
        {
            try
            {
                if (level < 0) using (var get = new System.Management.ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness")) foreach (System.Management.ManagementObject o in get.Get()) level = Convert.ToInt32(o["CurrentBrightness"]) + (up ? 10 : -10);
                level = Math.Max(0, Math.Min(100, level)); bool done = false;
                using (var set = new System.Management.ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods")) foreach (System.Management.ManagementObject o in set.Get()) { o.InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)level }); done = true; }
                if (done) return "ok, the brightness is " + level + "%";
            }
            catch (System.Management.ManagementException) { } // separate monitors do not offer this
            throw new PilotException("this screen does not let Windows set its brightness. Its own buttons do.");
        }
    }
}
