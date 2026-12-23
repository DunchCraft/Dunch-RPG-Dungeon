// Grid topology: cells, directional wall and door edges, and the movement rules between neighbouring tiles.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed partial class GridState
    {
        // Derived data only: rebuilt on demand, never serialised or hashed. Copies of a state share it.
        internal GridCache cache;
        internal GridCache Cache => cache ?? (cache = new GridCache());
    }

    internal sealed class GridCache
    {
        public readonly Dictionary<string, Nav> nav = new Dictionary<string, Nav>(StringComparer.Ordinal);
        public readonly Dictionary<string, LightGrid> light = new Dictionary<string, LightGrid>(StringComparer.Ordinal);
        // numeric lookup of edge keys, a hot path; rebuilt when the edge map or its size changes
        public SMap<Edge> indexed;
        public int indexedCount;
        public Dictionary<int, string> index;
    }

    /// <summary>One step of the eight neighbours.</summary>
    public static class Grid
    {
        public static readonly Tile[] Neighbours =
        {
            new Tile(0, -1), new Tile(1, 0), new Tile(0, 1), new Tile(-1, 0),
            new Tile(1, -1), new Tile(1, 1), new Tile(-1, 1), new Tile(-1, -1),
        };

        private const double DoorReach = 0.75;

        /// <summary>Reach in whole units: 1 = next to (up to 1.45, so a diagonal counts), 2 = a reach weapon; 0 = the same spot.</summary>
        public static int Span(Tile a, Tile b)
        {
            double d = a.Dist(b);
            return d <= 0.45 ? 0 : (int)Math.Ceiling(d - 0.45 - 1e-9);
        }

        public static bool InBounds(GridState g, double x, double y) => x >= -0.5 && y >= -0.5 && x < g.w - 0.5 && y < g.h - 0.5;
        public static CellKind CellAt(GridState g, double x, double y) =>
            InBounds(g, x, y) ? g.cells[(int)Math.Floor(y + 0.5) * g.w + (int)Math.Floor(x + 0.5)] : CellKind.Void;
        public static CellKind CellAt(GridState g, Tile t) => CellAt(g, t.x, t.y);
        /// <summary>Cells a creature may stand in (chasm and void never; water and rubble yes).</summary>
        public static bool Standable(CellKind k) => k == CellKind.Floor || k == CellKind.Difficult || k == CellKind.Water;
        /// <summary>Entering a difficult or water cell costs double.</summary>
        public static int CellCostMult(CellKind k) => k == CellKind.Difficult || k == CellKind.Water ? 2 : 1;

        /// <summary>Distance to the middle of the threshold, from either side.</summary>
        public static double DoorDistance(Tile p, double x, double y, string dir)
        {
            double dx = p.x - (dir == "E" ? x + .5 : x), dy = p.y - (dir == "S" ? y + .5 : y);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>Standing in the doorway: within reach of this threshold with no wall in between, or of its other leaf.</summary>
        public static bool AtDoorway(GridState g, Tile p, int x, int y, string dir)
        {
            Tile c = p.Cell;
            bool At(int lx, int ly)
            {
                if (DoorDistance(p, lx, ly, dir) > DoorReach) return false;
                var sides = new[] { new Tile(lx, ly), dir == "E" ? new Tile(lx + 1, ly) : new Tile(lx, ly + 1) };
                foreach (var t in sides)
                {
                    if (c == t) return true;
                    if (Math.Abs(c.x - t.x) + Math.Abs(c.y - t.y) == 1 && (dir == "E" ? c.x == t.x : c.y == t.y) && EdgePassable(EdgeBetween(g, c, t))) return true;
                }
                return false;
            }
            if (At(x, y)) return true;
            foreach (int d in new[] { -1, 1 })
            {
                int lx = x + (dir == "S" ? d : 0), ly = y + (dir == "E" ? d : 0);
                if (g.edges.Get(Str.EdgeKey(lx, ly, dir))?.kind == "door" && At(lx, ly)) return true;
            }
            return false;
        }

        /// <summary>Which chamber a tile belongs to: a room box on stitched floors, else the whole template.</summary>
        public static string RoomKeyAt(GridState g, Tile at)
        {
            Tile p = at.Cell;
            if (g.rooms != null)
                foreach (var r in g.rooms)
                    if (p.x >= r.x && p.x < r.x + r.w && p.y >= r.y && p.y < r.y + r.h) return r.id;
            return g.roomId ?? "room";
        }

        public struct EdgeRefResult { public int x, y; public string dir; }

        /// <summary>The edge between two orthogonally adjacent tiles, normalised to its owning (N or W) cell.</summary>
        public static EdgeRefResult? EdgeRef(Tile from, Tile to)
        {
            int ax = from.CellX, ay = from.CellY, bx = to.CellX, by = to.CellY;
            if (bx == ax + 1 && by == ay) return new EdgeRefResult { x = ax, y = ay, dir = "E" };
            if (bx == ax - 1 && by == ay) return new EdgeRefResult { x = bx, y = by, dir = "E" };
            if (by == ay + 1 && bx == ax) return new EdgeRefResult { x = ax, y = ay, dir = "S" };
            if (by == ay - 1 && bx == ax) return new EdgeRefResult { x = bx, y = by, dir = "S" };
            return null;
        }

        private static Dictionary<int, string> IndexOf(GridState g)
        {
            var c = g.Cache;
            if (c.indexed != g.edges || c.indexedCount != g.edges.Count)
            {
                var m = new Dictionary<int, string>();
                foreach (var k in g.edges.Keys)
                {
                    var parts = k.Split(',');
                    m[Slot(int.Parse(parts[0]), int.Parse(parts[1]), parts[2] == "S" ? 1 : 0)] = k;
                }
                c.indexed = g.edges; c.indexedCount = g.edges.Count; c.index = m;
            }
            return c.index;
        }
        private static int Slot(int x, int y, int s) => ((x + 1) * 4096 + (y + 1)) * 2 + s;

        public static Edge EdgeBetween(GridState g, Tile from, Tile to)
        {
            int ax = from.CellX, ay = from.CellY, bx = to.CellX, by = to.CellY;
            int dx = bx - ax, dy = by - ay, x, y, s;
            if (dy == 0 && dx == 1) { x = ax; y = ay; s = 0; }
            else if (dy == 0 && dx == -1) { x = bx; y = by; s = 0; }
            else if (dx == 0 && dy == 1) { x = ax; y = ay; s = 1; }
            else if (dx == 0 && dy == -1) { x = bx; y = by; s = 1; }
            else return null;
            return IndexOf(g).TryGetValue(Slot(x, y, s), out var k) ? g.edges.Get(k) : null;
        }

        /// <summary>Can a creature cross this edge without first interacting with it?</summary>
        public static bool EdgePassable(Edge e)
        {
            if (e == null) return true;
            if (e.kind == "door") return e.door.state == "open" || e.door.state == "broken";
            return e.kind == "pillar_gap"; // walls, windows and intact or hidden breakable walls stop you
        }

        /// <summary>Does this edge block line of sight? Windows and open doors do not.</summary>
        public static bool EdgeOpaque(Edge e)
        {
            if (e == null) return false;
            if (e.kind == "door") return !(e.door.state == "open" || e.door.state == "broken");
            return e.kind == "wall";
        }

        /// <summary>
        /// Terrain-only step test between neighbouring tiles. Diagonal steps may not cut corners: both orthogonal
        /// routes round the corner must be open. Occupancy is the pathfinder's business.
        /// </summary>
        public static bool CanStep(GridState g, Tile from, Tile to, Func<int, int, bool> extraBlocked = null)
        {
            Tile a = from.Cell, b = to.Cell;
            double dx = b.x - a.x, dy = b.y - a.y;
            if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1 || (dx == 0 && dy == 0)) return false;
            if (!Standable(CellAt(g, b))) return false;
            if (dx == 0 || dy == 0) return EdgePassable(EdgeBetween(g, a, b));
            foreach (var c in new[] { new Tile(a.x + dx, a.y), new Tile(a.x, a.y + dy) })
            {
                if (!Standable(CellAt(g, c)) || (extraBlocked != null && extraBlocked((int)c.x, (int)c.y))) return false;
                if (!EdgePassable(EdgeBetween(g, a, c)) || !EdgePassable(EdgeBetween(g, c, b))) return false;
            }
            return true;
        }

        public static GridState FromPlan(IReadOnlyList<string> plan, IEnumerable<TemplateEdge> edges = null, string roomId = null, string name = null)
        {
            int h = plan.Count, w = plan[0].Length;
            var cells = new CellKind[w * h];
            int i = 0;
            foreach (var row in plan)
                foreach (var ch in row)
                    cells[i++] = ch == '.' ? CellKind.Floor : ch == '~' ? CellKind.Water : ch == ':' ? CellKind.Difficult : ch == 'X' ? CellKind.Chasm : CellKind.Void;
            var g = new GridState { w = w, h = h, cells = cells, roomId = roomId, name = name };
            if (edges != null)
                foreach (var e in edges) g.edges[Str.EdgeKey(e.x, e.y, e.dir)] = e.ToEdge();
            return g;
        }
    }
}
