// Things that act on their own around a hero (the Cleric's Spirit Guardians halo and Spiritual Weapon) and the slime
// the Cistern Ooze leaves behind.
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Auras
    {
        private const int Radius = 2;
        /// <summary>Spirit Guardians damage dice per pulse</summary>
        public const int GuardianDice = 2;

        /// <summary>Clerics holding Spirit Guardians whose halo covers `t`, hostile to `id`.</summary>
        private static List<Entity> GuardiansOver(Sim sim, string id, Tile t)
        {
            var s = sim.s;
            var me = s.entities[id];
            var list = new List<Entity>();
            foreach (var c in s.entities.Values)
                if (c.id != id && Conditions.Has(c, "spirit_guardians") && c.concentratingOn == "spirit_guardians" && !Conditions.IsOut(c) && c.faction != me.faction && Grid.Span(c.pos, t) <= Radius) list.Add(c);
            return list;
        }

        private static void Pulse(Sim sim, string id, string casterId, string why)
        {
            var s = sim.s;
            Entity c = s.entities[casterId], e = s.entities[id];
            Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect
            {
                tiles = new List<Tile> { e.pos }, origin = c.pos, saveStat = "WIS", dc = Abils.SpellDC(c),
                damage = new Dice(GuardianDice, 8), extraDice = TalentRules.Has(c, "clr_am_3") ? new Dice(1, 6) : null,
                damageType = "radiant", halfOnSave = true, sourceId = casterId, label = $"Spirit Guardians ({why})", onlyEnemies = true, ignoreCover = true,
            });
        }

        private static void Slow(Sim sim, string id)
        {
            double left = sim.s.turn.moveLeft.Get(id);
            if (left > 1) sim.Emit(new Ev.ResourceSpent { entity = id, kind = "move", amount = System.Math.Floor(left / 2) });
            sim.Emit(new Ev.TurnFlag { entity = id, flag = "auraHit" });
        }

        /// <summary>A foe starting its turn inside the halo: slowed (half move) and a WIS save.</summary>
        public static void TurnStart(Sim sim, string id)
        {
            var s = sim.s;
            var e = s.E(id);
            if (e == null || !Entities.IsCreature(e) || e.dead || s.mode != "tactical") return;
            var over = GuardiansOver(sim, id, e.pos);
            if (over.Count == 0) return;
            var caster = over[0].id;
            Slow(sim, id);
            Pulse(sim, id, caster, "starts its turn in the halo");
        }

        public static bool WouldTrigger(Sim sim, string id, Tile from, Tile to)
        {
            var s = sim.s;
            return s.mode == "tactical" && !(s.turn.res.Get(id)?.auraHit ?? false) && GuardiansOver(sim, id, to).Count > 0 && GuardiansOver(sim, id, from).Count == 0;
        }

        /// <summary>A foe stepping into the halo for the first time this turn. Returns true if the mover dropped.</summary>
        public static bool OnEnter(Sim sim, string id, Tile from, Tile to)
        {
            var s = sim.s;
            if (s.E(id) == null || s.mode != "tactical" || (s.turn.res.Get(id)?.auraHit ?? false)) return false;
            var over = GuardiansOver(sim, id, to);
            if (over.Count == 0 || GuardiansOver(sim, id, from).Count > 0) return false;
            var caster = over[0].id;
            Slow(sim, id);
            Pulse(sim, id, caster, "enters the halo");
            var m = s.entities[id];
            return m.dead || (m.hp ?? 1) <= 0;
        }

        /// <summary>At the end of its owner's turn, each Spiritual Weapon drifts up to 3 tiles toward the nearest foe and strikes.</summary>
        public static void SummonsAct(Sim sim, string ownerId)
        {
            var s = sim.s;
            foreach (var sid in s.entities.KeyList())
            {
                var w = s.E(sid);
                if (w?.summon == null || w.summon.owner != ownerId) continue;
                var owner = s.E(ownerId);
                if (owner == null || Conditions.IsOut(owner)) { sim.Emit(new Ev.Despawned { entity = sid }); continue; }
                var from = w.pos;
                Entity target = null;
                int best = int.MaxValue;
                foreach (var f in s.entities.Values) // id order, so the first of the nearest wins ties
                {
                    if (!Entities.IsCreature(f) || f.faction == w.faction || f.faction == "neutral" || Conditions.IsOut(f) || f.dead || f.disguised || !Los.HasLineOfSight(s, from, f.pos)) continue;
                    int d = Grid.Span(f.pos, from);
                    if (d < best) { best = d; target = f; }
                }
                if (target != null)
                {
                    var targetId = target.id;
                    var p = from;
                    bool CanDrift(Tile a, Tile b) => Grid.InBounds(s.grid, b.x, b.y) && Grid.CellAt(s.grid, b) != CellKind.Void && Grid.CanStep(s.grid, a, b);
                    for (int i = 0; i < (w.move ?? 3) && Grid.Span(p, target.pos) > 1; i++)
                    {
                        var step = Entities.NextCell(p, Entities.StepDir(p, target.pos));
                        if (CanDrift(p, step)) { p = step; continue; }
                        Tile ax = new Tile(step.x, p.y), ay = new Tile(p.x, step.y);
                        if (ax != p && CanDrift(p, ax)) p = ax;
                        else if (ay != p && CanDrift(p, ay)) p = ay;
                        else break;
                    }
                    if (p != from) sim.Emit(new Ev.Teleported { entity = sid, to = p, ability = "spiritual_weapon_drift" });
                    if (Combat.InReach(s, s.entities[sid], s.entities[targetId]) && s.mode == "tactical")
                    {
                        owner = s.entities[ownerId];
                        int wis = Stats.Mod(owner, "WIS");
                        int empowered = TalentRules.Has(owner, "clr_ay_2") ? 2 : 0, hit = Abils.SpellAttackBonus(owner) + empowered;
                        Combat.WeaponAttack(sim, sid, targetId, new AttackOpts
                        {
                            weapon = new Weapon { label = "Spiritual Weapon", bonus = hit, damage = new Dice(1, 8, wis + empowered), type = "force", reach = 1 },
                            spell = true, costAction = false, label = "Spiritual Weapon", ruleTag = $"Spiritual Weapon: spell attack +{Str.Num(hit)}, 1d8 + {Str.Num(wis + empowered)} force",
                        });
                    }
                }
                sim.Emit(new Ev.SummonTick { entity = sid });
                if ((s.E(sid)?.summon?.turnsLeft ?? 0) <= 0) sim.Emit(new Ev.Despawned { entity = sid });
            }
        }

        /// <summary>The Cistern Ooze leaves a slick of cistern water where it ends its turn.</summary>
        public static void OozeTrail(Sim sim, string id)
        {
            var s = sim.s;
            var e = s.E(id);
            if (e == null || e.archetype != "cistern_ooze" || e.dead) return;
            var k = Str.Key(e.pos);
            if (s.surfaces.Get(k) != null) return;
            sim.Emit(new Ev.SurfaceChanged { changes = new List<SurfaceChange> { new SurfaceChange { key = k, surface = new Surface("water", 3, id) } }, cause = "ooze slime trail" });
        }
    }
}
