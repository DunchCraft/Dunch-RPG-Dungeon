// The only place a model key ever exists: a private field in the host's memory. It is never written to PlayerPrefs,
// a file, a log or the room; it goes out in one request header to the provider it belongs to, and nowhere else.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Aetherfall.Engine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Scripting.LifecycleManagement;
using UnityEngine.Networking;

namespace Aetherfall.AI
{
    internal sealed class AiRequest
    {
        public string url, body;
        public Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>status 0 means the request never got an answer.</summary>
    internal sealed class AiResponse { public int status; public string body; }

    public struct AiProbe { public bool ok; public string detail; }

    /// <summary>What the model is allowed to see and pick from: ids the host already knows are visible and in range.</summary>
    public sealed class StuntContext
    {
        public sealed class Row { public string id, label; public int dist; }
        public List<Row> props = new List<Row>(), hostiles = new List<Row>(), allies = new List<Row>();
        /// <summary>board size, so a destination tile can be bounds-checked before the engine checks the landing</summary>
        public int width, height;
    }

    public sealed class StuntChoice
    {
        public string stuntKey, propId, targetId, allyId;
        public Tile? destTile;
    }

    [NoAutoStaticsCleanup]     // the session is cleared by Forget and by the host session, not by a domain reload
    public static class AiProvider
    {
        public const string Gemini = "gemini", OpenAi = "openai", Anthropic = "anthropic", Offline = "offline";
        public const int TimeoutSeconds = 8;

        sealed class Session { public string provider, key, model; }
        static Session session;

        /// <summary>Tests swap this for a fake; nothing outside this assembly and its tests can reach it.</summary>
        internal static Func<AiRequest, Task<AiResponse>> Transport = Send;

        public static string DefaultModel(string provider) =>
            provider == OpenAi ? "gpt-4o-mini" : provider == Anthropic ? "claude-sonnet-4-5" : "gemini-3.5-flash-lite";

        static bool Online(string provider) => provider == Gemini || provider == OpenAi || provider == Anthropic;

        public static bool Connected => session != null;
        public static string Provider => session?.provider ?? Offline;
        public static string Model => session == null ? null : string.IsNullOrEmpty(session.model) ? DefaultModel(session.provider) : session.model;

        public static void SetHostKey(string provider, string key, string model = null)
        {
            key = key?.Trim() ?? "";
            session = key.Length > 0 && Online(provider) ? new Session { provider = provider, key = key, model = model?.Trim() } : null;
        }

        public static void Clear() => session = null;

        static AiRequest Request(string provider, string key, string model, string prompt, bool json, bool floor)
        {
            var name = string.IsNullOrEmpty(model) ? DefaultModel(provider) : model;
            var r = new AiRequest();
            r.headers["Content-Type"] = "application/json";
            JObject body;
            var message = new JObject { ["role"] = "user", ["content"] = prompt };
            if (provider == Gemini)
            {
                r.url = "https://generativelanguage.googleapis.com/v1beta/models/" + Uri.EscapeDataString(name) + ":generateContent";
                r.headers["x-goog-api-key"] = key;
                // thinking tokens count against the limit, so leave room for them
                var config = new JObject { ["maxOutputTokens"] = floor ? 4096 : 1536 };
                if (json) config["responseMimeType"] = "application/json";
                body = new JObject { ["contents"] = new JArray(new JObject { ["parts"] = new JArray(new JObject { ["text"] = prompt }) }), ["generationConfig"] = config };
            }
            else if (provider == OpenAi)
            {
                r.url = "https://api.openai.com/v1/chat/completions";
                r.headers["Authorization"] = "Bearer " + key;
                body = new JObject { ["model"] = name, ["messages"] = new JArray(message), ["max_completion_tokens"] = floor ? 3500 : 180 };
                if (json) body["response_format"] = new JObject { ["type"] = "json_object" };
            }
            else
            {
                r.url = "https://api.anthropic.com/v1/messages";
                r.headers["x-api-key"] = key;
                r.headers["anthropic-version"] = "2023-06-01";
                var msg = json ? new JObject { ["role"] = "user", ["content"] = prompt + " Reply with raw JSON only, no markdown fences." } : message;
                body = new JObject { ["model"] = name, ["max_tokens"] = floor ? 3500 : 180, ["messages"] = new JArray(msg) };
            }
            r.body = body.ToString(Formatting.None);
            return r;
        }

        static Task<AiResponse> Send(AiRequest r)
        {
            var web = new UnityWebRequest(r.url, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(r.body)),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = TimeoutSeconds,
                redirectLimit = 0,      // a redirect must never carry the key somewhere else
            };
            foreach (var h in r.headers) web.SetRequestHeader(h.Key, h.Value);
            var done = new TaskCompletionSource<AiResponse>();
            web.SendWebRequest().completed += _ =>
            {
                var answered = web.result != UnityWebRequest.Result.ConnectionError;
                done.TrySetResult(new AiResponse { status = answered ? (int)web.responseCode : 0, body = web.downloadHandler.text });
                web.Dispose();
            };
            return done.Task;
        }

        /// <summary>The model's words, or null. Any failure is silent: the offline DM carries on.</summary>
        public static async Task<string> Generate(string prompt, bool json = false, bool floor = false)
        {
            var active = session;
            if (active == null) return null;
            try
            {
                var result = await Transport(Request(active.provider, active.key, active.model, prompt, json, floor));
                if (result == null || result.status < 200 || result.status > 299) return null;
                var r = JObject.Parse(result.body);
                // thinking models may send their thoughts first: take the first real part
                var parts = r.SelectToken("candidates[0].content.parts") as JArray;
                var spoken = parts?.OfType<JObject>().FirstOrDefault(p => p["text"]?.Type == JTokenType.String && !((bool?)p["thought"] ?? false))?["text"];
                var token = spoken ?? r.SelectToken("choices[0].message.content") ?? r.SelectToken("content[0].text");
                if (token?.Type != JTokenType.String) return null;
                var value = (string)token;
                // an answer for a session that has since changed, or one that echoes the key, is thrown away
                if (active != session || value.Contains(active.key)) return null;
                value = value.Trim();
                if (json && value.StartsWith("```", StringComparison.Ordinal))
                {
                    value = Regex.Replace(value, @"^```(?:json)?\s*", "", RegexOptions.IgnoreCase);
                    value = Regex.Replace(value, @"\s*```$", "");
                    value = value.Trim();
                }
                var limit = floor ? 12000 : 500;
                return value.Length > limit ? value.Substring(0, limit) : value;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>One tiny request to see whether a key and model work. Fixed messages only: neither the key nor the reply is repeated.</summary>
        public static async Task<AiProbe> Test(string provider, string key, string model = null)
        {
            AiProbe No(string detail) => new AiProbe { ok = false, detail = detail };
            if (provider == Offline) return new AiProbe { ok = true, detail = "Offline DM needs no key" };
            key = key?.Trim() ?? "";
            if (key.Length == 0) return No("Enter a key first");
            if (!Online(provider)) return No("Unknown provider");
            try
            {
                var r = await Transport(Request(provider, key, model?.Trim(), "Reply with the word OK.", false, false));
                if (r == null || r.status == 0) return No("Connection failed");
                if (r.status >= 200 && r.status <= 299) return new AiProbe { ok = true, detail = "Connected ✓" };
                // Google answers 400, not 401, for a mistyped key
                if (r.status == 401 || r.status == 403 || r.status == 400 && Regex.IsMatch(r.body ?? "", "api.?key", RegexOptions.IgnoreCase))
                    return No(r.status + " Key rejected");
                return No(r.status == 404 ? "404 Model not found" : r.status == 429 ? "429 Rate limited" : r.status + " Request refused");
            }
            catch (Exception)
            {
                return No("Connection failed");
            }
        }

        static string Clean(string v)
        {
            var s = Regex.Replace(v ?? "", @"[^\w '\-]", "");
            return s.Length > 24 ? s.Substring(0, 24) : s;
        }

        /// <summary>The exact text sent to the model: categories plus a short whitelist. No hit points, no hidden creatures, no keys.</summary>
        public static string ArbitrationPrompt(string prompt, StuntContext c)
        {
            string List(IEnumerable<string> rows)
            {
                var all = string.Join("; ", rows);
                return all.Length > 0 ? all : "none";
            }
            if (prompt.Length > 160) prompt = prompt.Substring(0, 160);
            return "You sort a tabletop player's action into one category. Return only JSON: {\"stuntKey\": category, \"propId\"?: id, \"targetId\"?: id, \"allyId\"?: id, \"destTile\"?: {\"x\": int, \"y\": int}}. " +
                "Use only ids from these lists, and leave a field out when nothing fits. Allowed categories: " + string.Join(", ", Stunts.Keys) + ". " +
                "Props (id kind distance): " + List(c.props.Select(p => Clean(p.id) + " " + Clean(p.label) + " " + p.dist)) + ". " +
                "Enemies (id name distance): " + List(c.hostiles.Select(h => Clean(h.id) + " " + Clean(h.label) + " " + h.dist)) + ". " +
                "Adjacent allies (id name): " + List(c.allies.Select(a => Clean(a.id) + " " + Clean(a.label))) + ". " +
                "Player text: " + JsonConvert.ToString(prompt);
        }

        /// <summary>Strict: an unknown key, category or id outside the whitelist rejects the whole answer.</summary>
        public static StuntChoice ParseChoice(string raw, StuntContext c)
        {
            try
            {
                var o = JObject.Parse(raw);
                var choice = new StuntChoice();
                foreach (var p in o.Properties())
                {
                    if (p.Name == "destTile")
                    {
                        if (!(p.Value is JObject d) || d.Count != 2 || d["x"]?.Type != JTokenType.Integer || d["y"]?.Type != JTokenType.Integer) return null;
                        int x = (int)d["x"], y = (int)d["y"];
                        if (x < 0 || y < 0 || x > Math.Max(0, c.width - 1) || y > Math.Max(0, c.height - 1)) return null;
                        choice.destTile = new Tile(x, y);
                        continue;
                    }
                    if (p.Value.Type != JTokenType.String) return null;
                    var v = (string)p.Value;
                    switch (p.Name)
                    {
                        case "stuntKey": if (Array.IndexOf(Stunts.Keys, v) < 0) return null; choice.stuntKey = v; break;
                        case "propId": if (!c.props.Any(r => r.id == v)) return null; choice.propId = v; break;
                        case "targetId": if (!c.hostiles.Any(r => r.id == v)) return null; choice.targetId = v; break;
                        case "allyId": if (!c.allies.Any(r => r.id == v)) return null; choice.allyId = v; break;
                        default: return null;
                    }
                }
                return choice.stuntKey == null ? null : choice;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static async Task<StuntChoice> Classify(string prompt, StuntContext context)
        {
            if (!Connected) return null;
            var raw = await Generate(ArbitrationPrompt(prompt, context), true);
            return raw == null ? null : ParseChoice(raw, context);
        }
    }
}
