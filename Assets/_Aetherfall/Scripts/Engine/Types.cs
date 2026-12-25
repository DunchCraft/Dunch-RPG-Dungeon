// Core engine types. Everything in this assembly is headless: no Unity, no I/O.
// Units: 1 tile = 5 ft; the view maps a tile to 2 metres. x runs east, y runs south.
// Field names match the TypeScript reference, so the two can be compared record for record.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public enum CellKind : byte { Floor, Void, Chasm, Water, Difficult }

    public sealed class DoorInfo
    {
        /// <summary>open, closed, locked or broken</summary>
        public string state;
        public int? lockDC;
        public int? hp;
        public DoorInfo Copy() => (DoorInfo)MemberwiseClone();
    }
    public sealed class Breakable { public int hp; }
    public sealed class SecretInfo
    {
        public int dc;
        public bool found;
        public List<string> rolledBy;
    }

    /// <summary>An edge belongs to the cell on its N or W side: (x,y,'E') parts (x,y) from (x+1,y); 'S' parts (x,y) from (x,y+1).</summary>
    public sealed class Edge
    {
        /// <summary>wall, door, pillar_gap or window</summary>
        public string kind;
        public DoorInfo door;
        public Breakable breakable;
        public SecretInfo secret;
        public Edge Copy() => new Edge
        {
            kind = kind,
            door = door?.Copy(),
            breakable = breakable == null ? null : new Breakable { hp = breakable.hp },
            secret = secret == null ? null : new SecretInfo { dc = secret.dc, found = secret.found, rolledBy = secret.rolledBy == null ? null : new List<string>(secret.rolledBy) },
        };
    }

    public sealed class Dice
    {
        public int count, sides, bonus;
        public Dice() { }
        public Dice(int count, int sides, int bonus = 0) { this.count = count; this.sides = sides; this.bonus = bonus; }
        public Dice Copy() => new Dice(count, sides, bonus);
    }

    public sealed class OnHit { public string condition; public int turns; }
    public sealed class Rider { public Dice dice; public string type; }

    public sealed class Weapon
    {
        public string label;
        public int bonus;
        public Dice damage;
        public string type;
        public double? reach, range, longRange;
        public bool light;
        public OnHit onHit;
        public Rider rider;
        public string element;
        /// <summary>Dice, riders and on-hit records are never changed in place, so a shallow copy is enough.</summary>
        public Weapon Copy() => (Weapon)MemberwiseClone();
    }

    public sealed class Vision
    {
        public double coneDeg, brightRange, dimRange;
        /// <summary>senses vibration, not light: sees anything within dimRange, nothing beyond</summary>
        public bool tremor;
        public Vision() { }
        public Vision(double coneDeg, double brightRange, double dimRange, bool tremor = false) { this.coneDeg = coneDeg; this.brightRange = brightRange; this.dimRange = dimRange; this.tremor = tremor; }
    }

    public sealed class TrapSpec
    {
        /// <summary>spikes, darts or tripwire</summary>
        public string kind;
        public int detectDC, saveDC;
        public Dice damage;
        public bool armed, revealed;
        public List<string> rolledBy = new List<string>();
        public string status;
        public int noise;
        public TrapSpec Copy() { var t = (TrapSpec)MemberwiseClone(); t.rolledBy = new List<string>(rolledBy); return t; }
    }

    /// <summary>Per-turn action economy. The reaction lives across turns and refreshes at the start of the owner's turn.</summary>
    public sealed class Resources
    {
        public int action, bonus, reaction, freeInteract, freeSpeech;
        public bool disengaged, dodging, dashed, sneakUsed, guileGained;
        public int extraStrikes;
        public bool auraHit;
        public static Resources Fresh() => new Resources { action = 1, bonus = 1, reaction = 1, freeInteract = 1, freeSpeech = 1 };
        public Resources Copy() => (Resources)MemberwiseClone();
    }

    public sealed class InitEntry
    {
        public string id;
        public int total, dex;
        public InitEntry Copy() => (InitEntry)MemberwiseClone();
    }

    public sealed class Mod
    {
        public string label;
        public int value;
        public Mod() { }
        public Mod(string label, int value) { this.label = label; this.value = value; }
    }

    /// <summary>The "Why?" record: every die roll that decides something carries its full arithmetic.</summary>
    public sealed class CheckResult
    {
        public string actor;
        /// <summary>skill, save, attack, initiative or passive</summary>
        public string kind;
        public string skillOrSave;
        public int die;
        public int[] dice;
        public List<Mod> modifiers = new List<Mod>();
        public int total;
        public int? dc;
        public string targetId;
        /// <summary>adv, dis or normal</summary>
        public string advantage;
        /// <summary>crit_success, success, partial_cost, failure, crit_failure or info</summary>
        public string outcome;
        public string ruleTag;
        public bool Passed => outcome == "success" || outcome == "crit_success";
    }

    public sealed class Persona
    {
        /// <summary>has already called "Halt!" once: the next trespass is a fight</summary>
        public bool challenged;
        public string role;
        public string disposition;
        public int patience, maxPatience;
        public string motive;
        public string bestApproach;
        public string secret;
        public string revealsTrap, revealsEdge;
        public bool motiveKnown;
        public SMap<int> approachUses;
        public bool giftAdvantage;
        /// <summary>stood_down, yielded or fled</summary>
        public string resolved;
        public Persona Copy() { var p = (Persona)MemberwiseClone(); p.approachUses = approachUses?.Copy(); return p; }
    }

    public sealed class ParleyState
    {
        public string npcId;
        public int startedAt;
        public SMap<int> voices = new SMap<int>();
        public string initiator;
        /// <summary>sorted hero ids within parley range, with line of sight and standing</summary>
        public List<string> participants = new List<string>();
        public string disposition;
        public int patience, maxPatience;
        public bool motiveKnown;
        public SMap<int> approachUses = new SMap<int>();
        public bool giftAdvantage;
        public string lastSpeaker, lastApproach, lastOutcome;
        public ParleyState Copy()
        {
            var p = (ParleyState)MemberwiseClone();
            p.voices = voices.Copy(); p.participants = new List<string>(participants); p.approachUses = approachUses.Copy();
            return p;
        }
    }

    public sealed class Pool
    {
        public int cur, max;
        public int? die;
        /// <summary>turn, encounter, short_rest or long_rest</summary>
        public string refresh;
        public Pool() { }
        public Pool(int cur, int max, string refresh, int? die = null) { this.cur = cur; this.max = max; this.refresh = refresh; this.die = die; }
        public Pool Copy() => (Pool)MemberwiseClone();
    }

    public sealed class ClassKit
    {
        /// <summary>fighter, rogue, cleric, wizard or monster</summary>
        public string classId;
        public int level;
        public SMap<Pool> pools = new SMap<Pool>();
        /// <summary>ability id -> the owner's turns left before it can be used again; only a fight counts them</summary>
        public SMap<int> cooldowns = new SMap<int>();
        /// <summary>the round cooldowns last counted down, so delaying a turn does not count it twice</summary>
        public int? tickedRound;
        public List<string> abilities = new List<string>();
        public SMap<bool> reactionsArmed = new SMap<bool>();
        public int hitDie;
        public bool hdSpent;
        public ClassKit Copy()
        {
            var k = (ClassKit)MemberwiseClone();
            k.pools = pools.Copy(p => p.Copy()); k.abilities = new List<string>(abilities); k.reactionsArmed = reactionsArmed.Copy();
            k.cooldowns = cooldowns?.Copy() ?? new SMap<int>();
            return k;
        }
    }

    public sealed class ConditionState
    {
        public string id;
        public int? turnsLeft;
        public string sourceId;
        public ConditionState Copy() => (ConditionState)MemberwiseClone();
    }

    public sealed class Surface
    {
        /// <summary>oil, fire, water, electrified, ice or caltrops</summary>
        public string kind;
        public int turnsLeft;
        public string sourceId;
        public Surface() { }
        public Surface(string kind, int turnsLeft, string sourceId = null) { this.kind = kind; this.turnsLeft = turnsLeft; this.sourceId = sourceId; }
        public Surface Copy() => (Surface)MemberwiseClone();
    }

    public sealed class Size
    {
        public int w = 1, h = 1;
        public Size() { }
        public Size(int w, int h) { this.w = w; this.h = h; }
    }

    public sealed class Patrol
    {
        public List<Tile> waypoints = new List<Tile>();
        public int index;
        public Patrol Copy() => new Patrol { waypoints = new List<Tile>(waypoints), index = index };
    }

    public sealed class LightSpec
    {
        public double bright, dim;
        public LightSpec() { }
        public LightSpec(double bright, double dim) { this.bright = bright; this.dim = dim; }
    }

    public sealed class DeathSaves { public int pass, fail; }
    public sealed class Gear { public string left, right; public Gear Copy() => (Gear)MemberwiseClone(); }
    public sealed class Summon { public string owner; public int turnsLeft; public Summon Copy() => (Summon)MemberwiseClone(); }

    public sealed class Abilities
    {
        public int STR = 10, DEX = 10, CON = 10, INT = 10, WIS = 10, CHA = 10;
        public Abilities() { }
        public Abilities(int str, int dex, int con, int intl, int wis, int cha) { STR = str; DEX = dex; CON = con; INT = intl; WIS = wis; CHA = cha; }
        public int this[string ab]
        {
            get
            {
                switch (ab)
                {
                    case "STR": return STR;
                    case "DEX": return DEX;
                    case "CON": return CON;
                    case "INT": return INT;
                    case "WIS": return WIS;
                    case "CHA": return CHA;
                    default: throw new ArgumentException("unknown ability " + ab);
                }
            }
            set
            {
                switch (ab)
                {
                    case "STR": STR = value; break;
                    case "DEX": DEX = value; break;
                    case "CON": CON = value; break;
                    case "INT": INT = value; break;
                    case "WIS": WIS = value; break;
                    case "CHA": CHA = value; break;
                    default: throw new ArgumentException("unknown ability " + ab);
                }
            }
        }
        public Abilities Copy() => (Abilities)MemberwiseClone();
    }

    /// <summary>Anything on the board: hero, monster, person, prop or summoned helper.</summary>
    public sealed class Entity
    {
        public List<string> talents;
        /// <summary>lasting wounds: healing cannot raise hp above maxHp - trauma (heroes only; see Trauma)</summary>
        public int? trauma;
        /// <summary>slot -> item id</summary>
        public SMap<string> equipped;
        public Persona persona;
        public string id;
        /// <summary>pc, monster, npc, prop or summon</summary>
        public string kind;
        /// <summary>asset id from the manifest; informational for the engine</summary>
        public string asset;
        /// <summary>a hero's chosen sex, build and hair, or null for the class's own; the rules never read it</summary>
        public string look;
        public string name;
        /// <summary>party, hostile or neutral</summary>
        public string faction;
        public Tile pos;
        public Size size = new Size();
        /// <summary>0 = north, clockwise in 45 degree steps</summary>
        public int facing;
        /// <summary>mid-walk: watchers who only got a glimpse, and the paces walked since</summary>
        public SMap<double> glimpsedBy;
        public string calmedBy;
        /// <summary>exact heading in eighths of a turn, when it is not one of the 8 facings</summary>
        public double? yaw;
        public List<string> tags = new List<string>();
        public bool blocks;
        public bool opaque;
        public int? move, hp, maxHp;
        public string state;
        public string tetheredTo;
        public Abilities stats;
        public int? profBonus;
        /// <summary>skill -> prof or expert</summary>
        public SMap<string> skills;
        public List<string> saves;
        public int? ac;
        public Weapon attack;
        public double? darkvision;
        public Vision vision;
        public bool hidden;
        public int? stealthRoll;
        public bool surprised;
        public List<ConditionState> conditions;
        /// <summary>UNAWARE, SUSPICIOUS or ALERT</summary>
        public string awareness;
        public Tile? investigateTile;
        public int? searchBeats;
        public Patrol patrol;
        public LightSpec light;
        public bool lightOff;
        public TrapSpec trap;
        public List<string> resist, vulnerable, immune;
        public int? tempHp;
        public DeathSaves deathSaves;
        public bool dead;
        /// <summary>minion, elite or boss</summary>
        public string rank;
        public List<string> links;
        public ClassKit classKit;
        public bool undead;
        public string archetype;
        public Gear gear;
        public int? tint;
        public string concentratingOn;
        public Summon summon;
        public bool flying, mindless, disguised;
        public double? scale;
        public List<string> wardLinks;

        /// <summary>A shallow copy standing somewhere else, for asking "what if" without moving anyone.</summary>
        public Entity At(Tile p)
        {
            var e = (Entity)MemberwiseClone();
            e.pos = p;
            return e;
        }

        /// <summary>A deep copy of everything the rules change. Records that are only ever replaced are shared.</summary>
        public Entity Copy()
        {
            var e = (Entity)MemberwiseClone();
            if (talents != null) e.talents = new List<string>(talents);
            if (equipped != null) e.equipped = equipped.Copy();
            if (persona != null) e.persona = persona.Copy();
            if (glimpsedBy != null) e.glimpsedBy = glimpsedBy.Copy();
            if (tags != null) e.tags = new List<string>(tags);
            if (stats != null) e.stats = stats.Copy();
            if (skills != null) e.skills = skills.Copy();
            if (saves != null) e.saves = new List<string>(saves);
            if (attack != null) e.attack = attack.Copy();
            if (conditions != null)
            {
                e.conditions = new List<ConditionState>(conditions.Count);
                foreach (var c in conditions) e.conditions.Add(c.Copy());
            }
            if (patrol != null) e.patrol = patrol.Copy();
            if (trap != null) e.trap = trap.Copy();
            if (resist != null) e.resist = new List<string>(resist);
            if (vulnerable != null) e.vulnerable = new List<string>(vulnerable);
            if (immune != null) e.immune = new List<string>(immune);
            if (deathSaves != null) e.deathSaves = new DeathSaves { pass = deathSaves.pass, fail = deathSaves.fail };
            if (links != null) e.links = new List<string>(links);
            if (classKit != null) e.classKit = classKit.Copy();
            if (gear != null) e.gear = gear.Copy();
            if (summon != null) e.summon = summon.Copy();
            if (wardLinks != null) e.wardLinks = new List<string>(wardLinks);
            return e;
        }
    }

    public sealed class RoomBox
    {
        public string id;
        public int x, y, w, h;
    }

    public sealed partial class GridState
    {
        public int w, h;
        /// <summary>row-major cells; never changed after a room is built, so copies share the array</summary>
        public CellKind[] cells;
        /// <summary>optional row-major ground heights in centimetres; null on flat boards, shared across copies</summary>
        public int[] heights;
        public SMap<Edge> edges = new SMap<Edge>();
        public string roomId;
        public string name;
        /// <summary>room boxes on stitched and seeded floors, so rules can tell which chamber a tile is in</summary>
        public List<RoomBox> rooms;
        public GridState Copy() => new GridState { w = w, h = h, cells = cells, heights = heights, edges = edges.Copy(e => e.Copy()), roomId = roomId, name = name, rooms = rooms, cache = cache };
    }

    public sealed class Build
    {
        public SMap<string> equipped = new SMap<string>();
        public List<string> talents = new List<string>();
        /// <summary>the class that wore it; null in saves from before parties could be rebuilt</summary>
        public string classId;
        public Build Copy() => new Build { equipped = equipped.Copy(), talents = new List<string>(talents), classId = classId };
    }

    public sealed class TurnState
    {
        public string active;
        public SMap<double> moveLeft = new SMap<double>();
        public SMap<int> diagParity = new SMap<int>();
        public SMap<Resources> res = new SMap<Resources>();
        public TurnState Copy() => new TurnState { active = active, moveLeft = moveLeft.Copy(), diagParity = diagParity.Copy(), res = res.Copy(r => r.Copy()) };
    }

    public sealed class EngineState
    {
        public SMap<Build> reserveBuilds;
        public SMap<int> stash = new SMap<int>();
        public SMap<bool> looted = new SMap<bool>();
        public ParleyState parley;
        public SMap<int> stuntUses;
        /// <summary>chambers (and single objects, 'room:object') already searched</summary>
        public SMap<bool> searchedRooms;
        /// <summary>short rests taken since the last long rest (capped at Abils.MaxShortRests)</summary>
        public int shortRestsUsed;
        public int version = 1;
        public long seed;
        public RngState rng;
        /// <summary>last applied event</summary>
        public int seq;
        public GridState grid;
        public SMap<Entity> entities = new SMap<Entity>();
        public TurnState turn = new TurnState();
        /// <summary>free_roam or tactical</summary>
        public string mode = "free_roam";
        public int round;
        public List<InitEntry> initiative = new List<InitEntry>();
        /// <summary>light where no source reaches: bright, dim or dark</summary>
        public string ambient = "dark";
        /// <summary>ground surfaces per cell ("x,y")</summary>
        public SMap<Surface> surfaces = new SMap<Surface>();
        /// <summary>smoke clouds: turns left per cell</summary>
        public SMap<int> clouds = new SMap<int>();
        /// <summary>the party's shared pouch</summary>
        public SMap<int> inventory = new SMap<int>();

        /// <summary>The entity with this id, or null.</summary>
        public Entity E(string id) => entities.Get(id);

        /// <summary>A shallow view with one entity replaced; everything else is shared with this state.</summary>
        public EngineState With(Entity replaced)
        {
            var s = (EngineState)MemberwiseClone();
            s.entities = entities.Copy();
            s.entities[replaced.id] = replaced;
            return s;
        }

        /// <summary>A deep copy that shares the grid's cell array.</summary>
        public EngineState Copy() => new EngineState
        {
            reserveBuilds = reserveBuilds?.Copy(b => b.Copy()),
            stash = stash.Copy(),
            looted = looted.Copy(),
            parley = parley?.Copy(),
            stuntUses = stuntUses?.Copy(),
            searchedRooms = searchedRooms?.Copy(),
            shortRestsUsed = shortRestsUsed,
            version = version,
            seed = seed,
            rng = rng.Copy(),
            seq = seq,
            grid = grid.Copy(),
            entities = entities.Copy(e => e.Copy()),
            turn = turn.Copy(),
            mode = mode,
            round = round,
            initiative = initiative.ConvertAll(i => i.Copy()),
            ambient = ambient,
            surfaces = surfaces.Copy(s => s.Copy()),
            clouds = clouds.Copy(),
            inventory = inventory.Copy(),
        };
    }

    /// <summary>What the party says when it asks for something beyond the basic verbs.</summary>
    public class StuntSpec
    {
        /// <summary>sensory_check on one object instead of the whole room (its noun)</summary>
        public string focus;
        /// <summary>the arbiter found nothing to act on: refuse with this line, no dice</summary>
        public string refuse;
        public string actor, prompt, stuntKey, target, allyId;
        public Tile? destTile;
        public string consumesPropId;
    }

    public static class Stunts
    {
        public static readonly string[] Keys = { "drop_prop", "flip_table", "blind_trick", "trip_rug", "vault_leap", "distract", "ally_toss", "sensory_check", "social", "strike", "flavor" };
        public static readonly string[] ParleyApproaches = { "persuade", "deceive", "intimidate", "read_intent", "offer_item", "provoke_fight", "leave" };
        public static readonly string[] EquipSlots = { "helm", "cloak", "armor", "gloves", "boots", "amulet", "ring", "belt", "main_hand", "off_hand" };
    }
}
