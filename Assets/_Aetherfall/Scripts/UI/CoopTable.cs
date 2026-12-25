// The co-op table: this player's seat at it. It owns the connection, the client session (and the host session when this
// seat is the host), keeps the board in step with the room, and shows the others' plans, pings and consent requests.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Aetherfall.AI;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.Net;
using Aetherfall.View;
using UnityEngine;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.UI
{
    public sealed class CoopTable : MonoBehaviour, ICoopTable, ITableSeat
    {
        /// <summary>how long to wait for a table that answers nothing, one that is still sending the room, and a lost one</summary>
        public const float JoinSeconds = 10, SlowJoinSeconds = 40, ReconnectSeconds = 120;

        TabletopBoard board;
        HudController hud;
        ITableTransport db;
        ClientSession session;
        EphemeralSync ephemeral;
        IDisposable watch;
        SortedDictionary<string, Ephemeral> others = new SortedDictionary<string, Ephemeral>(StringComparer.Ordinal);
        readonly SortedDictionary<string, string> seenPings = new SortedDictionary<string, string>(StringComparer.Ordinal);
        readonly List<DmEntry> chronicle = new List<DmEntry>();
        string consentAsked;
        bool connecting, guest, reconnecting;
        float faultedAt = -1;

        public string Status { get; private set; } = "";
        public bool Seated => session?.Mirror != null;
        public string Unavailable => connecting ? "Connecting…" : null;
        /// <summary>The table's details; a guest has none until the host's arrive.</summary>
        public RoomMeta Meta => session?.Meta ?? session?.Host?.Meta;
        public string Uid => db?.Uid;
        public bool IsHost => session != null && session.IsHost;
        public ClientSession Session => session;
        public ITableTransport Transport => db;
        public bool Reconnecting => reconnecting;
        public int Unacked => session?.Unacked ?? 0;
        public IReadOnlyList<PlayerPresence> Players =>
            session == null ? new List<PlayerPresence>() : session.Presence.Where(p => p.online).OrderBy(p => p.joinedAt).ThenBy(p => p.uid, StringComparer.Ordinal).ToList();

        public void Setup(TabletopBoard target, HudController controller)
        {
            board = target;
            hud = controller;
            board.Loaded += OnLoaded;
        }

        // ---------------------------------------------------------------- joining and leaving

        public async void Create(string name, bool online)
        {
            if (connecting || session != null) return;
            connecting = true;
            Changed("Opening a table…");
            try
            {
                string code = null;
                ITableTransport transport = null;
                if (online)
                {
                    var relay = await UgsRelaySessionTransport.Host();
                    transport = relay;
                    code = relay.Code;
                }
                else
                {
                    var random = new System.Random();
                    for (var i = 0; i < 8 && transport == null; i++)
                    {
                        code = Protocol.MakeRoomCode(random.NextDouble);
                        transport = LocalLoopbackTransport.Host(code);
                    }
                    if (transport == null) throw new InvalidOperationException("no free port");
                }
                await HostOn(transport, name, code);
            }
            catch (Exception e) { Failed(online ? "Could not open an online table. Has online play been set up?" : "Could not open a table", e); }
            finally { connecting = false; Changed(); }
        }

        public async void Join(string name, string code, bool online)
        {
            if (connecting || session != null) return;
            connecting = true;
            Changed("Looking for the table…");
            try
            {
                ITableTransport transport = online ? await UgsRelaySessionTransport.Join(code) : (ITableTransport)LocalLoopbackTransport.Join(code);
                if (transport == null) { Failed("No table answers to that code", null); return; }
                await JoinOn(transport, name);
            }
            catch (Exception e) { Failed(online ? "Could not join that online table" : "Could not join that table", e); }
            finally { connecting = false; Changed(); }
        }

        /// <summary>Open a table on a connection, with the board as it stands.</summary>
        public async Task HostOn(ITableTransport transport, string name, string code)
        {
            Seat(transport, name);
            var state = board.State.Copy();
            var heroes = Heroes(state);
            var scenario = Scenarios.For(state);
            var meta = new RoomMeta
            {
                code = code, hostUid = db.Uid, status = "playing", createdAt = db.Now,
                scenario = new TableScenario { roomKey = scenario.key, seed = state.seed, level = Campaign.PartyLevel(state) },
                seats = Protocol.DefaultSeats(heroes, new[] { db.Uid }, db.Uid),
            };
            await session.HostNew(new Store(state), meta);
            // the table starts out knowing the country as the host's own campaign left it (read only: nothing is written back)
            if (hud.solo != null)
                foreach (var kept in hud.solo.KeptZones)
                    if (kept.Key != Zones.ZoneOf(state.grid.roomId)) await db.Set("world/" + kept.Key, Codec.Write(kept.Value));
            Changed("Table open. Share the code " + code);
        }

        public async Task JoinOn(ITableTransport transport, string name)
        {
            Seat(transport, name);
            guest = true;
            if (transport is ReplicaTransport replica)
            {
                var asked = Time.realtimeSinceStartup;
                while (!replica.Ready)
                {
                    var waited = Time.realtimeSinceStartup - asked;
                    if (replica.Alone || replica.Fault != null || waited > (replica.Heard ? SlowJoinSeconds : JoinSeconds))
                        throw new InvalidOperationException("nobody is at that table");
                    await Task.Yield();
                    replica.Tick();
                }
            }
            await session.Join();
            Changed("Seated. Claim a hero to play.");
        }

        void Seat(ITableTransport transport, string name)
        {
            db = transport;
            guest = false;
            hud.solo?.Flush();      // the player's own campaign is written before the table takes the board
            Application.runInBackground = true;      // a host in another window must keep answering
            chronicle.Clear();
            seenPings.Clear();
            var hooks = new ClientHooks
            {
                onEvents = events => board.Receive(events),
                onResync = OnResync,
                onNotice = n => { board.Say(n.reason); board.Strides.Stop(); },
                onMeta = _ => Changed(),
                onPresence = OnPresence,
                onChronicle = e => { chronicle.Add(e); hud.Codex.Write(e); },
                onConsent = OnConsent,
                onBecameHost = _ => { if (guest) board.Say("You are now the host"); Changed(); },
                onError = e => Debug.LogWarning("Table: " + e.GetType().Name + " " + e.Message),
            };
            var options = new ClientOptions { host = new HostOptions { onError = e => Debug.LogWarning("Table host: " + e.GetType().Name + " " + e.Message) } };
            session = new ClientSession(db, name, Protocol.PlayerColors[0], hooks, options);
            ephemeral = new EphemeralSync(db);
            watch = ephemeral.Watch(all => { others = all; ShowOthers(); });
            board.Pinged = SendPing;
        }

        void Failed(string message, Exception e)
        {
            if (e != null) Debug.LogWarning("Table: " + message + " (" + e.GetType().Name + " " + e.Message + ")");
            Leave();
            Status = message;
            board.Say(message);
        }

        public void Leave()
        {
            if (session == null && db == null) return;
            var was = Seated;
            board.Seat = null;
            board.Pinged = null;
            watch?.Dispose();
            ephemeral?.Dispose();
            if (session != null) session.Leave();
            else db?.Close();
            session = null; db = null; ephemeral = null; watch = null;
            moving = false; reconnecting = false; faultedAt = -1;
            others.Clear();
            chronicle.Clear();
            board.Overlays?.ShowGhosts(null);
            Status = "";
            // back to the player's own campaign; without a save, the game goes on alone from where the table stood
            if (was && hud.solo != null) hud.solo.Launch();
            else if (was && board.Store != null) Put(Scenarios.For(board.State.Copy()), true);
            Changed();
        }

        void OnDestroy()
        {
            if (board != null) board.Loaded -= OnLoaded;
            watch?.Dispose();
            session?.Leave();
            db?.Close();
            session = null; db = null;
        }

        // ---------------------------------------------------------------- the room to the board

        void Put(Scenario s, bool keepView) => board.Load(s.state, s.dressing, s.title, s.focus, keepView);

        void OnResync(EngineState state, string why)
        {
            board.Seat = this;
            Put(Scenarios.For(state), why != "join" && why != "new encounter");
        }

        void OnLoaded()
        {
            moving = false;
            if (!Seated) return;
            foreach (var e in chronicle) hud.Codex.Write(e);
            ShowOthers();
        }

        void Changed(string status = null)
        {
            if (status != null) Status = status;
            if (hud == null) return;
            hud.Invalidate();
            if (hud.Modals.Top == "lobby") hud.Modals.Lobby();
        }

        // ---------------------------------------------------------------- the seat

        PermissionContext Context() => new PermissionContext
        {
            state = board.State, meta = session.Meta,
            offlineFor = IsHost ? session.Host.OfflineFor : (Func<string, long>)(_ => 0),
        };

        public string Refusal(Intent intent)
        {
            if (session?.Meta == null) return "the table is not ready";
            var p = Protocol.Check(Context(), Uid, intent);
            return p.ok ? null : p.reason;
        }

        public bool CanDrive(string id)
        {
            if (session?.Meta == null) return false;
            var ctx = Context();
            return Protocol.IsSeated(session.Meta, Uid) && Protocol.MayDrive(ctx, Uid, Protocol.OwnerOf(ctx, id));
        }

        public void Submit(Intent intent)
        {
            ephemeral?.Clear();
            session?.Submit(intent);
        }

        // ---------------------------------------------------------------- heroes and seats

        static List<string> Heroes(EngineState s) => s.entities.Values.Where(e => e.faction == "party" && (e.kind == "pc" || e.kind == "npc")).Select(e => e.id).ToList();

        public IReadOnlyList<string> Heroes() => board.State == null ? new List<string>() : Heroes(board.State);

        public string OwnerName(string hero)
        {
            var seat = Meta?.seats.Get(hero) ?? Protocol.Host;
            if (seat == Protocol.Shared) return "Shared";
            var uid = seat == Protocol.Host ? Meta?.hostUid : seat;
            if (uid == Uid) return "You";
            return Players.FirstOrDefault(p => p.uid == uid)?.name ?? (uid == Meta?.hostUid ? "Host" : "Away");
        }

        /// <summary>Take a hero the host or the table holds.</summary>
        public void Claim(string hero) => Ask(hero, false);

        public void Release(string hero) => Ask(hero, true);

        /// <summary>Seats are written by the host alone: a guest asks.</summary>
        async void Ask(string hero, bool release)
        {
            if (db == null) return;
            try { await db.Push("claims", TableTransport.Token(new SeatClaim { uid = Uid, hero = hero, release = release })); }
            catch (TaskCanceledException) { /* the connection closed */ }
            catch (Exception e) { Debug.LogWarning("Table: " + e.GetType().Name); }
        }

        public void Assign(string hero, string seat)
        {
            if (IsHost) _ = session.Host.Change(m => m.seats[hero] = seat);
        }

        public void SetConsent(string choice)
        {
            if (IsHost) _ = session.Host.Change(m => m.prefs.allyConsentDefault = choice);
        }

        public void PassHost(string uid)
        {
            if (IsHost) _ = session.Host.PassHost(uid);
        }

        /// <summary>A newcomer with no hero is given one the host was holding, so nobody sits idle.</summary>
        void OnPresence(IReadOnlyList<PlayerPresence> players)
        {
            if (IsHost && board.State != null)
                foreach (var p in players.Where(p => p.online && p.uid != Uid).OrderBy(p => p.joinedAt))
                {
                    var meta = session.Host.Meta;
                    if (meta.seats.Values.Contains(p.uid)) continue;
                    var mine = Heroes(board.State).Where(h => board.State.E(h).kind == "pc" && (meta.seats.Get(h) == null || meta.seats.Get(h) == Protocol.Host || meta.seats.Get(h) == Uid)).ToList();
                    if (mine.Count < 2) break;
                    var give = mine[mine.Count - 1];
                    _ = session.Host.Change(m => m.seats[give] = p.uid);
                }
            Changed();
        }

        // ---------------------------------------------------------------- a new encounter

        /// <summary>Descend into a contract floor at a co-op table, keeping party gear, talents and any camp boons earned above.</summary>
        public async void DescendContract(Scenario contract, IReadOnlyList<HeroSlot> draft)
        {
            if (!Seated || !IsHost) return;
            try
            {
                if (board.State != null)
                    Campaign.Apply(contract.state, Party.Muster(draft, Campaign.Extract(board.State)).carry);
                EngineState overworld = board.State != null && Zones.ZoneOf(board.State.grid.roomId) == Zones.Overworld ? board.State : null;
                if (overworld == null && db != null && await db.Get("world/" + Zones.Overworld) is Newtonsoft.Json.Linq.JValue v && v.Type == Newtonsoft.Json.Linq.JTokenType.String)
                    overworld = Codec.Read<EngineState>((string)v.Value);
                if (db != null) await db.Remove("world/" + Zones.Dungeon);
                Act1.Boons(contract.state, overworld);
                Travel(contract);
            }
            catch (Exception e) { Debug.LogWarning("Table: could not descend (" + e.GetType().Name + " " + e.Message + ")"); }
        }

        /// <summary>Step directly down the cellar stair at a co-op table (resuming a locked floor if one was climbed out of, else descending at party level).</summary>
        public async void DescendCellar()
        {
            if (!Seated) return;
            if (!IsHost) { board.Say("Only the host can lead the company down the stair"); return; }
            var cur = board.State;
            if (cur == null || cur.mode == "tactical") return;
            try
            {
                var (roster, carry) = Party.Muster(Party.On(cur), Campaign.Extract(cur));
                var level = Math.Max(1, Math.Min(5, Campaign.PartyLevel(cur)));
                if (db != null && await db.Get("world/" + Zones.Dungeon) is Newtonsoft.Json.Linq.JValue lockedVal && lockedVal.Type == Newtonsoft.Json.Linq.JTokenType.String)
                {
                    var locked = Codec.Read<EngineState>((string)lockedVal.Value);
                    if (locked != null && HudModel.Build(locked, null, "", null, null).summary == null)
                    {
                        Travel(Scenarios.For(Encounters.ReenterFloor(locked, roster, carry, Math.Max(level, Campaign.PartyLevel(locked)))));
                        return;
                    }
                }
                var contract = Scenarios.Contract(new FloorOptions { seed = cur.seed, level = level, tier = "standard", party = roster });
                DescendContract(contract, roster);
            }
            catch (Exception e) { Debug.LogWarning("Table: could not descend (" + e.GetType().Name + " " + e.Message + ")"); }
        }

        /// <summary>Step out of the tavern into Highcairn at a co-op table, keeping the town and party as they were.</summary>
        public async void LeaveTavern()
        {
            if (moving || reconnecting || !Seated || !IsHost || board.Store == null || board.Busy) return;
            moving = true;
            var state = board.State.Copy();
            try
            {
                var world = new WorldCampaignState();
                if (await db.Get("world") is Newtonsoft.Json.Linq.JObject kept)
                    foreach (var zone in kept.Properties()) world.zones[zone.Name] = Codec.Read<EngineState>((string)zone.Value);
                if (!IsHost) return;
                var next = world.Arrive(Zones.LargeTown, state);
                Travel(Scenarios.For(next));
            }
            catch (TaskCanceledException) { }
            catch (Exception e) { Debug.LogWarning("Table: could not set out (" + e.GetType().Name + " " + e.Message + ")"); }
            finally { moving = false; }
        }

        /// <summary>The host put another board on the table: everyone moves to it.</summary>
        public async void Travel(Scenario scenario, TableScenario chosen = null, SMap<string> seats = null)
        {
            if (!Seated) return;
            if (!IsHost) { board.Say("Only the host can change the encounter (co-op table)"); return; }
            try
            {
                await session.Host.Reset(new Store(scenario.state), m =>
                {
                    m.scenario = chosen ?? new TableScenario { roomKey = scenario.key, seed = scenario.state.seed, level = Campaign.PartyLevel(scenario.state) };
                    var heroes = Heroes(scenario.state);
                    foreach (var gone in m.seats.Keys.Where(k => !heroes.Contains(k)).ToList()) m.seats.Remove(gone);
                    foreach (var h in heroes)
                        m.seats[h] = seats?.Get(h) ?? m.seats.Get(h) ?? Protocol.Host;
                });
            }
            catch (Exception e) { Debug.LogWarning("Table: " + e.GetType().Name + " " + e.Message); }
        }

        // ---------------------------------------------------------------- consent, plans and pings

        void OnConsent(ConsentPrompt prompt)
        {
            if (prompt.id == consentAsked) return;
            var seconds = (prompt.expiresAt - db.Now) / 1000f;
            if (seconds <= 0) return;
            consentAsked = prompt.id;
            var from = board.State.E(prompt.fromHero)?.name ?? "An ally";
            var ally = board.State.E(prompt.allyId)?.name ?? "your hero";
            var table = db;
            hud.Modals.Consent(from, ally, prompt.summary, seconds, () => _ = AllyConsent.Respond(table, prompt, true), () => _ = AllyConsent.Respond(table, prompt, false));
        }

        Color ColourOf(string uid)
        {
            var at = Players.ToList().FindIndex(p => p.uid == uid);
            return ColorUtility.TryParseHtmlString(Protocol.PlayerColors[Math.Max(0, at) % Protocol.PlayerColors.Length], out var c) ? c : Color.white;
        }

        string NameOf(string uid) => Players.FirstOrDefault(p => p.uid == uid)?.name ?? "Player";

        void SendPing(string kind, Tile at)
        {
            ephemeral?.Ping(kind, at);
            board.ShowPing(kind, at, ColourOf(Uid), null);
        }

        void ShowOthers()
        {
            if (board.Overlays == null || db == null) return;
            var ghosts = new List<Ghost>();
            foreach (var kv in others)
            {
                var e = kv.Value;
                if (e.plan != null || e.hoverArea?.tiles != null)
                    ghosts.Add(new Ghost { path = e.plan, tiles = e.hoverArea?.tiles, colour = ColourOf(kv.Key), name = NameOf(kv.Key) });
                var p = e.ping;
                if (p == null || seenPings.TryGetValue(kv.Key, out var last) && last == p.id) continue;
                seenPings[kv.Key] = p.id;
                if (db.Now - p.ts < EphemeralSync.PingMs) board.ShowPing(p.kind, p.tile, ColourOf(kv.Key), NameOf(kv.Key));
            }
            board.Overlays.ShowGhosts(ghosts);
        }

        /// <summary>What this player is about to do, for the others to see.</summary>
        void SharePlan()
        {
            var hero = board.Selected;
            var e = hero == null ? null : board.State.E(hero);
            if (e == null || !CanDrive(hero)) { ephemeral.Clear(); return; }
            List<Tile> plan = null;
            HoverArea area = null;
            if (board.Strides.Walking && board.Strides.Hero == hero)
            {
                plan = new List<Tile> { e.pos };
                plan.AddRange(board.Strides.Goals);
            }
            else if (board.Pending != null && board.HoverCell != null)
            {
                var def = board.Pending.kind == "ability" ? AbilityDefs.Get(board.Pending.ability) : null;
                var at = board.HoverCell.Value;
                if (def?.shape != null && def.shape != "self_radius")
                    area = new HoverArea { ability = def.id, tile = at, tiles = AbilityDefs.AreaTiles(def, at).ToList() };
            }
            else if (board.HoverAim != null && board.HoveredFoe == null) plan = new List<Tile> { e.pos, board.HoverAim.Value };
            ephemeral.SetPlan(hero, plan, area);
        }

        bool moving;

        /// <summary>
        /// A hero took a road out: the host carries the whole table to where it leads. What was left behind is kept in the
        /// room itself, so whoever hosts after a failover finds the country as it was.
        /// </summary>
        int lastExitCheckSeq = -1;

        async void FollowRoads()
        {
            if (moving || reconnecting || !Seated || !IsHost || board.Store == null || board.Busy) return;
            if (board.State.seq == lastExitCheckSeq) return;
            lastExitCheckSeq = board.State.seq;
            if (board.State.mode != "free_roam" || !(Exits.Destination(board.State) is string to)) return;
            moving = true;
            var state = board.State.Copy();
            try
            {
                var world = new WorldCampaignState();
                if (await db.Get("world") is Newtonsoft.Json.Linq.JObject kept)
                    foreach (var zone in kept.Properties()) world.zones[zone.Name] = Codec.Read<EngineState>((string)zone.Value);
                if (!IsHost) { moving = false; return; }
                var origin = Zones.ZoneOf(state.grid.roomId);
                var next = Zones.Outdoor(to) ? world.Arrive(to, state) : null;
                if (next == null) world.Keep(state);
                if (origin == Zones.Dungeon && db != null)
                    await db.Set("world/" + Zones.Dungeon, Codec.Write(Encounters.StandDown(state)));
                else if (origin != null && world.zones.TryGetValue(origin, out var left))
                    await db.Set("world/" + origin, Codec.Write(left));
                if (next != null) { Travel(Scenarios.For(next)); return; }
                var (roster, carry) = Party.Muster(Party.On(state), Campaign.Extract(state));
                var town = Scenarios.Build(Scenarios.Tavern, state.seed, roster, Campaign.PartyLevel(state));
                Campaign.Apply(town.state, carry);
                Travel(town);
            }
            catch (TaskCanceledException) { moving = false; }
            catch (Exception e) { moving = false; Debug.LogWarning("Table: could not travel (" + e.GetType().Name + " " + e.Message + ")"); }
        }

        // ---------------------------------------------------------------- a lost connection

        /// <summary>A link that stays broken is replaced: the same player joins the same table again and catches up.</summary>
        void Mind()
        {
            if (reconnecting || !(db is ReplicaTransport replica) || !(db is IRejoinable again)) return;
            if (replica.Fault == null || !Seated) { faultedAt = -1; return; }
            if (faultedAt < 0) faultedAt = Time.realtimeSinceStartup;
            if (Time.realtimeSinceStartup - faultedAt >= again.Patience) Rejoin(again);
        }

        async void Rejoin(IRejoinable again)
        {
            reconnecting = true;
            var seat = session;
            var until = Time.realtimeSinceStartup + ReconnectSeconds;
            Changed("Connection lost. Reconnecting…");
            board.Say("Connection lost. Reconnecting…");
            watch?.Dispose();
            ephemeral?.Dispose();
            db.Close();
            // "session != seat" means the player left the table while we were trying
            while (session == seat && Time.realtimeSinceStartup < until)
            {
                ITableTransport next = null;
                try
                {
                    next = await again.Rejoin();
                    if (session != seat) { next?.Close(); return; }
                    if (next != null)
                    {
                        db = next;
                        ephemeral = new EphemeralSync(db);
                        watch = ephemeral.Watch(all => { others = all; ShowOthers(); });
                        var back = seat.Reconnect(next);
                        while (!back.IsCompleted && session == seat && Time.realtimeSinceStartup < until && !(next is ReplicaTransport r && r.Fault != null))
                            await Task.Yield();
                        if (session != seat) return;
                        if (back.IsCompleted && !back.IsFaulted && !back.IsCanceled)
                        {
                            reconnecting = false;
                            faultedAt = -1;
                            Changed("Back at the table");
                            board.Say("Back at the table");
                            return;
                        }
                        if (back.IsFaulted) Debug.LogWarning("Table: rejoin failed (" + back.Exception.GetBaseException().Message + ")");
                    }
                }
                catch (Exception e) { Debug.LogWarning("Table: rejoin failed (" + e.GetType().Name + ")"); }
                next?.Close();
                var retry = Time.realtimeSinceStartup + 2;
                while (session == seat && Time.realtimeSinceStartup < retry) await Task.Yield();
            }
            if (session == seat) Failed("Lost the table", null);
        }

        void Update()
        {
            FollowRoads();
            if (db == null) return;
            db.Tick();
            Mind();
            if (Seated && !reconnecting && ephemeral != null && board.State != null) SharePlan();
        }
    }
}
