// Pure layout planning for the 3D room: which floor slabs, wall pieces, doors and corner posts to place.
// Nothing here touches the scene; RoomView turns the plan into objects.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;

namespace Aetherfall.View
{
    public enum Side { N, S, E, W }

    /// <summary>A boundary wall run: Len tiles (1 or 2) starting at cell (X, Y), on that cell's side.</summary>
    /// <summary>A stretch of boundary wall; `low` where a full one would hide floor behind it.</summary>
    public struct WallRun { public Side side; public int x, y, len; public bool low; }

    public struct FloorSlab { public int x, y, size; }

    public class InteriorEdge
    {
        public string key;
        public int x, y;
        /// <summary>E or S of cell (x, y).</summary>
        public string dir;
        public Edge edge;
        /// <summary>Doors only: the end the leaf swings from (W, E, N or S).</summary>
        public string hinge;
    }

    public struct CornerPost { public int x, y; public List<Side> sides; public bool low; }

    public sealed class RoomPlan
    {
        public readonly List<FloorSlab> slabs = new List<FloorSlab>();
        public readonly List<(int x, int y)> rough = new List<(int, int)>();
        public (int x, int y)? hole;
        public readonly List<WallRun> walls = new List<WallRun>();
        public readonly List<InteriorEdge> interior = new List<InteriorEdge>(), breakables = new List<InteriorEdge>(), doors = new List<InteriorEdge>();
        public readonly List<CornerPost> corners = new List<CornerPost>();

        public static (int dx, int dy) Normal(Side s) => s == Side.N ? (0, -1) : s == Side.S ? (0, 1) : s == Side.W ? (-1, 0) : (1, 0);

        public static Side Parse(string s) => s == "N" ? Side.N : s == "S" ? Side.S : s == "E" ? Side.E : Side.W;

        public static RoomPlan Of(GridState g, (int x, int y)? hole = null)
        {
            var plan = new RoomPlan { hole = hole };
            bool Open(int x, int y) => Grid.CellAt(g, x, y) != CellKind.Void;
            bool HasFloor(int x, int y) => Grid.Standable(Grid.CellAt(g, x, y));

            // floor: greedy 2x2 slabs, 1x1 for the rest
            var used = new HashSet<(int, int)>();
            if (hole != null && HasFloor(hole.Value.x, hole.Value.y)) used.Add(hole.Value);
            bool Free(int x, int y) => HasFloor(x, y) && !used.Contains((x, y));
            for (var y = 0; y < g.h; y++) for (var x = 0; x < g.w; x++)
            {
                if (Grid.CellAt(g, x, y) == CellKind.Difficult) plan.rough.Add((x, y));
                if (!Free(x, y)) continue;
                var size = Free(x + 1, y) && Free(x, y + 1) && Free(x + 1, y + 1) ? 2 : 1;
                for (var i = 0; i < size * size; i++) used.Add((x + i % size, y + i / size));
                plan.slabs.Add(new FloorSlab { x = x, y = y, size = size });
            }

            // boundary walls: an open cell next to rock or outside the map, paired into 2-tile runs where possible
            foreach (Side side in new[] { Side.N, Side.S, Side.E, Side.W })
            {
                var (dx, dy) = Normal(side);
                var across = side == Side.N || side == Side.S;
                var cells = new List<(int x, int y)>();
                for (var y = 0; y < g.h; y++) for (var x = 0; x < g.w; x++) if (Open(x, y) && !Open(x + dx, y + dy)) cells.Add((x, y));
                var set = new HashSet<(int, int)>(cells);
                // only a branching floor has rock between its rooms for another room to lie behind
                bool Low((int x, int y) c) => g.roomId == FloorBuilder.FloorId && FloorBuilder.Hides(Open, c.x, c.y, dx, dy);
                var done = new HashSet<(int, int)>();
                foreach (var (x, y) in cells.OrderBy(c => across ? c.y : c.x).ThenBy(c => across ? c.x : c.y))
                {
                    if (!done.Add((x, y))) continue;
                    var next = across ? (x + 1, y) : (x, y + 1);
                    var low = Low((x, y));
                    var len = set.Contains(next) && Low(next) == low && done.Add(next) ? 2 : 1;
                    plan.walls.Add(new WallRun { side = side, x = x, y = y, len = len, low = low });
                }
            }

            // interior edges
            bool IsDoor(int x, int y, string dir) => g.edges.TryGetValue(Str.EdgeKey(x, y, dir), out var o) && o.kind == "door";
            foreach (var kv in g.edges)
            {
                var parts = kv.Key.Split(',');
                var e = kv.Value;
                var item = new InteriorEdge { key = kv.Key, x = int.Parse(parts[0]), y = int.Parse(parts[1]), dir = parts[2], edge = e };
                if (e.kind == "door")
                {
                    item.hinge = item.dir == "S"
                        ? IsDoor(item.x - 1, item.y, "S") && !IsDoor(item.x + 1, item.y, "S") ? "E" : "W"
                        : IsDoor(item.x, item.y - 1, "E") && !IsDoor(item.x, item.y + 1, "E") ? "S" : "N";
                    plan.doors.Add(item);
                }
                else if (e.kind == "wall" && (e.breakable != null || e.secret != null)) plan.breakables.Add(item);
                else if (e.kind == "wall" || e.kind == "window") plan.interior.Add(item);
            }

            // corner posts where boundary walls of two different sides meet at a vertex
            var vertices = new Dictionary<(int x, int y), SortedSet<Side>>();
            void Add(int vx, int vy, Side s)
            {
                if (!vertices.TryGetValue((vx, vy), out var set)) vertices[(vx, vy)] = set = new SortedSet<Side>();
                set.Add(s);
            }
            foreach (var w in plan.walls)
            {
                switch (w.side)
                {
                    case Side.N: Add(w.x, w.y, Side.N); Add(w.x + w.len, w.y, Side.N); break;
                    case Side.S: Add(w.x, w.y + 1, Side.S); Add(w.x + w.len, w.y + 1, Side.S); break;
                    case Side.W: Add(w.x, w.y, Side.W); Add(w.x, w.y + w.len, Side.W); break;
                    default: Add(w.x + 1, w.y, Side.E); Add(w.x + 1, w.y + w.len, Side.E); break;
                }
            }
            foreach (var kv in vertices.OrderBy(v => v.Key.y).ThenBy(v => v.Key.x))
                if ((kv.Value.Contains(Side.N) || kv.Value.Contains(Side.S)) && (kv.Value.Contains(Side.E) || kv.Value.Contains(Side.W)))
                {
                    bool Meets(WallRun w) => w.side == Side.N || w.side == Side.S
                        ? (w.side == Side.N ? w.y : w.y + 1) == kv.Key.y && (w.x == kv.Key.x || w.x + w.len == kv.Key.x)
                        : (w.side == Side.W ? w.x : w.x + 1) == kv.Key.x && (w.y == kv.Key.y || w.y + w.len == kv.Key.y);
                    plan.corners.Add(new CornerPost { x = kv.Key.x, y = kv.Key.y, sides = kv.Value.ToList(), low = !plan.walls.Exists(w => !w.low && Meets(w)) });
                }
            return plan;
        }
    }
}
