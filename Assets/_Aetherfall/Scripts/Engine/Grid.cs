// Grid topology: cells, directional wall and door edges, and the movement rules between neighbouring tiles.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed partial class GridState
    {
        // Derived data only: rebuilt on demand, never serialised or hashed. Copies of a state share GridCache, while
        // eastEdges/southEdges belong to this GridState instance's own Edge objects so copies never thrash each other.
        internal GridCache cache;
        internal GridCache Cache => cache ?? (cache = new GridCache());
        internal Edge[] eastEdges, southEdges;
        internal int edgeTableCount = -1;
        internal void InvalidateEdges() { eastEdges = null; southEdges = null; edgeTableCount = -1; }
    }

    internal sealed class GridCache
    {
        public readonly Dictionary<string, Nav> nav = new Dictionary<string, Nav>(StringComparer.Ordinal);
        public readonly Dictionary<ulong, Nav> navFast = new Dictionary<ulong, Nav>();
        public readonly Dictionary<string, LightGrid> light = new Dictionary<string, LightGrid>(StringComparer.Ordinal);
        public readonly Dictionary<ulong, LightGrid> lightFast = new Dictionary<ulong, LightGrid>();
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
        /// <summary>Height step in centimetres between neighbouring cells that forms an unwalkable sheer ledge (1.45 m).</summary>
        public const int CliffStepCm = 145;
        /// <summary>Standing eye/upper-chest height in metres above ground for 3D ridge line-of-sight checks.</summary>
        public const double SightEyeM = 1.5;

        /// <summary>Ground height of cell (x, y) in centimetres (clamped to the nearest board edge; 0 on flat boards).</summary>
        public static int HeightCm(GridState g, int x, int y)
        {
            if (g?.heights == null || g.w <= 0 || g.h <= 0 || g.heights.Length < g.w * g.h) return 0;
            int cx = x < 0 ? 0 : x >= g.w ? g.w - 1 : x;
            int cy = y < 0 ? 0 : y >= g.h ? g.h - 1 : y;
            return g.heights[cy * g.w + cx];
        }

        private static double HeightCmAt(GridState g, double x, double y)
        {
            if (g?.heights == null || g.w <= 0 || g.h <= 0 || g.heights.Length < g.w * g.h) return 0;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0;
            double h00 = HeightCm(g, x0, y0), h10 = HeightCm(g, x0 + 1, y0);
            double h01 = HeightCm(g, x0, y0 + 1), h11 = HeightCm(g, x0 + 1, y0 + 1);
            double top = h00 + (h10 - h00) * fx;
            double bot = h01 + (h11 - h01) * fx;
            return top + (bot - top) * fy;
        }

        /// <summary>Bilinearly interpolated ground height in metres at continuous board position (x, y), where integers are cell centres.</summary>
        public static double HeightAt(GridState g, double x, double y) => HeightCmAt(g, x, y) * 0.01;
        public static double HeightAt(GridState g, Tile p) => HeightCmAt(g, p.x, p.y) * 0.01;

        /// <summary>Graded ranged attack modifier from height difference: +2 (>= 2.0 m), +1 (0.75..1.99 m), 0, -1, -2 (<= -2.0 m).</summary>
        public static int ElevationBonus(GridState g, Tile attacker, Tile target)
        {
            if (g?.heights == null) return 0;
            double dhCm = HeightCmAt(g, attacker.x, attacker.y) - HeightCmAt(g, target.x, target.y);
            if (dhCm >= 200.0 - 1e-4) return 2;
            if (dhCm >= 75.0 - 1e-4) return 1;
            if (dhCm <= -200.0 + 1e-4) return -2;
            if (dhCm <= -75.0 + 1e-4) return -1;
            return 0;
        }

        /// <summary>True when two cells are separated by a sheer height drop/climb (>= 1.45 m) that cannot be walked across directly.</summary>
        public static bool IsCliff(GridState g, Tile a, Tile b) =>
            g?.heights != null && Math.Abs(HeightCm(g, a.CellX, a.CellY) - HeightCm(g, b.CellX, b.CellY)) >= CliffStepCm;

        /// <summary>True when `to` is an open standable cell with no wall/door in the way and at least a CliffStepCm downhill drop.</summary>
        public static bool IsLedgeDrop(GridState g, Tile from, Tile to, out int dropCm)
        {
            dropCm = 0;
            if (g?.heights == null) return false;
            Tile a = from.Cell, b = to.Cell;
            double dx = b.x - a.x, dy = b.y - a.y;
            if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1 || (dx == 0 && dy == 0) || !Standable(CellAt(g, b))) return false;
            if (dx == 0 || dy == 0)
            {
                if (!EdgePassable(EdgeBetween(g, a, b))) return false;
            }
            else
            {
                Tile c1 = new Tile(a.x + dx, a.y), c2 = new Tile(a.x, a.y + dy);
                bool r1 = Standable(CellAt(g, c1)) && EdgePassable(EdgeBetween(g, a, c1)) && EdgePassable(EdgeBetween(g, c1, b));
                bool r2 = Standable(CellAt(g, c2)) && EdgePassable(EdgeBetween(g, a, c2)) && EdgePassable(EdgeBetween(g, c2, b));
                if (!r1 && !r2) return false;
            }
            dropCm = HeightCm(g, a.CellX, a.CellY) - HeightCm(g, b.CellX, b.CellY);
            return dropCm >= CliffStepCm;
        }

        /// <summary>True when no intermediate ridge or bluff rises above the sight line (+1.5 m eye-to-eye) between two board spots.</summary>
        public static bool HasHeightSight(GridState g, double ax, double ay, double bx, double by)
        {
            if (g?.heights == null) return true;
            double dx = bx - ax, dy = by - ay, dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist <= 0.5) return true;
            double z0 = HeightAt(g, ax, ay) + SightEyeM, z1 = HeightAt(g, bx, by) + SightEyeM;
            int steps = Math.Max(2, (int)Math.Ceiling(dist * 4));
            for (int k = 1; k < steps; k++)
            {
                double u = (double)k / steps;
                double z = z0 + (z1 - z0) * u;
                if (HeightAt(g, ax + dx * u, ay + dy * u) > z + 0.05) return false;
            }
            return true;
        }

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

        private static void EnsureEdgeTables(GridState g)
        {
            if (g.eastEdges != null && g.edgeTableCount == g.edges.Count) return;
            int n = Math.Max(0, g.w * g.h);
            var east = new Edge[n];
            var south = new Edge[n];
            foreach (var kv in g.edges)
            {
                var k = kv.Key;
                int c1 = k.IndexOf(','), c2 = c1 >= 0 ? k.IndexOf(',', c1 + 1) : -1;
                if (c1 < 0 || c2 < 0) continue;
                int x = int.Parse(k.Substring(0, c1)), y = int.Parse(k.Substring(c1 + 1, c2 - c1 - 1));
                if (x < 0 || y < 0 || x >= g.w || y >= g.h) continue;
                if (k[c2 + 1] == 'S') south[y * g.w + x] = kv.Value;
                else east[y * g.w + x] = kv.Value;
            }
            g.eastEdges = east;
            g.southEdges = south;
            g.edgeTableCount = g.edges.Count;
        }

        public static Edge EdgeBetween(GridState g, Tile from, Tile to)
        {
            int ax = from.CellX, ay = from.CellY, bx = to.CellX, by = to.CellY;
            int dx = bx - ax, dy = by - ay, x, y, s;
            if (dy == 0 && dx == 1) { x = ax; y = ay; s = 0; }
            else if (dy == 0 && dx == -1) { x = bx; y = by; s = 0; }
            else if (dx == 0 && dy == 1) { x = ax; y = ay; s = 1; }
            else if (dx == 0 && dy == -1) { x = bx; y = by; s = 1; }
            else return null;
            if (x < 0 || y < 0 || x >= g.w || y >= g.h) return g.edges.Get(Str.EdgeKey(x, y, s == 1 ? "S" : "E"));
            EnsureEdgeTables(g);
            return s == 0 ? g.eastEdges[y * g.w + x] : g.southEdges[y * g.w + x];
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
            if (dx == 0 || dy == 0) return EdgePassable(EdgeBetween(g, a, b)) && !IsCliff(g, a, b);
            foreach (var c in new[] { new Tile(a.x + dx, a.y), new Tile(a.x, a.y + dy) })
            {
                if (!Standable(CellAt(g, c)) || (extraBlocked != null && extraBlocked((int)c.x, (int)c.y))) return false;
                if (!EdgePassable(EdgeBetween(g, a, c)) || IsCliff(g, a, c) || !EdgePassable(EdgeBetween(g, c, b)) || IsCliff(g, c, b)) return false;
            }
            return true;
        }

        public static GridState FromPlan(IReadOnlyList<string> plan, IEnumerable<TemplateEdge> edges = null, string roomId = null, string name = null, int[] heights = null)
        {
            int h = plan.Count, w = plan[0].Length;
            var cells = new CellKind[w * h];
            int i = 0;
            foreach (var row in plan)
                foreach (var ch in row)
                    cells[i++] = ch == '.' ? CellKind.Floor : ch == '~' ? CellKind.Water : ch == ':' ? CellKind.Difficult : ch == 'X' ? CellKind.Chasm : CellKind.Void;
            var g = new GridState { w = w, h = h, cells = cells, heights = heights, roomId = roomId, name = name };
            if (edges != null)
                foreach (var e in edges) g.edges[Str.EdgeKey(e.x, e.y, e.dir)] = e.ToEdge();
            return g;
        }
    }
}
