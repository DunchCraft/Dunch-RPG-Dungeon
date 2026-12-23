// One central tree and a virtual clock. Every write goes up a FIFO uplink per connection; notifications come down with
// latency, jitter (which may reorder deliveries on the reorder paths) and optional drops. Seeded: same seed, same run.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Aetherfall.Net
{
    public struct NetProfile
    {
        public double latency, jitter;
        /// <summary>chance that a child-added delivery on a reorder path is lost</summary>
        public double drop;
    }

    public sealed class InMemoryHub
    {
        sealed class Job
        {
            public double at;
            public long n;
            public Action run;
            public bool timer;
        }

        public readonly Tree tree = new Tree();
        public double Now { get; private set; }
        readonly SortedSet<Job> queue = new SortedSet<Job>(Comparer<Job>.Create((a, b) => a.at != b.at ? a.at.CompareTo(b.at) : a.n.CompareTo(b.n)));
        long count;
        uint seed;
        readonly string[] reorderPaths;
        readonly List<InMemoryHubTransport> connections = new List<InMemoryHubTransport>();

        public InMemoryHub(uint seed = 1, params string[] reorderPaths)
        {
            this.seed = seed == 0 ? 1 : seed;
            this.reorderPaths = reorderPaths;
        }

        internal double Rand()
        {
            unchecked
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
            }
            return seed / 4294967296.0;
        }

        internal object At(double time, Action run, bool timer = false)
        {
            var job = new Job { at = Math.Max(time, Now), n = count++, run = run, timer = timer };
            queue.Add(job);
            return job;
        }

        internal void Cancel(object job) => queue.Remove((Job)job);

        public InMemoryHubTransport Connect(string uid, NetProfile net = default)
        {
            var c = new InMemoryHubTransport(this, uid, net);
            connections.Add(c);
            return c;
        }

        internal void Drop(InMemoryHubTransport c) => connections.Remove(c);

        void Step()
        {
            var job = queue.Min;
            queue.Remove(job);
            Now = job.at;
            job.run();
        }

        /// <summary>Run until only background timers are left.</summary>
        public void Settle()
        {
            for (var guard = 0; guard < 2000000; guard++)
            {
                if (!queue.Any(j => !j.timer)) return;
                Step();
            }
            throw new InvalidOperationException("the hub never settled");
        }

        /// <summary>Move the clock forward, running everything that falls due (timers included).</summary>
        public void Advance(double ms)
        {
            var end = Now + ms;
            for (var guard = 0; guard < 5000000 && queue.Count > 0 && queue.Min.at <= end; guard++) Step();
            Now = Math.Max(Now, end);
        }

        internal bool Reorders(string path) => reorderPaths.Any(p => Tree.Under(path, p));

        internal void Write(IReadOnlyList<KeyValuePair<string, JToken>> changes)
        {
            var paths = changes.Select(c => c.Key).ToList();
            // the children of every watched list this write touches, taken before it lands
            var before = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var c in connections)
                foreach (var watched in c.ListPaths())
                    if (!before.ContainsKey(watched) && paths.Any(p => Tree.Related(p, watched)))
                        before[watched] = new HashSet<string>(tree.ChildKeys(watched), StringComparer.Ordinal);
            foreach (var c in changes) tree.Set(c.Key, c.Value);
            foreach (var c in connections.ToList()) c.Notify(paths, before);
        }
    }

    public sealed class InMemoryHubTransport : ITableTransport
    {
        sealed class Sub
        {
            public bool value;
            public string path, startAfter;
            public Action<JToken> changed;
            public Action<string, JToken> added;
            public readonly HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
            public double lastAt;
            public bool gone;
        }

        readonly InMemoryHub hub;
        readonly NetProfile net;
        readonly List<Sub> subs = new List<Sub>();
        readonly List<string> onDisconnect = new List<string>();
        double upAt;
        long pushes;

        public string Uid { get; }
        public bool Open { get; private set; } = true;
        public long Now => (long)hub.Now;

        internal InMemoryHubTransport(InMemoryHub hub, string uid, NetProfile net) { this.hub = hub; Uid = uid; this.net = net; }

        double Latency() => net.latency + (net.jitter > 0 ? hub.Rand() * net.jitter : 0);

        /// <summary>The uplink: FIFO per connection, like a single socket.</summary>
        Task<T> Up<T>(Func<T> work)
        {
            var done = new TaskCompletionSource<T>();
            if (!Open) { done.SetCanceled(); return done.Task; }
            upAt = Math.Max(upAt, hub.Now + net.latency) + 0.001;
            hub.At(upAt, () =>
            {
                if (!Open) { done.TrySetCanceled(); return; }
                var result = work();
                hub.At(hub.Now + net.latency, () => done.TrySetResult(result));
            });
            return done.Task;
        }

        public Task<JToken> Get(string path) => Up(() => hub.tree.Get(path));

        public Task Update(IReadOnlyDictionary<string, JToken> changes)
        {
            var copy = changes.Select(c => new KeyValuePair<string, JToken>(c.Key, c.Value?.DeepClone())).OrderBy(c => c.Key, StringComparer.Ordinal).ToList();
            return Up(() => { hub.Write(copy); return true; });
        }

        public async Task<string> Push(string path, JToken value)
        {
            var key = $"{(long)hub.Now:D12}-{Uid}-{pushes++:D6}";
            await Update(new Dictionary<string, JToken>(StringComparer.Ordinal) { [path + "/" + key] = value });
            return key;
        }

        public Task<bool> Transaction(string path, Func<JToken, JToken> change) => Up(() =>
        {
            var next = change(hub.tree.Get(path));
            if (next == null) return false;
            hub.Write(new[] { new KeyValuePair<string, JToken>(path, next) });
            return true;
        });

        public IDisposable OnValue(string path, Action<JToken> callback)
        {
            var sub = new Sub { value = true, path = path, changed = callback };
            subs.Add(sub);
            var now = hub.tree.Get(path);
            Deliver(sub, false, () => callback(now));
            return new Disposer(() => { sub.gone = true; subs.Remove(sub); });
        }

        public IDisposable OnChildAdded(string path, Action<string, JToken> callback, string startAfter = null)
        {
            var sub = new Sub { path = path, added = callback, startAfter = startAfter };
            subs.Add(sub);
            foreach (var k in hub.tree.ChildKeys(path))
            {
                sub.known.Add(k);
                if (startAfter != null && string.CompareOrdinal(k, startAfter) <= 0) continue;
                var v = hub.tree.Get(path + "/" + k);
                var key = k;
                Deliver(sub, hub.Reorders(path), () => callback(key, v));
            }
            return new Disposer(() => { sub.gone = true; subs.Remove(sub); });
        }

        public void OnDisconnectRemove(string path) => onDisconnect.Add(path);

        public IDisposable Schedule(long ms, Action callback)
        {
            var job = hub.At(hub.Now + ms, () => { if (Open) callback(); }, true);
            return new Disposer(() => hub.Cancel(job));
        }

        public void Tick() { }

        public void Close()
        {
            if (!Open) return;
            Open = false;
            subs.Clear();
            hub.Drop(this);
            var paths = onDisconnect.ToList();
            onDisconnect.Clear();
            if (paths.Count > 0) hub.At(hub.Now + net.latency, () => hub.Write(paths.Select(p => new KeyValuePair<string, JToken>(p, null)).ToList()));
        }

        internal IEnumerable<string> ListPaths() => subs.Where(s => !s.value).Select(s => s.path);

        internal void Notify(List<string> paths, Dictionary<string, HashSet<string>> before)
        {
            foreach (var s in subs.ToList())
            {
                if (!paths.Any(p => Tree.Related(p, s.path))) continue;
                if (s.value)
                {
                    var v = hub.tree.Get(s.path);
                    Deliver(s, false, () => s.changed(v));
                    continue;
                }
                var now = hub.tree.ChildKeys(s.path);
                var was = before.TryGetValue(s.path, out var set) ? set : new HashSet<string>(StringComparer.Ordinal);
                foreach (var k in now)
                {
                    if (was.Contains(k) || !s.known.Add(k)) continue;
                    if (s.startAfter != null && string.CompareOrdinal(k, s.startAfter) <= 0) continue;
                    var v = hub.tree.Get(s.path + "/" + k);
                    var reorder = hub.Reorders(s.path);
                    if (reorder && net.drop > 0 && hub.Rand() < net.drop) continue;       // lost on the wire
                    var key = k;
                    Deliver(s, reorder, () => s.added(key, v));
                }
                s.known.IntersectWith(now);
            }
        }

        void Deliver(Sub s, bool reorder, Action run)
        {
            var at = hub.Now + Latency();
            if (!reorder) { at = Math.Max(at, s.lastAt + 0.0001); s.lastAt = at; }      // an ordered stream, like a real socket
            hub.At(at, () => { if (Open && !s.gone) run(); });
        }
    }
}
