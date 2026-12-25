// "Attack that one" from too far away: where the hero has to walk first so the order can be carried out from there.
// Covers weapon attacks, shoves, parleys and abilities aimed at one enemy. Pure and deterministic, so the preview and the click agree.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class ApproachPlan
    {
        public Tile to;
        public List<Tile> path = new List<Tile>();
        public double cost;
        public List<Provocation> provokes = new List<Provocation>();
    }

    public static class Approach
    {
        /// <summary>The attacker and target of an order this can walk into range for.</summary>
        private static bool Aimed(Intent order, out string id, out string target)
        {
            id = null; target = null;
            switch (order)
            {
                case In.Attack a: id = a.entity; target = a.target; break;
                case In.Shove h: id = h.entity; target = h.target; break;
                case In.StartParley p: id = p.entity; target = p.target; break;
                case In.UseAbility u when u.targets == null:
                    var d = AbilityDefs.Get(u.ability);
                    if (d == null || (d.target != "enemy" && d.target != "enemy_or_tile")) return false;
                    id = u.entity; target = u.target; break;
            }
            return id != null && target != null;
        }

        private static bool SpellAttack(string id) =>
            id == "fire_bolt" || id == "ray_of_frost" || id == "guiding_bolt" || id == "shocking_grasp" || id == "cinder_bolt";

        private static bool WeaponAbility(string id) =>
            id == "maneuver_trip" || id == "maneuver_push" || id == "ruthless_gouge" || id == "feinting_strike" || id == "pinning_arrow";

        /// <summary>Could the order be carried out from where its creature stands? (Range, sight, walls and full cover.)</summary>
        public static bool InPosition(EngineState s, Intent order) => InPosition(s, order, null, null);

        internal static bool InPosition(EngineState s, Intent order, Blockers opaque, IReadOnlyList<Entity> creatures)
        {
            if (!Aimed(order, out var id, out var target)) return false;
            Entity a = s.E(id), t = s.E(target);
            if (a == null || t == null) return false;
            if (order is In.Attack) return Combat.PreviewAttack(s, id, target, null, opaque, creatures).ok;
            if (order is In.Shove) return Combat.InReach(s, a, t);
            if (order is In.StartParley) return Parley.Nearby(s, id).Exists(n => n.id == target);
            var u = (In.UseAbility)order;
            var def = AbilityDefs.Get(u.ability);
            int range = Abils.Range(a, def.id);
            if (Combat.DistTo(a, t) > range) return false;
            if (range > 1)
            {
                opaque = opaque ?? Los.OpaqueTiles(s);
                if (!Entities.Footprint(t).Exists(p => Los.HasLineOfSight(s, a.pos, p, opaque))) return false;
            }
            else if (!Combat.InReach(s, a, t)) return false;
            if (WeaponAbility(def.id)) return Combat.PreviewAttack(s, id, target, null, opaque, creatures).ok;
            if (!SpellAttack(def.id)) return true;
            var w = new Weapon { label = def.name, bonus = 0, damage = new Dice(1, 4) };
            if (range > 1) { w.range = range; w.longRange = range; }
            else w.reach = 1;
            return Combat.PreviewAttack(s, id, target, w, opaque, creatures).ok;
        }

        /// <summary>Is there still an action (or pool) to pay for it? No point walking otherwise.</summary>
        public static bool Affordable(EngineState s, Intent order)
        {
            if (!Aimed(order, out var id, out _)) return false;
            if (order is In.UseAbility u) return Abils.Blocked(s, id, AbilityDefs.Get(u.ability).WithRange(Abils.Range(s.E(id), u.ability))) == null;
            if (s.mode != "tactical" || order is In.StartParley) return true;
            var res = s.turn.res.Get(id);
            return (res?.action ?? 0) >= 1 || order is In.Attack && (res?.extraStrikes ?? 0) > 0;
        }

        private static double FarthestUseful(EngineState s, Intent order, Entity a)
        {
            if (order is In.UseAbility u) return Abils.Range(a, u.ability);
            if (order is In.Shove) return 1;
            if (order is In.StartParley sp) return Parley.RangeOf(s.E(sp.target));
            var w = Combat.WeaponOf(a);
            return Combat.IsRanged(w) ? w.longRange ?? w.range.Value : w.reach ?? 1;
        }

        /// <summary>
        /// The walk to make before the order, or null when none is needed or none will do. Among the spots this turn's
        /// movement allows: the fewest opportunity attacks, then the shortest walk.
        /// </summary>
        public static ApproachPlan Find(EngineState s, Intent order)
        {
            if (!Aimed(order, out var id, out var target)) return null;
            Entity a = s.E(id), t = s.E(target);
            if (a == null || t == null || t.dead || s.mode == "tactical" && s.turn.active != id) return null;
            var opaque = Los.OpaqueTiles(s);
            var creatures = TacticsCommon.Creatures(s);
            if (!Affordable(s, order) || InPosition(s, order, opaque, creatures)) return null;
            double budget = s.mode == "tactical" ? s.turn.moveLeft.Get(id) : double.PositiveInfinity;
            if (budget <= 0.05) return null;
            double far = FarthestUseful(s, order, a);
            var tFootprint = Entities.Footprint(t);
            var spots = new List<(Tile at, double cost)>();
            foreach (var kv in Pathfinding.ReachableTiles(s, id, budget))
            {
                var at = Str.ParseKey(kv.Key);
                if (at != a.pos && tFootprint.Exists(p => Grid.Span(at, p) <= far)) spots.Add((at, kv.Value));
            }
            spots.Sort((x, y) =>
            {
                int c = x.cost.CompareTo(y.cost);
                if (c == 0) c = x.at.y.CompareTo(y.at.y);
                return c != 0 ? c : x.at.x.CompareTo(y.at.x);
            });
            ApproachPlan best = null;
            var savedPos = a.pos;
            foreach (var spot in spots)
            {
                bool inPos;
                a.pos = spot.at;
                try { inPos = InPosition(s, order, opaque, creatures); }
                finally { a.pos = savedPos; }
                if (!inPos) continue;
                var walk = Stepper.Evaluate(s, id, new List<Tile> { spot.at });
                if (!walk.reachable || walk.total > budget + 1e-9 || walk.legs.Count == 0) continue;
                var plan = new ApproachPlan { to = spot.at, cost = walk.total };
                foreach (var leg in walk.legs) plan.path.AddRange(leg.path);
                plan.provokes = Stepper.Provocations(s, id, plan.path);
                if (best == null || plan.provokes.Count < best.provokes.Count) best = plan;
                if (best.provokes.Count == 0) break;
            }
            return best;
        }
    }
}
