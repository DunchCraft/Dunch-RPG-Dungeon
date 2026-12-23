// Builds playable encounter states: from a room template, a stitched mini-dungeon, the tavern or a seeded floor.
// Also the encounter budget: every enemy has a threat weight and a fight's budget comes from party level and size.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Aetherfall.Engine;

namespace Aetherfall.Data
{
    public sealed class EncounterOpts
    {
        public bool noGuards;
        public bool? torchLit;
        public string leadClass;
        /// <summary>solo_duo or full_party (default)</summary>
        public string partyMode;
        /// <summary>hero level 1-5 (foes scale with it)</summary>
        public int? level;
    }

    public sealed class FloorOptions
    {
        public int level = 1;
        /// <summary>showcase, standard or hard</summary>
        public string tier = "standard";
        public string partyMode = "full_party";
        public string leadClass = "fighter";
        public long seed;
    }

    public sealed class TunedOpts
    {
        public int level = 1;
        public List<string> partyClasses = new List<string>();
        /// <summary>standard, hard or boss</summary>
        public string difficulty = "standard";
        public long seed;
        public bool? torchLit;
        public bool alert;
    }

    /// <summary>The tuned knobs of the balance pass.</summary>
    public static class Tuning
    {
        private static readonly double[] PerHeroByLevel = { 0, 2.25, 2.5, 3.0, 4.2, 5.5 };
        private static readonly double[] SmallPartyByLevel = { 0, 1.2, 1.0, 0.72, 0.72, 0.7 };
        private static readonly double[] BossMinionsByLevel = { 0, 1.5, 2.5, 3.5, 5.5, 8.5 };
        public static double PerHero(int level) => PerHeroByLevel[level];
        /// <summary>small parties (solo/duo + hireling) by level: their budget multiplier</summary>
        public static double SmallParty(int level) => SmallPartyByLevel[level];
        public static double BossMinions(int level) => BossMinionsByLevel[level];
        public const double Hard = 1.35, HirelingShare = 0.7;
        /// <summary>boss trial: soul braziers linked to Vaelen (each must be broken to drop his Soul-Ward)</summary>
        public const int Braziers = 2, BrazierHp = 16;
        /// <summary>level scaling for foes: per level above 1, +hit every 2 levels, +damage and +HP share per level</summary>
        public const double FoeHit = 0.75, FoeDmg = 1.75, FoeHp = 0.1;
        /// <summary>at most this many foes per hero (+2); budget left over toughens the ones that came</summary>
        public const double PerHeroCap = 1.0, EliteBias = 0.6;
    }

    public static class Encounters
    {
        private static readonly string[] Order = { "fighter", "rogue", "wizard", "cleric" };

        public static readonly SMap<double> Threat = new SMap<double>
        {
            { "bone_thrall", 1.0 }, { "cult_initiate", 1.1 }, { "crypt_longbowman", 1.2 }, { "gloom_wisp_lantern", 1.3 }, { "ossuary_shield_guard", 2.0 },
            { "poltergeist_blade_swarm", 2.2 }, { "cult_cinder_priest", 2.5 }, { "treasure_mimic", 2.5 }, { "cistern_ooze", 2.6 }, { "vaelen_ashcrown", 7.0 },
        };

        private static List<string> PartyClasses(string lead, string mode)
        {
            var classes = new List<string> { lead };
            if (mode == "solo_duo") classes.Add(lead == "cleric" ? "fighter" : "cleric");
            else foreach (var c in Order) if (c != lead) classes.Add(c);
            return classes;
        }

        public static List<Entity> PartyFor(IList<Tile> spawns, string lead = null, string mode = null, int level = 1)
        {
            var classes = PartyClasses(lead ?? "fighter", mode ?? "full_party");
            var party = new List<Entity>();
            for (int i = 0; i < classes.Count; i++) party.Add(Creatures.Hero(classes[i], spawns[i], level));
            return party;
        }

        public static EngineState BuildEncounter(RoomTemplate t, long seed, EncounterOpts opts = null)
        {
            var (s, _) = Assemble(t, seed, opts ?? new EncounterOpts(), false);
            PatrolGen.Assign(s);
            return s;
        }

        private static readonly Regex SoulBrazier = new Regex("^(r[0-9]+_)?soul_brazier_[01]$", RegexOptions.CultureInvariant);

        private static bool Plain(string kind) => kind == null || kind == "skeleton" || kind == "skeleton_archer";

        /// <summary>Also returns everything in authored order: thinning a garrison drops the last-written guards first.</summary>
        private static (EngineState, List<Entity>) Assemble(RoomTemplate t, long seed, EncounterOpts opts, bool authored)
        {
            var (grid, props) = Rooms.Instantiate(t);
            var pcs = PartyFor(t.spawns.party, opts.leadClass, opts.partyMode, opts.level ?? 1);
            if (opts.torchLit == false) foreach (var p in pcs) if (p.light != null) p.lightOff = true;
            var foes = new List<Entity>();
            if (!opts.noGuards)
            {
                // a two-hero party meets about 60% of the garrison (every 1st, 3rd, 5th... guard is kept)
                var spawns = new List<EnemySpawn>();
                for (int i = 0; i < t.spawns.enemies.Count; i++)
                {
                    var sp = t.spawns.enemies[i];
                    if (opts.partyMode != "solo_duo" || sp.kind == "vaelen_ashcrown" || (i % 5 != 1 && i % 5 != 3)) spawns.Add(sp);
                }
                for (int i = 0; i < spawns.Count; i++)
                {
                    var sp = spawns[i];
                    int facing = sp.facing ?? 4;
                    var at = new Tile(sp.x, sp.y);
                    var e = !Plain(sp.kind) ? Creatures.Enemy(sp.kind, sp.kind + "_" + Str.Num(i), at, facing)
                        : Creatures.Skeleton("skel_" + Str.Num(i), at, sp.kind == "skeleton_archer", facing);
                    if (e.archetype == "vaelen_ashcrown")
                    {
                        var links = new List<string>();
                        foreach (var p in props) if (SoulBrazier.IsMatch(p.id)) links.Add(p.id);
                        links.Sort(StringComparer.Ordinal);
                        e.wardLinks = links;
                    }
                    if (sp.patrol != null) e.patrol = new Patrol { waypoints = new List<Tile>(sp.patrol), index = 0 };
                    if (!authored && e.archetype == "vaelen_ashcrown") TuneVaelen(e, opts.level ?? 1);
                    else if (!authored && (opts.level ?? 1) > 1) ScaleFoe(e, opts.level.Value);
                    foes.Add(e);
                }
            }
            var all = new List<Entity>(props);
            all.AddRange(pcs);
            all.AddRange(foes);
            var s = Store.CreateState(seed, grid, all, t.ambient ?? "dark");
            Stock(s, t);
            var ordered = new List<Entity>();
            foreach (var e in all) ordered.Add(s.entities[e.id]);
            return (s, ordered);
        }

        private static void Stock(EngineState s, RoomTemplate t)
        {
            s.inventory = Props.StartingPouch();
            if (t.surfaces == null) return;
            foreach (var sf in t.surfaces) s.surfaces[Str.Key(sf.x, sf.y)] = new Surface(sf.kind, -1);
        }

        /// <summary>The two-room mini-dungeon: room 1 on top, room 2 behind a closed iron door.</summary>
        public static (EngineState state, Stitched stitched) BuildMiniDungeon(RoomTemplate a, RoomTemplate b, long seed, EncounterOpts opts = null)
        {
            var st = Stitching.Rooms(a, b);
            var state = BuildEncounter(st.template, seed, opts);
            var boxes = new List<RoomBox>();
            var parts = new[] { a, b };
            for (int i = 0; i < 2; i++)
                boxes.Add(new RoomBox { id = parts[i].id, x = (int)st.offsets[i].x, y = (int)st.offsets[i].y, w = parts[i].plan[0].Length, h = parts[i].plan.Count });
            state.grid.rooms = boxes;
            return (state, st);
        }

        public static EngineState BuildTavernState(long seed = 42, EncounterOpts opts = null)
        {
            opts = opts ?? new EncounterOpts();
            var s = BuildEncounter(RoomCatalog.T00(), seed, opts);
            if (opts.partyMode == "solo_duo")
            {
                var classes = PartyClasses(opts.leadClass ?? "fighter", "solo_duo");
                var second = s.entities[classes[1]];
                s.entities.Remove(second.id);
                s.entities["hireling"] = Hireling(opts.leadClass ?? "fighter", second.pos, opts.level ?? 1);
            }
            void Patron(string id, string name, string cls, int x, int y, Persona persona, Tile walkTo)
            {
                var e = Creatures.Hero(cls, new Tile(x, y), 1, id);
                e.name = name; e.kind = "npc"; e.faction = "neutral"; e.tags = new List<string> { "canParley" }; e.facing = 4; e.persona = persona;
                e.patrol = new Patrol { waypoints = new List<Tile> { new Tile(x, y), walkTo }, index = 0 };
                s.entities[id] = e;
            }
            Patron("bramwell", "Bramwell", "fighter", 4, 3, new Persona
            {
                role = "Innkeeper", disposition = "friendly", patience = 4, maxPatience = 4,
                motive = "Keep the cellar sealed until help arrives.", bestApproach = "persuade",
                secret = "Last night’s storm split the masonry under my ale cellar. There’s an ancient stair beneath it. Take this draught before you go.",
            }, new Tile(5.4, 2.4));   // up and down by his counter
            Patron("sera", "Chronicler Sera", "cleric", 7, 4, new Persona
            {
                role = "Chronicler", disposition = "friendly", patience = 4, maxPatience = 4,
                motive = "Protect the last record of the fallen warden.", bestApproach = "persuade",
                secret = "Vaelen Ashcrown’s Soul-Ward halves all damage. Shatter both Soul-Braziers in the deep Sanctum to break it.",
            }, new Tile(6.6, 2.4));   // between the table and the shelf
            return s;
        }

        public static EngineState BuildFloorEncounter(FloorLayout layout, FloorOptions opts)
        {
            int level = opts.level;
            var tier = opts.tier;
            var leadClass = opts.leadClass;
            var rng = Rng.Seed(opts.seed ^ 0x9e3779b9L);
            bool solo = opts.partyMode == "solo_duo", hard = tier == "hard";
            // Instantiate all authored guards before thinning. IDs, patrols and braziers stay stable across tiers.
            var (s, all) = Assemble(layout.template, opts.seed, new EncounterOpts { leadClass = leadClass, torchLit = true }, true);
            var boxes = new List<RoomBox>();
            foreach (var r in layout.rooms) boxes.Add(new RoomBox { id = r.id, x = r.x, y = r.y, w = r.w, h = r.h });
            s.grid.rooms = boxes;
            var spawns = layout.template.spawns.party;
            foreach (var e in all) if (e.kind == "pc") s.entities.Remove(e.id);
            var party = solo
                ? new List<Entity> { Creatures.Hero(leadClass, spawns[0], level), Hireling(leadClass, spawns[1], level) }
                : PartyFor(spawns, leadClass, opts.partyMode, level);
            foreach (var pc in party) s.entities[pc.id] = pc;

            var rooms = layout.rooms.FindAll(r => r.role != "entry" && r.role != "sanctum");
            foreach (var room in layout.rooms)
            {
                var guards = all.FindAll(e => e.faction == "hostile" && layout.RoomAt(e.pos) == room);
                bool sanctum = room.role == "sanctum";
                bool Keep(Entity e) => e.archetype == "vaelen_ashcrown" || e.archetype == "treasure_mimic" || e.persona != null || e.tags.Contains("canParley");
                int remove = solo ? (sanctum ? 1 : guards.Count - Math.Max(1, Quantize.RoundHalfUp(guards.Count * .6))) : 0;
                for (int i = guards.Count - 1; i >= 0; i--)
                {
                    var e = guards[i];
                    if (remove > 0 && !Keep(e)) { s.entities.Remove(e.id); remove--; continue; }
                    // The Warden's authored block is already tuned for level five.
                    if (e.archetype == "vaelen_ashcrown") { TuneVaelen(s.entities[e.id], level, hard); continue; }
                    if (level > 1 || hard) ScaleFoe(s.entities[e.id], level, hard && !sanctum ? 1.15 : 1);
                }
            }
            if (!hard && tier != "showcase") { PatrolGen.Assign(s); return s; }

            var reserved = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var e in all) foreach (var f in Entities.Footprint(e)) reserved.Add(Str.Key(f));
            foreach (var c in layout.connections)
            {
                reserved.Add(Str.Key(c.x, c.y));
                reserved.Add(Str.Key(c.x + (c.dir == "E" ? 1 : 0), c.y + (c.dir == "S" ? 1 : 0)));
            }
            var blocked = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in all) if (e.kind == "prop" && e.blocks) foreach (var f in Entities.Footprint(e)) blocked.Add(Str.Key(f));
            var reachable = new HashSet<string>(Rooms.FloodFill(s.grid, spawns[0], blocked, breakableOpen: true).Ordered, StringComparer.Ordinal);
            int serial = 0;
            void Reinforce(FloorRoom r, string archetype)
            {
                var open = new List<Tile>();
                for (int y = r.y + 1; y < r.y + r.h - 1; y++)
                    for (int x = r.x + 1; x < r.x + r.w - 1; x++)
                    {
                        var k = Str.Key(x, y);
                        if (layout.template.plan[y][x] == '.' && !reserved.Contains(k) && reachable.Contains(k) && !s.surfaces.ContainsKey(k)) open.Add(new Tile(x, y));
                    }
                if (open.Count == 0) throw new InvalidOperationException("No reinforcement space in " + r.id);
                var pos = open[Rng.Int(rng, 0, open.Count - 1)];
                reserved.Add(Str.Key(pos));
                var e = Creatures.Enemy(archetype, r.prefix + "extra_" + Str.Num(serial++), pos, 4);
                s.entities[e.id] = ScaleFoe(e, level, hard ? 1.15 : 1);
            }
            if (hard)
            {
                var roster = RosterFor(level);
                foreach (var r in rooms)
                    if (r.role == "main" || r.role == "antechamber") Reinforce(r, roster[Rng.Int(rng, 0, roster.Count - 1)]);
            }
            else
            {
                var present = new HashSet<string>(StringComparer.Ordinal);
                foreach (var e in s.entities.Values) if (e.archetype != null) present.Add(e.archetype);
                int offset = Rng.Int(rng, 0, rooms.Count - 1);
                foreach (var a in Creatures.Archetypes)
                    if (a != "vaelen_ashcrown" && !present.Contains(a)) Reinforce(rooms[offset++ % rooms.Count], a);
            }
            PatrolGen.Assign(s);
            return s;
        }

        public static Entity TuneVaelen(Entity e, int level, bool hard = false)
        {
            e.hp = e.maxHp = level == 5 ? (hard ? 96 : 85) : level == 3 ? (hard ? 68 : 60) : (hard ? 48 : 42);
            if (level < 5)
            {
                e.ac = level == 3 ? 16 : 15;
                e.attack = e.attack.Copy();
                e.attack.bonus = level == 3 ? 6 : 5;
                e.attack.damage = new Dice(1, level == 3 ? 10 : 8, level == 3 ? 4 : 3);
                e.attack.rider = new Rider { dice = new Dice(1, level == 3 ? 6 : 4), type = "necrotic" };
                if (level == 1 && e.classKit != null) e.classKit.abilities = e.classKit.abilities.FindAll(a => a != "extra_attack");
            }
            return e;
        }

        /// <summary>The threat a party of `size` heroes at `level` should face in a standard fight (hirelings count 0.7).</summary>
        public static double TargetThreat(int level, int partySize, string difficulty = "standard")
        {
            double eff = partySize + (partySize <= 2 ? Tuning.HirelingShare : 0);
            int L = Math.Max(1, Math.Min(5, level));
            return Tuning.PerHero(L) * eff * (difficulty == "hard" ? Tuning.Hard : 1) * (partySize <= 2 ? Tuning.SmallParty(L) : 1);
        }

        /// <summary>Which enemies may appear at a level (bosses only in boss fights).</summary>
        public static List<string> RosterFor(int level)
        {
            var roster = new List<string> { "bone_thrall", "cult_initiate", "crypt_longbowman", "gloom_wisp_lantern", "ossuary_shield_guard" };
            if (level >= 3) roster.AddRange(new[] { "poltergeist_blade_swarm", "cult_cinder_priest", "cistern_ooze" });
            return roster;
        }

        /// <summary>The hireling: Lyra (healer) for martial leads, the Guard Captain (blade) for casters. Two abilities each.</summary>
        public static Entity Hireling(string lead, Tile pos, int level)
        {
            bool healer = lead == "fighter" || lead == "rogue";
            var b = Creatures.Hero(healer ? "cleric" : "fighter", pos, level, "hireling");
            b.kind = "npc";
            b.name = healer ? "Lyra (hireling)" : "Guard Captain (hireling)";
            b.tint = healer ? 0x6a8fb0 : 0x8a6a3a;
            if (!healer) b.light = null;
            b.maxHp = Quantize.RoundHalfUp(b.maxHp.Value * 0.8);
            b.hp = b.maxHp;
            var kit = b.classKit;
            kit.classId = "monster";
            kit.reactionsArmed = new SMap<bool>();
            if (healer)
            {
                kit.abilities = new List<string> { "healing_word", "sacred_flame" };
                kit.pools = new SMap<Pool> { { "slots_1", new Pool(2, 2, "long_rest") } };
            }
            else
            {
                kit.abilities = new List<string> { "second_wind", "maneuver_trip" };
                kit.pools = new SMap<Pool> { { "second_wind", new Pool(1, 1, "short_rest") }, { "maneuver_dice", new Pool(2, 2, "short_rest") { die = 8 } } };
            }
            return b;
        }

        /// <summary>The room's enemy spawns first, then floor nearest to them that no one stands on (deterministic).</summary>
        private static List<Tile> EnemyTiles(RoomTemplate t, EngineState s)
        {
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in s.entities.Values) if (e.blocks || e.kind != "prop") taken.Add(Str.Key(e.pos));
            var party = t.spawns.party;
            var result = new List<Tile>();
            // only floor the party can walk to without opening a door, so every fight is actually reachable
            var region = new HashSet<string>(Rooms.FloodFill(s.grid, party[0], new HashSet<string>(), doorsBlock: true).Ordered, StringComparer.Ordinal);
            foreach (var sp in t.spawns.enemies)
            {
                var k = Str.Key(sp.x, sp.y);
                if (region.Contains(k) && !taken.Contains(k)) { result.Add(new Tile(sp.x, sp.y)); taken.Add(k); }
            }
            var cands = new List<(Tile at, double d)>();
            for (int y = 0; y < s.grid.h; y++)
                for (int x = 0; x < s.grid.w; x++)
                {
                    var k = Str.Key(x, y);
                    if (!Grid.Standable(Grid.CellAt(s.grid, x, y)) || taken.Contains(k) || !region.Contains(k)) continue;
                    double dParty = double.MaxValue, dSpawn = double.PositiveInfinity;
                    foreach (var p in party) dParty = Math.Min(dParty, Math.Max(Math.Abs(p.x - x), Math.Abs(p.y - y)));
                    if (dParty < 4) continue;
                    foreach (var p in t.spawns.enemies) dSpawn = Math.Min(dSpawn, Math.Max(Math.Abs(p.x - x), Math.Abs(p.y - y)));
                    cands.Add((new Tile(x, y), dSpawn * 10 - dParty));
                }
            // guards stand apart (no two touching) when the room allows it, so one blast doesn't catch the whole garrison
            var sorted = Sorting.Stable(cands, (a, b) =>
            {
                int c = a.d.CompareTo(b.d);
                if (c != 0) return c;
                c = a.at.y.CompareTo(b.at.y);
                return c != 0 ? c : a.at.x.CompareTo(b.at.x);
            });
            var spaced = new List<Tile>(result);
            var rest = new List<Tile>();
            foreach (var c in sorted)
                (spaced.Exists(p => Math.Max(Math.Abs(p.x - c.at.x), Math.Abs(p.y - c.at.y)) <= 1) ? rest : spaced).Add(c.at);
            spaced.AddRange(rest);
            return spaced;
        }

        public static EngineState BuildTunedEncounter(RoomTemplate room, TunedOpts o)
        {
            var (grid, props) = Rooms.Instantiate(room);
            int n = o.partyClasses.Count;
            var heroes = new List<Entity>();
            for (int i = 0; i < n; i++) heroes.Add(Creatures.Hero(o.partyClasses[i], room.spawns.party[i], o.level));
            if (n <= 2) heroes.Add(Hireling(o.partyClasses[0], room.spawns.party[n], o.level));
            if (o.torchLit == false) foreach (var h in heroes) if (h.light != null) h.lightOff = true;
            var first = new List<Entity>(props);
            first.AddRange(heroes);
            var s0 = Store.CreateState(o.seed, grid, first, room.ambient ?? "dark");
            var r = Rng.Seed(o.seed * 7919 + o.level * 31 + n);
            // pick the roster to the budget
            double budget = TargetThreat(o.level, n, o.difficulty);
            var picks = new List<string>();
            bool boss = o.difficulty == "boss";
            if (boss)
            {
                picks.Add("vaelen_ashcrown");
                budget = Tuning.BossMinions(Math.Max(1, Math.Min(5, o.level))) * (n + (n <= 2 ? Tuning.HirelingShare : 0)) / 4;
            }
            var roster = RosterFor(o.level);
            double total = budget;
            int cap = Quantize.RoundHalfUp(2 + Tuning.PerHeroCap * (n + (n <= 2 ? 1 : 0)));
            for (int guard = 0; guard < 40 && budget >= 0.95 && picks.Count < cap; guard++)
            {
                var fits = roster.FindAll(a => Threat[a] <= budget + 0.15);
                if (fits.Count == 0) break;
                // higher levels lean toward elites: weight = threat ^ (bias x (level - 1))
                var w = new double[fits.Count];
                double sum = 0;
                for (int i = 0; i < fits.Count; i++) { w[i] = Math.Pow(Threat[fits[i]], Tuning.EliteBias * (o.level - 1)); sum += w[i]; }
                double roll = Rng.Next(r) * sum;
                int pick = 0;
                while (pick < w.Length - 1 && roll > w[pick]) roll -= w[pick++];
                picks.Add(fits[pick]);
                budget -= Threat[fits[pick]];
            }
            double toughen = !boss && budget > 0.95 ? 1 + budget / Math.Max(1, total - budget) : 1;
            var tiles = EnemyTiles(room, s0);
            var foes = new List<Entity>();
            for (int i = 0; i < picks.Count && i < tiles.Count; i++)
            {
                var a = picks[i];
                var facing = i < room.spawns.enemies.Count ? room.spawns.enemies[i].facing ?? 4 : 4;
                var e = Creatures.Enemy(a, a + "_" + Str.Num(i), tiles[i], facing);
                if (o.alert) e.awareness = "ALERT";
                if (a != "vaelen_ashcrown") ScaleFoe(e, o.level, toughen);
                foes.Add(e);
            }
            // the boss trial: soul braziers in the far corners keep Vaelen's Soul-Ward up until they are smashed
            var extras = new List<Entity>();
            if (boss)
            {
                var spots = new List<Tile>();
                for (int i = foes.Count; i < tiles.Count; i++)
                    if (!foes.Exists(f => Math.Max(Math.Abs(f.pos.x - tiles[i].x), Math.Abs(f.pos.y - tiles[i].y)) <= 1)) spots.Add(tiles[i]);
                if (spots.Count > Tuning.Braziers) spots.RemoveRange(0, spots.Count - Tuning.Braziers);
                for (int i = 0; i < spots.Count; i++)
                    extras.Add(new Entity
                    {
                        id = "soul_brazier_" + Str.Num(i), kind = "prop", name = "Soul Brazier", asset = "brazier", faction = "neutral", pos = spots[i], size = new Size(1, 1),
                        facing = 0, tags = new List<string> { "soul_brazier", "breakable" }, blocks = true, opaque = false, hp = Tuning.BrazierHp, maxHp = Tuning.BrazierHp,
                        light = new LightSpec(2, 4),
                    });
                var v = foes.Find(f => f.archetype == "vaelen_ashcrown");
                if (v != null) v.wardLinks = extras.ConvertAll(x => x.id);
            }
            var all = new List<Entity>(props);
            all.AddRange(heroes);
            all.AddRange(foes);
            all.AddRange(extras);
            var s = Store.CreateState(o.seed, grid, all, room.ambient ?? "dark");
            Stock(s, room);
            PatrolGen.Assign(s);
            return s;
        }

        /// <summary>Level-scaled foes: the same Act I creature hits harder and lasts longer against a level 3 or 5 party.</summary>
        public static Entity ScaleFoe(Entity e, int level, double toughen = 1)
        {
            int up = Math.Max(0, Math.Min(4, level - 1));
            int hp = Quantize.RoundHalfUp(e.maxHp.Value * (1 + Tuning.FoeHp * up) * toughen);
            e.maxHp = hp;
            e.hp = hp;
            if (e.attack != null)
            {
                e.attack = e.attack.Copy();
                e.attack.bonus += (int)Math.Floor(Tuning.FoeHit * up);
                var d = e.attack.damage;
                e.attack.damage = new Dice(d.count, d.sides, d.bonus + Quantize.RoundHalfUp(Tuning.FoeDmg * up));
            }
            if (up > 0) e.profBonus = (e.profBonus ?? 2) + up / 2;
            return e;
        }

        /// <summary>Bestiary showcase: one of each of the ten Act I creatures (Vaelen included) in a room.</summary>
        public static EngineState BuildShowcase(RoomTemplate room, TunedOpts o)
        {
            var standard = new TunedOpts { level = o.level, partyClasses = o.partyClasses, difficulty = "standard", seed = o.seed, torchLit = o.torchLit, alert = o.alert };
            var state = BuildTunedEncounter(room, standard);
            foreach (var id in state.entities.KeyList()) if (state.entities[id].faction == "hostile") state.entities.Remove(id);
            var tiles = EnemyTiles(room, state);
            var order = new[]
            {
                "bone_thrall", "crypt_longbowman", "ossuary_shield_guard", "cult_initiate", "cult_cinder_priest",
                "cistern_ooze", "treasure_mimic", "poltergeist_blade_swarm", "gloom_wisp_lantern", "vaelen_ashcrown",
            };
            for (int i = 0; i < order.Length && i < tiles.Count; i++)
            {
                var a = order[i];
                var e = Creatures.Enemy(a, a + "_" + Str.Num(i), tiles[i], 4);
                if (o.alert && a != "treasure_mimic") e.awareness = "ALERT";
                if (a != "vaelen_ashcrown") ScaleFoe(e, o.level);
                state.entities[e.id] = e;
            }
            PatrolGen.Assign(state);
            return state;
        }
    }
}
