// Decides, in code and not by the model, which steps need the owner's OK.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WindowFall.Pilot
{
    public enum Verdict { Allow, Ask, Refuse }
    public class Ruling
    {
        public Verdict Verdict; public string Reason = "";
        public static Ruling Allow() { return new Ruling { Verdict = Verdict.Allow }; }
        public static Ruling Ask(string r) { return new Ruling { Verdict = Verdict.Ask, Reason = r }; }
        public static Ruling Refuse(string r) { return new Ruling { Verdict = Verdict.Refuse, Reason = r }; }
    }

    // Facts about the step, read from Windows and not from the model.
    public class StepContext { public string Task = "", Process = "", WindowTitle = "", Written = ""; public bool Own; public Element Target, Focus; }

    public static class Policy
    {
        const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Risky = new Regex(@"\b(send|submit|post|publish|reply all|share|invite|pay|buy|purchase|order|checkout|check out|subscribe|donate|transfer|withdraw|bid|book|reserve|delete|remove|erase|clear|discard|don['’]?t save|do not save|empty|format|reset|uninstall|install|update|upgrade|restart|shut ?down|sign ?out|log ?out|sign ?in|log ?in|accept|agree|allow|approve|authori[sz]e|grant|confirm|yes|continue|proceed|overwrite|replace|merge|push|deploy|run|execute|enable|disable|turn o(n|ff)|end task|unsubscribe|block|report|call|recycle)\b", Loose);
        static readonly HashSet<string> Shells = Set("windowsterminal openconsole conhost cmd powershell powershell_ise pwsh wsl ubuntu bash mintty wezterm-gui alacritty regedit mmc taskmgr");
        static readonly HashSet<string> Messaging = Set("slack teams ms-teams discord whatsapp whatsapp.root telegram signal outlook olk hxoutlook thunderbird messenger zoom skype phoneexperiencehost claude chatgpt");
        static readonly HashSet<string> Browsers = Set("msedge chrome firefox brave opera vivaldi arc iexplore zen");
        static readonly HashSet<string> Settings = Set("systemsettings control securityhealthhost securityhealthui");
        static readonly HashSet<string> Documents = Set(".txt .md .pdf .docx .xlsx .pptx .csv .png .jpg .jpeg .gif .webp .bmp .mp3 .wav .mp4 .mkv .mov .json .log");
        static readonly HashSet<string> Controls = Set("Button CheckBox RadioButton SplitButton Slider ComboBox Custom Image Group");
        static readonly HashSet<string> Fields = Set("Edit Document Text");

        // The shortcuts Pilot registered for the owner. It never presses them itself.
        public static readonly HashSet<string> OwnKeys = Set("ctrl+alt+x ctrl+alt+space");

        static HashSet<string> Set(string s) { return new HashSet<string>(s.Split(' '), StringComparer.OrdinalIgnoreCase); }
        // A complete sum for Calculator, not one that continues from the display such as "+5=".
        public static bool IsWholeSum(string text, string process)
        {
            string t = text.Trim();
            return process == "CalculatorApp" && t.Length > 1 && t.EndsWith("=") && (char.IsDigit(t[0]) || t[0] == '(' || t[0] == '.');
        }
        // In chats and web pages a plain Enter can send, so line breaks use Shift+Enter there.
        public static bool SoftBreaks(string process) { return Messaging.Contains(process) || Browsers.Contains(process); }
        static bool IsShell(StepContext c) { return Shells.Contains(c.Process) || (c.Process.Equals("explorer", StringComparison.OrdinalIgnoreCase) && c.WindowTitle == "Run"); }

        public static Ruling Check(Step s, StepContext c)
        {
            switch (s.Action)
            {
                case "system": case "files": case "look": case "wait": case "ask": case "done": case "switch": case "scroll": case "hover": case "point": case "point_at": return Ruling.Allow();
                case "close": return AskedToClose(c) ? Ruling.Allow() : Ruling.Ask("You did not ask to close this.");
                case "powershell": return Commands.Check(s.Text);
                case "open": return Open(s, c);
                case "click": case "double_click": case "right_click": case "click_at": return Click(c.Target, c);
                case "drag": return Drag(c);
                case "type": case "append": return Type(s, c);
                case "key": return Key(s, c);
                default: return Ruling.Refuse("Unknown action: " + s.Action);
            }
        }

        // The owner's own words must ask for closing and must mean this window. The window itself still asks about unsaved work.
        static bool AskedToClose(StepContext c)
        {
            if (!Regex.IsMatch(c.Task, @"\b(close|closing|quit|exit|shut)\b", Loose)) return false;
            if (Regex.IsMatch(c.Task, @"\b(close|quit|exit|shut) (it|this|that|the window|this window|this app|everything|all)\b", Loose)) return true;
            string task = Apps.Flat(c.Task), title = c.WindowTitle; int cut = title.LastIndexOf(" - ", StringComparison.Ordinal); string app = cut < 0 ? title : title.Substring(cut + 3);
            return Apps.Flat(c.Process).Length > 2 && task.Contains(Apps.Flat(c.Process)) || Regex.Matches(app, @"[\p{L}\p{Nd}]{4,}").Cast<Match>().Any(m => task.Contains(Apps.Flat(m.Value)));
        }

        // Saving writes a file the owner may not want, or over one they do.
        static bool UnaskedSave(StepContext c) { return !Regex.IsMatch(c.Task, @"\b(save|saved|saving|store|export|download|file)\b", Loose); }

        static Ruling Click(Element e, StepContext c)
        {
            if (e == null) return Ruling.Ask("Pilot cannot tell what is at this spot.");
            if (IsShell(c)) return Ruling.Ask("This is a system or command window.");
            if (c.Process == "CalculatorApp") return Ruling.Allow(); // Clear and Delete only affect the sum
            if ((e.Kind == "Button" || e.Kind == "MenuItem" || e.Kind == "SplitButton") && Regex.IsMatch(e.Name, @"^save\b", Loose) && UnaskedSave(c)) return Ruling.Ask("You did not ask to save this.");
            if (!Fields.Contains(e.Kind) && Risky.IsMatch(e.Name)) return Ruling.Ask("This button may be hard to undo.");
            if (Controls.Contains(e.Kind) && string.IsNullOrWhiteSpace(e.Name)) return Ruling.Ask("This control has no name, so Pilot cannot tell what it does.");
            if (Controls.Contains(e.Kind) && Settings.Contains(c.Process) && !Regex.IsMatch(e.Name, "^(back|close|minimi[sz]e|maximi[sz]e|restore|open navigation|search.*)$", Loose))
                return Ruling.Ask("This can change a Windows setting.");
            return Ruling.Allow();
        }

        static Ruling Drag(StepContext c)
        {
            if (IsShell(c) || Settings.Contains(c.Process)) return Ruling.Ask("This drags in a system window.");
            return c.Process.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? Ruling.Ask("Dragging here can move files.") : Ruling.Allow();
        }

        static Ruling Type(Step s, StepContext c)
        {
            if ((c.Target != null && c.Target.Password) || (c.Focus != null && c.Focus.Password)) return Ruling.Refuse("Pilot never types into password fields. The owner has to do this part.");
            if (LooksLikeCard(s.Text)) return Ruling.Refuse("This looks like a card number. The owner has to type it.");
            if (IsShell(c)) return Ruling.Ask("This types into a system or command window.");
            // Written is what Pilot itself typed last. Anything else in the field belongs to the owner.
            string old = c.Target == null ? "" : c.Target.Value.Trim();
            if (s.Action == "type" && old.Length > 0 && !IsFind(c.Target) && old.Replace("\r", "").Replace("\n", "") != c.Written.Trim().Replace("\r", "").Replace("\n", ""))
                return Ruling.Ask("This replaces text that is already there: " + Desktop.Short(old, 120));
            return Ruling.Allow();
        }

        static bool IsFind(Element e) { return e != null && Regex.IsMatch(e.Name, "address|search|find|url", Loose); }

        static Ruling Key(Step s, StepContext c)
        {
            var k = Native.SplitKeys(s.Text); string combo = string.Join("+", k);
            if (combo == "win+l" || combo == "ctrl+alt+delete" || OwnKeys.Contains(string.Join("+", k.OrderBy(x => x == "ctrl" ? 0 : x == "alt" ? 1 : 2)))) return Ruling.Refuse("Pilot does not press " + s.Text + ".");
            if (c.Focus != null && c.Focus.Password && (k.Count == 1 && k[0].Length == 1 || combo == "ctrl+v")) return Ruling.Refuse("Pilot never types into password fields.");
            if (IsShell(c)) return Ruling.Ask("This presses keys in a system or command window.");
            if (k.Contains("delete") || combo == "alt+f4" || combo == "ctrl+w" || combo == "ctrl+f4" || combo == "ctrl+d") return Ruling.Ask("These keys can close or delete something.");
            if ((combo == "ctrl+s" || combo == "ctrl+shift+s") && UnaskedSave(c)) return Ruling.Ask("You did not ask to save this.");
            if (k.Contains("enter") && k.Count > 1 && !k.Contains("shift")) return Ruling.Ask("These keys often send or submit.");
            if (combo != "enter" && combo != "space") return Ruling.Allow();
            if (c.Focus != null && !Fields.Contains(c.Focus.Kind)) return Click(c.Focus, c); // presses the focused button
            if (combo == "enter" && !IsFind(c.Focus) && SoftBreaks(c.Process)) return Ruling.Ask("Enter may send or submit this.");
            return Ruling.Allow();
        }

        static Ruling Open(Step s, StepContext c)
        {
            string t = s.Text.Trim(); Uri u;
            if (t == "https://www.google.com/search" || t.StartsWith("https://www.google.com/search?q=", StringComparison.OrdinalIgnoreCase)) return Ruling.Allow(); // a plain web search
            bool path = Regex.IsMatch(t, @"^([a-z]:[\\/]|\\\\)", Loose);
            if (path)
            {
                if (t.StartsWith(@"\\")) return Ruling.Ask("This opens a network location.");
                string ext = System.IO.Path.GetExtension(t);
                return System.IO.Directory.Exists(t) || Documents.Contains(ext) ? Ruling.Allow() : Ruling.Ask("Opening this file can run a program.");
            }
            if (Regex.IsMatch(t, "^ms-settings:[a-z-]*$", Loose)) return Ruling.Allow(); // only shows a Settings page
            if (Regex.IsMatch(t, "^[a-z][a-z0-9+.-]+:", Loose))
            {
                if (!Uri.TryCreate(t, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http")) return Ruling.Refuse("Pilot only opens http and https addresses.");
                if (c.Own && u.Scheme == "https") return Ruling.Allow(); // Quick.cs built it from its own list and the owner's words
                string host = u.Host.ToLowerInvariant(); if (host.StartsWith("www.")) host = host.Substring(4);
                bool named = Regex.IsMatch(c.Task, @"(?<![\w-])(www\.)?" + Regex.Escape(host) + @"(?![\w-]|\.\w)", Loose);
                return named && u.Query.Length == 0 && u.UserInfo.Length == 0 ? Ruling.Allow() : Ruling.Ask("You did not name this exact address in your task.");
            }
            if (Regex.IsMatch(t, @"terminal|powershell|command prompt|^cmd|registry|regedit|ubuntu|\bwsl|install|task manager|services", Loose)) return Ruling.Ask("This opens a system tool.");
            return Ruling.Allow();
        }

        // 13 to 19 digits that pass the card checksum.
        public static bool LooksLikeCard(string s)
        {
            foreach (Match m in Regex.Matches(s ?? "", @"(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)"))
            {
                var d = m.Value.Where(char.IsDigit).Select(x => x - '0').Reverse().ToArray(); int sum = 0;
                for (int i = 0; i < d.Length; i++) { int v = d[i]; if (i % 2 == 1) { v *= 2; if (v > 9) v -= 9; } sum += v; }
                if (sum % 10 == 0 && d.Any(x => x != 0)) return true;
            }
            return false;
        }

        // What the owner is asked to approve, built from facts and not from the model's words.
        public static string Describe(Step s, StepContext c)
        {
            string app = c.Process.Length > 0 ? " in " + c.Process : "", on = c.Target != null ? "\"" + c.Target.Label + "\"" : s.Action == "type" || s.Action == "append" ? "the current field" : "this spot";
            switch (s.Action)
            {
                case "open": return "Open " + s.Text;
                case "switch": return "Switch to another window";
                case "close": return "Close " + (c.WindowTitle.Length > 0 ? "\"" + Desktop.Short(c.WindowTitle, 80) + "\"" : "a window");
                case "system": return "Set " + s.Text;
                case "click": case "click_at": return "Click " + on + app;
                case "double_click": return "Double-click " + on + app;
                case "right_click": return "Right-click " + on + app;
                case "type": return "Type into " + on + app + ": " + s.Text;
                case "append": return "Add to " + on + app + ": " + s.Text;
                case "key": return "Press " + s.Text + app + (Regex.IsMatch(s.Text, "enter", Loose) && c.Written.Trim().Length > 0 ? ", after typing: " + Desktop.Short(c.Written.Trim(), 160) : "");
                case "scroll": return "Scroll " + s.Text;
                case "hover": return "Move over " + on + app;
                case "drag": return "Drag from " + on + app;
                case "point": case "point_at": return "Point at " + on + app;
                case "look": return "Look at the window";
                case "powershell": return "Run: " + s.Text;
                case "files": return "Search files: " + s.Text;
                case "wait": return "Wait a moment";
                default: return s.Text;
            }
        }
    }
}
