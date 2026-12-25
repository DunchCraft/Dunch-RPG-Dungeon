// Enemy turns. Pure: returns the next legal intent for the active creature; the caller dispatches it and asks again
// until END_TURN. Creatures with an archetype use the role-based AI; plain skeletons use the simple skirmisher.
//   Bone-Thrall    closes on the nearest hero, preferring heroes its pack already surrounds (Pack Swarm)
//   Longbowman     keeps distance, likes cover with line of sight, pins approaching melee heroes
//   Shield-Guard   shoves heroes into hazards, otherwise fights; turns its shield toward the party at turn end
//   Cult Initiate  throws its fire flask at heroes on oil or bunched together, otherwise knifes the frail ones
// Everyone: walks around fire/lightning/caltrops/ice, runs for water when burning, flees the Cleric when turned.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    internal static class TacticsCommon
    {
        /// <summary>Reachable cells row by row, so ties are always broken the same way.</summary>
        public static List<(Tile at, double cost)> Reach(EngineState s, string id, double budget)
        {
            var list = new List<(Tile at, double cost)>();
            foreach (var kv in Pathfinding.ReachableTiles(s, id, budget)) list.Add((Str.ParseKey(kv.Key), kv.Value));
            list.Sort((a, b) =>
            {
                int c = a.at.y.CompareTo(b.at.y);
                return c != 0 ? c : a.at.x.CompareTo(b.at.x);
            });
            return list;
        }

        public static HashSet<string> Keys(IEnumerable<Tile> tiles)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in tiles) set.Add(Str.Key(t));
            return set;
        }

        public static List<Entity> Creatures(EngineState s)
        {
            var list = new List<Entity>(24);
            foreach (var e in s.entities.Values)
                if (Entities.IsCreature(e)) list.Add(e);
            return list;
        }

        public static string SurfaceAt(EngineState s, Tile t) => s.surfaces.Count == 0 ? null : s.surfaces.Get(Str.Key(t))?.kind;
        public static bool Caster(Entity h) => h.classKit?.classId == "wizard" || h.classKit?.classId == "cleric";
        public static int Compare(string a, string b) => string.CompareOrdinal(a, b);
    }

    public static class MonsterAi
    {
        private static double HazardAt(EngineState s, Tile t)
        {
            switch (TacticsCommon.SurfaceAt(s, t))
            {
                case "fire": return 40;
                case "electrified": return 35;
                case "caltrops": return 20;
                case "ice": return 15;
                default: return 0;
            }
        }

        public static Intent Next(EngineState s, string id)
        {
            var end = new In.EndTurn();
            if (s.parley?.npcId == id) return end;
            var e = s.E(id);
            if (e?.archetype != null) return Tactical(s, id);
            if (e == null || s.mode != "tactical" || s.turn.active != id || Conditions.IsOut(e) || Conditions.Has(e, "stunned")) return end;
            var creatures = TacticsCommon.Creatures(s);
            var opaque = Los.OpaqueTiles(s);
            var heroes = new List<Entity>();
            foreach (var h in creatures)
                if (h.faction == "party" && !h.dead && !Conditions.Has(h, "shade") && !h.hidden) heroes.Add(h);
            var awake = heroes.FindAll(h => !Conditions.Has(h, "downed"));
            var pool = awake.Count > 0 ? awake : heroes;
            if (pool.Count == 0) return end;
            var byDist = Sorting.Stable(pool, (a, b) =>
            {
                int c = Grid.Span(e.pos, a.pos).CompareTo(Grid.Span(e.pos, b.pos));
                return c != 0 ? c : TacticsCommon.Compare(a.id, b.id);
            });
            if ((s.turn.res.Get(id)?.action ?? 0) >= 1)
                foreach (var h in byDist)
                    if (Combat.PreviewAttack(s, id, h.id, null, opaque, creatures).ok) return new In.Attack { entity = id, target = h.id };
            double left = s.turn.moveLeft.Get(id);
            if (left <= 0) return end;
            if (Conditions.Has(e, "prone")) return new In.StandUp { entity = id };
            var w = Combat.WeaponOf(e);
            bool ranged = Combat.IsRanged(w);
            Tile? best = null;
            double bestScore = 0;
            foreach (var (t, cost) in TacticsCommon.Reach(s, id, left))
            {
                if (cost == 0) continue;
                double near = double.PositiveInfinity;
                foreach (var h in byDist) near = Math.Min(near, Grid.Span(t, h.pos));
                double score;
                if (ranged)
                {
                    bool shot = byDist.Exists(h => Grid.Span(t, h.pos) <= (w.range ?? 0) && Los.HasLineOfSight(s, t, h.pos, opaque));
                    score = (shot ? -Grid.ElevationBonus(s.grid, t, byDist[0].pos) * 3 : 100 + near) + (near <= 1 ? 20 : 0) + cost * 0.01;
                }
                else score = (byDist.Exists(h => Combat.Adjacent(s, t, h.pos)) ? 0 : 100 + near) + cost * 0.01;
                if (best == null || score < bestScore) { best = t; bestScore = score; }
            }
            double here = double.PositiveInfinity;
            foreach (var h in byDist) here = Math.Min(here, Grid.Span(e.pos, h.pos));
            if (best == null || (!ranged && bestScore >= 100 + here)) return end;
            return new In.Move { entity = id, to = best.Value };
        }

        public static Intent Tactical(EngineState s, string id)
        {
            var end = new In.EndTurn();
            var e = s.E(id);
            if (e == null || s.mode != "tactical" || s.turn.active != id || Conditions.IsOut(e) || Conditions.Has(e, "stunned") || e.dead) return end;
            var role = e.archetype ?? "bone_thrall";
            var creatures = TacticsCommon.Creatures(s);
            var opaque = Los.OpaqueTiles(s);
            var heroesAll = new List<Entity>();
            foreach (var h in creatures)
                if (h.faction != e.faction && h.faction != "neutral" && !h.dead && !Conditions.Has(h, "shade") && !h.hidden) heroesAll.Add(h);
            var awake = heroesAll.FindAll(h => !Conditions.Has(h, "downed"));
            var heroes = awake.Count > 0 ? awake : heroesAll;
            double moveLeft = s.turn.moveLeft.Get(id);
            int slow = (Conditions.Has(e, "slowed") ? 1 : 0) + (Conditions.Has(e, "crippled") ? 2 : 0) + (Conditions.Has(e, "chilled") ? 2 : 0);
            bool moved = moveLeft < Math.Max(1, Stats.EffectiveMove(e) - slow);
            var res = s.turn.res.Get(id);
            bool action = (res?.action ?? 0) >= 1 || (res?.extraStrikes ?? 0) > 0;
            bool fullAction = (res?.action ?? 0) >= 1, bonus = (res?.bonus ?? 0) >= 1;
            if (Conditions.Has(e, "prone") && moveLeft >= Math.Ceiling(Stats.EffectiveMove(e) / 2.0)) return new In.StandUp { entity = id };

            // turned by the Cleric: get away, no attacks
            if (Conditions.Has(e, "turned"))
            {
                var src = e.conditions.Find(c => c.id == "turned").sourceId;
                Tile? from = src != null && s.E(src) != null ? s.E(src).pos : heroes.Count > 0 ? heroes[0].pos : (Tile?)null;
                if (from == null || moved || moveLeft <= 0) return end;
                var away = from.Value;
                var flee = PickTile(s, id, moveLeft, t => -Grid.Span(t, away) * 10 + HazardAt(s, t));
                return flee != null && Grid.Span(flee.Value, away) > Grid.Span(e.pos, away) ? (Intent)new In.Move { entity = id, to = flee.Value } : end;
            }
            // burning: dive into water if any is reachable
            if (Conditions.Has(e, "burning") && !moved && moveLeft > 0)
            {
                var wet = PickTile(s, id, moveLeft, t => (TacticsCommon.SurfaceAt(s, t) == "water" ? 0 : 1000) + Grid.Span(t, e.pos));
                if (wet != null && TacticsCommon.SurfaceAt(s, wet.Value) == "water") return new In.Move { entity = id, to = wet.Value };
            }
            if (heroes.Count == 0) return FaceEnd(s, e, end);
            // the mimic keeps still until someone is in reach of its jaws
            if (e.disguised)
            {
                var prey = heroes.Find(h => Combat.Adjacent(s, h.pos, e.pos));
                return prey != null && action ? (Intent)new In.Attack { entity = id, target = prey.id } : end;
            }
            bool CanUse(string ability) => Abils.Blocked(s, id, AbilityDefs.Get(ability)) == null;
            bool Friendly(HashSet<string> keys)
            {
                foreach (var o in creatures)
                    if (o.faction == e.faction && !o.dead && keys.Contains(Str.Key(o.pos))) return true;
                return false;
            }
            // Cinder-Priest: bless two allies first (bonus action)
            if (role == "cult_cinder_priest" && bonus && CanUse("dark_blessing"))
            {
                bool friends = false;
                foreach (var o in creatures)
                    if (o.id != id && o.faction == e.faction && !o.dead && !Conditions.Has(o, "blessed") && Grid.Span(o.pos, e.pos) <= 6) friends = true;
                if (friends && heroes.Exists(h => Grid.Span(h.pos, e.pos) <= 10)) return new In.UseAbility { entity = id, ability = "dark_blessing" };
            }
            // Orc Raider: surge +3 movement toward distant or wounded foes
            if (role == "orc_raider" && bonus && CanUse("blood_rush") && !heroes.Exists(h => Combat.Adjacent(s, h.pos, e.pos)))
            {
                double nearHero = double.PositiveInfinity;
                bool woundedInSight = false;
                foreach (var h in heroes)
                {
                    nearHero = Math.Min(nearHero, Grid.Span(h.pos, e.pos));
                    if ((h.hp ?? 0) < (h.maxHp ?? 0) && Grid.Span(h.pos, e.pos) <= 10) woundedInSight = true;
                }
                if (woundedInSight || nearHero > moveLeft + 1) return new In.UseAbility { entity = id, ability = "blood_rush" };
            }
            // Road Bandit: throw pocket grit in a nearby hero's eyes before swinging
            if (role == "road_bandit" && bonus && CanUse("pocket_grit"))
            {
                var mark = heroes.Find(h => !Conditions.Has(h, "blinded") && Grid.Span(e.pos, h.pos) <= 2 && Los.HasLineOfSight(s, e.pos, h.pos, opaque));
                if (mark != null) return new In.UseAbility { entity = id, ability = "pocket_grit", target = mark.id };
            }
            // Goblin Skirmisher: disengage as a bonus action after striking (or when bloodied) to slip away cleanly
            if (role == "goblin_skirmisher" && bonus && CanUse("nimble_escape") && !(res?.disengaged ?? false) && moveLeft >= 2
                && heroes.Exists(h => Combat.Adjacent(s, h.pos, e.pos)) && (!action || (e.hp ?? 0) <= (e.maxHp ?? 0) / 2))
                return new In.UseAbility { entity = id, ability = "nimble_escape" };

            if (action)
            {
                // Cinder-Priest: Ignite Shroud on oil or a cluster, otherwise Cinder Bolt
                if (role == "cult_cinder_priest" && fullAction)
                {
                    var shroud = AbilityDefs.Get("ignite_shroud");
                    if (CanUse("ignite_shroud"))
                        foreach (var h in heroes)
                        {
                            if (Grid.Span(e.pos, h.pos) > shroud.range || !Los.HasLineOfSight(s, e.pos, h.pos, opaque)) continue;
                            var keys = TacticsCommon.Keys(AbilityDefs.AreaTiles(shroud, h.pos));
                            bool oily = false;
                            foreach (var k in keys) oily |= s.surfaces.Get(k)?.kind == "oil";
                            int caught = heroes.FindAll(x => keys.Contains(Str.Key(x.pos))).Count;
                            if (!Friendly(keys) && (oily || caught >= 2)) return new In.UseAbility { entity = id, ability = "ignite_shroud", tile = h.pos };
                        }
                    var bolt = AbilityDefs.Get("cinder_bolt");
                    var flame = new Weapon { label = "Cinder Bolt", bonus = 0, damage = new Dice(2, 6), type = "fire", range = 8, longRange = 8 };
                    var targets = Sorting.Stable(heroes.FindAll(h => Grid.Span(e.pos, h.pos) <= bolt.range && Combat.PreviewAttack(s, id, h.id, flame, opaque, creatures).ok), (a, b) =>
                    {
                        int c = (a.hp ?? 0).CompareTo(b.hp ?? 0);
                        return c != 0 ? c : TacticsCommon.Compare(a.id, b.id);
                    });
                    if (targets.Count > 0 && CanUse("cinder_bolt")) return new In.UseAbility { entity = id, ability = "cinder_bolt", target = targets[0].id };
                }
                // Vaelen: drag a far-off hero in with the Oath-Chain
                if (role == "vaelen_ashcrown" && fullAction && CanUse("oath_chain") && !heroes.Exists(h => Grid.Span(h.pos, e.pos) <= 1))
                {
                    var far = Sorting.Stable(heroes.FindAll(h => Grid.Span(h.pos, e.pos) >= 2 && Grid.Span(h.pos, e.pos) <= 6 && Los.HasLineOfSight(s, e.pos, h.pos, opaque)), (a, b) =>
                    {
                        int c = Grid.Span(b.pos, e.pos).CompareTo(Grid.Span(a.pos, e.pos));
                        return c != 0 ? c : TacticsCommon.Compare(a.id, b.id);
                    });
                    if (far.Count > 0) return new In.UseAbility { entity = id, ability = "oath_chain", target = far[0].id };
                }
                // Cult Initiate: fire flask on oil or a cluster
                if (role == "cult_initiate" && CanUse("cult_fire_flask"))
                {
                    var def = AbilityDefs.Get("cult_fire_flask");
                    foreach (var h in heroes)
                    {
                        var at = h.pos;
                        if (Grid.Span(e.pos, at) > def.range || !Los.HasLineOfSight(s, e.pos, at, opaque)) continue;
                        var area = AbilityDefs.AreaTiles(def, at);
                        var keys = TacticsCommon.Keys(area);
                        bool oily = area.Exists(t => TacticsCommon.SurfaceAt(s, t) == "oil") && keys.Contains(Str.Key(h.pos));
                        int caught = heroes.FindAll(x => keys.Contains(Str.Key(x.pos))).Count;
                        if (!Friendly(keys) && (oily || caught >= 2)) return new In.UseAbility { entity = id, ability = "cult_fire_flask", tile = at };
                    }
                }
                // Ogre Brute: sweeping club knockback + knockdown
                if (role == "ogre_brute" && fullAction && CanUse("sweeping_club"))
                {
                    var reachFoes = heroes.FindAll(h => Combat.InReach(s, e, h) && Combat.PreviewAttack(s, id, h.id, null, opaque, creatures).ok);
                    if (reachFoes.Count > 0)
                    {
                        var pick = Sorting.Stable(reachFoes, (a, b) =>
                        {
                            var ba = Entities.NextCell(a.pos, Entities.StepDir(e.pos, a.pos));
                            var bb = Entities.NextCell(b.pos, Entities.StepDir(e.pos, b.pos));
                            bool ha = !Grid.InBounds(s.grid, ba.x, ba.y) || !Grid.CanStep(s.grid, a.pos, ba) || Grid.IsLedgeDrop(s.grid, a.pos, ba, out _);
                            bool hb = !Grid.InBounds(s.grid, bb.x, bb.y) || !Grid.CanStep(s.grid, b.pos, bb) || Grid.IsLedgeDrop(s.grid, b.pos, bb, out _);
                            int c = hb.CompareTo(ha);
                            return c != 0 ? c : TacticsCommon.Compare(a.id, b.id);
                        })[0];
                        return new In.UseAbility { entity = id, ability = "sweeping_club", target = pick.id };
                    }
                }
                // Shield-Guard / Deserter / Watch Guard: shove a hero into a hazard behind them
                if (role == "ossuary_shield_guard" || role == "army_deserter" || role == "town_guard")
                    foreach (var h in heroes)
                    {
                        if (!Combat.InReach(s, e, h)) continue;
                        var beyond = Entities.NextCell(h.pos, Entities.StepDir(e.pos, h.pos));
                        if (!Grid.InBounds(s.grid, beyond.x, beyond.y)) continue;
                        bool trapped = false;
                        foreach (var o in s.entities.Values)
                            if (o.trap != null && o.trap.armed && Entities.Footprint(o).Exists(f => f == beyond)) trapped = true;
                        if (Grid.CellAt(s.grid, beyond) == CellKind.Chasm || HazardAt(s, beyond) >= 20 || trapped
                            || (!h.flying && !Props.CreatureAtCell(s, beyond, h.id) && Grid.IsLedgeDrop(s.grid, h.pos, beyond, out _)))
                            return new In.Shove { entity = id, target = h.id, mode = "push" };
                    }
                // Longbowman / Bandit Archer: pin a melee hero who is closing in
                bool archerRole = role == "crypt_longbowman" || role == "bandit_archer";
                if (archerRole && CanUse("pinning_arrow"))
                {
                    var runner = heroes.Find(h => !Combat.IsRanged(Combat.WeaponOf(h)) && Grid.Span(h.pos, e.pos) <= 6 && Grid.Span(h.pos, e.pos) > 1 && Combat.PreviewAttack(s, id, h.id, null, opaque, creatures).ok);
                    if (runner != null) return new In.UseAbility { entity = id, ability = "pinning_arrow", target = runner.id };
                }
                // ordinary attack on the best target in reach
                var scored = new List<(string id, double score)>();
                foreach (var h in heroes)
                    if (Combat.PreviewAttack(s, id, h.id, null, opaque, creatures).ok) scored.Add((h.id, TargetScore(s, e, h, role, opaque, creatures)));
                var ranked = Sorting.Stable(scored, (a, b) =>
                {
                    int c = b.score.CompareTo(a.score);
                    return c != 0 ? c : TacticsCommon.Compare(a.id, b.id);
                });
                bool archerInFace = archerRole && !moved && moveLeft > 0 && (e.hp ?? 0) > 10 && heroes.Exists(h => Combat.Adjacent(s, h.pos, e.pos));
                if (ranked.Count > 0 && !archerInFace) return new In.Attack { entity = id, target = ranked[0].id };
            }
            if (moved || moveLeft <= 0) return FaceEnd(s, e, end);

            // where to stand
            bool caster = role == "cult_cinder_priest";
            var weapon = Combat.WeaponOf(e);
            bool isRanged = Combat.IsRanged(weapon) || caster;
            double range = caster ? 8 : weapon.range ?? 0;
            bool goblinSkirmishOut = role == "goblin_skirmisher" && !action && (res?.disengaged ?? false);
            var oaThreats = new List<Entity>();
            if (!e.hidden && !(res?.disengaged ?? false))
                foreach (var h in heroes)
                    if (!Combat.IsRanged(Combat.WeaponOf(h)) && (s.turn.res.Get(h.id)?.reaction ?? 1) >= 1
                        && e.pos.Dist(h.pos) <= Stepper.Melee && !Grid.IsCliff(s.grid, e.pos, h.pos) && Los.CanReach(s, e.pos, h.pos))
                        oaThreats.Add(h);
            double oaWeight = (e.hp ?? 0) <= 10 ? 70 : isRanged ? 16 : 26;
            double Goal(Tile t)
            {
                double near = double.PositiveInfinity;
                foreach (var h in heroes) near = Math.Min(near, Grid.Span(t, h.pos));
                double sc = HazardAt(s, t);
                if (oaThreats.Count > 0)
                    foreach (var th in oaThreats)
                        if (t.Dist(th.pos) > Stepper.Melee) sc += oaWeight;
                if (goblinSkirmishOut)
                {
                    sc += near <= 1 ? 60 : Math.Abs(near - 3) * 4;
                    return sc;
                }
                if (isRanged)
                {
                    bool shot = heroes.Exists(h => Grid.Span(t, h.pos) <= range && Los.HasLineOfSight(s, t, h.pos, opaque) && Combat.CoverBetween(s, t, h.pos, id, h.id) != "full");
                    sc += (shot ? 0 : 200 + near) + (near <= 1 ? 60 : near <= 2 ? 15 : 0);
                    var nearest = heroes[0];
                    foreach (var h in heroes) if (Grid.Span(t, h.pos) < Grid.Span(t, nearest.pos)) nearest = h;
                    // cover and high ground only count where you can shoot from
                    if (shot && Combat.CoverBetween(s, nearest.pos, t, id, nearest.id) == "half") sc -= 8;
                    if (shot && s.grid.heights != null) sc -= Grid.ElevationBonus(s.grid, t, nearest.pos) * 4;
                }
                else
                {
                    var adjacent = heroes.FindAll(h => Combat.Adjacent(s, t, h.pos));
                    sc += adjacent.Count > 0 ? 0 : 200 + near;
                    if (role == "bone_thrall" || role == "goblin_skirmisher")
                        foreach (var h in adjacent) sc -= 3 * PackAround(creatures, id, e.faction, h, role == "bone_thrall");
                    if (role == "orc_raider")
                        foreach (var h in adjacent) sc -= (h.hp ?? 0) < (h.maxHp ?? 0) ? 5 : 0;
                    if (role == "poltergeist_blade_swarm")
                        foreach (var h in adjacent) sc -= TacticsCommon.Caster(h) ? 6 : 0;
                    if (role == "cult_initiate" || role == "road_bandit")
                        foreach (var h in adjacent) { sc -= (h.hp ?? 0) < (h.maxHp ?? 0) ? 4 : 0; sc -= TacticsCommon.Caster(h) ? 3 : 0; }
                    if (role == "ossuary_shield_guard" || role == "army_deserter")
                        foreach (var f in creatures)
                            if (f.faction == e.faction && !f.dead && (f.archetype == "crypt_longbowman" || f.archetype == "bandit_archer" || f.archetype == "cult_initiate"))
                                sc -= Grid.Span(t, f.pos) <= 2 ? 2 : 0;
                }
                return sc;
            }
            double here = Goal(e.pos);
            var best = PickTile(s, id, moveLeft, Goal, true);
            // walled off and nowhere within one move to strike from: take the way round, which can lead away first
            if (here >= 100 && heroes.TrueForAll(h => !Los.CanReach(s, e.pos, h.pos)) && (best == null || Goal(best.Value) >= 100))
            {
                var round = WayRound(s, id, heroes, moveLeft);
                if (round != null) return new In.Move { entity = id, to = round.Value };
            }
            if (best == null || Goal(best.Value) >= here) return FaceEnd(s, e, end);
            return new In.Move { entity = id, to = best.Value };
        }

        /// <summary>This turn's stretch of the shortest route to a spot beside any hero, or null when there is none.</summary>
        private static Tile? WayRound(EngineState s, string id, List<Entity> heroes, double moveLeft)
        {
            PathResult shortest = null;
            foreach (var h in heroes)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var t = new Tile(h.pos.x + dx, h.pos.y + dy);
                        if ((dx == 0 && dy == 0) || !Combat.Adjacent(s, t, h.pos) || !Pathfinding.CanStand(s, id, t)) continue;
                        var p = Pathfinding.FindPath(s, id, t);
                        if (p != null && (shortest == null || p.cost < shortest.cost)) shortest = p;
                    }
            if (shortest == null) return null;
            var from = s.E(id).pos;
            var cut = Pathfinding.TrimPath(s, id, from, shortest.path, moveLeft - 0.01);
            return cut.Count > 0 && Pathfinding.PathCost(s, from, cut) > 0.05 ? cut[cut.Count - 1] : (Tile?)null;
        }

        private static int PackAround(IReadOnlyList<Entity> creatures, string id, string faction, Entity hero, bool undeadOnly = true)
        {
            int n = 0;
            foreach (var o in creatures)
                if (o.id != id && (!undeadOnly || o.undead) && !o.dead && o.faction == faction && Grid.Span(o.pos, hero.pos) <= 1) n++;
            return n;
        }

        private static double TargetScore(EngineState s, Entity e, Entity h, string role, Blockers opaque, IReadOnlyList<Entity> creatures)
        {
            double sc = Combat.PreviewAttack(s, e.id, h.id, null, opaque, creatures).chance * 10;
            if (Conditions.Has(h, "downed")) sc -= 6;
            if ((h.hp ?? 0) <= (h.maxHp ?? 0) / 2.0) sc += role == "orc_raider" ? 6 : 3;
            bool caster = TacticsCommon.Caster(h);
            if ((role == "cult_initiate" || role == "road_bandit") && caster) sc += 3;
            // fliers and shooters hunt the back line
            if ((role == "poltergeist_blade_swarm" || role == "gloom_wisp_lantern" || role == "crypt_longbowman" || role == "bandit_archer" || role == "cult_cinder_priest") && caster) sc += 4;
            if (role == "bone_thrall" || role == "goblin_skirmisher") sc += PackAround(creatures, e.id, e.faction, h, role == "bone_thrall");
            return sc;
        }

        /// <summary>Best reachable tile by score; with `pathCost`, hazards crossed on the way count too.</summary>
        private static Tile? PickTile(EngineState s, string id, double budget, Func<Tile, double> score, bool pathCost = false)
        {
            var scored = new List<(Tile at, double sc)>();
            foreach (var (t, cost) in TacticsCommon.Reach(s, id, budget))
                if (cost > 0) scored.Add((t, score(t) + cost * 0.01));
            var cands = Sorting.Stable(scored, (a, b) =>
            {
                int c = a.sc.CompareTo(b.sc);
                if (c != 0) return c;
                c = a.at.y.CompareTo(b.at.y);
                return c != 0 ? c : a.at.x.CompareTo(b.at.x);
            });
            if (!pathCost) return cands.Count > 0 ? cands[0].at : (Tile?)null;
            Tile? best = null;
            double bestScore = 0;
            for (int i = 0; i < cands.Count && i < 6; i++)
            {
                var p = Pathfinding.FindPath(s, id, cands[i].at);
                if (p == null) continue;
                double sc = cands[i].sc;
                for (int k = 0; k < p.path.Count - 1; k++) sc += HazardAt(s, p.path[k]);
                if (best == null || sc < bestScore) { best = cands[i].at; bestScore = sc; }
            }
            return best;
        }

        /// <summary>A Shield-Wall bearer squares its shield toward the nearest hero before ending its turn.</summary>
        private static Intent FaceEnd(EngineState s, Entity e, Intent end)
        {
            if (e.classKit == null || !e.classKit.abilities.Contains("shield_wall")) return end;
            Entity nearest = null;
            foreach (var h in s.entities.Values)
                if (h.faction == "party" && Entities.IsCreature(h) && !h.dead && !Conditions.Has(h, "shade")
                    && (nearest == null || Grid.Span(e.pos, h.pos) < Grid.Span(e.pos, nearest.pos))) nearest = h;
            if (nearest == null) return end;
            int f = Entities.FacingFromDelta(nearest.pos.x - e.pos.x, nearest.pos.y - e.pos.y, e.facing);
            return f != Entities.Heading(e) ? new In.Face { entity = e.id, facing = f } : end;
        }
    }
}
