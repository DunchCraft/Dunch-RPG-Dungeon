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
        /// <summary>one to four heroes; the classic four when null</summary>
        public List<HeroSlot> party;
        /// <summary>hero level 1-5 (foes scale with it)</summary>
        public int? level;
    }

    public sealed class FloorOptions
    {
        public int level = 1;
        /// <summary>showcase, standard or hard</summary>
        public string tier = "standard";
        /// <summary>one to four heroes; the classic four when null</summary>
        public List<HeroSlot> party;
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
        private static readonly double[] BossMinionsByLevel = { 0, 1.5, 2.5, 3.5, 5.5, 8.5 };
        public static double PerHero(int level) => PerHeroByLevel[level];
        public static double BossMinions(int level) => BossMinionsByLevel[level];
        public const double Hard = 1.35;
        /// <summary>boss trial: soul braziers linked to Vaelen (each must be broken to drop his Soul-Ward)</summary>
        public const int Braziers = 2, BrazierHp = 16;
        /// <summary>level scaling for foes: per level above 1, +hit every 2 levels, +damage and +HP share per level</summary>
        public const double FoeHit = 0.75, FoeDmg = 1.75, FoeHp = 0.1;
        /// <summary>at most this many foes per hero (+2); budget left over toughens the ones that came</summary>
        public const double PerHeroCap = 1.0, EliteBias = 0.6;
    }

    /// <summary>How a fight shrinks for a party of fewer than four.</summary>
    public static class EncounterBudget
    {
        // by party size, 1 to 4
        private static readonly double[] GuardShare = { 0, 0.4, 0.6, 0.8, 1 };
        private static readonly double[] Toughness = { 0, 0.7, 0.85, 0.95, 1 };
        // the tuned fights pick foes to a budget instead: its multiplier for one and two heroes, by level
        private static readonly double[] SoloByLevel = { 0, 1.0, 0.9, 0.7, 0.7, 0.65 };
        private static readonly double[] DuoByLevel = { 0, 1.1, 1.0, 0.8, 0.8, 0.8 };

        private static int Size(int heroes) => Math.Max(1, Math.Min(Party.Max, heroes));
        /// <summary>how many of a garrison of this many meet the party</summary>
        public static int Guards(int garrison, int heroes) =>
            garrison == 0 ? 0 : Math.Max(1, Quantize.RoundHalfUp(garrison * GuardShare[Size(heroes)]));
        /// <summary>share of its hit points each foe keeps; a rogue alone lacks a flanking ally so meets slightly leaner foes</summary>
        public static double FoeHp(int heroes, string loneClass = null) =>
            Size(heroes) == 1 && loneClass == "rogue" ? LoneRogue : Toughness[Size(heroes)];
        private const double LoneRogue = 0.6;

        /// <summary>Roster weight multiplier so zero-caster or zero-frontline custom parties aren't hard-countered by uniform stacks.</summary>
        public static double CompositionWeight(string archetype, IReadOnlyList<HeroSlot> party)
        {
            if (party == null || party.Count == 0) return 1.0;
            bool hasCaster = false, hasFrontline = false;
            foreach (var p in party)
            {
                if (p.classId == "wizard" || p.classId == "cleric") hasCaster = true;
                if (p.classId == "fighter" || p.classId == "cleric") hasFrontline = true;
            }
            if (!hasCaster && (archetype == "poltergeist_blade_swarm" || archetype == "cistern_ooze" || archetype == "gloom_wisp_lantern"))
                return 0.45;
            if (!hasCaster && archetype == "crypt_longbowman")
                return 0.7;
            if (!hasFrontline && (archetype == "ossuary_shield_guard" || archetype == "crypt_longbowman"))
                return 1.25;
            return 1.0;
        }
        // the Warden's fight is long for one or two: less of him, and braziers that break sooner
        private static readonly double[] Warden = { 0, 0.4, 0.75 };
        private static readonly double[] BrazierShare = { 0, 0.5, 0.75 };
        public static Entity Brazier(Entity brazier, int heroes)
        {
            if (Size(heroes) <= 2 && brazier.maxHp != null) brazier.maxHp = brazier.hp = Quantize.RoundHalfUp(brazier.maxHp.Value * BrazierShare[Size(heroes)]);
            return brazier;
        }
        /// <summary>soul braziers holding the Warden's ward: a lone hero has one to break, a company two</summary>
        public static int Braziers(int heroes) => Size(heroes) == 1 ? 1 : 2;
        public static double Threat(int heroes, int level) => heroes == 1 ? SoloByLevel[level] : heroes == 2 ? DuoByLevel[level] : 1;

        public static Entity Temper(Entity foe, IReadOnlyList<HeroSlot> party)
        {
            int heroes = party.Count;
            if (Size(heroes) == Party.Max) return foe;
            var share = heroes <= 2 && foe.archetype == "vaelen_ashcrown" ? Warden[Size(heroes)] : FoeHp(heroes, party[0].classId);
            foe.maxHp = foe.hp = Math.Max(1, Quantize.RoundHalfUp(foe.maxHp.Value * share));
            // the Warden swings once at one or two heroes: two blows fell a hero before anyone can answer
            if (heroes <= 2 && foe.archetype == "vaelen_ashcrown")
            {
                foe.classKit?.abilities.Remove("extra_attack");
                if (heroes == 1 && foe.attack != null)
                {
                    // alone against him there is nobody to share the blows: a plainer, slower blade
                    foe.attack = foe.attack.Copy();
                    foe.attack.bonus -= 2;
                    foe.attack.rider = null;
                }
            }
            return foe;
        }
    }

    public static class Encounters
    {

        public static readonly SMap<double> Threat = new SMap<double>
        {
            { "bone_thrall", 1.0 }, { "cult_initiate", 1.1 }, { "crypt_longbowman", 1.2 }, { "gloom_wisp_lantern", 1.3 }, { "ossuary_shield_guard", 2.0 },
            { "poltergeist_blade_swarm", 2.2 }, { "cult_cinder_priest", 2.5 }, { "treasure_mimic", 2.5 }, { "cistern_ooze", 2.6 }, { "vaelen_ashcrown", 7.0 },
            { "goblin_skirmisher", 0.8 }, { "road_bandit", 1.0 }, { "bandit_archer", 1.2 }, { "army_deserter", 1.4 }, { "orc_raider", 1.6 }, { "town_guard", 1.6 },
            { "ogre_brute", 3.5 }, { "hill_troll", 4.0 },
        };

        public static List<Entity> PartyFor(IList<Tile> spawns, IReadOnlyList<HeroSlot> party = null, int level = 1)
        {
            var slots = party ?? Party.Default();
            var heroes = new List<Entity>();
            for (int i = 0; i < slots.Count && i < Party.Max; i++) heroes.Add(Party.Hero(slots[i], spawns[i], level));
            return heroes;
        }

        /// <summary>
        /// Walk back into a locked floor. What was killed, opened, looted and searched stays that way; the company comes
        /// down the entry stair again rested, with the gear, talents and supplies it has now.
        /// </summary>
        public static EngineState ReenterFloor(EngineState locked, IReadOnlyList<HeroSlot> party, Carryover carry, int level)
        {
            var layout = FloorBuilder.Build(locked.seed);
            var s = StandDown(locked);
            s.shortRestsUsed = 0;
            var spawns = layout.template.spawns.party;
            var heroes = PartyFor(spawns, party, level);
            foreach (var pc in heroes)
            {
                s.entities[pc.id] = pc;
                if (!Pathfinding.CanStand(s, pc.id, pc.pos)) pc.pos = Pathfinding.NearestStand(s, pc.id, pc.pos, 3) ?? pc.pos;
            }
            return Campaign.Apply(s, carry);
        }

        /// <summary>A board as it is found on coming back: the company gone, no fight running, sentries back on their rounds.</summary>
        public static EngineState StandDown(EngineState left)
        {
            var s = left.Copy();
            foreach (var id in s.entities.KeyList())
                if (s.entities[id].faction == "party" && s.entities[id].kind != "prop") s.entities.Remove(id);
            s.mode = "free_roam"; s.round = 0; s.parley = null; s.stuntUses = null;
            s.initiative.Clear();
            s.turn = new TurnState();
            s.clouds = new SMap<int>();
            // the garrison has lost the trail; its sentries are back on their rounds
            foreach (var id in s.entities.KeyList())
            {
                var e = s.entities[id];
                if (e.kind == "prop" && e.state == Exits.Taken && e.tags.Contains(Exits.Tag)) { e.state = null; continue; }
                if (e.faction != "hostile" || e.dead || !Entities.IsCreature(e)) continue;
                e.awareness = "UNAWARE";
                e.investigateTile = null;
                if (e.patrol == null || e.patrol.waypoints.Count == 0) continue;
                var post = e.patrol.waypoints[0];
                if (Pathfinding.CanStand(s, id, post)) { e.pos = post; e.patrol.index = 0; }
            }
            return s;
        }

        public static EngineState BuildEncounter(RoomTemplate t, long seed, EncounterOpts opts = null)
        {
            if (Wildlands.Has(t.id)) return BuildCountry(t.id, seed, opts ?? new EncounterOpts());
            var (s, _) = Assemble(t, seed, opts ?? new EncounterOpts(), false);
            PatrolGen.Assign(s);
            return s;
        }

        /// <summary>the tag on whoever speaks for a band</summary>
        public const string Leader = Bands.Leader;

        static void DouseUnusedBrazier(Entity brazier)
        {
            if (brazier == null) return;
            brazier.state = "doused";
            brazier.lightOff = true;
            brazier.hp = brazier.maxHp = null;
            brazier.tags?.Remove("breakable");
        }

        /// <summary>
        /// An outdoor board: its camps and this run's wandering bands, each thinned to the company's size without losing its
        /// leader, and the people who live there.
        /// </summary>
        private static EngineState BuildCountry(string id, long seed, EncounterOpts opts)
        {
            var t = Wildlands.Get(id);
            if (id == Wildlands.Road) t.spawns.enemies.AddRange(Wildlands.Wanderers(seed));
            var (s, all) = Assemble(t, seed, opts, true);
            var party = opts.party ?? Party.Default();
            int level = opts.level ?? 1;

            var bands = new SortedDictionary<string, List<Entity>>(StringComparer.Ordinal);
            foreach (var e in all)
            {
                var band = e.faction == "hostile" ? Bands.Of(e) : null;
                if (band == null) continue;
                if (!bands.TryGetValue(band, out var members)) bands[band] = members = new List<Entity>();
                members.Add(e);
            }
            foreach (var kv in bands)
            {
                var members = kv.Value;
                int remove = members.Count - EncounterBudget.Guards(members.Count, party.Count);
                for (int i = members.Count - 1; i >= 0 && remove > 0; i--)
                {
                    if (members[i].tags.Contains(Leader)) continue;
                    s.entities.Remove(members[i].id);
                    members.RemoveAt(i);
                    remove--;
                }
                var camp = Array.Find(Act1StoryConfig.Camps, c => c.chamber == kv.Key);
                var chief = members.Find(e => e.tags.Contains(Leader));
                // a camp can always be talked to; a wandering band only if the one at its head has something to say
                var voice = camp != null ? camp.Persona() : chief?.persona;
                foreach (var e in members)
                {
                    if (level > 1) ScaleFoe(e, level);
                    EncounterBudget.Temper(e, party);
                    e.persona = voice?.Copy();
                    if (voice == null) continue;
                    if (!e.tags.Contains("canParley")) e.tags.Add("canParley");
                    e.rank = e == chief ? "elite" : "minion";
                    if (camp == null) continue;
                    if (e != chief)
                    {
                        // a sentry may be the one who calls out, and can only say where the prize is
                        e.persona.role = "Sentry of " + camp.name;
                        e.persona.secret = "What you'd want from us is in the strongbox: " + camp.seal + ".";
                        continue;
                    }
                    e.name = camp.leader;
                    e.maxHp = e.hp = Quantize.RoundHalfUp(e.maxHp.Value * 1.5);
                }
            }

            foreach (var f in Wildlands.People(id))
            {
                var e = Creatures.Hero("fighter", new Tile(f.x, f.y), 1, f.id);
                e.name = f.name; e.kind = "npc"; e.faction = "neutral"; e.asset = f.asset; e.facing = f.facing;
                e.gear = null; e.equipped = new SMap<string>(); e.light = null; e.tags = new List<string> { "canParley" };
                e.persona = f.persona ?? new Persona { role = "Townsfolk", disposition = "friendly", patience = 2, maxPatience = 2, bestApproach = "persuade" };
                if (f.walkTo != null) e.patrol = new Patrol { waypoints = new List<Tile> { e.pos, f.walkTo.Value }, index = 0 };
                s.entities[f.id] = e;
            }

            var chambers = Wildlands.Chambers(id);
            if (chambers.Count > 0) s.grid.rooms = chambers;
            PatrolGen.Assign(s);
            return s;
        }

        private static readonly Regex SoulBrazier = new Regex("^(r[0-9]+_)?soul_brazier_[01]$", RegexOptions.CultureInvariant);

        private static bool Plain(string kind) => kind == null || kind == "skeleton" || kind == "skeleton_archer";

        /// <summary>Also returns everything in authored order: thinning a garrison drops the last-written guards first.</summary>
        private static (EngineState, List<Entity>) Assemble(RoomTemplate t, long seed, EncounterOpts opts, bool authored)
        {
            var (grid, props) = Rooms.Instantiate(t);
            var pcs = PartyFor(t.spawns.party, opts.party, opts.level ?? 1);
            if (opts.torchLit == false) foreach (var p in pcs) if (p.light != null) p.lightOff = true;
            var foes = new List<Entity>();
            if (!opts.noGuards)
            {
                // a smaller party meets a smaller garrison, thinned evenly; the Warden always stands
                int count = t.spawns.enemies.Count;
                int keep = authored ? count : EncounterBudget.Guards(count, pcs.Count);
                var spawns = new List<EnemySpawn>();
                for (int i = 0; i < count; i++)
                {
                    var sp = t.spawns.enemies[i];
                    if (sp.kind == "vaelen_ashcrown" || (i * keep + count - 1) / count < ((i + 1) * keep + count - 1) / count) spawns.Add(sp);
                }
                for (int i = 0; i < spawns.Count; i++)
                {
                    var sp = spawns[i];
                    int facing = sp.facing ?? 4;
                    var at = new Tile(sp.x, sp.y);
                    var e = !Plain(sp.kind) ? Creatures.Enemy(sp.kind, sp.kind + "_" + Str.Num(i), at, facing)
                        : Creatures.Enemy(sp.kind == "skeleton_archer" ? "crypt_longbowman" : "bone_thrall", "skel_" + Str.Num(i), at, facing);
                    if (e.archetype == "vaelen_ashcrown")
                    {
                        var links = new List<string>();
                        foreach (var p in props) if (SoulBrazier.IsMatch(p.id)) links.Add(p.id);
                        links.Sort(StringComparer.Ordinal);
                        if (links.Count > EncounterBudget.Braziers(pcs.Count)) links.RemoveRange(EncounterBudget.Braziers(pcs.Count), links.Count - EncounterBudget.Braziers(pcs.Count));
                        e.wardLinks = links;
                        foreach (var p in props)
                            if (!authored && links.Contains(p.id)) EncounterBudget.Brazier(p, pcs.Count);
                            else if (!links.Contains(p.id) && SoulBrazier.IsMatch(p.id)) DouseUnusedBrazier(p);
                    }
                    if (sp.patrol != null) e.patrol = new Patrol { waypoints = new List<Tile>(sp.patrol), index = 0 };
                    if (sp.band != null)
                    {
                        e.tags = new List<string>(e.tags) { Bands.Prefix + sp.band };
                        if (sp.leader) e.tags.Add(Leader);
                        if (sp.anchored) e.tags.Add("anchored");
                    }
                    if (!authored && e.archetype == "vaelen_ashcrown") TuneVaelen(e, opts.level ?? 1);
                    else if (!authored && (opts.level ?? 1) > 1) ScaleFoe(e, opts.level.Value);
                    if (!authored) EncounterBudget.Temper(e, opts.party ?? Party.Default());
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
            var s = BuildEncounter(RoomCatalog.T00(), seed, opts);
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
            var rng = Rng.Seed(opts.seed ^ 0x9e3779b9L);
            bool hard = tier == "hard";
            // Instantiate all authored guards before thinning. IDs, patrols and braziers stay stable across tiers.
            var (s, all) = Assemble(layout.template, opts.seed, new EncounterOpts { party = opts.party, torchLit = true }, true);
            var boxes = new List<RoomBox>();
            foreach (var r in layout.rooms) boxes.Add(new RoomBox { id = r.id, x = r.x, y = r.y, w = r.w, h = r.h });
            // a passage belongs to the room it leads into: it lies on that side of the gate. A chasm is its own gate, so the
            // ledge before it stays with the room behind
            void Stretch(int room, Tile a, Tile b) =>
                boxes.Add(new RoomBox { id = layout.rooms[room].id, x = (int)Math.Min(a.x, b.x), y = (int)Math.Min(a.y, b.y), w = (int)Math.Abs(a.x - b.x) + 1, h = (int)Math.Abs(a.y - b.y) + 1 });
            foreach (var c in layout.connections)
            {
                if (c.chasm != null) Stretch(c.from, c.corridor[0], c.corridor[0]);
                Stretch(c.to, c.corridor[c.chasm != null ? 1 : 0], c.corridor[c.corridor.Count - 1]);
            }
            s.grid.rooms = boxes;
            var spawns = layout.template.spawns.party;
            foreach (var e in all) if (e.kind == "pc") s.entities.Remove(e.id);
            var slots = opts.party ?? Party.Default();
            var party = PartyFor(spawns, slots, level);
            int heroes = party.Count;
            foreach (var pc in party) s.entities[pc.id] = pc;

            var marks = new Milestones(layout).Marks;
            int RoomLevel(FloorRoom r)
            {
                if (r == null || r.role == "entry") return level;
                int step = r.step;
                if (step < 0)
                {
                    var from = layout.connections.Find(c => c.to == r.index);
                    step = from != null ? layout.rooms[from.from].step : 1;
                }
                int gain = 0;
                foreach (var m in marks) if (step >= m) gain++;
                return Math.Min(5, level + gain);
            }

            var rooms = layout.rooms.FindAll(r => r.role != "entry" && r.role != "sanctum");
            foreach (var room in layout.rooms)
            {
                int roomLevel = RoomLevel(room);
                var guards = all.FindAll(e => e.faction == "hostile" && layout.RoomAt(e.pos) == room);
                bool sanctum = room.role == "sanctum";
                bool Keep(Entity e) => e.archetype == "vaelen_ashcrown" || e.archetype == "treasure_mimic" || e.persona != null || e.tags.Contains("canParley");
                // the Warden's own hall loses one guard for each hero short of four
                int remove = sanctum ? Party.Max - heroes : guards.Count - EncounterBudget.Guards(guards.Count, heroes);
                for (int i = guards.Count - 1; i >= 0; i--)
                {
                    var e = guards[i];
                    if (remove > 0 && !Keep(e)) { s.entities.Remove(e.id); remove--; continue; }
                    // Each chamber scales to the level the company reaches along the floor (culminating at L5 in the Sanctum for an L3 descent).
                    if (e.archetype == "vaelen_ashcrown") TuneVaelen(s.entities[e.id], roomLevel, hard);
                    else if (roomLevel > 1 || hard) ScaleFoe(s.entities[e.id], roomLevel, hard && !sanctum ? 1.15 : 1);
                    var foe = EncounterBudget.Temper(s.entities[e.id], slots);
                    if (foe.wardLinks != null)
                    {
                        int keepBraziers = EncounterBudget.Braziers(heroes);
                        if (foe.wardLinks.Count > keepBraziers)
                        {
                            for (int b = keepBraziers; b < foe.wardLinks.Count; b++) DouseUnusedBrazier(s.E(foe.wardLinks[b]));
                            foe.wardLinks.RemoveRange(keepBraziers, foe.wardLinks.Count - keepBraziers);
                        }
                        foreach (var link in foe.wardLinks) if (s.E(link) is Entity brazier) EncounterBudget.Brazier(brazier, heroes);
                    }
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
            // and what lies past each chasm, which is leapt, not walked
            foreach (var c in layout.connections)
                if (c.chasm != null) reachable.UnionWith(Rooms.FloodFill(s.grid, c.corridor[c.corridor.Count - 1], blocked, breakableOpen: true).Ordered);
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
                int rLvl = RoomLevel(r);
                var e = Creatures.Enemy(archetype, r.prefix + "extra_" + Str.Num(serial++), pos, 4);
                s.entities[e.id] = EncounterBudget.Temper(ScaleFoe(e, rLvl, hard ? 1.15 : 1), slots);
            }
            if (hard && heroes < 3) { PatrolGen.Assign(s); return s; }     // one or two heroes: tougher foes, not more of them
            if (hard)
            {
                foreach (var r in rooms)
                    if (r.role == "main" || r.role == "antechamber")
                    {
                        var roster = RosterFor(RoomLevel(r));
                        Reinforce(r, roster[Rng.Int(rng, 0, roster.Count - 1)]);
                    }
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
            e.hp = e.maxHp = level >= 5 ? (hard ? 96 : 85) : level == 4 ? (hard ? 82 : 72) : level == 3 ? (hard ? 68 : 60) : level == 2 ? (hard ? 56 : 50) : (hard ? 48 : 42);
            if (level < 5)
            {
                e.ac = level >= 3 ? 16 : 15;
                e.attack = e.attack.Copy();
                e.attack.bonus = level >= 3 ? 6 : 5;
                e.attack.damage = new Dice(1, level >= 3 ? 10 : 8, level >= 3 ? 4 : 3);
                e.attack.rider = new Rider { dice = new Dice(1, level >= 4 ? 8 : level >= 2 ? 6 : 4), type = "necrotic" };
                if (level <= 2 && e.classKit != null) e.classKit.abilities = e.classKit.abilities.FindAll(a => a != "extra_attack");
            }
            return e;
        }

        /// <summary>The threat a party of `size` heroes at `level` should face in a standard fight.</summary>
        public static double TargetThreat(int level, int partySize, string difficulty = "standard")
        {
            int L = Math.Max(1, Math.Min(5, level));
            return Tuning.PerHero(L) * partySize * (difficulty == "hard" ? Tuning.Hard : 1) * EncounterBudget.Threat(partySize, L);
        }

        /// <summary>Which enemies may appear at a level (bosses only in boss fights).</summary>
        public static List<string> RosterFor(int level)
        {
            var roster = new List<string> { "bone_thrall", "cult_initiate", "crypt_longbowman", "gloom_wisp_lantern", "ossuary_shield_guard" };
            if (level >= 3) roster.AddRange(new[] { "poltergeist_blade_swarm", "cult_cinder_priest", "cistern_ooze" });
            return roster;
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
            var slots = Party.Of(o.partyClasses.ToArray());
            var heroes = PartyFor(room.spawns.party, slots, o.level);
            int n = heroes.Count;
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
                budget = Tuning.BossMinions(Math.Max(1, Math.Min(5, o.level))) * n * EncounterBudget.Threat(n, Math.Max(1, Math.Min(5, o.level))) / 4;
            }
            var roster = RosterFor(o.level);
            double total = budget;
            int cap = Quantize.RoundHalfUp(2 + Tuning.PerHeroCap * n);
            for (int guard = 0; guard < 40 && budget >= 0.95 && picks.Count < cap; guard++)
            {
                var fits = roster.FindAll(a => Threat[a] <= budget + 0.15);
                if (fits.Count == 0) break;
                // higher levels lean toward elites: weight = threat ^ (bias x (level - 1))
                var w = new double[fits.Count];
                double sum = 0;
                for (int i = 0; i < fits.Count; i++)
                {
                    w[i] = Math.Pow(Threat[fits[i]], Tuning.EliteBias * (o.level - 1)) * EncounterBudget.CompositionWeight(fits[i], slots);
                    sum += w[i];
                }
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
                foes.Add(EncounterBudget.Temper(e, slots));
            }
            // the boss trial: soul braziers in the far corners keep Vaelen's Soul-Ward up until they are smashed
            var extras = new List<Entity>();
            if (boss)
            {
                var spots = new List<Tile>();
                for (int i = foes.Count; i < tiles.Count; i++)
                    if (!foes.Exists(f => Math.Max(Math.Abs(f.pos.x - tiles[i].x), Math.Abs(f.pos.y - tiles[i].y)) <= 1)) spots.Add(tiles[i]);
                int braziers = Math.Min(Tuning.Braziers, EncounterBudget.Braziers(n));
                if (spots.Count > braziers) spots.RemoveRange(0, spots.Count - braziers);
                for (int i = 0; i < spots.Count; i++)
                    extras.Add(EncounterBudget.Brazier(new Entity
                    {
                        id = "soul_brazier_" + Str.Num(i), kind = "prop", name = "Soul Brazier", asset = "brazier", faction = "neutral", pos = spots[i], size = new Size(1, 1),
                        facing = 0, tags = new List<string> { "soul_brazier", "breakable" }, blocks = true, opaque = false, hp = Tuning.BrazierHp, maxHp = Tuning.BrazierHp,
                        light = new LightSpec(2, 4),
                    }, n));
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
