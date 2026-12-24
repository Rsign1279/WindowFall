// Turns speech into text on this PC with the open-source sherpa-onnx engine. No sound is saved and none leaves the computer.
// It works while the owner is still talking, so the text is normally ready the moment they stop.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace WindowFall.Pilot
{
    // The speech model and the voice detector, called through the engine's C interface.
    public class SpeechModel : IDisposable
    {
        public const string Version = "1.13.8"; public const int Rate = 16000, Window = 512; public static int Before = Rate / 5, After = Rate / 2; // the layouts below belong to this version
        const string Dll = "sherpa-onnx-c-api";
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string file, IntPtr zero, uint flags);
        [DllImport(Dll)] static extern IntPtr SherpaOnnxGetVersionStr();
        [DllImport(Dll)] static extern IntPtr SherpaOnnxCreateOfflineRecognizer(byte[] config);
        [DllImport(Dll)] static extern void SherpaOnnxDestroyOfflineRecognizer(IntPtr r);
        [DllImport(Dll)] static extern IntPtr SherpaOnnxCreateOfflineStream(IntPtr r);
        [DllImport(Dll)] static extern void SherpaOnnxDestroyOfflineStream(IntPtr s);
        [DllImport(Dll)] static extern void SherpaOnnxAcceptWaveformOffline(IntPtr s, int rate, float[] samples, int n);
        [DllImport(Dll)] static extern void SherpaOnnxDecodeOfflineStream(IntPtr r, IntPtr s);
        [DllImport(Dll)] static extern IntPtr SherpaOnnxGetOfflineStreamResult(IntPtr s);
        [DllImport(Dll)] static extern void SherpaOnnxDestroyOfflineRecognizerResult(IntPtr r);
        [DllImport(Dll)] static extern IntPtr SherpaOnnxCreateVoiceActivityDetector(byte[] config, float seconds);
        [DllImport(Dll)] static extern void SherpaOnnxDestroyVoiceActivityDetector(IntPtr v);
        [DllImport(Dll)] static extern void SherpaOnnxVoiceActivityDetectorAcceptWaveform(IntPtr v, float[] samples, int n);
        [DllImport(Dll)] static extern int SherpaOnnxVoiceActivityDetectorDetected(IntPtr v);
        [DllImport(Dll)] static extern void SherpaOnnxVoiceActivityDetectorClear(IntPtr v);
        [DllImport(Dll)] static extern void SherpaOnnxVoiceActivityDetectorReset(IntPtr v);

        // Fills a C structure: p is a pointer, i a 32-bit value, | the end of an inner structure. Everything that is not set stays zero, which means "default".
        class Layout : IDisposable
        {
            readonly byte[] data; readonly List<int> at = new List<int>(); readonly List<IntPtr> texts = new List<IntPtr>();
            public Layout(string fields)
            {
                int n = 0; foreach (char c in fields) { if (c == ' ') continue; if (c != 'i') n = (n + 7) & ~7; if (c == '|') continue; at.Add(n); n += c == 'i' ? 4 : 8; }
                data = new byte[(n + 7) & ~7];
            }
            public Layout Set(int field, object v)
            {
                byte[] b; if (v is string) { byte[] t = Encoding.UTF8.GetBytes((string)v + "\0"); IntPtr p = Marshal.AllocHGlobal(t.Length); Marshal.Copy(t, 0, p, t.Length); texts.Add(p); b = BitConverter.GetBytes(p.ToInt64()); }
                else b = v is float ? BitConverter.GetBytes((float)v) : BitConverter.GetBytes((int)v);
                b.CopyTo(data, at[field]); return this;
            }
            public byte[] Bytes { get { return data; } }
            public void Dispose() { foreach (var p in texts) Marshal.FreeHGlobal(p); }
        }
        IntPtr recognizer, voice;

        public static bool Present(string folder) { return File.Exists(Path.Combine(folder, "encoder.int8.onnx")) && File.Exists(Path.Combine(folder, Dll + ".dll")); }
        public SpeechModel(string folder, int threads)
        {
            foreach (var f in new[] { "onnxruntime.dll", Dll + ".dll" }) // by full path, because Windows has an older onnxruntime of its own
                if (LoadLibraryEx(Path.Combine(folder, f), IntPtr.Zero, 8) == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            string v = Marshal.PtrToStringAnsi(SherpaOnnxGetVersionStr()); if (v != Version) throw new InvalidOperationException("The speech engine is version " + v + ", but Pilot needs " + Version + ".");
            Func<string, string> file = delegate(string n) { return Path.Combine(folder, n); };
            // features, transducer, paraformer, nemo, whisper, tdnn, tokens, threads and debug, provider, model type, 3 more, then the other model kinds, language model, decoding
            using (var c = new Layout("ii ppp p p ppppiii p p ii p p ppp ppi ppppp pp p p ppppi p p p ppppppiiiipip p ppppiiiiip pppii pi p i p i pp i ppp"))
            {
                c.Set(0, Rate).Set(1, 80).Set(2, file("encoder.int8.onnx")).Set(3, file("decoder.int8.onnx")).Set(4, file("joiner.int8.onnx")).Set(15, file("tokens.txt")).Set(16, threads).Set(18, "cpu").Set(19, "nemo_transducer").Set(74, "greedy_search");
                recognizer = SherpaOnnxCreateOfflineRecognizer(c.Bytes);
            }
            if (recognizer == IntPtr.Zero) throw new InvalidOperationException("The speech model could not be loaded.");
            using (var c = new Layout("piiiii| ii p i piiiii"))
            {
                c.Set(0, file("silero_vad.onnx")).Set(1, 0.4f).Set(2, 0.1f).Set(3, 0.06f).Set(4, Window).Set(5, 600f).Set(6, Rate).Set(7, 1).Set(8, "cpu");
                voice = SherpaOnnxCreateVoiceActivityDetector(c.Bytes, 60);
            }
            if (voice == IntPtr.Zero) throw new InvalidOperationException("The voice detector could not be loaded.");
        }
        public string Read(float[] sound, int from, int to)
        {
            var part = new float[Before + to - from + After]; Array.Copy(sound, from, part, Before, to - from); // silence around it helps with short commands and the last word
            float top = 0; for (int i = Before; i < Before + to - from; i++) top = Math.Max(top, Math.Abs(part[i])); // a quiet microphone is made as loud as a normal one
            if (top > 0.0001f && top < 0.5f) { float gain = Math.Min(600, 0.5f / top); for (int i = Before; i < Before + to - from; i++) part[i] *= gain; }
            IntPtr s = SherpaOnnxCreateOfflineStream(recognizer);
            try
            {
                SherpaOnnxAcceptWaveformOffline(s, Rate, part, part.Length); SherpaOnnxDecodeOfflineStream(recognizer, s); IntPtr r = SherpaOnnxGetOfflineStreamResult(s), t = Marshal.ReadIntPtr(r); int n = 0;
                while (Marshal.ReadByte(t, n) != 0) n++; var b = new byte[n]; Marshal.Copy(t, b, 0, n); SherpaOnnxDestroyOfflineRecognizerResult(r); return Encoding.UTF8.GetString(b).Trim();
            }
            finally { SherpaOnnxDestroyOfflineStream(s); }
        }
        // True while someone talks. Takes Window samples at a time.
        public bool Voice(float[] window) { SherpaOnnxVoiceActivityDetectorAcceptWaveform(voice, window, window.Length); SherpaOnnxVoiceActivityDetectorClear(voice); return SherpaOnnxVoiceActivityDetectorDetected(voice) != 0; }
        public void Fresh() { SherpaOnnxVoiceActivityDetectorReset(voice); }
        public void Dispose() { if (recognizer != IntPtr.Zero) SherpaOnnxDestroyOfflineRecognizer(recognizer); if (voice != IntPtr.Zero) SherpaOnnxDestroyVoiceActivityDetector(voice); recognizer = voice = IntPtr.Zero; }
    }

    // Follows one conversation: finds where the owner starts and stops, and keeps the text up to date.
    public class Ears : IDisposable
    {
        const int Rate = SpeechModel.Rate, Lead = Rate * 35 / 100, Tail = Rate * 7 / 100, Hush = Rate * 6 / 100, Long = Rate * 9, StepMs = 90;
        readonly SpeechModel model; readonly object gate = new object(); readonly Queue<float[]> waiting = new Queue<float[]>(); readonly AutoResetEvent more = new AutoResetEvent(false); readonly Thread worker;
        // Events come from the worker thread.
        public event Action<string> Partial, Heard; public event Action Voiced;
        volatile bool quit, handsFree; bool fresh; Action<string> done; int epoch; // epoch: counts starts and cancels
        float[] sound = new float[Rate * 30]; int count, checkedTo, first, last, readTo, endAt; bool voiced, settled; string before = "", text = ""; float loud; readonly float[] window = new float[SpeechModel.Window]; int lastRead;

        public Ears(SpeechModel m) { model = m; Clear(); worker = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; worker.Start(); }
        public void Begin(bool free) { lock (gate) { waiting.Clear(); fresh = true; epoch++; done = null; handsFree = free; } more.Set(); }
        public void Feed(float[] samples) { lock (gate) waiting.Enqueue(samples); more.Set(); }
        // Gives the text of everything since Begin, normally at once.
        public void Finish(Action<string> then) { lock (gate) { done = then; endAt = -1; } more.Set(); }
        public void Cancel() { Begin(false); }
        public void Dispose() { quit = true; more.Set(); worker.Join(3000); model.Dispose(); }

        void Clear() { count = checkedTo = readTo = 0; first = last = -1; voiced = settled = false; before = text = ""; loud = 0; }
        // Drops what was read and keeps listening.
        void Next(bool keepText) { string t = keepText ? (before + " " + text).Trim() : ""; int rest = count - checkedTo; Array.Copy(sound, checkedTo, sound, 0, rest); count = rest; checkedTo = readTo = 0; first = last = -1; voiced = settled = false; text = ""; before = t; }
        string All { get { return Tidy((before + " " + text).Trim()); } }

        void Work()
        {
            while (!quit)
            {
                more.WaitOne(20); Action<string> finish; int mine; bool begin;
                lock (gate)
                {
                    begin = fresh; fresh = false; finish = done; mine = epoch; if (begin) { Clear(); model.Fresh(); }
                    while (waiting.Count > 0) { var s = waiting.Dequeue(); if (count + s.Length > sound.Length) Array.Resize(ref sound, sound.Length * 2); s.CopyTo(sound, count); count += s.Length; }
                }
                Listen();
                if (finish != null) { End(finish, mine); continue; }
                bool newWords = first >= 0 && last > readTo, paused = first >= 0 && !voiced && !settled;
                if (paused || (newWords && unchecked(Environment.TickCount - lastRead) >= StepMs)) { Read(); if (Current(mine)) Tell(Partial, All); }
                if (!settled || !Current(mine)) continue;
                int silence = count - last;
                if (handsFree && silence >= Patience(All) * Rate / 1000) { string t = All; Next(false); if (t.Length > 0) Tell(Heard, t); }
                else if (!handsFree && count - first > Long && silence > Rate * 3 / 10) Next(true); // long dictation is read in parts, so it stays fast
            }
        }
        bool Current(int mine) { lock (gate) return mine == epoch; }
        static void Tell(Action<string> to, string t) { if (to != null) to(t); }

        void Listen()
        {
            while (count - checkedTo >= window.Length)
            {
                float peak = 0; for (int i = 0; i < window.Length; i++) peak = Math.Max(peak, Math.Abs(sound[checkedTo + i])); loud = Math.Max(peak, loud * 0.995f);
                float gain = loud < 0.0002f ? 1 : Math.Max(1, Math.Min(600, 0.35f / loud)); for (int i = 0; i < window.Length; i++) window[i] = sound[checkedTo + i] * gain; // quiet microphones too
                bool now = model.Voice(window); checkedTo += window.Length;
                if (now) { if (first < 0) { first = Math.Max(0, checkedTo - window.Length - Lead); var v = Voiced; if (v != null) v(); } last = checkedTo; settled = false; }
                voiced = now;
            }
        }
        void Read()
        {
            int to = count; bool pause = !voiced; text = model.Read(sound, first, to); readTo = to; settled = pause; lastRead = Environment.TickCount;
        }
        void End(Action<string> finish, int mine)
        {
            if (endAt < 0) endAt = voiced && !Quiet(count - Hush) ? count + Tail : count; // the key often comes up during the last word
            if (count < endAt && silentTicks++ < 8) return; silentTicks = 0; // the microphone may already be closed
            if (first < 0 && loud > 0.0002f && count > Rate / 5) { first = 0; last = count; } // whispering can escape the detector
            if (first >= 0 && !settled && !(readTo - first > Hush && Quiet(readTo - Hush))) Read(); // what was read last already has every word
            string t = All; lock (gate) { if (mine != epoch || done != finish) return; done = null; } Clear(); finish(t);
        }
        int silentTicks;
        // True when nothing but background noise came after this point.
        bool Quiet(int from) { float peak = 0; for (int i = Math.Max(0, from); i < count; i++) peak = Math.Max(peak, Math.Abs(sound[i])); return peak < loud * 0.06f; }

        // How long a pause ends a sentence. A complete short command goes at once; "open Notepad and" waits for the rest.
        public static int Patience(string t)
        {
            if (Regex.IsMatch(t, @"(,|\.\.\.|\b(and|or|then|to|the|a|an|for|with|in|on|at|of|my|about|called|named|saying|that|is|if|because|so|but|from|type|search|write))[.]?$", RegexOptions.IgnoreCase)) return 1300;
            var q = Quick.Parse(t); if (q != null && q.Steps.Count == 1 && (q.Steps[0].Action == "key" || q.Steps[0].Action == "scroll")) return 170;
            if (Regex.IsMatch(Quick.Bare(t), "^(stop|stop it|cancel|never mind|stop listening)$", RegexOptions.IgnoreCase)) return 90;
            return q != null && (q.App != null || q.Click != null || q.Window != null) ? 300 : 480;
        }
        // Names of apps and sites that speech recognition may spell its own way: "Spatify" is Spotify.
        public static string[] Names = { "Spotify", "YouTube", "Netflix", "Facebook", "Instagram", "LinkedIn", "WhatsApp", "Discord", "Notepad", "Photoshop", "PowerPoint", "Wikipedia", "Outlook", "Calculator", "Minecraft", "GitHub", "Telegram", "Blender", "Firefox", "OneDrive" };
        static string Named(string word)
        {
            string w = word.ToLowerInvariant(); string best = null;
            foreach (var n in Names) { string l = n.ToLowerInvariant(); if (l == w) return n; if (l[0] == w[0] && Far(l, w) <= (l.Length >= 7 ? 2 : 1)) best = best == null ? n : word; }
            return best ?? word;
        }
        public static int Far(string a, string b)
        {
            if (Math.Abs(a.Length - b.Length) > 2) return 9; var d = new int[a.Length + 1, b.Length + 1]; for (int i = 0; i <= a.Length; i++) d[i, 0] = i; for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1)); return d[a.Length, b.Length];
        }
        // Leaves out hesitation, and sounds that are not words.
        public static string Tidy(string t)
        {
            t = Regex.Replace(t, @"(^|(?<=[\s,.]))(u+m+|u+h+|e+r+m*|h+m+|mm+-?hm+)\b[,.]?\s*", "", RegexOptions.IgnoreCase).Trim(' ', ',');
            if (!Regex.IsMatch(t, @"[\p{L}\p{N}]")) return "";
            t = Regex.Replace(t, @"(?<=\p{L})(?=[$€£₹]\d)", " ");
            t = Regex.Replace(t, @"\b(at|by|until|till|around|before|after) (\d{1,2})\.([0-5]\d)\b(?!\s*(%|percent|dollars|euros|pounds|rupees))", "$1 $2:$3", RegexOptions.IgnoreCase); // a time, not a number
            t = Regex.Replace(t, @"(?<=\w,? )\p{Lu}\p{L}{5,}(?![\w-])", delegate(Match m) { return Named(m.Value); });
            return char.ToUpper(t[0]) + t.Substring(1);
        }
    }
}
