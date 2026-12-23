// A table with no server: every seat keeps a full replica of the room and broadcasts its writes over a peer link.
// A newcomer asks for a copy ("hello" -> "dump"). Seats send a heartbeat; when one goes quiet the others apply its
// disconnect removals themselves. Because every replica is complete, any seat can carry the table on as its host.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Aetherfall.Data;
using Newtonsoft.Json.Linq;

namespace Aetherfall.Net
{
    /// <summary>Carries whole messages to every other seat, in order per sender.</summary>
    public interface IPeerLink : IDisposable
    {
        bool Open { get; }
        /// <summary>why the link is no longer usable, or null</summary>
        string Fault { get; }
        void Send(string message);
        /// <summary>Hand over every message that has arrived, on the caller's thread.</summary>
        void Poll(Action<string> receive);
    }

    public class ReplicaTransport : ITableTransport
    {
        public const long HeartbeatMs = 2000, DeadAfterMs = 6000;
        /// <summary>how long a newcomer waits for a copy of the room</summary>
        public const long HelloWaitMs = 4000;
        const int MaxChanges = 2048;

        sealed class Sub
        {
            public bool value, gone;
            public string path, startAfter;
            public Action<JToken> changed;
            public Action<string, JToken> added;
        }

        sealed class Timer { public long at; public Action run; }

        readonly IPeerLink link;
        readonly Func<long> clock;
        readonly Tree tree = new Tree();
        readonly List<Sub> subs = new List<Sub>();
        readonly Queue<Action> deliveries = new Queue<Action>();
        readonly Queue<Action> waiting = new Queue<Action>();
        readonly List<Timer> timers = new List<Timer>();
        readonly List<string> myDisconnect = new List<string>();
        readonly SortedDictionary<string, List<string>> peerDisconnect = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        readonly SortedDictionary<string, long> lastHeard = new SortedDictionary<string, long>(StringComparer.Ordinal);
        readonly long started;
        long nextBeat, pushes;
        bool ticking;

        public string Uid { get; }
        public bool Open { get; private set; } = true;
        /// <summary>true once this seat has the room (the creator has it from the start)</summary>
        public bool Ready { get; private set; }
        /// <summary>the newcomer found nobody at the table</summary>
        public bool Alone { get; private set; }
        public string Fault => link.Fault;
        public long Now => clock();

        public ReplicaTransport(IPeerLink link, string uid, bool creator, Func<long> clock = null)
        {
            this.link = link;
            Uid = uid;
            this.clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            started = Now;
            Ready = creator;
            nextBeat = started;
            if (!creator) Post(new JObject { ["t"] = "hello" });
        }

        void Post(JObject message)
        {
            if (!Open) return;
            message["from"] = Uid;
            link.Send(message.ToString(Newtonsoft.Json.Formatting.None));
        }

        public void Tick()
        {
            if (!Open || ticking) return;
            ticking = true;
            try
            {
                link.Poll(Receive);
                var now = Now;
                if (now >= nextBeat)
                {
                    nextBeat = now + HeartbeatMs;
                    Post(new JObject { ["t"] = "hb" });
                    if (!Ready) Post(new JObject { ["t"] = "hello" });
                }
                foreach (var peer in lastHeard.Where(p => now - p.Value > DeadAfterMs).Select(p => p.Key).ToList()) PeerGone(peer);
                if (!Ready && now - started >= HelloWaitMs) { Alone = true; MakeReady(); }
                foreach (var t in timers.Where(t => t.at <= now).OrderBy(t => t.at).ToList())
                    if (timers.Remove(t)) t.run();
                for (var guard = 0; deliveries.Count > 0 && guard < 10000; guard++) deliveries.Dequeue()();
            }
            finally { ticking = false; }
        }

        void Receive(string text)
        {
            try
            {
                var m = (JObject)Codec.Parse(text);
                var from = (string)m["from"];
                if (string.IsNullOrEmpty(from) || from == Uid) return;
                lastHeard[from] = Now;
                switch ((string)m["t"])
                {
                    case "w": Apply(Changes((JArray)m["changes"])); break;
                    case "hello":
                        if (!Ready) break;
                        Post(new JObject { ["t"] = "dump", ["to"] = from, ["tree"] = tree.Root.DeepClone() });
                        if (myDisconnect.Count > 0) Post(new JObject { ["t"] = "ondisc", ["paths"] = new JArray(myDisconnect) });
                        break;
                    case "dump":
                        if ((string)m["to"] != Uid || Ready) break;
                        tree.Root = (JObject)m["tree"].DeepClone();
                        MakeReady();
                        break;
                    case "ondisc": peerDisconnect[from] = ((JArray)m["paths"]).Select(p => (string)p).Take(16).ToList(); break;
                    case "bye": PeerGone(from); break;
                }
            }
            catch (Exception)
            {
                // a malformed message from a peer is dropped, never obeyed
            }
        }

        static List<KeyValuePair<string, JToken>> Changes(JArray changes)
        {
            if (changes == null || changes.Count > MaxChanges) throw new FormatException("changes");
            return changes.Select(c => new KeyValuePair<string, JToken>((string)c[0], c[1])).ToList();
        }

        void MakeReady()
        {
            Ready = true;
            while (waiting.Count > 0) waiting.Dequeue()();
        }

        void PeerGone(string peer)
        {
            lastHeard.Remove(peer);
            if (!peerDisconnect.TryGetValue(peer, out var paths)) return;
            peerDisconnect.Remove(peer);
            if (paths.Count > 0) Apply(paths.Select(p => new KeyValuePair<string, JToken>(p, null)).ToList());
        }

        void Write(List<KeyValuePair<string, JToken>> changes)
        {
            Apply(changes);
            Post(new JObject { ["t"] = "w", ["changes"] = new JArray(changes.Select(c => new JArray(c.Key, c.Value ?? JValue.CreateNull()))) });
        }

        void Apply(List<KeyValuePair<string, JToken>> changes)
        {
            var paths = changes.Select(c => c.Key).ToList();
            var before = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var s in subs)
                if (!s.value && !before.ContainsKey(s.path) && paths.Any(p => Tree.Related(p, s.path)))
                    before[s.path] = new HashSet<string>(tree.ChildKeys(s.path), StringComparer.Ordinal);
            foreach (var c in changes) tree.Set(c.Key, c.Value);
            foreach (var s in subs)
            {
                if (!paths.Any(p => Tree.Related(p, s.path))) continue;
                var sub = s;
                if (s.value)
                {
                    var v = tree.Get(s.path);
                    deliveries.Enqueue(() => { if (!sub.gone) sub.changed(v); });
                    continue;
                }
                var was = before[s.path];
                foreach (var k in tree.ChildKeys(s.path))
                {
                    if (was.Contains(k) || s.startAfter != null && string.CompareOrdinal(k, s.startAfter) <= 0) continue;
                    var key = k;
                    var v = tree.Get(s.path + "/" + k);
                    deliveries.Enqueue(() => { if (!sub.gone) sub.added(key, v); });
                }
            }
        }

        Task<T> WhenReady<T>(Func<T> work)
        {
            var done = new TaskCompletionSource<T>();
            void Run()
            {
                if (!Open) { done.TrySetCanceled(); return; }
                try { done.TrySetResult(work()); }
                catch (Exception e) { done.TrySetException(e); }
            }
            if (Ready || !Open) Run(); else waiting.Enqueue(Run);
            return done.Task;
        }

        public Task<JToken> Get(string path) => WhenReady(() => tree.Get(path));

        public Task Update(IReadOnlyDictionary<string, JToken> changes)
        {
            var copy = changes.Select(c => new KeyValuePair<string, JToken>(c.Key, c.Value?.DeepClone())).OrderBy(c => c.Key, StringComparer.Ordinal).ToList();
            return WhenReady(() => { Write(copy); return true; });
        }

        public async Task<string> Push(string path, JToken value)
        {
            var key = $"{Now:D13}-{Uid}-{pushes++:D6}";
            await Update(new Dictionary<string, JToken>(StringComparer.Ordinal) { [path + "/" + key] = value });
            return key;
        }

        /// <summary>Local and broadcast: the only contended write is a host hand-over, and every seat elects the same one.</summary>
        public Task<bool> Transaction(string path, Func<JToken, JToken> change) => WhenReady(() =>
        {
            var next = change(tree.Get(path));
            if (next == null) return false;
            Write(new List<KeyValuePair<string, JToken>> { new KeyValuePair<string, JToken>(path, next) });
            return true;
        });

        public IDisposable OnValue(string path, Action<JToken> callback)
        {
            var sub = new Sub { value = true, path = path, changed = callback };
            subs.Add(sub);
            _ = WhenReady(() =>
            {
                var v = tree.Get(path);
                deliveries.Enqueue(() => { if (!sub.gone) callback(v); });
                return true;
            });
            return new Disposer(() => { sub.gone = true; subs.Remove(sub); });
        }

        public IDisposable OnChildAdded(string path, Action<string, JToken> callback, string startAfter = null)
        {
            var sub = new Sub { path = path, added = callback, startAfter = startAfter };
            subs.Add(sub);
            _ = WhenReady(() =>
            {
                foreach (var k in tree.ChildKeys(path))
                {
                    if (startAfter != null && string.CompareOrdinal(k, startAfter) <= 0) continue;
                    var key = k;
                    var v = tree.Get(path + "/" + k);
                    deliveries.Enqueue(() => { if (!sub.gone) callback(key, v); });
                }
                return true;
            });
            return new Disposer(() => { sub.gone = true; subs.Remove(sub); });
        }

        public void OnDisconnectRemove(string path)
        {
            if (!myDisconnect.Contains(path)) myDisconnect.Add(path);
            Post(new JObject { ["t"] = "ondisc", ["paths"] = new JArray(myDisconnect) });
        }

        public IDisposable Schedule(long ms, Action callback)
        {
            var timer = new Timer { at = Now + ms, run = callback };
            timers.Add(timer);
            return new Disposer(() => timers.Remove(timer));
        }

        public virtual void Close()
        {
            if (!Open) return;
            if (Ready && myDisconnect.Count > 0) Write(myDisconnect.Select(p => new KeyValuePair<string, JToken>(p, null)).ToList());
            Post(new JObject { ["t"] = "bye" });
            Open = false;
            subs.Clear();
            timers.Clear();
            deliveries.Clear();
            waiting.Clear();
            link.Dispose();
        }
    }
}
