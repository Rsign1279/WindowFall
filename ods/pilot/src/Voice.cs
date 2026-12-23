// Listening and speaking. Speech is turned into text on this PC, see Ears.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Speech.Synthesis;
using System.Threading;

namespace WindowFall.Pilot
{
    class Voice : IDisposable
    {
        // All events come from another thread.
        public event Action<string> Partial, Heard, Trouble; public event Action Changed;
        public bool On { get; private set; } public bool Ready { get { return ears != null; } } public bool HandsFree { get; private set; }
        public Mic Mic { get; private set; }
        readonly object gate = new object(); readonly SpeechSynthesizer speaker = new SpeechSynthesizer(); readonly List<float[]> early = new List<float[]>(); // early: what was said while the model was still loading
        volatile Ears ears; volatile bool speaking; bool failed; Action afterLoad;
        public static string Folder { get { return Path.Combine(Path.GetDirectoryName(typeof(Voice).Assembly.Location), "speech"); } }

        public Voice(string microphone)
        {
            speaker.Rate = 1; speaker.SetOutputToDefaultAudioDevice(); speaker.SpeakCompleted += delegate { speaking = false; };
            Mic = new Mic(microphone); Mic.Sound += Sound; Mic.Trouble += delegate(string t) { Stop(); Tell(Trouble, t); };
            var load = new Thread(Load) { IsBackground = true }; load.Start();
        }
        void Load()
        {
            try
            {
                var m = new SpeechModel(Folder, Math.Max(2, Math.Min(4, Environment.ProcessorCount / 2))); m.Read(new float[SpeechModel.Rate], 0, SpeechModel.Rate); // the first use is slow, so it happens now
                var e = new Ears(m); e.Partial += delegate(string t) { if (On) Tell(Partial, t); }; e.Heard += delegate(string t) { if (On) Tell(Heard, t); };
                Action then; lock (gate) { if (On) { e.Begin(HandsFree); foreach (var s in early) e.Feed(s); } early.Clear(); ears = e; then = afterLoad; afterLoad = null; }
                if (then != null) then();
            }
            catch (Exception) { failed = true; if (On) Missing(); } // files are missing or damaged; talking then explains it
            Raise();
        }
        void Missing() { Stop(); Tell(Trouble, "Pilot's speech files are missing. Run install.ps1 again to get them."); }

        public float Level { get { return !On || speaking ? 0 : Mic.Level; } }
        public void Start(bool handsFree)
        {
            if (On) return; if (failed) { Missing(); return; }
            lock (gate) { On = true; HandsFree = handsFree; early.Clear(); if (ears != null) ears.Begin(handsFree); } Mic.Start(); Raise();
        }
        void Sound(float[] s) { if (!On || (speaking && HandsFree)) return; lock (gate) { if (ears != null) ears.Feed(s); else if (early.Count < 6000) early.Add(s); } } // Pilot does not listen to its own voice
        // The owner let go of the key: gives everything that was said.
        public void Finish(Action<string> then)
        {
            Action go = delegate { ears.Finish(delegate(string t) { Mic.Stop(); On = false; Raise(); then(t); }); };
            lock (gate) if (ears == null && !failed) { afterLoad = go; return; }
            if (failed) then(""); else go();
        }
        public void Stop() { if (!On) return; On = false; Mic.Stop(); lock (gate) { afterLoad = null; early.Clear(); if (ears != null) ears.Cancel(); } Raise(); }
        public void Forget() { lock (gate) if (ears != null) ears.Begin(HandsFree); } // drops the words so far and keeps listening
        void Raise() { var c = Changed; if (c != null) c(); }
        static void Tell(Action<string> to, string text) { if (to != null) to(text); }

        public void Say(string text) { speaking = true; speaker.SpeakAsyncCancelAll(); speaking = true; speaker.SpeakAsync(text.Length > 600 ? text.Substring(0, 600) : text); }
        public void Quiet() { speaker.SpeakAsyncCancelAll(); speaking = false; }
        public void Dispose() { On = false; Quiet(); Mic.Dispose(); var e = ears; if (e != null) e.Dispose(); speaker.Dispose(); }
    }

    // The key the owner holds while talking. It looks at that key only, and at the others just while it is held,
    // so a shortcut such as Ctrl+C never starts a recording that is kept.
    class TalkKey
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        const int TapMs = 250, AgainMs = 450; public volatile string Name;
        public event Action Down, Up, Cancel, DoubleTap; // from another thread
        public TalkKey(string name) { Name = name; var t = new Thread(Watch) { IsBackground = true }; t.Start(); }
        static bool Held(int key) { return GetAsyncKeyState(key) < 0; }
        static bool OthersHeld(int own) { for (int k = 8; k < 255; k++) if (k != own && k != 0x10 && k != 0x11 && k != 0x12 && Held(k)) return true; return false; }
        void Watch()
        {
            int lastTap = Environment.TickCount - 60000;
            while (true)
            {
                Thread.Sleep(8); int key = Name == "rightctrl" ? 0xA3 : Name == "rightshift" ? 0xA1 : Name == "f8" ? 0x77 : 0; if (key == 0 || !Held(key)) continue;
                int start = Environment.TickCount; bool other = OthersHeld(key); if (!other) Down();
                while (Held(key)) { Thread.Sleep(5); if (!other && OthersHeld(key)) { other = true; Cancel(); } }
                if (other) continue; int now = Environment.TickCount;
                if (unchecked(now - start) >= TapMs) { Up(); continue; }
                Cancel(); if (unchecked(now - lastTap) < AgainMs) { DoubleTap(); lastTap = now - 60000; } else lastTap = now;
            }
        }
    }
}
