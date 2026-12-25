// Party auto-play. Pure: Next(state, id) returns the next legal intent for a hero (or hireling) whose turn it is; the
// caller dispatches it and asks again until END_TURN. The balance tests use it so headless fights exercise real class
// play. Every candidate is checked against the engine's own rules, so it never asks for something the host refuses.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class HeroBot
    {
        private sealed class Ctx
        {
            public EngineState s;
            public Entity e;
            public List<Entity> foes, allies, creatures;
            public Blockers opaque;
            public bool action, strike, bonus, moved;
            public double moveLeft;
            private SMap<double> reachMap;
            public SMap<double> ReachMap => reachMap ?? (reachMap = Pathfinding.ReachableTiles(s, e.id, moveLeft));
        }

        private static double Hazard(EngineState s, Tile t)
        {
            switch (TacticsCommon.SurfaceAt(s, t))
            {
                case "fire": return 40;
                case "electrified": return 35;
                case "caltrops": return 20;
                case "ice": return 10;
                default: return 0;
            }
        }

        public static Intent Next(EngineState s, string id)
        {
            var end = new In.EndTurn();
            var e = s.E(id);
            if (e == null || s.mode != "tactical" || s.turn.active != id || Conditions.IsOut(e) || e.dead || Conditions.Has(e, "stunned")) return end;
            var r = s.turn.res.Get(id);
            var creatures = TacticsCommon.Creatures(s);
            var foes = new List<Entity>();
            var allies = new List<Entity>();
            foreach (var f in creatures)
            {
                if (f.faction == "hostile" && !f.dead && !Conditions.IsOut(f) && !f.disguised) foes.Add(f);
                if (f.faction == e.faction && !f.dead && !Conditions.Has(f, "shade")) allies.Add(f);
            }
            if (foes.Count == 0) return end;
            double moveLeft = s.turn.moveLeft.Get(id);
            var c = new Ctx
            {
                s = s, e = e, foes = foes, allies = allies, creatures = creatures, opaque = Los.OpaqueTiles(s),
                action = (r?.action ?? 0) >= 1, strike = (r?.extraStrikes ?? 0) > 0,
                bonus = (r?.bonus ?? 0) >= 1, moveLeft = moveLeft, moved = moveLeft < Stats.EffectiveMove(e) - 2,
            };
            if (Conditions.Has(e, "prone") && moveLeft >= Math.Ceiling(Stats.EffectiveMove(e) / 2.0)) return new In.StandUp { entity = id };
            var cls = e.classKit?.classId == "monster" ? (e.classKit.abilities.Contains("healing_word") ? "cleric" : "fighter") : e.classKit?.classId ?? "fighter";
            var plan = cls == "cleric" ? Cleric(c) : cls == "wizard" ? Wizard(c) : cls == "rogue" ? Rogue(c) : Fighter(c);
            return plan ?? Walk(c, cls) ?? end;
        }

        // ---------- helpers ----------
        private static bool Ok(Ctx c, string id)
        {
            var d = AbilityDefs.Get(id);
            return d != null && c.e.classKit != null && c.e.classKit.abilities.Contains(id) && Abils.Blocked(c.s, c.e.id, d) == null;
        }
        private static int PoolLeft(Ctx c, string p) => c.e.classKit?.pools.Get(p)?.cur ?? 0;
        private static bool Sees(Ctx c, Tile t) => Los.HasLineOfSight(c.s, c.e.pos, t, c.opaque);
        private static bool SpellAttack(string id) =>
            id == "fire_bolt" || id == "ray_of_frost" || id == "guiding_bolt" || id == "shocking_grasp" || id == "cinder_bolt";

        private static bool InRange(Ctx c, string ability, Entity t)
        {
            var d = AbilityDefs.Get(ability);
            var cells = Entities.Footprint(t);
            double near = double.PositiveInfinity;
            foreach (var p in cells) near = Math.Min(near, Grid.Span(c.e.pos, p));
            if (near > d.range) return false;
            if (d.range > 1 && !cells.Exists(p => Sees(c, p))) return false;
            if (!SpellAttack(d.id)) return true;
            var w = new Weapon { label = d.name, bonus = 0, damage = new Dice(1, 4) };
            if (d.range > 1) { w.range = d.range; w.longRange = d.range; }
            else w.reach = 1;
            return Combat.PreviewAttack(c.s, c.e.id, t.id, w, c.opaque, c.creatures).ok;
        }

        private static In.UseAbility Use(Ctx c, string ability, string target = null, Tile? tile = null, List<string> targets = null) =>
            new In.UseAbility { entity = c.e.id, ability = ability, target = target, tile = tile, targets = targets };
        private static List<Entity> AdjacentFoes(Ctx c) => c.foes.FindAll(f => Combat.Adjacent(c.s, f.pos, c.e.pos));
        private static double HpFrac(Entity a) => (a.hp ?? 0) / (double)Math.Max(1, a.maxHp ?? 1);
        /// <summary>Hit points healing could still give back, under the Trauma ceiling.</summary>
        private static int Room(Entity a) => Trauma.Ceiling(a) - (a.hp ?? 0);
        private static bool Tough(Entity f) => f.rank == "elite" || f.rank == "boss";
        private static bool Has(List<string> list, string value) => list != null && list.Contains(value);

        private static bool FreeTile(EngineState s, Tile t, string self)
        {
            if (!Grid.InBounds(s.grid, t.x, t.y)) return false;
            var k = Grid.CellAt(s.grid, t);
            if (k != CellKind.Floor && k != CellKind.Difficult) return false;
            foreach (var o in s.entities.Values)
                if (o.id != self && (o.blocks || Entities.IsCreature(o) || o.kind == "summon") && !o.dead && Entities.Footprint(o).Exists(f => f == t)) return false;
            return true;
        }

        private static T First<T>(List<T> items, Comparison<T> compare) where T : class
        {
            var sorted = Sorting.Stable(items, compare);
            return sorted.Count > 0 ? sorted[0] : null;
        }

        /// <summary>Best weapon target in reach (kill-able first, then flanked or advantaged, then lowest HP).</summary>
        private static Entity WeaponTarget(Ctx c)
        {
            var scored = new List<(Entity f, double score)>();
            foreach (var f in c.foes)
            {
                var p = Combat.PreviewAttack(c.s, c.e.id, f.id, null, c.opaque, c.creatures);
                if (!p.ok) continue;
                var type = p.weapon.type ?? "slashing";
                double score = p.chance * 10 + (p.flanked ? 2 : 0) + (Has(f.vulnerable, type) ? 4 : 0) - HpFrac(f) * 3 + (Has(f.resist, type) ? -3 : 0);
                scored.Add((f, score));
            }
            var sorted = Sorting.Stable(scored, (a, b) =>
            {
                int n = b.score.CompareTo(a.score);
                return n != 0 ? n : TacticsCommon.Compare(a.f.id, b.f.id);
            });
            return sorted.Count > 0 ? sorted[0].f : null;
        }

        /// <summary>Lit soul braziers that still shield a living boss.</summary>
        private static List<Entity> WardBraziers(Ctx c)
        {
            var seen = new List<string>();
            foreach (var f in c.foes)
                if (f.wardLinks != null)
                    foreach (var link in f.wardLinks) if (!seen.Contains(link)) seen.Add(link);
            var list = new List<Entity>();
            foreach (var id in seen)
            {
                var b = c.s.E(id);
                if (b != null && b.state != "broken" && !b.dead) list.Add(b);
            }
            return list;
        }

        private static Intent Attack(Ctx c)
        {
            if (!c.action && !c.strike) return null;
            var brazier = WardBraziers(c).Find(b => Combat.PreviewAttack(c.s, c.e.id, b.id, null, c.opaque, c.creatures).ok && !AdjacentFoes(c).Exists(f => f.rank == "boss"));
            if (brazier != null) return new In.Attack { entity = c.e.id, target = brazier.id };
            var t = WeaponTarget(c);
            return t != null ? new In.Attack { entity = c.e.id, target = t.id } : null;
        }

        /// <summary>Best anchor for an area ability: most foes caught, allies weighted by `allyCost` (infinity = never).</summary>
        private static Tile? BestArea(Ctx c, string ability, int minFoes, double allyCost)
        {
            var d = AbilityDefs.Get(ability);
            Tile? best = null;
            double bestScore = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in c.foes)
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        var t = new Tile(f.pos.x + dx, f.pos.y + dy);
                        if (!seen.Add(Str.Key(t))) continue;
                        if (!Grid.InBounds(c.s.grid, t.x, t.y) || Grid.CellAt(c.s.grid, t) == CellKind.Void || Grid.Span(c.e.pos, t) > d.range || !Sees(c, t)) continue;
                        var keys = TacticsCommon.Keys(AbilityDefs.AreaTiles(d, t));
                        var caught = c.foes.FindAll(o => Entities.Footprint(o).Exists(p => keys.Contains(Str.Key(p))));
                        int friends = c.allies.FindAll(a => keys.Contains(Str.Key(a.pos))).Count;
                        if (caught.Count < minFoes || (friends > 0 && double.IsPositiveInfinity(allyCost))) continue;
                        double sc = 0;
                        foreach (var o in caught) sc += Tough(o) ? 1.6 : 1;
                        if (friends > 0) sc -= friends * allyCost; // never 0 × infinity, which is NaN

                        if (best == null || sc > bestScore) { best = t; bestScore = sc; }
                    }
            return best != null && bestScore >= minFoes - 0.01 ? best : null;
        }

        // ---------- classes ----------
        private static Intent Cleric(Ctx c)
        {
            var s = c.s;
            var e = c.e;
            var downed = c.allies.Find(a => Conditions.Has(a, "downed") && !Conditions.Has(a, "shade") && Grid.Span(a.pos, e.pos) <= 8 && Sees(c, a.pos));
            if (downed != null && Ok(c, "healing_word")) return Use(c, "healing_word", downed.id);
            var hurt = First(c.allies.FindAll(a => !Conditions.IsOut(a) && HpFrac(a) <= 0.35 && Grid.Span(a.pos, e.pos) <= 8 && Sees(c, a.pos)),
                (a, b) => HpFrac(a).CompareTo(HpFrac(b)));
            if (hurt != null && Room(hurt) < 3) hurt = null; // Trauma leaves nothing to heal into
            if (hurt != null && Ok(c, "healing_word")) return Use(c, "healing_word", hurt.id);
            if (c.bonus && Ok(c, "spiritual_weapon") && s.E("spiritual_weapon_" + e.id) == null)
            {
                var near = First(c.foes.FindAll(f => Grid.Span(f.pos, e.pos) <= 8), (a, b) => Grid.Span(a.pos, e.pos).CompareTo(Grid.Span(b.pos, e.pos)));
                if (near != null)
                {
                    var spots = Neighbours(near.pos).FindAll(t => Grid.Span(t, e.pos) <= 6 && FreeTile(s, t, e.id) && Sees(c, t));
                    var sorted = Sorting.Stable(spots, (a, b) => Grid.Span(a, e.pos).CompareTo(Grid.Span(b, e.pos)));
                    if (sorted.Count > 0) return Use(c, "spiritual_weapon", tile: sorted[0]);
                }
            }
            if (!c.action) return null;
            var near3 = c.foes.FindAll(f => Grid.Span(f.pos, e.pos) <= 3);
            if (Ok(c, "spirit_guardians") && e.concentratingOn == null && near3.Count > 0) return Use(c, "spirit_guardians");
            if (Ok(c, "cd_rebuke") && near3.FindAll(f => f.undead).Count >= 2) return Use(c, "cd_rebuke");
            int lowAround = c.allies.FindAll(a => !Conditions.IsOut(a) && HpFrac(a) < 0.5 && Room(a) >= 3 && Grid.Span(a.pos, e.pos) <= 3).Count;
            if (Ok(c, "cd_radiance") && lowAround >= 2) return Use(c, "cd_radiance");
            if (Ok(c, "aid") && c.allies.FindAll(a => !Conditions.IsOut(a) && HpFrac(a) < 0.6 && Grid.Span(a.pos, e.pos) <= 3).Count >= 2) return Use(c, "aid");
            var elite = c.foes.Find(f => Tough(f) && InRange(c, "guiding_bolt", f));
            if (elite != null && Ok(c, "guiding_bolt")) return Use(c, "guiding_bolt", elite.id);
            var adj = Sorting.Stable(AdjacentFoes(c).FindAll(f => Combat.PreviewAttack(s, e.id, f.id).ok), (a, b) =>
            {
                int n = Has(b.vulnerable, "bludgeoning").CompareTo(Has(a.vulnerable, "bludgeoning"));
                return n != 0 ? n : HpFrac(a).CompareTo(HpFrac(b));
            });
            if (adj.Count > 0 && (Has(adj[0].vulnerable, "bludgeoning") || (adj[0].ac ?? 10) <= 14)) return new In.Attack { entity = e.id, target = adj[0].id };
            var flame = First(c.foes.FindAll(f => InRange(c, "sacred_flame", f) && !Has(f.immune, "radiant")), (a, b) =>
            {
                int n = Has(b.vulnerable, "radiant").CompareTo(Has(a.vulnerable, "radiant"));
                return n != 0 ? n : HpFrac(a).CompareTo(HpFrac(b));
            });
            if (flame != null && Ok(c, "sacred_flame")) return Use(c, "sacred_flame", flame.id);
            return adj.Count > 0 ? new In.Attack { entity = e.id, target = adj[0].id } : null;
        }

        private static Intent Wizard(Ctx c)
        {
            var s = c.s;
            var e = c.e;
            var adj = AdjacentFoes(c);
            if (c.bonus && adj.Count > 0 && Ok(c, "misty_step") && !c.moved)
            {
                var spot = Retreat(c, 6, true);
                if (spot != null) return Use(c, "misty_step", tile: spot);
            }
            if (c.bonus && Ok(c, "arcane_recovery") && (e.classKit.cooldowns?.Count ?? 0) >= 2) return Use(c, "arcane_recovery");
            if (!c.action) return null;
            if (Ok(c, "fireball")) { var t = BestArea(c, "fireball", 2, 0.6); if (t != null) return Use(c, "fireball", tile: t); }
            if (Ok(c, "shatter")) { var t = BestArea(c, "shatter", 2, double.PositiveInfinity); if (t != null) return Use(c, "shatter", tile: t); }
            if (Ok(c, "grease")) { var t = BestArea(c, "grease", 3, double.PositiveInfinity); if (t != null) return Use(c, "grease", tile: t); }
            var br = WardBraziers(c).Find(b => Grid.Span(b.pos, e.pos) <= 10 && Sees(c, b.pos));
            if (br != null && Ok(c, "fire_bolt")) return Use(c, "fire_bolt", br.id);
            var oily = c.foes.Find(f => TacticsCommon.SurfaceAt(s, f.pos) == "oil" && InRange(c, "fire_bolt", f) && !c.allies.Exists(a => Grid.Span(a.pos, f.pos) <= 1));
            if (oily != null && Ok(c, "fire_bolt")) return Use(c, "fire_bolt", oily.id);
            var missile = First(c.foes.FindAll(f => InRange(c, "magic_missile", f) && !Conditions.Has(f, "shielded") && ((f.hp ?? 0) <= 7 || Has(f.vulnerable, "force"))),
                (a, b) => (a.hp ?? 0).CompareTo(b.hp ?? 0));
            if (missile != null && Ok(c, "magic_missile"))
                return Use(c, "magic_missile", missile.id, targets: new List<string> { missile.id, missile.id, missile.id });
            if (adj.Count > 0 && Ok(c, "shocking_grasp"))
            {
                var t = First(adj.FindAll(f => !Has(f.immune, "lightning")), (a, b) => HpFrac(a).CompareTo(HpFrac(b)));
                if (t != null) return Use(c, "shocking_grasp", t.id);
            }
            Entity Pick(string ability, string type) => First(c.foes.FindAll(f => InRange(c, ability, f) && !Has(f.immune, type)), (a, b) =>
            {
                int n = Has(a.resist, type).CompareTo(Has(b.resist, type));
                return n != 0 ? n : HpFrac(a).CompareTo(HpFrac(b));
            });
            var fb = Pick("fire_bolt", "fire");
            if (fb != null && Ok(c, "fire_bolt") && !Has(fb.resist, "fire")) return Use(c, "fire_bolt", fb.id);
            var rf = Pick("ray_of_frost", "cold");
            if (rf != null && Ok(c, "ray_of_frost")) return Use(c, "ray_of_frost", rf.id);
            if (fb != null && Ok(c, "fire_bolt")) return Use(c, "fire_bolt", fb.id);
            return null;
        }

        private static Intent Rogue(Ctx c)
        {
            var s = c.s;
            var e = c.e;
            var res = s.turn.res.Get(e.id);
            bool bow = Combat.IsRanged(Combat.WeaponOf(e));
            if (bow && AdjacentFoes(c).Count > 0 && c.bonus && Ok(c, "cunning_disengage") && !(res?.disengaged ?? false) && c.moveLeft >= 2)
                return Use(c, "cunning_disengage");
            if (bow && (res?.disengaged ?? false) && AdjacentFoes(c).Count > 0 && c.moveLeft > 0 && !c.moved)
            {
                var stepBack = Retreat(c, Math.Min(6, c.moveLeft), false);
                if (stepBack != null && c.ReachMap.ContainsKey(Str.Key(stepBack.Value))) return new In.Move { entity = e.id, to = stepBack.Value };
            }
            if (c.bonus && Ok(c, "shadowstep") && AdjacentFoes(c).Count == 0)
            {
                var light = Lighting.Map(s);
                var sightCtx = Awareness.Context(s, c.opaque);
                var spots = new List<(Tile t, Entity f)>();
                foreach (var f in c.foes)
                    foreach (var t in Neighbours(f.pos))
                        if (Grid.Span(t, e.pos) <= 5 && FreeTile(s, t, e.id) && Sees(c, t) && (light.At(t.CellX, t.CellY) != "bright" || s.clouds.Get(Str.Key(t)) > 0 || sightCtx.Foliage(t)))
                            spots.Add((t, f));
                var sorted = Sorting.Stable(spots, (a, b) =>
                {
                    int n = FlankScore(c, b.f).CompareTo(FlankScore(c, a.f));
                    return n != 0 ? n : HpFrac(a.f).CompareTo(HpFrac(b.f));
                });
                if (sorted.Count > 0) return Use(c, "shadowstep", tile: sorted[0].t);
            }
            // Ruthless Gouge forces Sneak Attack: spend Guile on it when a plain attack wouldn't sneak (or on elites)
            if ((c.action || c.strike) && Ok(c, "ruthless_gouge") && PoolLeft(c, "guile") >= 2 && !(res?.sneakUsed ?? false))
            {
                var open = AdjacentFoes(c).FindAll(f =>
                {
                    var p = Combat.PreviewAttack(s, e.id, f.id);
                    return p.ok && (Tough(f) || (p.adv != "adv" && !p.flanked));
                });
                var t = First(open, (a, b) =>
                {
                    int n = Tough(b).CompareTo(Tough(a));
                    return n != 0 ? n : HpFrac(a).CompareTo(HpFrac(b));
                });
                if (t != null) return Use(c, "ruthless_gouge", t.id);
            }
            // Feinting Strike (1 Guile, melee or ranged): self-setup Advantage when Sneak Attack isn't already online
            if ((c.action || c.strike) && Ok(c, "feinting_strike") && PoolLeft(c, "guile") >= 1 && !(res?.sneakUsed ?? false))
            {
                int range = Abils.Range(e, "feinting_strike");
                var open = c.foes.FindAll(f =>
                {
                    if (Combat.DistTo(e, f) > range) return false;
                    var p = Combat.PreviewAttack(s, e.id, f.id);
                    return p.ok && p.adv != "adv" && !p.flanked && p.advState.dis.Count == 0;
                });
                var t = First(open, (a, b) =>
                {
                    int n = Tough(b).CompareTo(Tough(a));
                    return n != 0 ? n : HpFrac(a).CompareTo(HpFrac(b));
                });
                if (t != null) return Use(c, "feinting_strike", t.id);
            }
            var attack = Attack(c);
            if (attack != null) return attack;
            if (c.bonus && AdjacentFoes(c).Count > 0 && Ok(c, "cunning_disengage") && HpFrac(e) < 0.4 && !(res?.disengaged ?? false)) return Use(c, "cunning_disengage");
            if ((res?.disengaged ?? false) && HpFrac(e) < 0.4 && c.moveLeft > 0 && !c.moved)
            {
                var t = Retreat(c, Math.Min(6, c.moveLeft), false);
                if (t != null && c.ReachMap.ContainsKey(Str.Key(t.Value))) return new In.Move { entity = e.id, to = t.Value };
            }
            return null;
        }

        private static Intent Fighter(Ctx c)
        {
            var s = c.s;
            var e = c.e;
            if (c.bonus && Ok(c, "second_wind") && HpFrac(e) <= 0.5 && Room(e) >= 3) return Use(c, "second_wind");
            if (!c.action && !c.strike && Ok(c, "action_surge") && s.round <= 2 && AdjacentFoes(c).Count > 0) return Use(c, "action_surge");
            if (!c.action && !c.strike) return null;
            foreach (var f in AdjacentFoes(c))
            {
                if (!Combat.PreviewAttack(s, e.id, f.id).ok) continue;
                var beyond = Entities.NextCell(f.pos, Entities.StepDir(e.pos, f.pos));
                bool bad = Grid.InBounds(s.grid, beyond.x, beyond.y) && (Grid.CellAt(s.grid, beyond) == CellKind.Chasm || Hazard(s, beyond) >= 20 || Grid.IsLedgeDrop(s.grid, f.pos, beyond, out _));
                if (bad && Ok(c, "maneuver_push") && !f.tags.Contains("anchored") && !f.flying && f.rank != "boss") return Use(c, "maneuver_push", f.id);
            }
            var elite = AdjacentFoes(c).Find(f => Tough(f) && !Conditions.Has(f, "prone") && Combat.PreviewAttack(s, e.id, f.id).ok);
            if (elite != null && Ok(c, "maneuver_trip")) return Use(c, "maneuver_trip", elite.id);
            return Attack(c);
        }

        // ---------- movement ----------
        private static readonly int[,] Around = { { -1, -1 }, { 0, -1 }, { 1, -1 }, { -1, 0 }, { 1, 0 }, { -1, 1 }, { 0, 1 }, { 1, 1 } };

        private static List<Tile> Neighbours(Tile at)
        {
            var p = at.Cell;
            var list = new List<Tile>(8);
            for (int i = 0; i < 8; i++) list.Add(new Tile(p.x + Around[i, 0], p.y + Around[i, 1]));
            return list;
        }

        private static int FlankScore(Ctx c, Entity f) =>
            c.allies.FindAll(a => a.id != c.e.id && !Conditions.IsOut(a) && Grid.Span(a.pos, f.pos) <= 1).Count * 2 + (Tough(f) ? 1 : 0);

        /// <summary>A tile up to `r` away, far from foes, with sight of at least one (for casters stepping back).</summary>
        private static Tile? Retreat(Ctx c, double r, bool teleport)
        {
            Tile? best = null;
            double bestScore = 0;
            int n = (int)Math.Floor(r);
            var o = c.e.pos.Cell;
            for (int dy = -n; dy <= n; dy++)
                for (int dx = -n; dx <= n; dx++)
                {
                    var t = new Tile(o.x + dx, o.y + dy);
                    if (Grid.Span(c.e.pos, t) > r || !FreeTile(c.s, t, c.e.id) || (teleport && !Sees(c, t))) continue;
                    double near = double.PositiveInfinity;
                    foreach (var f in c.foes) near = Math.Min(near, Grid.Span(f.pos, t));
                    if (near < 3) continue;
                    double sc = Math.Min(near, 6) * 3 + (c.foes.Exists(f => Grid.Span(f.pos, t) <= 8 && Los.HasLineOfSight(c.s, t, f.pos, c.opaque)) ? 10 : 0) - Hazard(c.s, t);
                    if (best == null || sc > bestScore) { best = t; bestScore = sc; }
                }
            return best;
        }

        /// <summary>A spot beside a foe that a jump reaches when walking cannot: over a gap, or just further.</summary>
        private static Tile? Leap(Ctx c)
        {
            if (!c.bonus || !c.action || Jump.Blocked(c.s, c.e.id) != null) return null;
            foreach (var f in c.foes)
                foreach (var t in Neighbours(f.pos))
                    if (Combat.Adjacent(c.s, f.pos, t) && Jump.Check(c.s, c.e.id, t) == null && Hazard(c.s, t) < 20) return t;
            return null;
        }

        private static Intent Walk(Ctx c, string cls)
        {
            var s = c.s;
            var e = c.e;
            if (Conditions.Has(e, "restrained") || Conditions.Has(e, "prone")) return null;
            if (c.moveLeft <= 0 || (c.moved && !(c.action || c.strike) && AdjacentFoes(c).Count > 0)) return null;
            var wpn = Combat.WeaponOf(e);
            bool bow = Combat.IsRanged(wpn);
            var reach = new List<(Tile at, double cost)>(c.ReachMap.Count);
            foreach (var kv in c.ReachMap) reach.Add((Str.ParseKey(kv.Key), kv.Value));
            reach.Sort((a, b) => { int cmp = a.at.y.CompareTo(b.at.y); return cmp != 0 ? cmp : a.at.x.CompareTo(b.at.x); });
            // melee heroes who can't reach anyone this turn dash (the Rogue's Cunning Dash first, it only costs the bonus action)
            if (!bow && (cls == "fighter" || cls == "rogue") && AdjacentFoes(c).Count == 0)
            {
                bool canReach = reach.Exists(x => c.foes.Exists(f => Combat.Adjacent(s, f.pos, x.at)));
                if (!canReach && Leap(c) is Tile landing) return new In.Jump { entity = e.id, to = landing };
                if (!canReach && !(s.turn.res.Get(e.id)?.dashed ?? false))
                {
                    if (c.bonus && Ok(c, "cunning_dash")) return Use(c, "cunning_dash");
                    if (c.action && cls == "fighter") return new In.UseBasicAction { entity = e.id, action = "dash" };
                }
            }
            bool ranged = bow || cls == "wizard" || (cls == "cleric" && !AdjacentFoes(c).Exists(f => Has(f.vulnerable, "bludgeoning")));
            bool Shot(Tile t, double range) =>
                c.foes.Exists(f => Grid.Span(f.pos, t) <= range && Los.HasLineOfSight(s, t, f.pos, c.opaque) && Combat.CoverBetween(s, t, f.pos, e.id, f.id) != "full");
            double Score(Tile t, double cost)
            {
                double near = double.PositiveInfinity;
                foreach (var f in c.foes) near = Math.Min(near, Grid.Span(f.pos, t));
                double v = Hazard(s, t) + cost * 0.05;
                if (bow)
                {
                    double r = wpn.range ?? 10;
                    v += (near < 3 ? 36 - near * 10 : 0) + (Shot(t, r) ? -Grid.HeightAt(s.grid, t) * 1.8 : 30 + near * 2) + Math.Abs(near - Math.Min(6, r - 2));
                }
                else if (cls == "wizard") v += (near < 3 ? 40 - near * 8 : 0) + (Shot(t, 10) ? -Grid.HeightAt(s.grid, t) * 1.5 : 30 + near * 2) + Math.Abs(near - 5);
                else if (ranged && cls == "cleric") v += (near > 1 && !Shot(t, 8) ? 30 + near * 2 : -Grid.HeightAt(s.grid, t) * 1.2) + near * 0.5;
                else
                {
                    var adjacent = c.foes.FindAll(f => Combat.Adjacent(s, f.pos, t));
                    if (adjacent.Count > 0)
                    {
                        int top = int.MinValue;
                        foreach (var f in adjacent) top = Math.Max(top, FlankScore(c, f));
                        v -= top;
                    }
                    else v += 20 + near * 2;
                }
                return v;
            }
            Tile? best = null;
            double bestScore = 0, here = Score(e.pos, 0);
            foreach (var (t, cost) in reach)
            {
                if (cost == 0) continue;
                double v = Score(t, cost);
                if (best == null || v < bestScore) { best = t; bestScore = v; }
            }
            if (best == null || bestScore >= here - 1) return null;
            return new In.Move { entity = e.id, to = best.Value };
        }
    }
}
