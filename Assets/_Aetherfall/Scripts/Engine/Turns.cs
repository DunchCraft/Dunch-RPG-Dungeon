// The dual-mode turn machine: free roam <-> tactical, seeded initiative, surprise, turn order, delay and the universal
// basic actions. Everything goes out through a Sim.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Turns
    {
        /// <summary>still takes turns: living monsters; heroes even when downed or a Shade</summary>
        private static bool Alive(EngineState s, string id)
        {
            var e = s.E(id);
            return e != null && e.faction != "neutral" && !e.dead && (e.faction == "party" || (e.hp ?? 1) > 0);
        }

        private static List<Mod> InitiativeMods(Entity e)
        {
            var mods = new List<Mod>();
            if (TalentRules.Has(e, "clr_ay_1")) mods.Add(new Mod("Vigilant Shepherd", 2));
            mods.Add(new Mod("DEX", Stats.Mod(e, "DEX")));
            return mods;
        }

        /// <summary>
        /// Everyone takes part: all living creatures in the party's part of the dungeon. Hostiles not yet ALERT become ALERT;
        /// with `ambush`, those who were UNAWARE are surprised.
        /// </summary>
        public static void StartCombat(Sim sim, string cause, bool ambush = false)
        {
            var s = sim.s;
            if (s.mode == "tactical") return;
            // only those in the party's part of the dungeon (closed doors separate rooms) join, plus anyone already alert
            var region = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in s.entities.Values)
                if (p.faction == "party" && Entities.IsCreature(p) && !p.dead)
                    foreach (var k in Rooms.FloodFill(s.grid, p.pos, null, doorsBlock: true).Ordered) region.Add(k);
            // out of doors there are no doors to shut a camp away: a band joins only if the fight has reached it
            var reached = Bands.Reached(sim);
            var ids = new List<string>();
            foreach (var id in s.entities.Keys)
            {
                var e = s.entities[id];
                if (id == s.parley?.npcId || !Entities.IsCreature(e) || !Alive(s, id)) continue;
                var band = Bands.Of(e);
                if (e.faction == "party" || e.awareness == "ALERT" || (band == null ? region.Contains(Str.Key(e.pos)) : reached.Contains(band))) ids.Add(id);
            }
            if (!ids.Exists(id => s.entities[id].faction == "hostile")) return;
            var surprised = new List<string>();
            foreach (var id in ids)
            {
                var e = s.entities[id];
                if (!Awareness.IsWatcher(e)) continue;
                if (ambush && (e.awareness ?? "UNAWARE") == "UNAWARE") surprised.Add(id);
                if (e.awareness != "ALERT") sim.Emit(new Ev.AwarenessChanged { entity = id, awareness = "ALERT", cause = cause });
            }
            sim.Emit(new Ev.ModeChanged { mode = "tactical" });
            if (s.turn.active != null) sim.Emit(new Ev.TurnEnded { entity = s.turn.active });
            var order = new List<InitEntry>();
            foreach (var id in ids)
            {
                var e = s.entities[id];
                var c = Stats.D20Check(sim.rng, new CheckSpec { actor = id, kind = "initiative", what = "Initiative", mods = InitiativeMods(e), ruleTag = "Initiative: d20 + DEX (ties: DEX score, then id)" });
                sim.Emit(new Ev.CheckRolled { check = c });
                order.Add(new InitEntry { id = id, total = c.total, dex = Stats.Of(e).DEX });
            }
            order.Sort((a, b) => a.total != b.total ? b.total - a.total : a.dex != b.dex ? b.dex - a.dex : string.CompareOrdinal(a.id, b.id));
            sim.Emit(new Ev.InitiativeRolled { order = order, surprised = surprised });
            // Guile starts each fight at 1 (2 if the party sprang an ambush); encounter pools refill
            foreach (var id in ids)
            {
                var k = s.entities[id].classKit;
                if (k == null) continue;
                foreach (var name in k.pools.KeyList())
                {
                    var p = k.pools[name];
                    int cur = name == "guile" ? Math.Min(p.max, (ambush ? 2 : 1) + (p.max >= 4 ? 1 : 0)) : p.refresh == "encounter" ? p.max : p.cur;
                    if (cur != p.cur) sim.Emit(new Ev.PoolSet { entity = id, pool = name, cur = cur });
                }
            }
            sim.Emit(new Ev.RoundStarted { round = 1 });
            BeginTurnAt(sim, 0);
        }

        private static void BeginTurnAt(Sim sim, int idx, int depth = 0)
        {
            var s = sim.s;
            int n = s.initiative.Count;
            if (n == 0 || depth > n * 2) return;
            int i = idx;
            for (int k = 0; k <= n; k++, i++)
            {
                if (i >= n)
                {
                    i = 0;
                    sim.Emit(new Ev.RoundStarted { round = s.round + 1 });
                    if (HasTimedSurfaces(s)) sim.Emit(new Ev.SurfacesTicked());
                }
                var id = s.initiative[i].id;
                if (!Alive(s, id)) continue;
                var e = s.entities[id];
                bool outOfIt = Conditions.Has(e, "downed") || Conditions.Has(e, "shade");
                bool pinned = outOfIt || Conditions.Has(e, "restrained");
                int slow = (Conditions.Has(e, "slowed") ? 1 : 0) + (Conditions.Has(e, "crippled") ? 2 : 0) + (Conditions.Has(e, "chilled") ? 2 : 0);
                sim.Emit(new Ev.TurnStarted
                {
                    entity = id, move = pinned ? 0 : Math.Max(1, Stats.EffectiveMove(e) - slow),
                    skipped = e.surprised || Conditions.Has(e, "stunned") || Conditions.Has(e, "downed"),
                });
                var kit = s.entities[id].classKit;
                if (kit != null && (e.faction == "party" || (kit.cooldowns?.Count ?? 0) > 0) && kit.tickedRound != s.round) sim.Emit(new Ev.CooldownsTicked { entity = id });
                Auras.TurnStart(sim, id);
                if (s.mode != "tactical") return;
                bool cannotAct = Conditions.OnTurnStart(sim, id);
                if (s.mode != "tactical") return; // the turn-start effects ended the fight
                if (cannotAct) EndTurn(sim, depth + 1);
                return;
            }
        }

        private static bool HasTimedSurfaces(EngineState s)
        {
            if (s.clouds.Count > 0) return true;
            foreach (var v in s.surfaces.Values)
                if (v.turnsLeft > 0) return true;
            return false;
        }

        public static void EndTurn(Sim sim, int depth = 0)
        {
            var s = sim.s;
            var active = s.turn.active;
            if (active != null)
            {
                Auras.SummonsAct(sim, active);
                Auras.OozeTrail(sim, active);
                Conditions.OnTurnEnd(sim, active);
            }
            if (s.mode != "tactical") { sim.Emit(new Ev.TurnEnded { entity = active }); return; }
            int idx = s.initiative.FindIndex(i => i.id == active);
            sim.Emit(new Ev.TurnEnded { entity = active });
            JoinLateComers(sim);
            Combat.CheckCombatOver(sim);
            if (s.mode != "tactical") return;
            BeginTurnAt(sim, idx + 1, depth);
        }

        /// <summary>Guards who turned ALERT after initiative was rolled roll in and join at the end.</summary>
        public static void JoinLateComers(Sim sim)
        {
            var s = sim.s;
            var late = new List<string>();
            foreach (var id in s.entities.Keys)
            {
                var e = s.entities[id];
                if (Awareness.IsWatcher(e) && e.awareness == "ALERT" && !s.initiative.Exists(i => i.id == id)) late.Add(id);
            }
            if (late.Count == 0) return;
            var order = s.initiative.ConvertAll(o => o.Copy());
            foreach (var id in late)
            {
                var e = s.entities[id];
                var c = Stats.D20Check(sim.rng, new CheckSpec { actor = id, kind = "initiative", what = "Initiative", mods = InitiativeMods(e), ruleTag = "Joining a fight already under way: rolls in at the end of the order" });
                sim.Emit(new Ev.CheckRolled { check = c });
                order.Add(new InitEntry { id = id, total = c.total, dex = Stats.Of(e).DEX });
            }
            sim.Emit(new Ev.InitiativeDelayed { entity = late[0], order = order });
        }

        public static void DelayTurn(Sim sim)
        {
            var s = sim.s;
            var id = s.turn.active;
            if (s.mode != "tactical" || id == null) { sim.Reject("DELAY_TURN", "only during your combat turn"); return; }
            var r = s.turn.res[id];
            var e = s.entities[id];
            if (r.action < 1 || r.bonus < 1 || s.turn.moveLeft.Get(id) < Stats.EffectiveMove(e)) { sim.Reject("DELAY_TURN", "you already acted this turn"); return; }
            int i = s.initiative.FindIndex(x => x.id == id);
            if (i < 0 || i >= s.initiative.Count - 1) { sim.Reject("DELAY_TURN", "already last this round"); return; }
            var order = s.initiative.ConvertAll(x => x.Copy());
            var me = order[i];
            order.RemoveAt(i);
            order.Insert(i + 1, me);
            sim.Emit(new Ev.TurnEnded { entity = id });
            sim.Emit(new Ev.InitiativeDelayed { entity = id, order = order });
            BeginTurnAt(sim, i);
        }

        public static void EndCombat(Sim sim, bool force = false)
        {
            var s = sim.s;
            if (s.mode != "tactical") { sim.Reject("END_COMBAT", "not in combat"); return; }
            int alert = 0;
            foreach (var e in s.entities.Values)
                if (Awareness.IsWatcher(e) && e.awareness == "ALERT") alert++;
            if (alert > 0 && !force) { sim.Reject("END_COMBAT", $"{Str.Num(alert)} enemies are still alert"); return; }
            if (s.turn.active != null) sim.Emit(new Ev.TurnEnded { entity = s.turn.active });
            sim.Emit(new Ev.ModeChanged { mode = "free_roam" });
        }

        /// <summary>action: dash, disengage, dodge, hide, ready or torch.</summary>
        public static void BasicAction(Sim sim, string id, string action, bool viaBonus = false)
        {
            var s = sim.s;
            var e = s.E(id);
            void Reject(string reason) => sim.Reject("USE_BASIC_ACTION", reason);
            if (e == null) { Reject("no such entity"); return; }
            bool tactical = s.mode == "tactical";
            if (Conditions.IsOut(e) || Conditions.Has(e, "stunned")) { Reject($"{e.name} can't do that now"); return; }
            if (action == "hide" && e.hidden) { sim.Emit(new Ev.HiddenChanged { entity = id, hidden = false }); return; } // leaving stealth is free
            if (action == "torch")
            {
                // a free object interaction: light or douse a carried light
                if (e.light == null) { Reject($"{e.name} carries no light"); return; }
                if (tactical && (s.turn.active != id || (s.turn.res.Get(id)?.freeInteract ?? 0) < 1)) { Reject("no free interaction left"); return; }
                sim.Emit(new Ev.LightToggled { entity = id, on = e.lightOff });
                return;
            }
            if (tactical)
            {
                if (s.turn.active != id) { Reject("not your turn"); return; }
                var r = s.turn.res.Get(id);
                if ((r == null ? 0 : viaBonus ? r.bonus : r.action) < 1) { Reject(viaBonus ? "no bonus action left this turn" : "no action left this turn"); return; }
            }
            else if (action != "hide") { Reject($"{action} only matters in combat"); return; }
            if (action == "hide")
            {
                var ctx = Awareness.Context(s);
                var watchers = new List<Entity>();
                foreach (var w in s.entities.Values)
                    if (Awareness.IsWatcher(w)) watchers.Add(w);
                var clear = watchers.Find(o => Awareness.SightOf(s, o, e.pos, ctx) == "bright");
                if (clear != null) { Reject($"{clear.name} has clear sight of you — break line of sight or leave bright light"); return; }
                if (e.light != null && !e.lightOff) { Reject($"douse {e.name}'s torch first — you can't hide holding a light"); return; }
                var c = Stats.D20Check(sim.rng, new CheckSpec { actor = id, kind = "skill", what = "Stealth", mods = Stats.SkillMods(e, "stealth"), ruleTag = "Hide: your Stealth total is what watchers must beat" });
                sim.Emit(new Ev.CheckRolled { check = c });
                sim.Emit(new Ev.BasicAction { entity = id, action = action, viaBonus = viaBonus });
                // anyone already glimpsing you (obscured sight) contests the new roll right away
                bool failed = false;
                foreach (var o in watchers)
                {
                    var d = Awareness.Detail(s, o, e.pos, ctx);
                    if (d.sight != "dim") continue;
                    var r = Awareness.ContestStealth(sim, o.id, id, c.total, d, "Hiding in view: passive Perception vs your Stealth");
                    if (r == null) continue;
                    failed = true;
                    if (r.awareness != (o.awareness ?? "UNAWARE"))
                        sim.Emit(new Ev.AwarenessChanged { entity = o.id, awareness = r.awareness, investigateTile = r.awareness == "SUSPICIOUS" ? e.pos : (Tile?)null, cause = r.spotted ? $"saw {e.name} try to hide" : "glimpsed movement" });
                    if (r.spotted && s.mode == "free_roam") { StartCombat(sim, $"{e.name} was seen trying to hide"); return; }
                }
                if (!failed) sim.Emit(new Ev.HiddenChanged { entity = id, hidden = true, stealth = c.total });
                return;
            }
            sim.Emit(new Ev.BasicAction { entity = id, action = action, viaBonus = viaBonus, extraMove = action == "dash" ? Stats.EffectiveMove(e) : 0 });
        }
    }
}
