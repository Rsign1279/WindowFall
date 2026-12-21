// Settings, and the client that asks a model for the next step.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace WindowFall.Pilot
{
    public class Settings
    {
        public string Server = "http://127.0.0.1:11434", Model = "", KeyProtected = "";
        public bool AskEveryStep, StartWithWindows;

        public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowFall Pilot"); } }
        static string FilePath { get { return Path.Combine(Folder, "settings.json"); } }
        public static Settings Load() { return File.Exists(FilePath) ? new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath)) : new Settings(); }
        public void Save() { Directory.CreateDirectory(Folder); File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this)); }

        // Only this Windows account can read the saved key.
        public string GetKey() { return KeyProtected.Length == 0 ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(KeyProtected), null, DataProtectionScope.CurrentUser)); }
        public void SetKey(string key) { KeyProtected = key.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser)); }

        public bool IsLocal { get { Uri u; return Uri.TryCreate(Server, UriKind.Absolute, out u) && u.IsLoopback; } }
        // Screen text and pictures go to this server, so anything off this PC must be encrypted.
        public static string CheckServer(string server)
        {
            Uri u;
            if (!Uri.TryCreate(server, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) return "Enter an address such as http://127.0.0.1:11434";
            if (!u.IsLoopback && u.Scheme != "https") return "A server on another computer needs an https address.";
            return null;
        }
    }

    public class ModelClient
    {
        // Best first. Measured on Pilot's own decision scenarios; see README.md.
        static readonly string[] Preferred = { "bonsai-2:27b", "gemma4:12b", "gemma4", "qwen3.5" };
        static readonly string[] Actions = { "open", "switch", "click", "double_click", "right_click", "type", "append", "key", "scroll", "look", "click_at", "powershell", "wait", "ask", "done" };
        readonly Settings settings; readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        bool? ollama;
        public ModelClient(Settings s) { settings = s; }

        public static string Prompt()
        {
            using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("prompt.txt"))) return r.ReadToEnd();
        }

        string Base { get { return settings.Server.TrimEnd('/'); } }
        string OpenAiBase { get { return Base.EndsWith("/v1") ? Base : Base + "/v1"; } }

        bool IsOllama(CancellationToken ct)
        {
            if (ollama == null)
            {
                if (Base.EndsWith("/v1")) ollama = false;
                else try { Send("GET", Base + "/api/version", null, 5000, ct); ollama = true; }
                    catch (WebException e) { if (!(e.Response is HttpWebResponse)) throw; ollama = false; } // it answered, but is not Ollama
            }
            return ollama.Value;
        }

        public List<string> Models(CancellationToken ct)
        {
            bool o = IsOllama(ct);
            var d = (Dictionary<string, object>)json.DeserializeObject(Send("GET", o ? Base + "/api/tags" : OpenAiBase + "/models", null, 15000, ct));
            return ((IEnumerable)d[o ? "models" : "data"]).Cast<Dictionary<string, object>>().Select(m => (string)m[o ? "name" : "id"]).ToList();
        }
        public static string Choose(List<string> models)
        {
            foreach (var p in Preferred) { var hit = models.FirstOrDefault(m => m.StartsWith(p, StringComparison.OrdinalIgnoreCase)); if (hit != null) return hit; }
            return models.FirstOrDefault() ?? "";
        }

        static Dictionary<string, object> Obj(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }
        static object Schema()
        {
            return Obj("type", "object", "additionalProperties", false, "required", new[] { "why", "action", "target", "text" }, "properties", Obj(
                "why", Obj("type", "string"), "action", Obj("type", "string", "enum", Actions), "target", Obj("type", "integer"), "text", Obj("type", "string")));
        }

        public Step Next(string user, byte[] picture, CancellationToken ct)
        {
            string content;
            if (IsOllama(ct))
            {
                var msg = Obj("role", "user", "content", user);
                if (picture != null) msg["images"] = new[] { Convert.ToBase64String(picture) };
                var body = Obj("model", settings.Model, "stream", false, "think", false, "keep_alive", "10m", "format", Schema(),
                    "options", Obj("temperature", 0, "num_ctx", 12288, "num_predict", 1500), "messages", new object[] { Obj("role", "system", "content", Prompt()), msg });
                var d = (Dictionary<string, object>)json.DeserializeObject(Send("POST", Base + "/api/chat", body, 180000, ct));
                content = (string)((Dictionary<string, object>)d["message"])["content"];
            }
            else
            {
                object c = picture == null ? (object)user : new object[] { Obj("type", "text", "text", user), Obj("type", "image_url", "image_url", Obj("url", "data:image/jpeg;base64," + Convert.ToBase64String(picture))) };
                var body = Obj("model", settings.Model, "messages", new object[] { Obj("role", "system", "content", Prompt()), Obj("role", "user", "content", c) },
                    "response_format", Obj("type", "json_schema", "json_schema", Obj("name", "step", "strict", true, "schema", Schema())));
                var d = (Dictionary<string, object>)json.DeserializeObject(Send("POST", OpenAiBase + "/chat/completions", body, 180000, ct));
                var first = (Dictionary<string, object>)((IEnumerable)d["choices"]).Cast<object>().First();
                content = (string)((Dictionary<string, object>)first["message"])["content"];
            }
            return Parse(content);
        }

        // Null means the reply was not a usable step.
        public static Step Parse(string content)
        {
            content = (content ?? "").Trim();
            int a = content.IndexOf('{'), b = content.LastIndexOf('}');
            if (a < 0 || b <= a) return null;
            Dictionary<string, object> d;
            try { d = new JavaScriptSerializer().DeserializeObject(content.Substring(a, b - a + 1)) as Dictionary<string, object>; }
            catch (ArgumentException) { return null; }
            object v; int n = 0;
            if (d == null || !d.TryGetValue("action", out v) || !Actions.Contains(v as string)) return null;
            var s = new Step { Action = (string)v };
            if (d.TryGetValue("why", out v)) s.Why = v as string ?? "";
            if (d.TryGetValue("text", out v)) s.Text = v as string ?? "";
            if (d.TryGetValue("target", out v) && v != null) int.TryParse(v.ToString(), out n);
            s.Target = n;
            return s;
        }

        string Send(string method, string url, object body, int timeout, CancellationToken ct)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.Method = method; r.Timeout = timeout; r.ReadWriteTimeout = timeout; r.AllowAutoRedirect = false;
            if (settings.IsLocal) r.Proxy = null;
            string key = settings.GetKey(); if (key.Length > 0) r.Headers["Authorization"] = "Bearer " + key;
            using (ct.Register(r.Abort))
            {
                try
                {
                    if (body != null)
                    {
                        byte[] data = Encoding.UTF8.GetBytes(json.Serialize(body)); r.ContentType = "application/json";
                        using (var s = r.GetRequestStream()) s.Write(data, 0, data.Length);
                    }
                    using (var resp = r.GetResponse()) using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
                }
                catch (WebException) { ct.ThrowIfCancellationRequested(); throw; }
            }
        }
    }
}
