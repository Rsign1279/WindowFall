// Listening and speaking. Windows' own online speech is used when the owner has it turned on; otherwise the offline recogniser.
using System;
using System.Runtime.InteropServices;
using System.Speech.Synthesis;
using System.Threading;
using Windows.Foundation;
using Windows.Media.SpeechRecognition;
using Offline = System.Speech.Recognition;

namespace WindowFall.Pilot
{
    class Voice : IDisposable
    {
        const int PrivacyOff = unchecked((int)0x80045509);
        // All events come from another thread.
        public event Action<string> Partial, Heard, Trouble; public event Action Changed;
        public bool On { get; private set; } public bool UsingOffline { get; private set; } public bool Ready { get; private set; } // Ready: Windows is really listening
        readonly object gate = new object(); readonly SpeechSynthesizer speaker = new SpeechSynthesizer(); readonly Meter meter = new Meter();
        SpeechRecognizer online; volatile int turn; // counts starts and stops, so late work knows it is out of date
        Offline.SpeechRecognitionEngine offline; volatile bool speaking;
        public Voice()
        {
            speaker.Rate = 1; speaker.SetOutputToDefaultAudioDevice();
            speaker.SpeakCompleted += delegate { speaking = false; };
        }
        public float Level { get { var o = offline; return !On || speaking ? 0 : o != null ? Math.Max(meter.Peak(), o.AudioLevel / 100f) : meter.Peak(); } }

        static void Wait(IAsyncInfo i) { while (i.Status == AsyncStatus.Started) Thread.Sleep(10); if (i.Status == AsyncStatus.Error) throw i.ErrorCode; }

        public void Start()
        {
            if (On) return; On = true; Ready = false; int mine = ++turn; Raise();
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (gate)
                {
                    if (!On || mine != turn) return; // stopped, or started again, in the meantime
                    try { StartOnline(); UsingOffline = false; }
                    catch (Exception e) // Windows reports a missing language, microphone or permission in many ways, and offline speech may still work
                    {
                        CloseOnline();
                        try { StartOffline(); UsingOffline = e.HResult == PrivacyOff; }
                        catch (Exception f) { CloseOffline(); On = false; Tell(Trouble, "Pilot cannot hear you. Check your microphone in Windows Settings, under Privacy, Microphone. (" + f.Message.Trim() + ")"); }
                    }
                }
                Ready = On && mine == turn; Raise();
            });
        }
        // Lets Windows finish the sentence it is hearing, then stops. The last words arrive through Heard before done runs.
        public void Finish(Action done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (gate)
                {
                    turn++;
                    if (online != null) try { Wait(online.ContinuousRecognitionSession.StopAsync()); } catch (Exception) { } // Windows throws several kinds when it already stopped by itself
                    var r = offline;
                    if (r != null) using (var end = new ManualResetEvent(false)) { r.RecognizeCompleted += delegate { end.Set(); }; r.RecognizeAsyncStop(); end.WaitOne(2500); r = null; CloseOffline(); }
                    CloseOnline(); On = false; Ready = false;
                }
                Raise(); done();
            });
        }
        public void Stop()
        {
            if (!On) return; On = false; Ready = false; int closing = ++turn; Raise();
            ThreadPool.QueueUserWorkItem(delegate { lock (gate) { if (closing == turn) { CloseOnline(); CloseOffline(); } } });
        }
        void Raise() { var c = Changed; if (c != null) c(); }
        static void Tell(Action<string> to, string text) { if (to != null) to(text); }

        void StartOnline()
        {
            var r = online = new SpeechRecognizer();
            r.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "task")); var c = r.CompileConstraintsAsync(); Wait(c);
            if (c.GetResults().Status != SpeechRecognitionResultStatus.Success) throw new InvalidOperationException("Windows speech is not available.");
            r.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromMinutes(3);
            r.HypothesisGenerated += delegate(SpeechRecognizer s, SpeechRecognitionHypothesisGeneratedEventArgs a) { if (!speaking) Tell(Partial, a.Hypothesis.Text); };
            r.ContinuousRecognitionSession.ResultGenerated += delegate(SpeechContinuousRecognitionSession s, SpeechContinuousRecognitionResultGeneratedEventArgs a) { if (!speaking && a.Result.Text.Trim().Length > 0) Tell(Heard, a.Result.Text.Trim()); };
            r.ContinuousRecognitionSession.Completed += delegate { if (ReferenceEquals(r, online)) Stop(); };
            Wait(r.ContinuousRecognitionSession.StartAsync());
        }
        void CloseOnline() { var r = online; online = null; if (r != null) r.Dispose(); }
        void StartOffline()
        {
            var r = offline = new Offline.SpeechRecognitionEngine(); r.LoadGrammar(new Offline.DictationGrammar()); r.SetInputToDefaultAudioDevice(); r.EndSilenceTimeout = TimeSpan.FromMilliseconds(900);
            r.SpeechHypothesized += delegate(object o, Offline.SpeechHypothesizedEventArgs a) { if (!speaking) Tell(Partial, a.Result.Text); };
            r.SpeechRecognized += delegate(object o, Offline.SpeechRecognizedEventArgs a) { if (!speaking && a.Result.Confidence > 0.35) Tell(Heard, a.Result.Text); };
            r.RecognizeAsync(Offline.RecognizeMode.Multiple);
        }
        void CloseOffline() { var r = offline; offline = null; if (r != null) r.Dispose(); }

        public void Say(string text) { speaking = true; speaker.SpeakAsyncCancelAll(); speaking = true; speaker.SpeakAsync(text.Length > 600 ? text.Substring(0, 600) : text); }
        public void Quiet() { speaker.SpeakAsyncCancelAll(); speaking = false; }
        public void Dispose() { On = false; Quiet(); lock (gate) { CloseOnline(); CloseOffline(); } speaker.Dispose(); }
    }

    // The key the owner holds while talking. It looks at that key only, and at the others just while it is held,
    // so a shortcut such as Ctrl+C never starts a recording that is kept.
    class TalkKey
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        const int TapMs = 300, AgainMs = 450; public volatile string Name;
        public event Action Down, Up, Cancel, DoubleTap; // from another thread
        public TalkKey(string name) { Name = name; var t = new Thread(Watch) { IsBackground = true }; t.Start(); }
        static bool Held(int key) { return GetAsyncKeyState(key) < 0; }
        static bool OthersHeld(int own) { for (int k = 8; k < 255; k++) if (k != own && k != 0x10 && k != 0x11 && k != 0x12 && Held(k)) return true; return false; }
        void Watch()
        {
            int lastTap = Environment.TickCount - 60000;
            while (true)
            {
                Thread.Sleep(15); int key = Name == "rightctrl" ? 0xA3 : Name == "rightshift" ? 0xA1 : Name == "f8" ? 0x77 : 0; if (key == 0 || !Held(key)) continue;
                int start = Environment.TickCount; bool other = OthersHeld(key); if (!other) Down();
                while (Held(key)) { Thread.Sleep(15); if (!other && OthersHeld(key)) { other = true; Cancel(); } }
                if (other) continue; int now = Environment.TickCount;
                if (unchecked(now - start) >= TapMs) { Up(); continue; }
                Cancel(); if (unchecked(now - lastTap) < AgainMs) { DoubleTap(); lastTap = now - 60000; } else lastTap = now;
            }
        }
    }

    // How loud the microphone is right now, from Windows' own level meter.
    class Meter
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr list); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice { [PreserveSig] int Activate(ref Guid id, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMeter { [PreserveSig] int GetPeakValue(out float v); }
        IMeter meter; int retry;
        public float Peak()
        {
            float v = 0;
            if (meter == null && unchecked(Environment.TickCount - retry) >= 0) { retry = Environment.TickCount + 2000; Open(); }
            if (meter != null && meter.GetPeakValue(out v) != 0) { meter = null; return 0; } // the microphone was unplugged
            return v;
        }
        void Open()
        {
            IDevice d; object o; Guid id = typeof(IMeter).GUID;
            if (((IEnumerator)new Enumerator()).GetDefaultAudioEndpoint(1, 0, out d) == 0 && d.Activate(ref id, 23, IntPtr.Zero, out o) == 0) meter = (IMeter)o;
        }
    }
}
