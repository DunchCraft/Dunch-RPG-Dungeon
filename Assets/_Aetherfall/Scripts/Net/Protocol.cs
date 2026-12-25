// The co-op protocol: the records kept in a room, and who may do what. Pure data and rules shared by every transport.
//
// Room layout:
//   meta                 RoomMeta (host, status, scenario, table rules, seats, snapshot pointer, hash beat)
//   presence/<uid>       PlayerPresence (removed on disconnect)
//   snapshot             full engine state every SnapshotEvery events
//   events/<seqKey>      { j: JSON of one event, i?: intentId that produced it }
//   intents/<pushId>     IntentEnvelope from any player; only the host consumes them
//   claims/<pushId>      SeatClaim from a guest; only the host writes seats, so two claims can never leave seats disagreeing
//   world/<zone>         outdoor boards as the company left them, so whoever hosts next remembers them
//   notices/<uid>/<id>   private replies (rejections) for one player
//   ephemeral/<uid>      planning ghosts and pings
//   consent/<uid>, consentReplies/<uid>, chronicle/<seqKey>, floorLore, floorVisits, floorNotes
//
// Only the host decides events and rolls dice. Everyone else converges by applying the ordered events.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aetherfall.Data;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.Net
{
    public sealed class TableScenario
    {
        public string roomKey;
        /// <summary>1, 3 or 5</summary>
        public int level = 1;
        /// <summary>room, standard, hard, boss or showcase</summary>
        public string encounterTier = "standard";
        /// <summary>the host's roster, one to four heroes</summary>
        public List<HeroSlot> party;
        public long seed;
    }

    public sealed class TablePrefs
    {
        /// <summary>ask, allow or deny</summary>
        public string allyConsentDefault = "ask";
        /// <summary>0, 60 or 90</summary>
        public int turnTimerSec;
    }

    public sealed class HashBeat { public int seq; public string h; }

    public sealed class RoomMeta
    {
        public string code, hostUid;
        public int hostEpoch;
        /// <summary>lobby or playing</summary>
        public string status = "lobby";
        public long createdAt;
        public TableScenario scenario = new TableScenario();
        public TablePrefs prefs = new TablePrefs();
        /// <summary>hero id -> the uid that drives it, "host" (whoever hosts) or "shared" (any seated player)</summary>
        public SMap<string> seats = new SMap<string>();
        public int? snapshotSeq;
        public HashBeat hash;
        /// <summary>bumped each time the host starts or resets the encounter: everyone re-reads the snapshot</summary>
        public int epoch;
    }

    public sealed class PlayerPresence
    {
        public string uid, name, color;
        public bool online;
        public long joinedAt, lastSeen;
    }

    public sealed class IntentEnvelope
    {
        public string intentId, uid;
        public long sentAt;
        public Intent intent;
    }

    public sealed class SeatClaim { public string uid, hero; public bool release; }
    public sealed class Notice { public string intentId, reason; public long at; }
    public sealed class StoredEvent { public string j, i; }
    public sealed class SnapshotRecord { public int seq; public string stateJson, hash; }

    public sealed class Ping { public string kind; public Tile tile; public string id; public long ts; }
    public sealed class HoverArea { public string ability; public Tile tile; public List<Tile> tiles; }
    public sealed class Ephemeral
    {
        public List<Tile> plan;
        public string hero;
        public HoverArea hoverArea;
        public Ping ping;
    }

    public sealed class ConsentPrompt
    {
        public string id, fromHero, allyId, summary;
        public long expiresAt;
    }
    public sealed class ConsentReply { public string id; public bool allow; }

    public sealed class Permission
    {
        public bool ok;
        public string reason;
        public static Permission Yes() => new Permission { ok = true };
        public static Permission No(string reason) => new Permission { reason = reason };
    }

    public sealed class PermissionContext
    {
        public EngineState state;
        public RoomMeta meta;
        /// <summary>ms a uid has been offline (0 = online now; long.MaxValue = never seen)</summary>
        public Func<string, long> offlineFor;
        public long graceMs = Protocol.GraceMs;
    }

    [NoAutoStaticsCleanup]     // read-only tables
    public static class Protocol
    {
        public const int SnapshotEvery = 50, KeepBeforeSnapshot = 50, HashEvery = 10, DedupeRing = 256;
        public const long GraceMs = 25000, GapResyncMs = 5000;
        public const string Shared = "shared", Host = "host";
        public static readonly string[] PingKinds = { "look", "attack", "danger", "hold" };
        /// <summary>rim and ping colours, one per player slot</summary>
        public static readonly string[] PlayerColors = { "#e8b04a", "#4fb0ff", "#7bd88f", "#e06ac0" };
        const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // no 0/O/1/I

        public static string MakeRoomCode(Func<double> rand)
        {
            var c = "";
            for (var i = 0; i < 4; i++) c += CodeAlphabet[(int)(rand() * CodeAlphabet.Length) % CodeAlphabet.Length];
            return c;
        }

        public static bool IsRoomCode(string c) => c != null && Regex.IsMatch(c, "^[A-HJ-NP-Z2-9]{4}$");

        /// <summary>Event keys sort in seq order.</summary>
        public static string SeqKey(int seq) => seq.ToString("D9");

        /// <summary>A name a player may show: short, one line, no markup.</summary>
        public static string CleanName(string name)
        {
            var s = Regex.Replace(name ?? "", @"[^\p{L}\p{N} '\-_.]", "").Trim();
            if (s.Length > 24) s = s.Substring(0, 24).Trim();
            return s.Length > 0 ? s : "Adventurer";
        }

        /// <summary>Default seat split for 1-4 players (they can claim others in the lobby).</summary>
        public static SMap<string> DefaultSeats(IReadOnlyList<string> heroes, IReadOnlyList<string> uids, string hostUid)
        {
            var seats = new SMap<string>();
            for (var i = 0; i < heroes.Count; i++)
                seats[heroes[i]] = uids.Count == 0 || heroes[i] == "hireling" ? Host : uids.Count >= heroes.Count ? uids[i] : uids[i % uids.Count];
            if (uids.Count == 3 && heroes.Count == 4) seats[heroes[3]] = Shared;     // three players: the fourth hero is the table's
            return seats;
        }

        // ---------------------------------------------------------------- permissions

        static readonly HashSet<string> ActorIntents = new HashSet<string>(StringComparer.Ordinal)
        {
            "SPEND_TALENT", "RESET_TALENTS", "EQUIP_ITEM", "UNEQUIP_ITEM", "USE_ITEM", "LOOT_CONTAINER", "UNLOCK_DOOR", "START_PARLEY", "PARLEY_ACTION", "REQUEST_PARLEY",
            "REQUEST_STUNT", "MOVE", "COMMIT_PLAN", "ATTACK", "USE_ABILITY", "USE_BASIC_ACTION", "TOGGLE_REACTION", "SHOVE", "INTERACT_PROP", "THROW_ITEM", "STABILIZE",
            "HEAL", "SPECTRAL_HELP", "STAND_UP", "FACE", "JUMP",
        };
        static readonly HashSet<string> TurnIntents = new HashSet<string>(StringComparer.Ordinal) { "END_TURN", "DELAY_TURN" };
        static readonly HashSet<string> WorldIntents = new HashSet<string>(StringComparer.Ordinal) { "TOGGLE_DOOR", "DAMAGE_EDGE", "REVEAL_EDGE" };
        static readonly HashSet<string> TableIntents = new HashSet<string>(StringComparer.Ordinal) { "LEVEL_UP_PARTY", "GRANT_SAMPLE_LOOT", "SHORT_REST", "ADVANCE_WORLD_BEAT", "ENTER_TACTICAL" };

        static string EntityOf(Intent i) => Intent.EntityIdOf(i);

        /// <summary>Who drives an entity: a uid, "shared" or the host's uid. Hostiles, props and unseated things belong to the host.</summary>
        public static string OwnerOf(PermissionContext ctx, string entityId)
        {
            if (string.IsNullOrEmpty(entityId)) return ctx.meta.hostUid;
            var e = ctx.state.E(entityId);
            if (e?.summon != null && e.summon.owner != entityId) return OwnerOf(ctx, e.summon.owner);
            var seat = ctx.meta.seats.Get(entityId);
            return seat == null || seat == Host || e == null || e.faction != "party" ? ctx.meta.hostUid : seat;
        }

        /// <summary>A seat a guest may claim: nobody's, the host's or the table's.</summary>
        public static bool HostHeld(RoomMeta meta, string seat) => seat == null || seat == Host || seat == Shared || seat == meta.hostUid;

        public static bool IsSeated(RoomMeta meta, string uid) => uid == meta.hostUid || meta.seats.Values.Contains(uid);

        public static bool MayDrive(PermissionContext ctx, string uid, string owner)
        {
            if (owner == uid) return true;
            if (owner == Shared) return IsSeated(ctx.meta, uid);
            // the host may stand in for a player who dropped longer than the grace window, so nobody soft-locks a fight
            return uid == ctx.meta.hostUid && ctx.offlineFor(owner) >= ctx.graceMs;
        }

        /// <summary>May this player send this intent right now? Pure: never touches state or dice.</summary>
        public static Permission Check(PermissionContext ctx, string uid, Intent intent)
        {
            var state = ctx.state;
            var meta = ctx.meta;
            var isHost = uid == meta.hostUid;
            if (intent == null) return Permission.No("Invalid request");
            if (!IsSeated(meta, uid)) return Permission.No("you have no seat at this table");
            var t = intent.type;
            string Name(string id, string otherwise) => state.E(id)?.name ?? id ?? otherwise;
            // only the host may say a door was worked from afar; players work it by hand with a hero they drive
            if (!isHost && (intent is In.ToggleDoor td && (td.via == "magic" || td.via == "ranged") || intent is In.UnlockDoor ud && (ud.via == "magic" || ud.via == "ranged")))
                return Permission.No("Move to the doorway first");
            if (intent is In.ToggleDoor door && !string.IsNullOrEmpty(door.entity) && !MayDrive(ctx, uid, OwnerOf(ctx, door.entity)))
                return Permission.No($"{Name(door.entity, "that hero")} is controlled by another player");
            if (ActorIntents.Contains(t))
            {
                var id = EntityOf(intent);
                return MayDrive(ctx, uid, OwnerOf(ctx, id)) ? Permission.Yes() : Permission.No($"{Name(id, "that hero")} is controlled by another player");
            }
            var tactical = state.mode == "tactical";
            if (TurnIntents.Contains(t))
            {
                if (!tactical) return Permission.Yes();      // "wait" while exploring
                return MayDrive(ctx, uid, OwnerOf(ctx, state.turn.active)) ? Permission.Yes() : Permission.No($"it is {state.E(state.turn.active)?.name ?? "someone else"}'s turn");
            }
            if (WorldIntents.Contains(t))
            {
                if (!tactical) return Permission.Yes();
                return MayDrive(ctx, uid, OwnerOf(ctx, state.turn.active)) ? Permission.Yes() : Permission.No("only the active hero can do that during combat");
            }
            if (TableIntents.Contains(t))
            {
                if (t == "LEVEL_UP_PARTY" && !isHost) return Permission.No("Only the host can level the party");
                if (t == "GRANT_SAMPLE_LOOT" && !isHost) return Permission.No("only the host can grant loot");
                if (isHost || !tactical) return Permission.Yes();
                return MayDrive(ctx, uid, OwnerOf(ctx, state.turn.active)) ? Permission.Yes() : Permission.No("only the host or the active player can do that");
            }
            // everything else (spawning, dice, forced combat end, scripted turns) is the host's
            return isHost ? Permission.Yes() : Permission.No("only the host can do that");
        }
    }
}
