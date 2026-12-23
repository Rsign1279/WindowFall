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
        public string Done = "Done.", App, Window, Click; public List<Step> Steps = new List<Step>();
        public int KeepScrolling; public bool Slowly, Again;

        const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly string[,] Shortcuts = {
            { "(open )?(a )?new tab", "Ctrl+T", "Opened a new tab." }, { "(open )?(a )?new window", "Ctrl+N", "Opened a new window." }, { "close (this|the) tab", "Ctrl+W", "Closed the tab." },
            { "reopen (the )?(closed|last) tab", "Ctrl+Shift+T", "Reopened the tab." }, { "next tab", "Ctrl+Tab", "Next tab." }, { "previous tab", "Ctrl+Shift+Tab", "Previous tab." },
            { "copy( (this|that|it))?", "Ctrl+C", "Copied." }, { "paste( (this|that|it))?", "Ctrl+V", "Pasted." }, { "undo( (this|that|it))?", "Ctrl+Z", "Undone." }, { "redo( (this|that|it))?", "Ctrl+Y", "Redone." },
            { "select (all|everything)", "Ctrl+A", "Selected everything." }, { "save( (this|it|the file))?", "Ctrl+S", "Pressed save." }, { "zoom in", "Ctrl+Plus", "Zoomed in." }, { "zoom out", "Ctrl+Minus", "Zoomed out." },
            { "page down", "PageDown", "Page down." }, { "page up", "PageUp", "Page up." }, { "(scroll|go) to the (bottom|end)", "Ctrl+End", "At the end." }, { "(scroll|go) to the (top|start|beginning)", "Ctrl+Home", "At the start." },
            { "(refresh|reload)( (this|the) page)?", "F5", "Refreshed." }, { "go back", "Alt+Left", "Went back." }, { "go forward", "Alt+Right", "Went forward." },
            { "show (me )?(my |the )?notifications", "Win+N", "Your notifications." }, { "show (me )?(my |the )?desktop", "Win+D", "Your desktop." }, { "minimi[sz]e (this |the )?window", "Win+Down", "Minimised." }, { "maximi[sz]e (this |the )?window", "Win+Up", "Maximised." } };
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
            t = Regex.Replace(t, @"^(please|can you|could you|would you)\s+", "", Loose);
            return Regex.Replace(t, @"[\s,]*(please)?[.!?]*$", "", Loose).Trim();
        }

        public static Quick Parse(string text)
        {
            string t = Bare(text); Match m; if (t.Length == 0 || t.Length > 300 || t.Contains("\n")) return null;
            m = Regex.Match(t, @"^type (?:in )?(.+)$", Loose);
            if (m.Success) return Regex.IsMatch(t, @"\b(then|and (press|hit|click|send|open|save)|in(to)? the)\b", Loose) ? null : Do("Typed it.", "type", m.Groups[1].Value);
            if (Regex.IsMatch(t, @"\b(and|then|also|after|but)\b|[,;]", Loose)) return null; // more than one thing
            for (int i = 0; i < Shortcuts.GetLength(0); i++) if (Regex.IsMatch(t, "^(" + Shortcuts[i, 0] + ")$", Loose)) return Do(Shortcuts[i, 2], "key", Shortcuts[i, 1]);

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
            m = Regex.Match(t, @"^(?:switch to|go to|bring up) (?:the |my )?([\w .+-]{1,40}?)( app| window)?$", Loose);
            if (m.Success) return new Quick { Window = m.Groups[1].Value, App = m.Groups[1].Value };
            m = Regex.Match(t, @"^(?:open|launch|start)(?: up)? (?:the |my )?([\w .+-]{1,40}?)( app| website)?$", Loose);
            if (m.Success && m.Groups[1].Value.Split(' ').Length <= 4) return new Quick { App = m.Groups[1].Value };
            return null;
        }
    }
}
