// The sessions talk to a tiny shared tree, so the same host and client code runs over every transport:
//   InMemoryHubTransport      deterministic, virtual clock, latency / jitter / reordering / drops (tests)
//   LocalLoopbackTransport    several instances on one computer (Multiplayer Play Mode), over 127.0.0.1
//   UgsRelaySessionTransport  Unity Relay with a shareable join code
// Paths are relative to the room and use '/'.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Aetherfall.Data;
using Newtonsoft.Json.Linq;

namespace Aetherfall.Net
{
    public interface ITableTransport
    {
        string Uid { get; }
        /// <summary>ms on the transport's clock (virtual in tests)</summary>
        long Now { get; }
        bool Open { get; }
        Task<JToken> Get(string path);
        /// <summary>Several full paths written at once. A null value removes.</summary>
        Task Update(IReadOnlyDictionary<string, JToken> changes);
        /// <summary>Add a child under a fresh, time-ordered key; resolves to the key.</summary>
        Task<string> Push(string path, JToken value);
        /// <summary>Atomic read-modify-write. Return null from <paramref name="change"/> to leave the value alone.</summary>
        Task<bool> Transaction(string path, Func<JToken, JToken> change);
        IDisposable OnValue(string path, Action<JToken> callback);
        /// <summary>Existing children (keys after <paramref name="startAfter"/>, in key order), then every new one.</summary>
        IDisposable OnChildAdded(string path, Action<string, JToken> callback, string startAfter = null);
        /// <summary>Removed by the table when this connection drops.</summary>
        void OnDisconnectRemove(string path);
        IDisposable Schedule(long ms, Action callback);
        /// <summary>Deliver what has arrived. Called every frame.</summary>
        void Tick();
        /// <summary>Drop the connection; the disconnect removals run.</summary>
        void Close();
    }

    public static class TableTransport
    {
        public static JToken Token(object value) => value == null ? null : value as JToken ?? Codec.Parse(Codec.Write(value));

        public static Task Set(this ITableTransport db, string path, object value) =>
            db.Update(new Dictionary<string, JToken>(StringComparer.Ordinal) { [path] = Token(value) });

        public static Task Remove(this ITableTransport db, string path) => db.Set(path, null);

        /// <summary>The value read as a record, or null when it is missing or malformed.</summary>
        public static T As<T>(this JToken token) where T : class
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            try { return Codec.Read<T>(token); }
            catch (Exception) { return null; }
        }
    }

    public sealed class Disposer : IDisposable
    {
        Action dispose;
        public Disposer(Action dispose) => this.dispose = dispose;
        public void Dispose() { var d = dispose; dispose = null; d?.Invoke(); }
    }

    /// <summary>The room itself: plain JSON objects, empty branches pruned.</summary>
    public sealed class Tree
    {
        public const int MaxSegments = 12;
        public JObject Root = new JObject();

        static string[] Split(string path) => (path ?? "").Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);

        JToken Find(string path)
        {
            JToken n = Root;
            foreach (var k in Split(path))
            {
                if (!(n is JObject o) || !o.TryGetValue(k, StringComparison.Ordinal, out n)) return null;
            }
            return n;
        }

        public JToken Get(string path) => Find(path)?.DeepClone();

        public void Set(string path, JToken value)
        {
            var keys = Split(path);
            if (keys.Length == 0 || keys.Length > MaxSegments) throw new ArgumentException("bad path");
            var remove = value == null || value.Type == JTokenType.Null;
            var n = Root;
            var chain = new List<JObject> { Root };
            for (var i = 0; i < keys.Length - 1; i++)
            {
                if (!(n[keys[i]] is JObject next))
                {
                    if (remove) return;
                    next = new JObject();
                    n[keys[i]] = next;
                }
                n = next;
                chain.Add(n);
            }
            if (!remove) { n[keys[keys.Length - 1]] = value.DeepClone(); return; }
            n.Remove(keys[keys.Length - 1]);
            for (var d = chain.Count - 1; d > 0 && !chain[d].HasValues; d--) chain[d - 1].Remove(keys[d - 1]);
        }

        public List<string> ChildKeys(string path) =>
            Find(path) is JObject o ? o.Properties().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToList() : new List<string>();

        public static bool Under(string path, string prefix) => prefix.Length == 0 || path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal);
        public static bool Related(string a, string b) => Under(a, b) || Under(b, a);
    }
}
