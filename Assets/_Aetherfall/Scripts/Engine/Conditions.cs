// Conditions: queries and changes, advantage bookkeeping, and the turn-start and turn-end ticks.
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    /// <summary>Any number of advantage and disadvantage sources cancel to a straight roll.</summary>
    public sealed class AdvState
    {
        public readonly List<string> adv = new List<string>();
        public readonly List<string> dis = new List<string>();
        public string Resolve() => adv.Count > 0 && dis.Count == 0 ? "adv" : dis.Count > 0 && adv.Count == 0 ? "dis" : "normal";
        /// <summary>The reasons as zero-value modifier lines, so the "Why?" card shows them.</summary>
        public List<Mod> Lines()
        {
            var list = new List<Mod>();
            foreach (var r in adv) list.Add(new Mod($"Advantage — {r}", 0));
            foreach (var r in dis) list.Add(new Mod($"Disadvantage — {r}", 0));
            return list;
        }
    }

    public static class Conditions
    {
        public static bool Has(Entity e, string id)
        {
            if (e?.conditions == null) return false;
            foreach (var c in e.conditions)
                if (c.id == id) return true;
            return false;
        }
        public static bool IsOut(Entity e) => e.dead || Has(e, "downed") || Has(e, "shade");
        /// <summary>can take ordinary actions this turn</summary>
        public static bool CanAct(Entity e) => !IsOut(e) && !Has(e, "stunned");

        public static void Add(Sim sim, string id, string c, int? turnsLeft = null, string sourceId = null)
        {
            var e = sim.s.E(id);
            if (e == null || e.dead) return;
            var cur = e.conditions?.Find(x => x.id == c);
            if (cur != null && (turnsLeft == null || (cur.turnsLeft ?? int.MaxValue) >= turnsLeft)) return;
            sim.Emit(new Ev.ConditionAdded { entity = id, condition = c, turnsLeft = turnsLeft, sourceId = sourceId });
        }
        public static void Remove(Sim sim, string id, string c)
        {
            if (Has(sim.s.E(id), c)) sim.Emit(new Ev.ConditionRemoved { entity = id, condition = c });
        }

        /// <summary>Advantage and disadvantage a creature brings to its own d20 tests.</summary>
        public static AdvState SelfAdv(Entity e, string kind, string ability = null)
        {
            var a = new AdvState();
            if (kind != "save" && Has(e, "poisoned")) a.dis.Add("poisoned");
            if (kind == "attack")
            {
                if (Has(e, "prone")) a.dis.Add("attacking while prone");
                if (Has(e, "blinded")) a.dis.Add("blinded");
                if (Has(e, "frightened")) a.dis.Add("frightened");
                if (Has(e, "restrained")) a.dis.Add("restrained");
            }
            if (kind == "save" && ability == "DEX" && Has(e, "restrained")) a.dis.Add("restrained");
            if (kind != "save" && Has(e, "inspired_help")) a.adv.Add("Spectral Help");
            return a;
        }

        /// <summary>Runs right after TURN_STARTED. True when the creature can't act this turn (the caller ends it).</summary>
        public static bool OnTurnStart(Sim sim, string id)
        {
            var s = sim.s;
            var e = s.E(id);
            if (e == null || e.dead) return true;
            if (Has(e, "shade")) return false; // a Shade keeps its Spectral Help action
            if (Has(e, "shielded")) Remove(sim, id, "shielded");
            if (Has(e, "burning") && (e.hp ?? 0) > 0) Combat.DealDamage(sim, id, 0, "fire", "burning", new DamageOpts { dice = new Dice(1, 4), note = "burning" });
            var bleeder = sim.s.E(id).conditions?.Find(c => c.id == "bleeding")?.sourceId;
            if (Has(sim.s.E(id), "bleeding") && (sim.s.E(id).hp ?? 0) > 0)
                Combat.DealDamage(sim, id, 0, "slashing", bleeder ?? "bleeding", new DamageOpts { dice = new Dice(1, 4, TalentRules.Has(sim.s.E(bleeder), "rog_em_2") ? 1 : 0), note = "bleeding" });
            Surfaces.TurnStart(sim, id);
            var me = s.entities[id];
            if (me.dead) return true;
            if (me.classKit != null && me.classKit.abilities.Contains("troll_regen"))
            {
                if (Has(me, "regen_suppressed")) Remove(sim, id, "regen_suppressed");
                else if ((me.hp ?? 0) > 0 && (me.hp ?? 0) < (me.maxHp ?? 0)) Combat.Heal(sim, id, 5, "Troll Regeneration");
            }
            me = s.entities[id];
            if (me.dead) return true;
            if (Has(me, "downed"))
            {
                if (Has(me, "stabilized")) return true;
                var c = Stats.D20Check(sim.rng, new CheckSpec { actor = id, kind = "save", what = "Death save", mods = new List<Mod>(), dc = 10, ruleTag = "Death save: d20, no modifiers. 10+ pass, 9- fail, 1 = two fails, 20 = back up with 1 HP" });
                sim.Emit(new Ev.CheckRolled { check = c });
                var ds = me.deathSaves ?? new DeathSaves();
                if (c.die == 20)
                {
                    Combat.Heal(sim, id, 1, "critical death save");
                    sim.Emit(new Ev.TurnStarted { entity = id, move = Stats.EffectiveMove(me) });
                    return false;
                }
                int pass = ds.pass + (c.die >= 10 ? 1 : 0), fail = ds.fail + (c.die == 1 ? 2 : c.die < 10 ? 1 : 0);
                sim.Emit(new Ev.DeathSave { entity = id, pass = pass, fail = fail });
                if (fail >= 3)
                {
                    sim.Emit(new Ev.BecameShade { entity = id });
                    sim.Emit(new Ev.TurnStarted { entity = id, move = 0 });
                }
                else if (pass >= 3) Add(sim, id, "stabilized");
                return !Has(s.E(id), "shade");
            }
            return Has(me, "stunned");
        }

        /// <summary>Runs right before TURN_ENDED: counts down timed conditions.</summary>
        public static void OnTurnEnd(Sim sim, string id)
        {
            var e = sim.s.E(id);
            if (e?.conditions == null || !e.conditions.Exists(c => c.turnsLeft != null || c.id == "stunned")) return;
            sim.Emit(new Ev.ConditionTick { entity = id });
        }

        /// <summary>
        /// The Cleric's armed Guidance: a skill check missed by 1 to 4, by an ally within 6 tiles of a ready cleric, gains
        /// +1d4 (the cleric spends their reaction). Changes the check before it is emitted.
        /// </summary>
        public static CheckResult OfferGuidance(Sim sim, string actorId, CheckResult c)
        {
            if (c.dc == null || c.outcome == "success" || c.outcome == "crit_success") return c;
            int miss = c.dc.Value - c.total;
            if (miss < 1 || miss > 4) return c;
            var s = sim.s;
            var actor = s.entities[actorId];
            foreach (var id in s.entities.KeyList())
            {
                var cl = s.entities[id];
                var k = cl.classKit;
                if (k == null || !k.abilities.Contains("guidance") || (k.reactionsArmed.TryGetValue("guidance", out var armed) && !armed) || cl.faction != actor.faction) continue;
                if (cl.dead || IsOut(cl) || Has(cl, "stunned") || (s.turn.res.Get(id)?.reaction ?? 1) < 1) continue;
                if (Grid.Span(cl.pos, actor.pos) > 6) continue;
                int r = Rng.RollDie(sim.rng, 4);
                var name = cl.name;
                sim.Emit(new Ev.ReactionUsed { entity = id, reaction = "guidance", trigger = actorId, target = actorId });
                sim.Emit(new Ev.ResourceSpent { entity = id, kind = "reaction", amount = 1 });
                c.modifiers.Add(new Mod($"Guidance from {name} (+1d4 = {Str.Num(r)})", r));
                c.total += r;
                c.outcome = c.total >= c.dc ? "success" : c.outcome;
                return c;
            }
            return c;
        }
    }
}
