// The universal Jump: a Strength-scaled leap over chasms, traps and bad ground. It costs a bonus action and 10 ft of
// movement in a fight and nothing while exploring. Only where the hero takes off and lands matters: what he passes
// over cannot touch him, but walls, closed doors, pillars and anything tall enough to block sight stop the leap.
using System;

namespace Aetherfall.Engine
{
    public static class Jump
    {
        public const string Id = "jump";
        /// <summary>movement a jump spends in a fight (10 ft)</summary>
        public const double MoveCost = 2.0;

        /// <summary>2.0 units (10 ft, enough for a 1-tile chasm) at Strength 8 or less, and a further 1.25 ft a point above it.</summary>
        public static double Range(Entity e) => 2.0 + 0.25 * Math.Max(0, Stats.Of(e).STR - 8);

        /// <summary>Maximum vertical ledge climb (metres) on a jump: 1.35 m at STR 8, reaching 1.85 m at STR 16.</summary>
        public static double MaxClimb(Entity e) => 1.35 + 0.0625 * Math.Max(0, Stats.Of(e).STR - 8);

        /// <summary>Why this hero can't jump at all right now, or null.</summary>
        public static string Blocked(EngineState s, string id)
        {
            var e = s.E(id);
            if (e == null) return "no such creature";
            if (e.faction != "party" || !Entities.IsCreature(e)) return "only heroes jump";
            if (e.dead || Conditions.IsOut(e) || Conditions.Has(e, "stunned")) return $"{e.name} can't act";
            if (Conditions.Has(e, "restrained")) return "restrained";
            if (Conditions.Has(e, "prone")) return "stand up first";
            if (s.mode != "tactical") return null;
            if (s.turn.active != id) return "not your turn";
            if ((s.turn.res.Get(id)?.bonus ?? 0) < 1) return "no bonus action left";
            if (s.turn.moveLeft.Get(id) < MoveCost - 1e-9) return "needs 10 ft of movement";
            return null;
        }

        /// <summary>Why this hero can't jump to that spot, or null. The preview and the rules share this.</summary>
        public static string Check(EngineState s, string id, Tile to)
        {
            var why = Blocked(s, id);
            if (why != null) return why;
            var e = s.E(id);
            if (!Grid.InBounds(s.grid, to.x, to.y)) return "out of bounds";
            double dist = e.pos.Dist(to);
            if (dist > Range(e) + 0.005) return $"too far ({Stepper.Feet(Range(e))} at most)";
            if (dist < 0.5) return "pick a spot to leap to";
            if (s.grid.heights != null)
            {
                double h0 = Grid.HeightAt(s.grid, e.pos), h1 = Grid.HeightAt(s.grid, to);
                if (h1 - h0 > MaxClimb(e) + 1e-6) return "too high to jump up";
                if (h0 - h1 > 3.20) return "too far a drop to jump";
            }
            if (!ClearArc(s, e.pos, to)) return "something is in the way";
            return Pathfinding.CanStand(s, id, to) ? null : "no room to land there";
        }

        /// <summary>No wall, window, closed door, solid rock, pillar or other sight blocker under the straight line.</summary>
        public static bool ClearArc(EngineState s, Tile from, Tile to)
        {
            int steps = Math.Max(1, (int)Math.Ceiling(from.Dist(to) * 16));
            var cur = from.Cell;
            bool Open(Tile a, Tile b) => Grid.InBounds(s.grid, b.x, b.y) && Grid.CellAt(s.grid, b) != CellKind.Void && Grid.EdgePassable(Grid.EdgeBetween(s.grid, a, b));
            for (int i = 1; i <= steps; i++)
            {
                var next = new Tile(from.x + (to.x - from.x) * i / steps, from.y + (to.y - from.y) * i / steps).Cell;
                if (next == cur) continue;
                if (next.x == cur.x || next.y == cur.y) { if (!Open(cur, next)) return false; }
                else
                {
                    Tile c1 = new Tile(next.x, cur.y), c2 = new Tile(cur.x, next.y);
                    if (!(Open(cur, c1) && Open(c1, next)) && !(Open(cur, c2) && Open(c2, next))) return false;
                }
                cur = next;
            }
            if (s.grid.heights != null)
            {
                double h0 = Grid.HeightAt(s.grid, from), h1 = Grid.HeightAt(s.grid, to);
                for (int i = 1; i < steps; i++)
                {
                    double u = (double)i / steps;
                    double arc = h0 + (h1 - h0) * u + 1.15 * 4 * u * (1 - u);
                    if (Grid.HeightAt(s.grid, from.x + (to.x - from.x) * u, from.y + (to.y - from.y) * u) > arc + 0.15) return false;
                }
            }
            foreach (var o in s.entities.Values)
            {
                if (!o.opaque || o.dead) continue;
                if (Los.IsPost(o)) { if (Navigation.SegPointDist2(o.pos, from, to) < Los.PostRadius * Los.PostRadius) return false; }
                else
                    foreach (var t in Entities.Footprint(o))
                        if (Navigation.CrossesCell(from, to, t.x, t.y)) return false;
            }
            return true;
        }

        public static void Use(Sim sim, string id, Tile to)
        {
            var at = new Tile(Quantize.Round2(to.x), Quantize.Round2(to.y));
            var why = Check(sim.s, id, at);
            if (why != null) { sim.Reject("JUMP", why); return; }
            if (sim.s.mode == "tactical")
            {
                sim.Emit(new Ev.ResourceSpent { entity = id, kind = "bonus", amount = 1 });
                sim.Emit(new Ev.ResourceSpent { entity = id, kind = "move", amount = MoveCost });
            }
            Stepper.Leap(sim, id, at);
        }
    }
}
