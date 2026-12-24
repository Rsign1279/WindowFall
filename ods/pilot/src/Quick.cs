// Short commands that need no AI: "open Notepad", "scroll down", "search YouTube for jazz". They run at once.
// Anything unclear returns null and goes to Claude.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WindowFall.Pilot
{
    // One of these is set: Steps to run, an App, Window or Click to look up by name, or a scroll that goes on until "stop".
    public class Quick
    {
        public string Done = "Done.", App, Window, Click, Close, Answer; // Close: an app, or empty for the window in front. Answer: known without looking
         public List<Step> Steps = new List<Step>();
        public int KeepScrolling; public bool Slowly, Again, OnlyApp; // OnlyApp: the owner said it is an app, so never a website

        const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly string[,] Shortcuts = {
            { "(open )?(a )?new tab", "Ctrl+T", "Opened a new tab." }, { "(open )?(a )?new window", "Ctrl+N", "Opened a new window." }, { "close (this|the) tab", "Ctrl+W", "Closed the tab." },
            { "reopen (the )?(closed|last) tab", "Ctrl+Shift+T", "Reopened the tab." }, { "next tab", "Ctrl+Tab", "Next tab." }, { "previous tab", "Ctrl+Shift+Tab", "Previous tab." },
            { "copy( (this|that|it))?", "Ctrl+C", "Copied." }, { "paste( (this|that|it))?", "Ctrl+V", "Pasted." }, { "undo( (this|that|it))?", "Ctrl+Z", "Undone." }, { "redo( (this|that|it))?", "Ctrl+Y", "Redone." },
            { "select (all|everything)", "Ctrl+A", "Selected everything." }, { "save( (this|it|the file))?", "Ctrl+S", "Pressed save." }, { "zoom in", "Ctrl+Plus", "Zoomed in." }, { "zoom out", "Ctrl+Minus", "Zoomed out." },
            { "page down", "PageDown", "Page down." }, { "page up", "PageUp", "Page up." }, { "(scroll|go) to the (bottom|end)", "Ctrl+End", "At the end." }, { "(scroll|go) to the (top|start|beginning)", "Ctrl+Home", "At the start." },
            { "(refresh|reload)( (this|the) page)?", "F5", "Refreshed." }, { "go back", "Alt+Left", "Went back." }, { "go forward", "Alt+Right", "Went forward." },
            { "show (me )?(my |the )?notifications", "Win+N", "Your notifications." }, { "(show (me )?(my |the )?desktop|minimi[sz]e everything)", "Win+D", "Your desktop." }, { "take (a )?screenshot", "Win+Shift+S", "Drag over the part you want." }, { "minimi[sz]e (this |the )?window", "Win+Down", "Minimised." }, { "maximi[sz]e (this |the )?window", "Win+Up", "Maximised." } };
        static readonly string[,] Knobs = {
            { "(turn|make) (it|the (volume|sound|music)|my (volume|music)) (up|louder)|turn up (the |my )?(volume|sound|music)|volume up|louder", "volume up", "Louder." }, { "(turn|make) (it|the (volume|sound|music)|my (volume|music)) (down|quieter|softer)|turn down (the |my )?(volume|sound|music)|volume down|quieter", "volume down", "Quieter." },
            { "mute( (it|everything|the (sound|volume|pc|computer)|my (sound|pc|computer)))?|sound off", "mute", "Muted." }, { "unmute( (it|everything|the (sound|volume|pc|computer)|my (sound|pc|computer)))?|sound on", "unmute", "Sound is on." },
            { "(pause|resume|unpause)( (it|this|the (music|song|video|podcast)|my music|music|spotify))?|play (the |my )?music|stop (the |my )?music", "play pause", "Done." },
            { "(next|skip) (song|track)|skip( (this|the))? (song|track)|(play )?the next (song|track)|skip (this )?(one|it)", "next track", "Next song." }, { "(previous|last) (song|track)|(play )?the (previous|last) (song|track)|go back (a|one) (song|track)", "previous track", "Previous song." },
            { "(turn|make) (the |my )?(brightness|screen) (up|brighter)|brighter", "brightness up", "Brighter." }, { "(turn|make) (the |my )?(brightness|screen) (down|dimmer|darker)|dimmer", "brightness down", "Dimmer." } };
        // Names people say, the page to open, and its search address.
        static readonly string[,] Sites = {
            { "youtube", "www.youtube.com/", "www.youtube.com/results?search_query=" }, { "google", "www.google.com/", "www.google.com/search?q=" }, { "gmail", "mail.google.com/", "mail.google.com/mail/#search/" },
            { "google maps|maps", "www.google.com/maps", "www.google.com/maps/search/" }, { "google drive", "drive.google.com/", "" }, { "google docs", "docs.google.com/", "" }, { "google calendar", "calendar.google.com/", "" },
            { "wikipedia", "www.wikipedia.org/", "en.wikipedia.org/w/index.php?search=" }, { "reddit", "www.reddit.com/", "www.reddit.com/search/?q=" }, { "github", "github.com/", "github.com/search?q=" }, { "amazon", "www.amazon.com/", "www.amazon.com/s?k=" },
            { "linkedin", "www.linkedin.com/", "www.linkedin.com/search/results/all/?keywords=" }, { "x|twitter", "x.com/", "x.com/search?q=" }, { "instagram", "www.instagram.com/", "" }, { "facebook", "www.facebook.com/", "www.facebook.com/search/top?q=" },
            { "tiktok", "www.tiktok.com/", "www.tiktok.com/search?q=" }, { "netflix", "www.netflix.com/", "www.netflix.com/search?q=" }, { "spotify", "open.spotify.com/", "open.spotify.com/search/" }, { "ebay", "www.ebay.com/", "www.ebay.com/sch/i.html?_nkw=" }, { "claude", "claude.ai/", "" }, { "chatgpt", "chatgpt.com/", "" } };

        static Quick Do(string done, string action, string text) { return new Quick { Done = done, Steps = { new Step { Action = action, Text = text } } }; }
        static string Site(string name, int column)
        {
            for (int i = 0; i < Sites.GetLength(0); i++) if (Sites[i, 0].Split('|').Contains(name.Trim().ToLowerInvariant()) && Sites[i, column].Length > 0) return "https://" + Sites[i, column];
            return null;
        }
        public static string SiteNamed(string name) { return Site(name, 1); }

        // Pilot's name, also the way speech recognition may spell it.
        const string Name = @"^((hey|hi|ok|okay)\b[,.]?\s+)?(pilot|pilots|pilate|pylot)\b[,.!:]?\s*";
        public static bool Named(string t) { return Regex.IsMatch(t.TrimStart(), Name, Loose); }
        // The words after Pilot's name and politeness, without the full stop that dictation adds.
        public static string Bare(string text)
        {
            string t = Regex.Replace(text.Trim(), Name, "", Loose);
            t = Regex.Replace(t, @"^((please|can you|could you|would you|will you|i want you to|i need you to|i want to|let['’]?s|go ahead and|just|now|okay|ok|yo|bro|hey)\b[\s,]*)+", "", Loose);
            return Regex.Replace(t, @"[\s,]*(please)?[.!?]*$", "", Loose).Trim();
        }

        static string The(string name) { return Regex.Replace(name.Trim(), @"^(the|my)\s+", "", Loose); }
        static bool IsName(string name) { name = The(name); return name.Length > 0 && name.Split(' ').Length <= 4 && !Regex.IsMatch(name, @"\b(and|then|also|after|but|file|folder|page|this|that)\b", Loose); }

        public static Quick Parse(string text)
        {
            string t = Bare(text); Match m; if (t.Length == 0 || t.Length > 300 || t.Contains("\n")) return null;
            m = Regex.Match(t, @"^type (?:in )?(.+)$", Loose);
            if (m.Success) return Regex.IsMatch(t, @"\b(then|and (press|hit|click|send|open|save)|in(to)? the)\b", Loose) ? null : Do("Typed it.", "type", m.Groups[1].Value);
            m = Regex.Match(t, @"^(?<go>open|launch|start|run|fire up|pull up|go to|switch to|bring up|take me to|show me)(?: up)? (?<name>[\w .+-]{1,40}?)(?<app>[\s,]+(?:(?:the|my|its|it['’]?s|a)\s+)*(?:desktop\s+)?(?:app|application|program)|[\s,]+(?:on|from) (?:my|the|this) (?:pc|computer|desktop|laptop|machine|taskbar)|[\s,]+not the (?:website|site|browser|tab))+$", Loose);
            if (m.Success && IsName(m.Groups["name"].Value)) return new Quick { App = The(m.Groups["name"].Value), Window = Regex.IsMatch(m.Groups["go"].Value, "^(go|switch|bring|take|show)", Loose) ? The(m.Groups["name"].Value) : null, OnlyApp = true };
            if (Regex.IsMatch(t, @"\b(and|then|also|after|but)\b|[,;]", Loose)) return null; // more than one thing
            for (int i = 0; i < Shortcuts.GetLength(0); i++) if (Regex.IsMatch(t, "^(" + Shortcuts[i, 0] + ")$", Loose)) return Do(Shortcuts[i, 2], "key", Shortcuts[i, 1]);

            m = Regex.Match(t, @"^(?:set |turn |put )?(?:the |my )?(?:pc |computer |system )?(?<w>volume|sound|brightness)(?: up| down)?(?: to| at)? (?<n>\d{1,3})\s*(?:%|percent)?$", Loose);
            if (m.Success && int.Parse(m.Groups["n"].Value) <= 100) { string w = m.Groups["w"].Value.ToLowerInvariant() == "brightness" ? "brightness" : "volume"; return Do(char.ToUpper(w[0]) + w.Substring(1) + " " + m.Groups["n"].Value + "%.", "system", w + " " + m.Groups["n"].Value); }
            for (int i = 0; i < Knobs.GetLength(0); i++) if (Regex.IsMatch(t, "^(" + Knobs[i, 0] + ")$", Loose)) return Do(Knobs[i, 2], "system", Knobs[i, 1]);
            if (Regex.IsMatch(t, "^(what time is it|what['’]?s the time|what is the time|tell me the time)( now| right now)?$", Loose)) return new Quick { Answer = "It is " + DateTime.Now.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture) + "." };
            if (Regex.IsMatch(t, "^(what['’]?s (the date|today['’]?s date)|what (day|date) is it|what is (the date|today['’]?s date))( today)?$", Loose)) return new Quick { Answer = "It is " + DateTime.Now.ToString("dddd, MMMM d", System.Globalization.CultureInfo.InvariantCulture) + "." };
            m = Regex.Match(t, @"^(?:close|quit|exit) (?:out of )?(?:(?<it>it|this|this (?:window|app)|the window)|(?:the |my )?(?<n>[\w .+-]{1,40}?)(?: app| window)?)$", Loose);
            if (m.Success && (m.Groups["it"].Success || (IsName(m.Groups["n"].Value) && !Regex.IsMatch(m.Groups["n"].Value, @"\b(tab|tabs|all|everything|every|other|popup|pop-up|dialog|menu|file|document)\b", Loose)))) return new Quick { Close = m.Groups["n"].Value.Trim() };

            if (Regex.IsMatch(t, "^(again|(a (little|bit) )?more|a little further)$", Loose)) return new Quick { Again = true, Done = "Scrolled." };
            m = Regex.Match(t, "^(keep scrolling|scroll slowly|keep going)( (?<d>up|down))?(?<s> slowly)?$|^scroll (?<d>up|down) (?<s>slowly)$", Loose);
            if (m.Success) return new Quick { KeepScrolling = m.Groups["d"].Value.ToLowerInvariant() == "up" ? 1 : -1, Slowly = m.Groups["s"].Success || t.ToLowerInvariant() == "scroll slowly", Done = "Stopped scrolling." };
            m = Regex.Match(t, "^scroll( (up|down))?( (a little|a bit|a lot))?$", Loose);
            if (m.Success)
            {
                string way = m.Groups[2].Value.ToLowerInvariant() == "up" ? "up" : "down", much = m.Groups[4].Value.ToLowerInvariant();
                return Do("Scrolled " + way + ".", "scroll", way + (much.Length == 0 ? "" : much == "a lot" ? " far" : " little"));
            }

            m = Regex.Match(t, @"^(?:search|look on) (?<s>[\w ]{1,20}?) for (?<q>.+)$|^(?:search|look)(?: for| up)? (?<q>.+) on (?<s>[\w ]{1,20})$|^(?<s>google|youtube) (?<q>.+)$|^(?:search|look)(?: the (?:web|internet))? (?:for|up) (?<q>.+)$", Loose);
            if (m.Success)
            {
                string site = m.Groups["s"].Success ? m.Groups["s"].Value : "google", at = Site(site.Replace("the web", "google"), 2);
                if (at != null) return Do("Searched for " + m.Groups["q"].Value + ".", "open", at + Uri.EscapeDataString(m.Groups["q"].Value));
                return null;
            }
            m = Regex.Match(t, @"^press (?:the )?([\w+ -]{1,30}?)( key)?$", Loose);
            if (m.Success)
            {
                string keys = Regex.Replace(m.Groups[1].Value.Trim(), @"[\s+-]+", "+").Replace("page+", "Page");
                return Native.AreKeys(keys) ? Do("Pressed " + keys + ".", "key", keys) : new Quick { Click = m.Groups[1].Value.Trim(), Done = "Clicked it." };
            }
            m = Regex.Match(t, @"^click (?:on )?(?:the )?(.{1,60}?)( button| link| tab)?$", Loose);
            if (m.Success) return Regex.IsMatch(m.Groups[1].Value, "^(this|that|it|here|there)$|first|second|last", Loose) ? null : new Quick { Click = m.Groups[1].Value, Done = "Clicked it." };
            m = Regex.Match(t, @"^(?:switch to|go to|go back to|bring up|take me to) (?:the |my )?([\w .+-]{1,40}?)( app| window)?$", Loose);
            if (m.Success) return new Quick { Window = m.Groups[1].Value, App = m.Groups[1].Value };
            m = Regex.Match(t, @"^(?:open|launch|start|fire up|pull up)(?: up)? (?:the |my )?([\w .+-]{1,40}?)( app| website)?$", Loose);
            if (m.Success && IsName(m.Groups[1].Value)) return new Quick { App = m.Groups[1].Value };
            return null;
        }
    }
}
