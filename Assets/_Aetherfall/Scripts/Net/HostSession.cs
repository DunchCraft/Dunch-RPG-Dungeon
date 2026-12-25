// Host authority. The host owns the only authoritative Store: it takes intents from the room in arrival order, drops
// repeats (a ring of the last 256 ids, so a resent request never fires twice), checks seat permissions, lets the engine
// decide (the only place dice are rolled) and publishes the ordered events. Every SnapshotEvery events it publishes a
// snapshot and prunes older events, so the room stays small; every HashEvery events it stamps a state hash.
//
// A model key stays in the host's memory and is never written to the room. A promoted host uses its own key, or the
// offline Dungeon Master.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Aetherfall.AI;
using Aetherfall.Data;
using Aetherfall.Engine;
using Newtonsoft.Json.Linq;

namespace Aetherfall.Net
{
    public sealed class HostOptions
    {
        public long graceMs = Protocol.GraceMs;
        /// <summary>called with the events of every processed intent</summary>
        public Action<IReadOnlyList<EngineEvent>, IntentEnvelope> onEvents;
        public Action<Exception> onError;
    }

    public sealed class HostSession
    {
        sealed class Job
        {
            public string key;
            public IntentEnvelope envelope;
            public TaskCompletionSource<IReadOnlyList<EngineEvent>> done;
        }

        readonly ITableTransport db;
        readonly HostOptions options;
        public Store Store { get; private set; }
        public RoomMeta Meta { get; private set; }
        public bool Stopped { get; private set; }
        public int Processed { get; private set; }

        readonly Queue<string> ring = new Queue<string>();
        readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<Job> queue = new Queue<Job>();
        readonly SortedDictionary<string, PlayerPresence> presence = new SortedDictionary<string, PlayerPresence>(StringComparer.Ordinal);
        readonly SortedDictionary<string, long> offlineSince = new SortedDictionary<string, long>(StringComparer.Ordinal);
        readonly SortedSet<string> everSeen = new SortedSet<string>(StringComparer.Ordinal);
        readonly List<IDisposable> subscriptions = new List<IDisposable>();
        bool busy;
        int lowestKept;
        Milestones milestones;
        FloorJournal journal;

        public HostSession(ITableTransport db, Store store, RoomMeta meta, IEnumerable<string> seenIntentIds = null, HostOptions options = null)
        {
            this.db = db;
            Store = store;
            Meta = Codec.Read<RoomMeta>(Codec.Write(meta));
            this.options = options ?? new HostOptions();
            if (seenIntentIds != null)
                foreach (var id in seenIntentIds.Reverse().Take(Protocol.DedupeRing).Reverse()) Remember(id);
            lowestKept = Math.Max(0, (meta.snapshotSeq ?? store.state.seq) - Protocol.KeepBeforeSnapshot);
        }

        /// <summary>fresh = a brand-new table (publish the meta and first snapshot); otherwise a running one is being taken over.</summary>
        public async Task Start(bool fresh)
        {
            if (Store.state.grid.roomId == "t00_act1_floor") await BeginFloor(fresh);
            if (fresh)
            {
                await PublishSnapshot(Store.state);
                Meta.hash = new HashBeat { seq = Store.state.seq, h = Store.Hash() };
                Meta.snapshotSeq = Store.state.seq;
                await db.Set("meta", Meta);
            }
            subscriptions.Add(db.OnValue("presence", OnPresence));
            subscriptions.Add(db.OnValue("meta", v =>
            {
                var m = v.As<RoomMeta>();
                if (m == null) return;
                Meta = m;
                if (m.hostUid != db.Uid) Stop();
            }));
            subscriptions.Add(db.OnChildAdded("claims", (key, v) =>
            {
                var claim = v.As<SeatClaim>();
                if (claim != null) Run(Seat(claim));
                _ = db.Remove("claims/" + key);
            }));
            subscriptions.Add(db.OnChildAdded("intents", (key, v) =>
            {
                var envelope = v.As<IntentEnvelope>();
                if (envelope?.intentId == null || envelope.uid == null) { _ = db.Remove("intents/" + key); return; }
                queue.Enqueue(new Job { key = key, envelope = envelope });
                Run(Pump());
            }));
        }

        public void Stop()
        {
            if (Stopped) return;
            Stopped = true;
            foreach (var s in subscriptions) s.Dispose();
            subscriptions.Clear();
            while (queue.Count > 0) queue.Dequeue().done?.TrySetResult(null);
        }

        /// <summary>The host's own actions skip the room round trip but pass exactly the same checks.</summary>
        public Task<IReadOnlyList<EngineEvent>> SubmitLocal(IntentEnvelope envelope)
        {
            var done = new TaskCompletionSource<IReadOnlyList<EngineEvent>>();
            if (Stopped) { done.SetResult(null); return done.Task; }
            queue.Enqueue(new Job { envelope = envelope, done = done });
            Run(Pump());
            return done.Task;
        }

        public long OfflineFor(string uid)
        {
            if (uid == Protocol.Shared || uid == Protocol.Host) return 0;
            if (presence.TryGetValue(uid, out var p) && p.online) return 0;
            if (offlineSince.TryGetValue(uid, out var since)) return db.Now - since;
            return everSeen.Contains(uid) ? 0 : long.MaxValue;
        }

        public PermissionContext Context() => new PermissionContext { state = Store.state, meta = Meta, offlineFor = OfflineFor, graceMs = options.graceMs };

        void OnPresence(JToken v)
        {
            var now = db.Now;
            presence.Clear();
            if (v is JObject o)
                foreach (var p in o.Properties())
                {
                    var player = p.Value.As<PlayerPresence>();
                    if (player != null) presence[p.Name] = player;
                }
            foreach (var uid in presence.Keys)
            {
                everSeen.Add(uid);
                offlineSince.Remove(uid);
            }
            foreach (var uid in everSeen)
                if ((!presence.TryGetValue(uid, out var p) || !p.online) && !offlineSince.ContainsKey(uid)) offlineSince[uid] = now;
        }

        void Remember(string id)
        {
            if (!seen.Add(id)) return;
            ring.Enqueue(id);
            if (ring.Count > Protocol.DedupeRing) seen.Remove(ring.Dequeue());
        }

        /// <summary>Watch a background task: a failure is reported, never swallowed.</summary>
        async void Run(Task task)
        {
            try { await task; }
            catch (TaskCanceledException) { /* the connection closed */ }
            catch (Exception e) { options.onError?.Invoke(e); }
        }

        async Task Pump()
        {
            if (busy || Stopped) return;
            busy = true;
            try
            {
                while (queue.Count > 0 && !Stopped)
                {
                    var job = queue.Dequeue();
                    IReadOnlyList<EngineEvent> events = null;
                    try
                    {
                        events = await Process(job.envelope);
                        if (job.key != null) await db.Remove("intents/" + job.key);
                    }
                    finally { job.done?.TrySetResult(events); }
                }
            }
            finally { busy = false; }
        }

        async Task<IReadOnlyList<EngineEvent>> Process(IntentEnvelope envelope)
        {
            if (seen.Contains(envelope.intentId)) return null;     // a resend of something already done
            Remember(envelope.intentId);
            var permission = Protocol.Check(Context(), envelope.uid, envelope.intent);
            if (!permission.ok) { await Tell(envelope, permission.reason); return null; }
            var store = Store;
            var epoch = Meta.epoch;
            bool Current() => !Stopped && store == Store && epoch == Meta.epoch && Meta.hostUid == db.Uid;

            var intent = envelope.intent;
            if (intent is In.ResolveStunt) { await Tell(envelope, "Submit a text request"); return null; }
            if (intent is In.RequestStunt || intent is In.RequestParley)
            {
                var hero = intent is In.RequestStunt rs ? rs.entity : ((In.RequestParley)intent).entity;
                var prompt = intent is In.RequestStunt ps ? ps.prompt : ((In.RequestParley)intent).prompt;
                if (string.IsNullOrWhiteSpace(prompt) || store.state.E(hero)?.kind != "pc") { await Tell(envelope, "Invalid request"); return null; }
                string refusal = null;
                try
                {
                    var asked = intent;
                    intent = asked is In.RequestParley
                        ? await ParleyAi.Arbitrate(store.state.Copy(), hero, prompt)
                        : await Arbitrator.Arbitrate(store.state.Copy(), hero, prompt);
                    if (!Current()) return null;
                    if (intent is In.ResolveStunt stunt)
                    {
                        var owner = Protocol.OwnerOf(Context(), stunt.allyId);
                        refusal = await AllyConsent.Ask(db, Context(), envelope.uid, envelope.intentId, stunt);
                        if (!Current()) return null;
                        if (refusal == null && owner != Protocol.OwnerOf(Context(), stunt.allyId)) refusal = "Seat changed";
                    }
                    else if (!Protocol.Check(Context(), envelope.uid, intent).ok) refusal = "Action unavailable";
                    if (refusal == null && !Protocol.Check(Context(), envelope.uid, envelope.intent).ok) refusal = "Seat changed";
                }
                catch (Exception e) when (!(e is TaskCanceledException))
                {
                    options.onError?.Invoke(e);
                    refusal = "Unable to resolve request";
                }
                if (refusal != null) { await Tell(envelope, refusal); return null; }
            }

            var before = store.state.seq;
            var events = store.Dispatch(intent);
            milestones?.Collect(store, events);
            Act1.CollectOverlandMilestones(store, events);
            Processed++;
            if (events.Count == 0) return events;
            var changes = new Dictionary<string, JToken>(StringComparer.Ordinal);
            foreach (var ev in events) changes["events/" + Protocol.SeqKey(ev.seq)] = TableTransport.Token(new StoredEvent { j = Codec.Write(ev), i = envelope.intentId });
            var after = store.state.seq;
            await db.Update(changes);
            // the hash beat and snapshots on the boundaries this batch crossed
            if (after / Protocol.HashEvery > before / Protocol.HashEvery && store.state.seq == after)
            {
                Meta.hash = new HashBeat { seq = after, h = store.Hash() };
                await db.Set("meta/hash", Meta.hash);
            }
            var snapshotAt = after / Protocol.SnapshotEvery * Protocol.SnapshotEvery;
            if (snapshotAt > before && snapshotAt > 0 && store.snapshots.ContainsKey(snapshotAt))
            {
                await PublishSnapshot(store.SnapshotAt(snapshotAt));
                Meta.snapshotSeq = snapshotAt;
                await db.Set("meta/snapshotSeq", snapshotAt);
                await Prune(snapshotAt - Protocol.KeepBeforeSnapshot);
            }
            options.onEvents?.Invoke(events, envelope);
            if (journal != null && Current()) await RecordRooms(events);
            if (Narrator.NeedsCompose(events)) Run(Narrate(events, store, Current));
            return events;
        }

        async Task Narrate(IReadOnlyList<EngineEvent> events, Store store, Func<bool> current)
        {
            var entry = await Narrator.Compose(events, store.state.Copy(), db.Now, Meta.seats);
            if (entry == null || !current()) return;
            await db.Set("chronicle/" + Protocol.SeqKey((int)entry.seq), entry);
            var all = await db.Get("chronicle") as JObject;
            if (all == null || !current()) return;
            var old = all.Properties().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (old.Count <= 40) return;
            await db.Update(old.Take(old.Count - 40).ToDictionary(k => "chronicle/" + k, k => (JToken)null, StringComparer.Ordinal));
        }

        async Task BeginFloor(bool fresh)
        {
            var store = Store;
            journal = null;
            milestones = null;
            if (store.state.grid.roomId != "t00_act1_floor") return;
            var layout = FloorBuilder.Build(store.state.seed);
            var authored = FloorDirector.Offline(layout, store.state);
            var lore = authored;
            if (fresh) lore = await FloorDirector.Direct(layout, store.state.Copy());
            else
            {
                var kept = await db.Get("floorLore");
                if (kept != null)
                {
                    // a missing or incomplete record falls back to the authored text
                    try { lore = FloorDirector.Parse(kept, authored); }
                    catch (FormatException) { }
                }
            }
            var notes = fresh ? null : await db.Get("floorNotes") as JObject;
            var visits = fresh ? null : await db.Get("floorVisits") as JObject;
            if (Stopped || store != Store) return;
            var visited = visits?.Properties().Select(p => p.Name).ToList() ?? new List<string>();
            milestones = new Milestones(layout, visited);
            journal = new FloorJournal(layout, lore, visited, notes?.Properties().Select(p => p.Name).ToList());
            if (fresh) await db.Set("floorLore", lore);
            if (!Stopped && store == Store) await RecordRooms(new List<EngineEvent>());
        }

        async Task RecordRooms(IReadOnlyList<EngineEvent> events)
        {
            if (journal == null) return;
            var changes = new Dictionary<string, JToken>(StringComparer.Ordinal);
            foreach (var d in journal.Discover(Store.state, events, db.Now))
            {
                var key = (d.kind ?? "room") + "-" + d.id;
                changes[d.kind != null ? "floorNotes/" + key : "floorVisits/" + d.id] = new JValue(true);
                changes["chronicle/" + Protocol.SeqKey((int)Math.Floor(d.entry.seq)) + "-" + key] = TableTransport.Token(d.entry);
            }
            if (changes.Count > 0) await db.Update(changes);
        }

        Task PublishSnapshot(EngineState state)
        {
            var json = Codec.Write(state);
            return db.Set("snapshot", new SnapshotRecord { seq = state.seq, stateJson = json, hash = Canon.Fnv1a(json) });
        }

        async Task Prune(int upTo)
        {
            if (upTo < lowestKept) return;
            var changes = new Dictionary<string, JToken>(StringComparer.Ordinal);
            for (var s = lowestKept; s <= upTo; s++) changes["events/" + Protocol.SeqKey(s)] = null;
            lowestKept = upTo + 1;
            await db.Update(changes);
        }

        Task Tell(IntentEnvelope envelope, string reason)
        {
            var safe = new string(envelope.intentId.Select(c => ".#$[]/".IndexOf(c) >= 0 ? '_' : c).ToArray());
            return db.Set($"notices/{envelope.uid}/{safe}", new Notice { intentId = envelope.intentId, reason = reason, at = db.Now });
        }

        /// <summary>Start or restart the encounter: a brand-new state for everyone (history cleared, then the epoch moves on).</summary>
        public async Task Reset(Store store, Action<RoomMeta> change = null)
        {
            if (journal != null)
            {
                await db.Remove("floorNotes");
                await db.Remove("floorVisits");
                await db.Remove("floorLore");
            }
            Store = store;
            lowestKept = 0;
            await db.Remove("chronicle");
            await db.Remove("events");
            await BeginFloor(true);
            await PublishSnapshot(Store.state);
            var meta = Codec.Read<RoomMeta>(Codec.Write(Meta));
            change?.Invoke(meta);
            meta.epoch = Meta.epoch + 1;
            meta.snapshotSeq = Store.state.seq;
            meta.hash = new HashBeat { seq = Store.state.seq, h = Store.Hash() };
            Meta = meta;
            await db.Set("meta", meta);
        }

        /// <summary>Change the lobby or seats. Only the host writes the meta.</summary>
        public Task Change(Action<RoomMeta> change)
        {
            var meta = Codec.Read<RoomMeta>(Codec.Write(Meta));
            change(meta);
            meta.hostUid = Meta.hostUid;
            meta.hostEpoch = Meta.hostEpoch;
            Meta = meta;
            return db.Set("meta", meta);
        }

        /// <summary>A guest asks for a hero, or gives one back. Claims are settled one at a time, first come first served.</summary>
        Task Seat(SeatClaim claim)
        {
            if (claim.uid == null || claim.hero == null || Store.state.E(claim.hero)?.faction != "party") return Task.CompletedTask;
            var now = Meta.seats.Get(claim.hero);
            if (claim.release ? now != claim.uid : !Protocol.HostHeld(Meta, now)) return Task.CompletedTask;
            return Change(m => m.seats[claim.hero] = claim.release ? Protocol.Host : claim.uid);
        }

        /// <summary>Hand the table to someone else right away.</summary>
        public async Task PassHost(string toUid)
        {
            await db.Transaction("meta", t =>
            {
                var m = t.As<RoomMeta>();
                if (m == null || m.hostUid != db.Uid) return null;
                m.hostUid = toUid;
                m.hostEpoch++;
                return TableTransport.Token(m);
            });
            Stop();
        }
    }
}
