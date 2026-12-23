// Talks to Claude through the owner's own Claude Code program, so it uses their Claude subscription.
// Pilot never sees the sign-in: Claude Code keeps it.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace WindowFall.Pilot
{
    public class Account { public bool Installed, SignedIn; public string Plan = ""; }
    public class SignInException : PilotException { public SignInException() : base("Sign in to Claude first.") { } }

    public interface IBrain { void Warm(); void Reset(); string Ask(string text, byte[] picture, CancellationToken ct); }

    public class Claude : IBrain, IDisposable
    {
        public Action<string> Saying; // Claude's sentence for the owner, while it is still being written; from the working thread
        const int ReplyLimitMs = 120000;
        readonly Settings settings; readonly object gate = new object();
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        Process process; BlockingCollection<string> lines; StringBuilder errors; bool used;
        public Claude(Settings s) { settings = s; }

        public static string Find()
        {
            var places = new List<string> {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".local\bin\claude.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe") };
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (dir.Trim().Length > 0 && dir.IndexOfAny(Path.GetInvalidPathChars()) < 0) places.Add(Path.Combine(dir.Trim(), "claude.exe"));
            return places.FirstOrDefault(File.Exists);
        }

        static ProcessStartInfo Info(string args, bool hidden)
        {
            string work = Settings.FileIn("work"); Directory.CreateDirectory(work);
            var i = new ProcessStartInfo(Find(), args) { UseShellExecute = false, CreateNoWindow = hidden, WorkingDirectory = work };
            if (hidden) { i.RedirectStandardInput = i.RedirectStandardOutput = i.RedirectStandardError = true; i.StandardOutputEncoding = i.StandardErrorEncoding = Encoding.UTF8; }
            // An API key in the environment would bill the API instead of the subscription.
            foreach (var k in i.EnvironmentVariables.Keys.Cast<string>().ToList())
                if ((k.StartsWith("anthropic", StringComparison.OrdinalIgnoreCase) || k.StartsWith("claude", StringComparison.OrdinalIgnoreCase)) && !k.Equals("claude_config_dir", StringComparison.OrdinalIgnoreCase)) i.EnvironmentVariables.Remove(k);
            return i;
        }

        public static Account Check()
        {
            if (Find() == null) return new Account();
            using (var p = Process.Start(Info("auth status", true)))
            {
                p.StandardInput.Close(); var err = p.StandardError.ReadToEndAsync(); string o = p.StandardOutput.ReadToEnd(); p.WaitForExit();
                var a = new Account { Installed = true }; object v; int start = o.IndexOf('{'); if (start < 0) return a;
                var d = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(o.Substring(start));
                a.SignedIn = d.TryGetValue("loggedIn", out v) && v is bool && (bool)v;
                if (d.TryGetValue("subscriptionType", out v) && v is string) a.Plan = (string)v;
                return a;
            }
        }
        // Opens Claude Code's own sign-in. It needs a visible window in case it asks for a code.
        public static Process SignIn() { return Process.Start(Info("auth login --claudeai", false)); }

        static string Prompt()
        {
            using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("prompt.txt"))) return r.ReadToEnd();
        }

        // Starting takes a moment, so Pilot does it before the owner has finished typing.
        public void Warm()
        {
            lock (gate)
            {
                if (process != null && !process.HasExited) return;
                if (Find() == null) throw new SignInException();
                string prompt = Settings.FileIn("prompt.txt");
                File.WriteAllText(prompt, Prompt() + (settings.Instructions.Trim().Length > 0 ? "\n\nThe owner's standing instructions:\n" + settings.Instructions.Trim() : ""), new UTF8Encoding(false));
                var start = Info("-p --input-format stream-json --output-format stream-json --include-partial-messages --verbose --no-session-persistence --tools \"\" --strict-mcp-config --setting-sources \"\" --effort low"
                    + " --model " + settings.Model + " --system-prompt-file \"" + prompt + "\"", true);
                if (settings.Model == "haiku") start.EnvironmentVariables["MAX_THINKING_TOKENS"] = "0"; // it answers in about a second instead of four
                var p = Process.Start(start);
                var q = new BlockingCollection<string>(); var e = new StringBuilder();
                p.OutputDataReceived += delegate(object o, DataReceivedEventArgs a) { if (a.Data == null) q.CompleteAdding(); else q.Add(a.Data); };
                p.ErrorDataReceived += delegate(object o, DataReceivedEventArgs a) { if (a.Data != null) lock (e) e.AppendLine(a.Data); };
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                process = p; lines = q; errors = e; used = false;
            }
        }
        // A new task starts with a clean conversation. An unused one is already clean.
        public void Reset() { if (used) Dispose(); }
        public void Dispose()
        {
            lock (gate)
            {
                if (process == null) return;
                try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } // it ended by itself
                process.Dispose(); process = null;
            }
        }

        static Dictionary<string, object> Obj(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        public string Ask(string text, byte[] picture, CancellationToken ct)
        {
            Warm(); used = true;
            var content = new List<object>();
            if (picture != null) content.Add(Obj("type", "image", "source", Obj("type", "base64", "media_type", "image/jpeg", "data", Convert.ToBase64String(picture))));
            content.Add(Obj("type", "text", "text", text));
            byte[] data = Encoding.UTF8.GetBytes(json.Serialize(Obj("type", "user", "message", Obj("role", "user", "content", content))) + "\n");
            var from = process; var queue = lines; var written = new StringBuilder(); string said = ""; var clock = Stopwatch.StartNew();
            using (ct.Register(Dispose))
            {
                try { from.StandardInput.BaseStream.Write(data, 0, data.Length); from.StandardInput.BaseStream.Flush(); }
                catch (IOException) { } // it closed early; the reason is read below
                catch (InvalidOperationException) { ct.ThrowIfCancellationRequested(); throw; }
                while (true)
                {
                    string line;
                    if (!queue.TryTake(out line, 200))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (queue.IsCompleted) { string why; lock (errors) why = errors.ToString().Trim(); Dispose(); throw Problem(why.Length > 0 ? why : "Claude Code closed without an answer."); }
                        if (clock.ElapsedMilliseconds > ReplyLimitMs) { Dispose(); throw new PilotException("Claude took too long to answer. Check your internet connection and try again."); }
                        continue;
                    }
                    if (line.Contains("\"stream_event\"")) { string more = Delta(line); if (more.Length > 0) { written.Append(more); string now = Sentence(written.ToString()); if (now.Length > said.Length && Saying != null) { said = now; Saying(now); } } continue; }
                    string answer; bool failed;
                    if (!Result(line, out answer, out failed)) continue;
                    if (failed) { Dispose(); throw Problem(answer); }
                    return answer;
                }
            }
        }

        // The new text in a line that carries a piece of the reply.
        public static string Delta(string line)
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"""type"":""text_delta"",""text"":(""(?:[^""\\]|\\.)*"")");
            return m.Success ? new JavaScriptSerializer().Deserialize<string>(m.Groups[1].Value) : "";
        }
        // The "say" sentence of a reply that may not be complete yet.
        public static string Sentence(string reply)
        {
            var m = System.Text.RegularExpressions.Regex.Match(reply, @"""say""\s*:\s*""((?:[^""\\]|\\[^u]|\\u[0-9a-fA-F]{4})*)");
            return m.Success ? new JavaScriptSerializer().Deserialize<string>("\"" + m.Groups[1].Value + "\"") : "";
        }

        // True for the line that ends a reply.
        public static bool Result(string line, out string answer, out bool failed)
        {
            answer = ""; failed = false; Dictionary<string, object> d; object v;
            if (!line.StartsWith("{")) return false;
            try { d = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 }.DeserializeObject(line) as Dictionary<string, object>; }
            catch (ArgumentException) { return false; } // not a message
            if (d == null || !d.TryGetValue("type", out v) || !"result".Equals(v)) return false;
            if (d.TryGetValue("result", out v) && v is string) answer = (string)v; else if (d.TryGetValue("subtype", out v)) answer = "Claude Code stopped: " + v;
            failed = d.TryGetValue("is_error", out v) && v is bool && (bool)v;
            return true;
        }
        public static PilotException Problem(string text)
        {
            string t = text.ToLowerInvariant();
            if (t.Contains("not logged in") || t.Contains("/login") || t.Contains("oauth") || t.Contains("authentication")) return new SignInException();
            return new PilotException(Desktop.Short(text, 300));
        }
    }

    public class Step { public string Action = "", Text = ""; public int Target; }

    // One reply: what to tell the owner, and up to six steps to take before looking again.
    public class Plan
    {
        public const int MaxSteps = 6;
        static readonly string[] Actions = { "open", "switch", "click", "double_click", "right_click", "hover", "type", "append", "key", "scroll", "look", "click_at", "drag", "point", "point_at", "files", "powershell", "wait", "ask", "done" };
        public string Say = ""; public List<Step> Steps = new List<Step>();

        // Null means the reply was not a usable plan.
        public static Plan Parse(string content)
        {
            content = content ?? ""; int a = content.IndexOf('{'), b = content.LastIndexOf('}'); if (a < 0 || b <= a) return null;
            Dictionary<string, object> d; object v;
            try { d = new JavaScriptSerializer().DeserializeObject(content.Substring(a, b - a + 1)) as Dictionary<string, object>; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            if (d == null || !d.TryGetValue("steps", out v) || !(v is object[])) return null;
            var plan = new Plan(); foreach (var o in (object[])v)
            {
                var s = o as Dictionary<string, object>; object x; int n = 0;
                if (s == null || !s.TryGetValue("action", out x) || !Actions.Contains(x as string)) return null;
                var step = new Step { Action = (string)x };
                if (s.TryGetValue("text", out x) && x != null) step.Text = x.ToString();
                if (s.TryGetValue("target", out x) && x != null) int.TryParse(x.ToString(), out n);
                step.Target = n; plan.Steps.Add(step);
            }
            if (plan.Steps.Count == 0 || plan.Steps.Count > MaxSteps) return null;
            if (d.TryGetValue("say", out v)) plan.Say = v as string ?? "";
            return plan;
        }
    }
}
