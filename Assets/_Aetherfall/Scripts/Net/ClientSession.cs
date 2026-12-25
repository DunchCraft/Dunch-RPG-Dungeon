// A player's seat at a table. Every peer, host included, runs one:
//  - reads the latest snapshot and replays only the events after it,
//  - takes events in any order, holding the ones that arrive ahead of a gap, so its mirror matches the host's state,
//  - compares its hash with the host's heartbeat and re-reads the snapshot on a mismatch or a gap that will not close,
//  - sends intents with stable ids (resent unchanged when unanswered or after a reconnect; the host drops repeats),
//  - takes over as host when the host has been gone past the grace window and this peer has been seated longest.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Aetherfall.Data;
using Aetherfall.Engine;
using Newtonsoft.Json.Linq;

namespace Aetherfall.Net
{
    public sealed class ClientHooks
    {
        /// <summary>Events applied to the mirror, in order. These are copies: the receiver may keep and apply them.</summary>
        public Action<IReadOnlyList<EngineEvent>> onEvents;
        /// <summary>The mirror was rebuilt from a snapshot: redraw everything from it.</summary>
        public Action<EngineState, string> onResync;
        public Action<Notice> onNotice;
        public Action<RoomMeta> onMeta;
        public Action<IReadOnlyList<PlayerPresence>> onPresence;
        public Action<AI.DmEntry> onChronicle;
        public Action<ConsentPrompt> onConsent;
        public Action<HostSession> onBecameHost;
        public Action<Exception> onError;
    }

    public sealed class ClientOptions
    {
        public long graceMs = Protocol.GraceMs, watchdogMs = 1000;
        public HostOptions host;
    }

    public sealed class ClientSession
    {
        /// <summary>how long an unanswered request waits before it is sent again, and how many times it is</summary>
        public const long ResendMs = 6000;
        const int Resends = 3;
        public ITableTransport Db { get; private set; }
        public EngineState Mirror { get; private set; }
        public RoomMeta Meta { get; private set; }
        public HostSession Host { get; private set; }
        public int Resyncs { get; private set; }
        public long JoinedAt { get; private set; }
        public readonly string Name, Color;
        public string Uid => Db.Uid;
        public bool IsHost => Host != null && !Host.Stopped;
        public int Unacked => pending.Count;
        public IReadOnlyCollection<PlayerPresence> Presence => presence.Values;

        readonly ClientHooks hooks;
        readonly ClientOptions options;
        readonly SortedDictionary<string, PlayerPresence> presence = new SortedDictionary<string, PlayerPresence>(StringComparer.Ordinal);
        readonly Dictionary<string, IntentEnvelope> pending = new Dictionary<string, IntentEnvelope>(StringComparer.Ordinal);
        readonly SortedDictionary<int, StoredEvent> ahead = new SortedDictionary<int, StoredEvent>();
        readonly List<string> seenIntents = new List<string>();
        readonly Dictionary<string, int> resent = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly List<IDisposable> subscriptions = new List<IDisposable>();
        IDisposable eventSubscription, timer;
        long? gapSince, hostGoneSince;
        bool hydrating, claiming, left;
        readonly string nonce;
        int sent;

        public ClientSession(ITableTransport db, string name, string color = null, ClientHooks hooks = null, ClientOptions options = null)
        {
            Db = db;
            Name = Protocol.CleanName(name);
            Color = color ?? Protocol.PlayerColors[0];
            this.hooks = hooks ?? new ClientHooks();
            this.options = options ?? new ClientOptions();
            nonce = db.Now.ToString("x");
        }

        public async Task Join()
        {
            left = false;
            if (JoinedAt == 0) JoinedAt = Db.Now;
            Db.OnDisconnectRemove("presence/" + Uid);
            Db.OnDisconnectRemove("ephemeral/" + Uid);
            await Db.Set("presence/" + Uid, new PlayerPresence { uid = Uid, name = Name, color = Color, online = true, joinedAt = JoinedAt, lastSeen = Db.Now });
            subscriptions.Add(Db.OnValue("meta", v => OnMeta(v.As<RoomMeta>())));
            subscriptions.Add(Db.OnValue("presence", OnPresence));
            subscriptions.Add(Db.OnChildAdded("notices/" + Uid, (key, v) =>
            {
                var n = v.As<Notice>();
                if (n == null) return;
                if (n.intentId != null) pending.Remove(n.intentId);
                hooks.onNotice?.Invoke(n);
                _ = Db.Remove("notices/" + Uid + "/" + key);
            }));
            subscriptions.Add(Db.OnValue("consent/" + Uid, v =>
            {
                var c = v.As<ConsentPrompt>();
                if (c != null) hooks.onConsent?.Invoke(c);
            }));
            subscriptions.Add(Db.OnChildAdded("chronicle", (key, v) =>
            {
                var e = v.As<AI.DmEntry>();
                if (e?.text != null) hooks.onChronicle?.Invoke(e);
            }));
            await Hydrate("join");
            Watch();
        }

        /// <summary>Start as the host of a new table.</summary>
        public async Task HostNew(Store store, RoomMeta meta)
        {
            JoinedAt = Db.Now;
            Host = new HostSession(Db, store, meta, null, options.host);
            await Host.Start(true);
            await Join();
            hooks.onBecameHost?.Invoke(Host);
        }

        /// <summary>The same player on a new connection: rejoin and resend anything not yet answered.</summary>
        public async Task Reconnect(ITableTransport db)
        {
            StopListening();
            // whoever hosts now is for the room to say: a seat that was host takes it up again only if the room still says so
            Host?.Stop();
            Host = null;
            claiming = false;
            hydrating = false;
            Db = db;
            await Join();
            foreach (var envelope in pending.Values.OrderBy(e => e.intentId, StringComparer.Ordinal).ToList())
                await Db.Push("intents", TableTransport.Token(envelope));
        }

        public void Leave()
        {
            left = true;
            Host?.Stop();
            StopListening();
            Db.Close();
        }

        public string Submit(Intent intent)
        {
            var envelope = new IntentEnvelope { intentId = $"{Uid}-{nonce}-{sent++}", uid = Uid, sentAt = Db.Now, intent = intent };
            pending[envelope.intentId] = envelope;
            if (IsHost) Run(SubmitToSelf(envelope));
            else Run(Db.Push("intents", TableTransport.Token(envelope)));
            return envelope.intentId;
        }

        /// <summary>A request nothing came back for may have been lost on the way: send it again, a few times.</summary>
        void Resend(long now)
        {
            foreach (var envelope in pending.Values.OrderBy(e => e.intentId, StringComparer.Ordinal).ToList())
            {
                resent.TryGetValue(envelope.intentId, out var times);
                if (now - envelope.sentAt < ResendMs * (times + 1)) continue;
                if (times >= Resends) { pending.Remove(envelope.intentId); resent.Remove(envelope.intentId); continue; }
                resent[envelope.intentId] = times + 1;
                Run(Db.Push("intents", TableTransport.Token(envelope)));
            }
        }

        async Task SubmitToSelf(IntentEnvelope envelope)
        {
            var events = await Host.SubmitLocal(envelope);
            if (events == null || events.Count == 0) pending.Remove(envelope.intentId);
        }

        async void Run(Task task)
        {
            try { await task; }
            catch (TaskCanceledException) { /* the connection closed */ }
            catch (Exception e) { hooks.onError?.Invoke(e); }
        }

        // ---------------------------------------------------------------- events

        async Task Hydrate(string why)
        {
            if (hydrating || left) return;
            hydrating = true;
            try
            {
                eventSubscription?.Dispose();
                eventSubscription = null;
                var snapshot = (await Db.Get("snapshot")).As<SnapshotRecord>();
                if (snapshot?.stateJson == null) throw new InvalidOperationException("This table has no game yet");
                Mirror = Codec.Read<EngineState>(snapshot.stateJson);
                gapSince = null;
                ahead.Clear();
                hooks.onResync?.Invoke(Mirror.Copy(), why);
                eventSubscription = Db.OnChildAdded("events", (key, v) =>
                {
                    var stored = v.As<StoredEvent>();
                    if (stored?.j != null && int.TryParse(key, out var seq)) Take(new[] { new KeyValuePair<int, StoredEvent>(seq, stored) });
                }, Protocol.SeqKey(snapshot.seq));
            }
            finally { hydrating = false; }
        }

        void Take(IEnumerable<KeyValuePair<int, StoredEvent>> incoming)
        {
            foreach (var kv in incoming)
            {
                var intentId = kv.Value.i;
                if (intentId != null)
                {
                    pending.Remove(intentId);
                    if (seenIntents.Count == 0 || seenIntents[seenIntents.Count - 1] != intentId)
                    {
                        seenIntents.Add(intentId);
                        if (seenIntents.Count > Protocol.DedupeRing) seenIntents.RemoveAt(0);
                    }
                }
                if (kv.Key > Mirror.seq) ahead[kv.Key] = kv.Value;
            }
            var applied = new List<EngineEvent>();
            while (ahead.TryGetValue(Mirror.seq + 1, out var next))
            {
                ahead.Remove(Mirror.seq + 1);
                var before = Mirror.seq;
                var ev = Codec.Read<EngineEvent>(next.j);
                Reducer.Apply(Mirror, ev);
                applied.Add(ev);
                if (Mirror.seq == before) break;
                CheckHash();
                if (hydrating) return;
            }
            if (ahead.Count > 0) gapSince = gapSince ?? Db.Now;
            else gapSince = null;
            if (applied.Count > 0) hooks.onEvents?.Invoke(applied);
        }

        void CheckHash()
        {
            var h = Meta?.hash;
            if (h == null || Mirror == null || Mirror.seq != h.seq || Canon.Hash(Mirror) == h.h) return;
            Resyncs++;
            Run(Hydrate("hash mismatch"));
        }

        /// <summary>A fresh snapshot, now.</summary>
        public Task Resync(string why = "requested")
        {
            Resyncs++;
            return Hydrate(why);
        }

        // ---------------------------------------------------------------- meta, watchdog, host failover

        void OnPresence(JToken v)
        {
            presence.Clear();
            if (v is JObject o)
                foreach (var p in o.Properties())
                {
                    var player = p.Value.As<PlayerPresence>();
                    if (player != null) presence[p.Name] = player;
                }
            hooks.onPresence?.Invoke(presence.Values.ToList());
        }

        void OnMeta(RoomMeta m)
        {
            if (m == null) return;
            var previousHost = Meta?.hostUid;
            var had = Meta != null;
            var previousEpoch = Meta?.epoch ?? 0;
            Meta = m;
            hooks.onMeta?.Invoke(m);
            if (had && m.epoch != previousEpoch && Mirror != null) { Run(Hydrate("new encounter")); return; }
            if (m.hostUid == Uid && !IsHost && !claiming) Run(Promote(previousHost != Uid ? "host passed to me" : "meta"));
            if (!hydrating) CheckHash();
        }

        void Watch()
        {
            timer?.Dispose();
            timer = Db.Schedule(options.watchdogMs, () =>
            {
                var now = Db.Now;
                if (gapSince != null && now - gapSince.Value > Protocol.GapResyncMs) { gapSince = null; Run(Resync("event gap")); }
                var host = Meta?.hostUid;
                if (host != null && host != Uid && !(presence.TryGetValue(host, out var p) && p.online))
                {
                    hostGoneSince = hostGoneSince ?? now;
                    if (now - hostGoneSince.Value >= options.graceMs && LongestConnected(host)) Run(ClaimHost(host));
                }
                else hostGoneSince = null;
                if (!IsHost && !hydrating) Resend(now);
                Watch();
            });
        }

        bool LongestConnected(string oldHost)
        {
            var first = presence.Values.Where(p => p.online && p.uid != oldHost).OrderBy(p => p.joinedAt).ThenBy(p => p.uid, StringComparer.Ordinal).FirstOrDefault();
            return first?.uid == Uid;
        }

        async Task ClaimHost(string oldHost)
        {
            if (claiming || IsHost) return;
            claiming = true;
            RoomMeta claimed = null;
            try
            {
                var committed = await Db.Transaction("meta", t =>
                {
                    var m = t.As<RoomMeta>();
                    if (m == null || m.hostUid != oldHost) return null;
                    m.hostUid = Uid;
                    m.hostEpoch++;
                    claimed = m;
                    return TableTransport.Token(m);
                });
                if (committed && claimed != null)
                {
                    Meta = claimed;
                    await Promote("host timed out");
                }
            }
            finally { claiming = false; }
        }

        /// <summary>Become the host: catch up on every event already written, then run a Store from the mirror.</summary>
        async Task Promote(string why)
        {
            if (IsHost || Mirror == null) return;
            claiming = true;
            try
            {
                async Task CatchUp()
                {
                    if (!(await Db.Get("events") is JObject all)) return;
                    Take(all.Properties().Select(p => new { ok = int.TryParse(p.Name, out var seq), seq, stored = p.Value.As<StoredEvent>() })
                        .Where(x => x.ok && x.stored?.j != null && x.seq > Mirror.seq).OrderBy(x => x.seq)
                        .Select(x => new KeyValuePair<int, StoredEvent>(x.seq, x.stored)).ToList());
                }
                await CatchUp();
                if (ahead.Count > 0)
                {
                    await Hydrate("promotion");
                    await CatchUp();
                }
                var meta = (await Db.Get("meta")).As<RoomMeta>();
                if (meta == null || meta.hostUid != Uid) return;
                Host = new HostSession(Db, new Store(Mirror), meta, seenIntents, options.host);
                await Host.Start(false);
                hooks.onBecameHost?.Invoke(Host);
            }
            finally { claiming = false; }
        }

        void StopListening()
        {
            timer?.Dispose();
            timer = null;
            foreach (var s in subscriptions) s.Dispose();
            subscriptions.Clear();
            eventSubscription?.Dispose();
            eventSubscription = null;
        }
    }
}
