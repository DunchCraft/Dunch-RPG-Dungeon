// Patrol routes drawn from the map itself. Every mobile guard without an authored route gets a 2 to 4 point loop inside
// its own chamber: a straight sweep, a circuit round a pillar, or a rectangle along the room. Routes start where the
// guard starts, keep clear of traps, hazards and the party's entrance, and never use a closed door.
// Deterministic: the choice depends only on the encounter seed and the guard's id.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class PatrolGen
    {
        private const double Wide = 2.5, Entrance = 4;

        private static uint Mix(long seed, string id)
        {
            unchecked
            {
                uint h = (uint)seed ^ 0x5bd1e995u;
                foreach (char c in id) h = (h ^ c) * 0x01000193u;
                return h;
            }
        }

        /// <summary>guards who walk: not bosses, not lurking mimics, not anyone rooted to the spot</summary>
        private static bool Walks(Entity e) =>
            Awareness.IsWatcher(e) && e.patrol == null && !e.dead && e.rank != "boss" && !e.tags.Contains("anchored") && (e.move ?? 0) > 0;

        public static void Assign(EngineState s)
        {
            var hazards = new KeySet();
            foreach (var kv in s.surfaces)
                if (kv.Value.kind == "fire" || kv.Value.kind == "electrified" || kv.Value.kind == "caltrops" || kv.Value.kind == "ice") hazards.Add(kv.Key);
            foreach (var e in s.entities.Values)
                if (e.trap != null)
                    foreach (var t in Entities.Footprint(e)) hazards.Add(Str.Key(t));
            var party = new List<Tile>();
            var posts = new List<Entity>();
            foreach (var e in s.entities.Values)
            {
                if (e.faction == "party" && e.kind != "prop") party.Add(e.pos);
                if (e.kind == "prop" && e.blocks && e.size.w == 1 && e.size.h == 1) posts.Add(e); // already in id order
            }
            foreach (var id in s.entities.KeyList())
            {
                var e = s.entities[id];
                if (!Walks(e)) continue;
                var home = e.pos.Cell;
                var room = Grid.RoomKeyAt(s.grid, home);
                var rng = Rng.Seed(Mix(s.seed, id));
                bool Good(Tile t) =>
                    Grid.Standable(Grid.CellAt(s.grid, t)) && Grid.RoomKeyAt(s.grid, t) == room && !hazards.Has(Str.Key(t))
                    && !party.Exists(p => p.Dist(t) < Entrance) && Pathfinding.CanStand(s, id, t);
                // walk the loop once: every leg must exist, stay in the chamber, off hazards, and not wander far
                bool Walkable(List<Tile> loop)
                {
                    for (int i = 0; i < loop.Count; i++)
                    {
                        Tile a = loop[i], b = loop[(i + 1) % loop.Count];
                        var r = Pathfinding.FindPath(s.With(e.At(a)), id, b, avoid: hazards.Ordered);
                        if (r == null) return false;
                        double length = 0;
                        for (int k = 0; k < r.path.Count; k++) length += (k > 0 ? r.path[k - 1] : a).Dist(r.path[k]);
                        if (!(length <= a.Dist(b) * 1.6 + 1)) return false;
                        var points = new List<Tile> { a };
                        points.AddRange(r.path);
                        if (!points.TrueForAll(p => Grid.RoomKeyAt(s.grid, p) == room)) return false;
                        if (party.Exists(p => points.Exists(q => p.Dist(q) < Entrance - 1))) return false;
                    }
                    return true;
                }
                double Width(List<Tile> loop)
                {
                    double w = double.NegativeInfinity;
                    foreach (var a in loop)
                        foreach (var b in loop) w = Math.Max(w, a.Dist(b));
                    return w;
                }
                var plans = new List<List<Tile>>();
                // a hallway sweep: out along the longest open line and back
                foreach (var (dx, dy) in new[] { (0, -1), (1, 0), (0, 1), (-1, 0), (1, 1), (-1, 1), (1, -1), (-1, -1) })
                    for (int n = 6; n >= 2; n--)
                    {
                        var t = new Tile(home.x + dx * n, home.y + dy * n);
                        if (Good(t)) { plans.Add(new List<Tile> { home, t }); break; }
                    }
                // a circuit round a pillar, beam or crate
                foreach (var post in posts)
                {
                    var c = post.pos.Cell;
                    if (c.Dist(home) > 5) continue;
                    var ring = new List<Tile>();
                    foreach (var (x, y) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                    {
                        var t = new Tile(c.x + x, c.y + y);
                        if (Good(t)) ring.Add(t);
                    }
                    if (ring.Count != 4) continue;
                    var sorted = Sorting.Stable(ring, (a, b) => Math.Atan2(a.y - c.y, a.x - c.x).CompareTo(Math.Atan2(b.y - c.y, b.x - c.x)));
                    var plan = new List<Tile> { home };
                    foreach (var t in sorted)
                        if (t != home && plan.Count < 4) plan.Add(t);
                    plans.Add(plan);
                }
                // a rectangle along the room, with the guard's post as one corner
                foreach (var w in new[] { 5, 4, 3, -3, -4, -5 })
                    foreach (var h in new[] { 4, 3, -3, -4 })
                    {
                        var loop = new List<Tile> { home, new Tile(home.x + w, home.y), new Tile(home.x + w, home.y + h), new Tile(home.x, home.y + h) };
                        if (Good(loop[1]) && Good(loop[2]) && Good(loop[3])) plans.Add(loop);
                    }
                // take a random one that really works, wide ones first; a cramped chamber may only have room for a short pace
                foreach (var wide in new[] { true, false })
                {
                    var pool = plans.FindAll(p => (Width(p) >= Wide) == wide);
                    while (pool.Count > 0 && e.patrol == null)
                    {
                        int pick = Rng.Int(rng, 0, pool.Count - 1);
                        var loop = pool[pick];
                        pool.RemoveAt(pick);
                        if (Walkable(loop)) e.patrol = new Patrol { waypoints = new List<Tile>(loop), index = 0 };
                    }
                    if (e.patrol != null) break;
                }
            }
        }
    }
}
