// The interruption stepper. A walk is sampled every 0.2 units along its straight legs, so anything that stops it does so
// at the exact spot. At every sample, in order:
//   1. opportunity attacks for leaving an enemy's reach      (tactical only; Disengage and hiding avoid them)
//   2. passive Perception lookahead for traps and secret walls within 2.2 units (once per hero per thing)
//        -> a newly seen trap on the rest of the route halts the hero where he stands, move intact
//   3. entering a cell with an armed trap: it fires, DEX save, damage, noise, and the move ends there
//   4. watchers re-evaluate the mover at the new spot (cones, light, Stealth): being spotted ends the move and,
//      out of combat, starts it.
// Every roll goes out as a CHECK_ROLLED event with its full arithmetic.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class PlanLeg
    {
        public Tile to;
        public List<Tile> path;
        public double cost;
    }

    /// <summary>An enemy who gets a free swing, and where the mover stands as they slip out of its reach.</summary>
    public struct Provocation { public string by; public Tile at; }

    public sealed class PlanEval
    {
        public List<PlanLeg> legs = new List<PlanLeg>();
        public double total, budget;
        public bool fitsBudget, reachable;
        public List<Tile> autoTrimmedSteps = new List<Tile>();
        public int autoTrimmedWaypoints;
        public List<Tile> partialCommitSteps = new List<Tile>();
        public string breakdown;
    }

    public static class Stepper
    {
        /// <summary>melee reach, how close a hidden thing must be to be noticed, and how finely a walk is sampled</summary>
        public const double Melee = 1.45, Notice = 2.2, Sample = 0.2;
        private const int Footstep = 3;

        /// <summary>The spots a straight leg is checked at, ending exactly on its corner.</summary>
        public static List<Tile> Samples(Tile a, Tile b)
        {
            int n = Math.Max(1, (int)Math.Ceiling(a.Dist(b) / Sample - 1e-6));
            var list = new List<Tile>(n);
            for (int k = 1; k < n; k++) list.Add(new Tile(Quantize.Round2(a.x + (b.x - a.x) * k / n), Quantize.Round2(a.y + (b.y - a.y) * k / n)));
            list.Add(b);
            return list;
        }

        /// <summary>May `o` make an opportunity attack on this mover at all, right now?</summary>
        private static bool Threatens(EngineState s, Entity mover, Entity o) =>
            o != null && o.id != mover.id && Entities.IsCreature(o) && (o.hp ?? 1) > 0 && Entities.Relation(mover, o) == "enemy"
            && !(o.surprised || (Awareness.IsWatcher(o) && o.awareness != "ALERT") || o.attack == null || (o.attack.range ?? 0) != 0 || Conditions.IsOut(o) || Conditions.Has(o, "stunned") || o.dead)
            && (s.turn.res.Get(o.id) ?? Resources.Fresh()).reaction >= 1;

        private static bool LeavesReach(EngineState s, Tile cur, Tile next, Entity o) =>
            cur.Dist(o.pos) <= Melee && next.Dist(o.pos) > Melee && Los.CanReach(s, cur, o.pos);

        private static bool Provokable(EngineState s, Entity mover) =>
            s.mode == "tactical" && !mover.hidden && !(s.turn.res.Get(mover.id)?.disengaged ?? false);

        /// <summary>Who would get an opportunity attack if the mover walked this path. The same rule the walk applies.</summary>
        public static List<Provocation> Provocations(EngineState s, string moverId, IList<Tile> path)
        {
            var found = new List<Provocation>();
            var mover = s.E(moverId);
            if (mover == null || !Provokable(s, mover)) return found;
            var cur = mover.pos;
            var from = cur;
            foreach (var corner in path)
            {
                foreach (var next in Samples(from, corner))
                {
                    foreach (var id in s.entities.KeyList())
                    {
                        var o = s.E(id);
                        if (Threatens(s, mover, o) && !found.Exists(f => f.by == id) && LeavesReach(s, cur, next, o)) found.Add(new Provocation { by = id, at = cur });
                    }
                    cur = next;
                }
                from = corner;
            }
            return found;
        }

        private static Entity TrapAt(EngineState s, Tile t)
        {
            foreach (var e in s.entities.Values)
                if (e.trap != null && e.trap.armed && Entities.Footprint(e).Exists(p => p == t)) return e;
            return null;
        }

        /// <summary>Walk the path, stopping wherever something interrupts. Returns why it stopped, or null.</summary>
        public static string ExecuteMove(Sim sim, string moverId, List<Tile> path, int? stride = null)
        {
            var old = sim.s.entities[moverId].glimpsedBy;
            // watcher -> distance walked when it only got a glimpse
            var warned = new SMap<double>();
            if (stride != null && stride != 0 && old != null)
                foreach (var kv in old) warned[kv.Key] = -kv.Value;
            var walk = new Walk(sim, moverId, path, warned);
            var stop = walk.Run();
            if (stride != null && stop == null && warned.Count > 0)
            {
                var by = new SMap<double>();
                foreach (var kv in warned) by[kv.Key] = Quantize.Round2(walk.walked - kv.Value);
                sim.Emit(new Ev.Glimpsed { entity = moverId, by = by });
            }
            else if (old != null) sim.Emit(new Ev.Glimpsed { entity = moverId });
            return stop;
        }

        /// <summary>One walk: the corners not yet reported and where the mover really is.</summary>
        private sealed class Walk
        {
            private readonly Sim sim;
            private readonly string moverId;
            private readonly List<Tile> path;
            private readonly SMap<double> warned;
            public double walked;
            private List<Tile> corners = new List<Tile>();
            private Tile segStart, here;

            public Walk(Sim sim, string moverId, List<Tile> path, SMap<double> warned)
            {
                this.sim = sim;
                this.moverId = moverId;
                this.path = path;
                this.warned = warned;
                segStart = sim.s.entities[moverId].pos;
                here = segStart;
            }

            private bool Moved => here != segStart || corners.Count > 0;

            /// <summary>Report the stretch walked so far: its corners, ending exactly where the mover is now.</summary>
            private void Flush(string stop = null)
            {
                if (!Moved && stop == null) return;
                var walk = new List<Tile>();
                if (Moved)
                {
                    walk.AddRange(corners);
                    if (corners.Count == 0 || corners[corners.Count - 1] != here) walk.Add(here);
                }
                var s = sim.s;
                sim.Emit(new Ev.Moved { entity = moverId, path = walk, cost = s.turn.active == moverId ? Pathfinding.PathCost(s, segStart, walk) : 0, stoppedEarly = stop });
                corners = new List<Tile>();
                segStart = here;
            }

            /// <summary>Emit the walked segment before an event that happens at the mover's new tile.</summary>
            private void FlushBefore()
            {
                if (Moved) Flush();
            }

            /// <summary>A glimpse makes a guard wary; it takes another full pace in half-light before he is sure.</summary>
            private Detection Look(string watcher, string target, Sim view, SightCtx ctx)
            {
                var t = view.s.entities[target];
                if (warned.TryGetValue(watcher, out var g) && walked - g < 1 && Awareness.Detail(view.s, view.s.entities[watcher], t.pos, ctx).sight != "bright") return null;
                var res = Awareness.Detect(view, watcher, target, ctx);
                if (res != null && !res.spotted) warned[watcher] = walked;
                return res;
            }

            /// <summary>Detection reads the mover's position (and, for a guard, where he looks) from the state; the step may not be flushed yet.</summary>
            private Sim WithPos(Tile pos, double? look = null)
            {
                var e = sim.s.entities[moverId];
                if (look == null && e.pos == pos) return sim;
                var at = e.At(pos);
                if (look != null) Entities.TurnTo(at, look.Value);
                return new SimView(sim, sim.s.With(at));
            }

            public string Run()
            {
                var s = sim.s;
                bool isParty = s.entities[moverId].faction == "party";
                SightCtx sight = null;
                for (int i = 0; i < path.Count; i++)
                {
                    foreach (var next in Samples(i > 0 ? path[i - 1] : segStart, path[i]))
                    {
                        var mover = s.entities[moverId];
                        var cur = here;
                        bool final = i == path.Count - 1 && next == path[i];
                        Tile ca = cur.Cell, cb = next.Cell;
                        bool entered = ca != cb;

                        // 1. opportunity attacks for leaving reach
                        if (Provokable(s, mover))
                        {
                            foreach (var id in s.entities.KeyList())
                            {
                                var o = s.E(id);
                                if (!Threatens(s, mover, o) || !LeavesReach(s, cur, next, o)) continue;
                                Flush();
                                var m = s.entities[moverId];
                                var w = Combat.WeaponOf(o);
                                var mods = new List<Mod> { new Mod("Attack bonus", w.bonus) };
                                mods.AddRange(Combat.AttackTalentMods(o, m, false));
                                var c = Stats.D20Check(sim.rng, new CheckSpec
                                {
                                    actor = o.id, kind = "attack", what = $"{w.label} (opportunity attack)", mods = mods, dc = Stats.Ac(m), targetId = moverId,
                                    adv = (s.turn.res.Get(moverId)?.dodging ?? false) ? "dis" : "normal", ruleTag = "Opportunity attack: leaving reach without Disengage (uses the Reaction)",
                                });
                                if (c.die == 19 && TalentRules.Has(o, "ftr_em_2")) c.outcome = "crit_success";
                                sim.Emit(new Ev.CheckRolled { check = c });
                                bool hit = c.Passed;
                                int dmg = hit ? Stats.RollDice(sim.rng, w.damage, c.outcome == "crit_success") + Combat.HobbledBonus(o, m) : 0;
                                sim.Emit(new Ev.OpportunityAttack { attacker = o.id, target = moverId, hit = hit, damage = dmg });
                                if (hit && dmg > 0) Combat.DealDamage(sim, moverId, dmg, w.type ?? "slashing", o.id, new DamageOpts { crit = c.outcome == "crit_success" });
                                var mm = s.entities[moverId];
                                if ((mm.hp ?? 1) <= 0 || mm.dead || Conditions.Has(mm, "downed")) { Flush("downed"); return "downed"; }
                            }
                        }

                        // 2. passive Perception lookahead (heroes only)
                        if (isParty)
                        {
                            var m = s.entities[moverId];
                            foreach (var id in s.entities.KeyList())
                            {
                                var tr = s.E(id);
                                var t = tr?.trap;
                                if (t == null || !t.armed || t.revealed || t.rolledBy.Contains(moverId)) continue;
                                Tile? near = null;
                                foreach (var p in Entities.Footprint(tr))
                                    if (cur.Dist(p) <= Notice && Los.HasLineOfSight(s, cur, p)) { near = p; break; }
                                if (near == null) continue;
                                var lvl = Lighting.Perceived(Awareness.Context(WithPos(cur).s).At(near.Value), m.At(cur), near.Value);
                                if (lvl == "dark") continue;
                                Flush();
                                var c = Stats.D20Check(sim.rng, new CheckSpec
                                {
                                    actor = moverId, kind = "skill", what = "Perception", mods = Stats.SkillMods(m, "perception"), dc = t.detectDC, targetId = id,
                                    adv = lvl == "dim" ? "dis" : "normal", ruleTag = "Trap lookahead: Perception within 2 tiles (once per hero per trap)",
                                });
                                sim.Emit(new Ev.CheckRolled { check = c });
                                sim.Emit(new Ev.SearchRolled { by = moverId, trap = id });
                                if (c.Passed)
                                {
                                    sim.Emit(new Ev.TrapRevealed { trap = id, by = moverId });
                                    Combat.PoolAdd(sim, moverId, "guile", 1);
                                    bool ahead = false;
                                    var cells = Entities.Footprint(tr);
                                    for (int n = i; n < path.Count && !ahead; n++)
                                    {
                                        var a = n > i ? path[n - 1] : cur;
                                        var b = path[n];
                                        ahead = cells.Exists(q => Navigation.CrossesCell(a, b, q.x, q.y));
                                    }
                                    if (ahead) { Flush("spotted_trap"); return "spotted_trap"; }
                                }
                            }
                            foreach (var k in s.grid.edges.KeyList())
                            {
                                var sec = s.grid.edges[k].secret;
                                if (sec == null || sec.found || (sec.rolledBy != null && sec.rolledBy.Contains(moverId))) continue;
                                var parts = k.Split(',');
                                var a = new Tile(int.Parse(parts[0]), int.Parse(parts[1]));
                                var b = parts[2] == "E" ? new Tile(a.x + 1, a.y) : new Tile(a.x, a.y + 1);
                                if (Math.Min(cur.Dist(a), cur.Dist(b)) > Notice) continue;
                                var side = cur.Dist(a) <= cur.Dist(b) ? a : b;
                                if (!Los.HasLineOfSight(s, cur, side)) continue;
                                Flush();
                                var c = Stats.D20Check(sim.rng, new CheckSpec
                                {
                                    actor = moverId, kind = "skill", what = "Perception", mods = Stats.SkillMods(m, "perception"), dc = sec.dc,
                                    ruleTag = "Secret wall lookahead: Perception within 2 tiles (once per hero)",
                                });
                                sim.Emit(new Ev.CheckRolled { check = c });
                                sim.Emit(new Ev.SearchRolled { by = moverId, edge = k });
                                if (c.Passed) sim.Emit(new Ev.EdgeRevealed { x = (int)a.x, y = (int)a.y, dir = parts[2] });
                            }
                        }

                        // 3. step in; armed traps fire (heroes only; monsters know their own traps)
                        walked += cur.Dist(next);
                        here = next;
                        if (!isParty && Auras.WouldTrigger(sim, moverId, cur, next))
                        {
                            Flush();
                            if (Auras.OnEnter(sim, moverId, cur, next)) return "downed";
                            if (!final) { Flush("budget"); return "budget"; } // slowed: the rest of the walk is planned again
                        }
                        var trapEntity = isParty && entered ? TrapAt(s, cb) : null;
                        if (trapEntity != null)
                        {
                            Flush("trap");
                            var t = trapEntity.trap;
                            var m = s.entities[moverId];
                            sim.Emit(new Ev.TrapTriggered { trap = trapEntity.id, entity = moverId });
                            var c = Stats.D20Check(sim.rng, new CheckSpec
                            {
                                actor = moverId, kind = "save", what = "DEX save", mods = Stats.SaveMods(m, "DEX", sim.s), dc = t.saveDC, targetId = trapEntity.id,
                                ruleTag = $"{t.kind} trap: DEX save, half damage on a success",
                            });
                            sim.Emit(new Ev.CheckRolled { check = c });
                            int full = Stats.RollDice(sim.rng, t.damage);
                            int dmg = c.Passed ? full / 2 : full;
                            if (dmg > 0) Combat.DealDamage(sim, moverId, dmg, "piercing", trapEntity.id, new DamageOpts { note = $"{t.kind} trap" });
                            if (!c.Passed && t.status != null) Conditions.Add(sim, moverId, t.status, null, trapEntity.id);
                            var alerted = Awareness.ProcessNoise(sim, next, t.noise, $"{t.kind} trap");
                            if (alerted.Count > 0 && s.mode == "free_roam") Turns.StartCombat(sim, "trap noise");
                            return "trap";
                        }
                        // 3b. hazardous ground: fire, electrified water, ice (slip); water puts out burning
                        var sf = entered ? Surfaces.At(s, next) : null;
                        if (sf != null && sf.kind != "oil")
                        {
                            Flush();
                            var r = Surfaces.EnterTile(sim, moverId, next);
                            if (r != null) { Flush(r); return r; }
                        }

                        // 4. watchers re-evaluate at the new tile
                        var view = WithPos(next, isParty ? (double?)null : Entities.HeadingOf(next.x - cur.x, next.y - cur.y, Entities.Heading(mover)));
                        if (sight == null || entered || (mover.light != null && !mover.lightOff)) sight = Awareness.Context(view.s);
                        var ctx = sight;
                        bool spotted = false;
                        var callers = new List<Caller>();
                        if (isParty)
                        {
                            foreach (var id in s.entities.KeyList())
                            {
                                var o = s.E(id);
                                if (o == null || !Awareness.IsWatcher(o)) continue;
                                var res = Look(id, moverId, view, ctx);
                                if (res == null) continue;
                                if (res.spotted && Parley.WillChallenge(s, id, o.pos, moverId, next)) { callers.Add(new Caller { npc = id, hero = moverId }); continue; }
                                var voice = res.spotted ? Parley.Spokesman(s, id, moverId, next) : null;
                                if (voice != null) { callers.Add(new Caller { npc = voice, hero = moverId }); continue; }
                                if (res.awareness != (o.awareness ?? "UNAWARE"))
                                {
                                    FlushBefore();
                                    sim.Emit(new Ev.AwarenessChanged
                                    {
                                        entity = id, awareness = res.awareness, investigateTile = res.awareness == "SUSPICIOUS" ? next : (Tile?)null,
                                        cause = res.spotted ? $"saw {s.entities[moverId].name}" : "glimpsed movement",
                                    });
                                }
                                if (res.spotted) spotted = true;
                            }
                        }
                        else if (Awareness.IsWatcher(s.entities[moverId]))
                        {
                            foreach (var id in s.entities.KeyList())
                            {
                                var p = s.E(id);
                                if (p == null || p.faction != "party" || !Entities.IsCreature(p)) continue;
                                var res = Look(moverId, id, view, ctx);
                                if (res == null) continue;
                                var me = s.entities[moverId];
                                if (res.spotted && Parley.WillChallenge(s, moverId, next, id, p.pos)) { callers.Add(new Caller { npc = moverId, hero = id }); continue; }
                                var voice = res.spotted ? Parley.Spokesman(s, moverId, id, p.pos) : null;
                                if (voice != null) { callers.Add(new Caller { npc = voice, hero = id }); continue; }
                                if (res.awareness != (me.awareness ?? "UNAWARE"))
                                {
                                    FlushBefore();
                                    sim.Emit(new Ev.AwarenessChanged
                                    {
                                        entity = moverId, awareness = res.awareness, investigateTile = res.awareness == "SUSPICIOUS" ? p.pos : (Tile?)null,
                                        cause = res.spotted ? $"saw {p.name}" : "glimpsed movement",
                                    });
                                }
                                if (res.spotted)
                                {
                                    spotted = true;
                                    if (p.hidden) sim.Emit(new Ev.HiddenChanged { entity = id, hidden = false });
                                }
                            }
                        }
                        // 4b. a disguised mimic: passive Perception 14 within 2 tiles notices it; stepping next to it springs the trap
                        if (isParty)
                        {
                            foreach (var id in s.entities.KeyList())
                            {
                                var mm = s.E(id);
                                if (mm == null || !mm.disguised || mm.dead) continue;
                                int d = Grid.Span(next, mm.pos);
                                if (d <= 2 && Stats.Passive(s.entities[moverId], "perception") >= 14) { FlushBefore(); Combat.RevealDisguised(sim, id, moverId); spotted = true; continue; }
                                if (d <= 1)
                                {
                                    FlushBefore();
                                    Combat.RevealDisguised(sim, id, moverId);
                                    Flush("spotted");
                                    Combat.WeaponAttack(sim, id, moverId, new AttackOpts { costAction = false, reaction = true, label = "Ambush bite", ruleTag = "Mimic ambush: the chest bites as you step close" });
                                    return "spotted";
                                }
                            }
                        }
                        // "Halt!": an undecided guard who can talk calls out before anyone draws, unless someone already raised the alarm
                        if (callers.Count > 0)
                        {
                            if (!spotted)
                            {
                                var probe = WithPos(next).s;
                                if (callers.Exists(c => Parley.Participants(probe, c.npc).Contains(c.hero)))
                                {
                                    Flush("challenged");
                                    Parley.Challenge(sim, callers);
                                    return "challenged";
                                }
                            }
                            FlushBefore();
                            var called = new List<string>();
                            foreach (var c in callers)
                                if (!called.Contains(c.npc)) called.Add(c.npc);
                            foreach (var id in called) sim.Emit(new Ev.AwarenessChanged { entity = id, awareness = "ALERT", cause = $"saw {s.entities[callers[0].hero].name}" });
                            spotted = true;
                        }
                        if (spotted)
                        {
                            if (isParty && s.entities[moverId].hidden) { FlushBefore(); sim.Emit(new Ev.HiddenChanged { entity = moverId, hidden = false }); }
                            Flush("spotted");
                            if (s.mode == "free_roam") Turns.StartCombat(sim, $"{s.entities[moverId].name} was spotted");
                            return "spotted";
                        }
                        // footsteps: an unhidden hero walking normally can be heard (only reported when someone reacts)
                        if (entered && isParty && s.mode == "free_roam" && !s.entities[moverId].hidden && Awareness.WouldHear(s, next, Footstep))
                        {
                            FlushBefore();
                            var alerted = Awareness.ProcessNoise(sim, next, Footstep, "footsteps", true);
                            if (alerted.Count > 0) { Flush("spotted"); Turns.StartCombat(sim, "footsteps"); return "spotted"; }
                        }
                        if (next == path[i]) corners.Add(next);
                    }
                }
                Flush();
                return null;
            }
        }

        private static KeySet KnownTraps(EngineState s, string faction)
        {
            var set = new KeySet();
            // everyone steers round burning, sparking and spiked ground when there is another way
            foreach (var kv in s.surfaces)
                if (kv.Value.kind == "fire" || kv.Value.kind == "electrified" || kv.Value.kind == "caltrops") set.Add(kv.Key);
            if (faction != "party") return set;
            foreach (var e in s.entities.Values)
                if (e.trap != null && e.trap.armed && e.trap.revealed)
                    foreach (var t in Entities.Footprint(e)) set.Add(Str.Key(t));
            return set;
        }

        /// <summary>A plan through several waypoints: what it costs, and what auto-trim or partial commit would walk.</summary>
        public static PlanEval Evaluate(EngineState s, string id, List<Tile> waypoints)
        {
            var e = s.E(id);
            double budget = s.turn.active == id ? s.turn.moveLeft.Get(id) : double.PositiveInfinity;
            var eval = new PlanEval { budget = budget, reachable = true };
            var pos = e.pos;
            double total = 0;
            foreach (var w in waypoints)
            {
                var view = s.With(e.At(pos));
                // route round traps the party already knows about; walk over them only if there is no other way
                var safe = Pathfinding.FindPath(view, id, w, avoid: KnownTraps(s, e.faction).Ordered);
                var direct = Pathfinding.FindPath(view, id, w);
                if (direct != null && !double.IsPositiveInfinity(budget) && total + direct.cost > budget) direct = Pathfinding.ReachPath(view, id, w, Quantize.Round2(budget - total)) ?? direct;
                var r = safe != null && (total + safe.cost <= budget || direct == null || total + direct.cost > budget) ? safe : direct;
                if (r == null) { eval.reachable = false; break; }
                eval.legs.Add(new PlanLeg { to = w, path = r.path, cost = r.cost });
                total = Quantize.Round2(total + r.cost);
                if (r.path.Count > 0) pos = r.path[r.path.Count - 1];
            }
            // auto-trim: drop trailing waypoints until the rest fits; commit partial: walk the full route as far as it fits
            double acc = 0;
            foreach (var l in eval.legs)
            {
                if (Quantize.Round2(acc + l.cost) > budget) break;
                acc = Quantize.Round2(acc + l.cost);
                eval.autoTrimmedWaypoints++;
                eval.autoTrimmedSteps.AddRange(l.path);
            }
            var full = new List<Tile>();
            foreach (var l in eval.legs) full.AddRange(l.path);
            eval.partialCommitSteps = Pathfinding.TrimPath(s, id, e.pos, full, budget);
            var parts = new List<string>();
            for (int i = 0; i < eval.legs.Count; i++) parts.Add($"leg {Str.Num(i + 1)}: {Feet(eval.legs[i].cost)}");
            eval.breakdown = string.Join(" · ", parts) + $" = {Feet(total)}{(double.IsPositiveInfinity(budget) ? "" : $" of {Feet(budget)}")}";
            eval.total = total;
            eval.fitsBudget = eval.reachable && total <= budget;
            return eval;
        }

        /// <summary>1 unit = 5 ft</summary>
        public static string Feet(double units) => double.IsPositiveInfinity(units) ? "Infinity ft" : $"{Str.Num(Quantize.RoundHalfUp(units * 5))} ft";
    }
}
