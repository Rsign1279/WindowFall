// What Pilot remembers between runs: settings and past tasks. Both stay in this Windows account.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace WindowFall.Pilot
{
    public class Settings
    {
        public static readonly string[] Models = { "haiku", "sonnet", "opus" };
        public static readonly string[] Colors = { "#FFB000", "#FF7A66", "#4CC3F0", "#4FD6A5", "#D58BF2" };

        public static readonly string[] TalkKeys = { "rightctrl", "rightshift", "f8", "off" };

        public string Model = "sonnet", Color = "#FFB000", Theme = "system", Place = "center", Instructions = "", Talk = "rightctrl", Microphone = ""; // Microphone: empty follows Windows
        public int Speed = 1; // 0 deliberate, 1 balanced, 2 fast
        public bool Speak = true, OnlyByName, AskEveryStep, FullAccess, StartWithWindows, KeepBar = true;

        public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowFall Pilot"); } }
        public static string FileIn(string name) { Directory.CreateDirectory(Folder); return Path.Combine(Folder, name); }

        public static Settings Load()
        {
            string path = FileIn("settings.json");
            return Clean(File.Exists(path) ? new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path)) : null);
        }
        // Values from an older version or a hand edit fall back to the defaults.
        public static Settings Clean(Settings s)
        {
            s = s ?? new Settings(); var d = new Settings();
            if (!Models.Contains(s.Model)) s.Model = d.Model;
            if (!Colors.Contains(s.Color)) s.Color = d.Color;
            if (s.Theme != "light" && s.Theme != "dark") s.Theme = d.Theme;
            if (s.Place != "left" && s.Place != "right") s.Place = d.Place;
            if (!TalkKeys.Contains(s.Talk)) s.Talk = d.Talk;
            if (s.Speed < 0 || s.Speed > 2) s.Speed = d.Speed;
            if (s.AskEveryStep) s.FullAccess = false; // the careful one wins
            s.Instructions = s.Instructions ?? ""; s.Microphone = s.Microphone ?? "";
            return s;
        }
        public void Save() { File.WriteAllText(FileIn("settings.json"), new JavaScriptSerializer().Serialize(this)); }
        public int GlideMs { get { return new[] { 560, 260, 130 }[Speed]; } }
    }

    // Kind: you, step, failed, answer, question, stopped, problem
    public class Entry { public string Kind = "", Text = "", Note = ""; }
    public class TaskRecord { public string Title = ""; public DateTime Started; public List<Entry> Items = new List<Entry>(); }

    public class History
    {
        const int Keep = 60;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        public List<TaskRecord> Tasks = new List<TaskRecord>();
        static string FilePath { get { return Settings.FileIn("history.json"); } }
        public static History Load()
        {
            var h = new History();
            if (File.Exists(FilePath)) h.Tasks = h.json.Deserialize<List<TaskRecord>>(File.ReadAllText(FilePath)) ?? h.Tasks;
            foreach (var t in h.Tasks) t.Started = t.Started.ToLocalTime(); // the file keeps world time
            return h;
        }
        public void Save()
        {
            if (Tasks.Count > Keep) Tasks.RemoveRange(Keep, Tasks.Count - Keep);
            File.WriteAllText(FilePath, json.Serialize(Tasks));
        }
    }
}
