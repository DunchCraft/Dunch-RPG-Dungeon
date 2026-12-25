// Elemental surfaces and the reaction matrix. One ground surface per tile, plus smoke clouds.
//   oil  + fire       -> the connected oil (8-way, up to 32 tiles) bursts into fire (3 rounds), 1d4 to occupants
//   fire + water/cold -> water douses it into steam (smoke 2 rounds); cold just puts it out
//   water+ lightning  -> the connected water (up to 16 tiles) is electrified (2 rounds): 1d4 and no reactions
//   water+ cold       -> ice (3 rounds): DEX save DC 12 or fall prone (stops movement); fire melts ice
//   smoke             -> blocks sight beyond 1 tile; heroes inside can hide
// Expiry: fire and smoke vanish, ice and electrified water return to water.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class ElementOpts
    {
        public string source;
        public bool ignitePlain;
        public int? turns;
    }

    public static class Surfaces
    {
        public static int Turns(string kind)
        {
            switch (kind)
            {
                case "oil": return -1;
                case "fire": return 3;
                case "water": return -1;
                case "electrified": return 2;
                case "ice": return 3;
                case "caltrops": return 3;
                default: throw new ArgumentException("unknown surface " + kind);
            }
        }

        private static readonly int[][] N8 = { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 }, new[] { 1, 1 }, new[] { 1, -1 }, new[] { -1, 1 }, new[] { -1, -1 } };

        /// <summary>Permanent water on '~' cells.</summary>
        public static SMap<Surface> Terrain(GridState g)
        {
            var map = new SMap<Surface>();
            for (int y = 0; y < g.h; y++)
                for (int x = 0; x < g.w; x++)
                    if (Grid.CellAt(g, x, y) == CellKind.Water) map[Str.Key(x, y)] = new Surface("water", -1);
            return map;
        }

        public static Surface At(EngineState s, Tile t) => s.surfaces.Get(Str.Key(t));
        public static bool SmokeAt(EngineState s, Tile t) => s.clouds.Get(Str.Key(t)) > 0;

        /// <summary>The pure round tick (applied by SURFACES_TICKED).</summary>
        public static void Tick(EngineState s)
        {
            foreach (var k in s.surfaces.KeyList())
            {
                var v = s.surfaces[k];
                if (v.turnsLeft < 0) continue;
                v.turnsLeft -= 1;
                if (v.turnsLeft > 0) continue;
                if (v.kind == "ice" || v.kind == "electrified") s.surfaces[k] = new Surface("water", -1);
                else s.surfaces.Remove(k);
            }
            foreach (var k in s.clouds.KeyList())
            {
                s.clouds[k] = s.clouds[k] - 1;
                if (s.clouds[k] <= 0) s.clouds.Remove(k);
            }
        }

        private static bool Among(EngineState s, string key, string[] kinds)
        {
            var sf = s.surfaces.Get(key);
            return sf != null && Array.IndexOf(kinds, sf.kind) >= 0;
        }

        private static List<string> Cluster(EngineState s, IEnumerable<Tile> start, string[] kinds, int max)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var found = new List<string>();
            var q = new Queue<string>();
            foreach (var t in start)
            {
                var k = Str.Key(t);
                if (Among(s, k, kinds)) q.Enqueue(k);
            }
            foreach (var k in q)
                if (seen.Add(k)) found.Add(k);
            while (q.Count > 0 && found.Count < max)
            {
                var t = Str.ParseKey(q.Dequeue());
                foreach (var d in N8)
                {
                    var nt = new Tile(t.x + d[0], t.y + d[1]);
                    var nk = Str.Key(nt);
                    if (seen.Contains(nk) || !Among(s, nk, kinds) || !Los.CanReach(s, t, nt)) continue;
                    if (found.Count >= max) break;
                    seen.Add(nk);
                    found.Add(nk);
                    q.Enqueue(nk);
                }
            }
            found.Sort(string.CompareOrdinal);
            return found;
        }

        private static List<string> OccupantsOf(EngineState s, List<string> keys)
        {
            var set = new HashSet<string>(keys, StringComparer.Ordinal);
            var list = new List<string>();
            foreach (var kv in s.entities)
            {
                var e = kv.Value;
                if (Entities.IsCreature(e) && !e.dead && Entities.Footprint(e).Exists(t => set.Contains(Str.Key(t)))) list.Add(kv.Key);
            }
            return list;
        }

        /// <summary>An element lands on some tiles: run the reaction matrix.</summary>
        public static void ApplyElement(Sim sim, IEnumerable<Tile> tiles, string el, ElementOpts o)
        {
            var s = sim.s;
            var keys = new List<string>();
            foreach (var t in tiles)
                if (Grid.CellAt(s.grid, t) != CellKind.Void) keys.Add(Str.Key(t));
            var changes = new List<SurfaceChange>();
            var clouds = new List<CloudChange>();
            void Set(string key, string kind, int? turns = null) =>
                changes.Add(new SurfaceChange { key = key, surface = kind != null ? new Surface(kind, turns ?? Turns(kind), o.source) : null });
            List<string> popKeys = null;
            string popType = null;
            switch (el)
            {
                case "oil":
                    foreach (var k in keys)
                    {
                        var cur = s.surfaces.Get(k)?.kind;
                        if (cur == "fire") continue;
                        if (cur != "water" && cur != "ice" && cur != "electrified") Set(k, "oil");
                    }
                    break;
                case "water":
                    foreach (var k in keys)
                    {
                        var cur = s.surfaces.Get(k)?.kind;
                        if (cur == "fire") { Set(k, null); clouds.Add(new CloudChange { key = k, turns = 2 }); }
                        else if (cur != "ice" && cur != "electrified") Set(k, "water");
                    }
                    break;
                case "smoke":
                    foreach (var k in keys) clouds.Add(new CloudChange { key = k, turns = o.turns ?? 2 });
                    break;
                case "fire":
                {
                    var oil = Cluster(s, keys.ConvertAll(Str.ParseKey), new[] { "oil" }, 32);
                    foreach (var k in oil) Set(k, "fire");
                    if (oil.Count > 0) { popKeys = oil; popType = "fire"; }
                    foreach (var k in keys)
                    {
                        var cur = s.surfaces.Get(k)?.kind;
                        if (oil.Contains(k)) continue;
                        if (cur == "ice") Set(k, "water");
                        else if (cur == "water" || cur == "electrified") clouds.Add(new CloudChange { key = k, turns = 2 });
                        else if (o.ignitePlain && cur != "fire") Set(k, "fire", o.turns ?? 2);
                    }
                    break;
                }
                case "cold":
                    foreach (var k in keys)
                        if (s.surfaces.Get(k)?.kind == "fire") Set(k, null);
                    foreach (var k in Cluster(s, keys.ConvertAll(Str.ParseKey), new[] { "water", "electrified" }, 16))
                        if (keys.Contains(k) || s.surfaces.Get(k)?.kind != null) Set(k, "ice");
                    break;
                case "lightning":
                {
                    var wet = Cluster(s, keys.ConvertAll(Str.ParseKey), new[] { "water", "electrified" }, 16);
                    foreach (var k in wet) Set(k, "electrified");
                    if (wet.Count > 0) { popKeys = wet; popType = "lightning"; }
                    break;
                }
            }
            if (changes.Count == 0 && clouds.Count == 0) return;
            sim.Emit(new Ev.SurfaceChanged { changes = changes, clouds = clouds, cause = $"{el} ({o.source})" });
            if (el == "water")
                foreach (var id in OccupantsOf(s, keys)) Conditions.Remove(sim, id, "burning");
            if (popKeys != null)
                foreach (var id in OccupantsOf(s, popKeys))
                {
                    Combat.DealDamage(sim, id, 0, popType, o.source, new DamageOpts { dice = new Dice(1, 4), note = popType == "fire" ? "oil bursts into flame" : "electrified water" });
                    if (popType == "lightning") Shock(sim, id);
                    else Conditions.Add(sim, id, "burning", 2, o.source);
                }
        }

        private static void Shock(Sim sim, string id)
        {
            var e = sim.s.E(id);
            if (e == null || e.dead) return;
            Conditions.Add(sim, id, "shocked", 1);
            if ((sim.s.turn.res.Get(id)?.reaction ?? 1) > 0) sim.Emit(new Ev.ResourceSpent { entity = id, kind = "reaction", amount = 1 });
        }

        /// <summary>A creature steps onto a tile. Returns "slipped" or "downed" when it must halt there.</summary>
        public static string EnterTile(Sim sim, string id, Tile t)
        {
            var s = sim.s;
            var sf = At(s, t);
            if (sf == null) return null;
            var e = s.entities[id];
            if (e.flying && sf.kind != "fire" && sf.kind != "electrified") return null; // flyers skim over oil, ice, caltrops and water
            switch (sf.kind)
            {
                case "fire":
                    Combat.DealDamage(sim, id, 0, "fire", "fire", new DamageOpts { dice = new Dice(1, 4), note = "walked into fire" });
                    Conditions.Add(sim, id, "burning", 1, "fire");
                    break;
                case "water":
                    if (Conditions.Has(e, "burning")) Conditions.Remove(sim, id, "burning");
                    break;
                case "caltrops":
                {
                    var source = sf.sourceId;
                    Combat.DealDamage(sim, id, 0, "piercing", source ?? "caltrops", new DamageOpts { dice = new Dice(1, 4, TalentRules.Has(s.E(source), "rog_am_2") ? 2 : 0), note = "caltrops" });
                    Conditions.Add(sim, id, "crippled", 2, "caltrops");
                    break;
                }
                case "electrified":
                    Combat.DealDamage(sim, id, 0, "lightning", "electrified water", new DamageOpts { dice = new Dice(1, 4) });
                    Shock(sim, id);
                    break;
                case "ice":
                {
                    var adv = Conditions.SelfAdv(e, "save", "DEX");
                    var mods = Stats.SaveMods(e, "DEX", s, true);
                    mods.AddRange(adv.Lines());
                    var c = Stats.D20Check(sim.rng, new CheckSpec { actor = id, kind = "save", what = "DEX save", mods = mods, dc = 12, adv = adv.Resolve(), ruleTag = "Ice: DEX save DC 12 or slip and fall prone" });
                    sim.Emit(new Ev.CheckRolled { check = c });
                    if (!c.Passed) { Conditions.Add(sim, id, "prone", null, "ice"); return "slipped"; }
                    break;
                }
            }
            var me = s.entities[id];
            if (me.dead || Conditions.Has(me, "downed")) return "downed";
            return null;
        }

        /// <summary>Start of a creature's turn on a hazardous surface.</summary>
        public static void TurnStart(Sim sim, string id)
        {
            var s = sim.s;
            var e = s.E(id);
            if (e == null || e.dead) return;
            var sf = At(s, e.pos);
            if (sf == null || (e.flying && sf.kind == "electrified")) return;
            if (sf.kind == "fire") Combat.DealDamage(sim, id, 0, "fire", "fire", new DamageOpts { dice = new Dice(1, 4), note = "standing in fire" });
            if (sf.kind == "electrified")
            {
                Combat.DealDamage(sim, id, 0, "lightning", "electrified water", new DamageOpts { dice = new Dice(1, 4) });
                Shock(sim, id);
            }
        }

        /// <summary>Fire sheds light (bright 2, dim 4) like a torch.</summary>
        public static List<Tile> FireCells(EngineState s)
        {
            var list = new List<Tile>();
            foreach (var kv in s.surfaces)
                if (kv.Value.kind == "fire") list.Add(Str.ParseKey(kv.Key));
            return list;
        }
    }
}
