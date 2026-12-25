// Line of sight on the tile grid. Pure and deterministic, so the host, every client and the tests agree.
// A tile is visible when at least one of a few sight lines between the two tiles reaches it: the line must not cross
// an opaque edge (wall, closed door), pass through a void cell, or pass through a tile holding an opaque prop.
// Pillars and beams are round posts: they stop only the lines that really meet them, so they cast narrow shadows.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    /// <summary>What stops sight: whole tiles (crates, smoke) plus round posts.</summary>
    public sealed class Blockers
    {
        private readonly HashSet<string> tiles = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<Tile> posts = new List<Tile>();
        private bool[] tileGrid;
        private bool[] postGrid;
        private int gridW, gridH;

        public void InitPosts(int w, int h)
        {
            gridW = w; gridH = h;
            int n = Math.Max(0, w * h);
            tileGrid = new bool[n];
            postGrid = new bool[n];
            foreach (var k in tiles)
            {
                var t = Str.ParseKey(k);
                int x = t.CellX, y = t.CellY;
                if (x >= 0 && x < gridW && y >= 0 && y < gridH) tileGrid[y * gridW + x] = true;
            }
        }

        public void AddCell(int x, int y)
        {
            if (tileGrid != null && x >= 0 && x < gridW && y >= 0 && y < gridH) tileGrid[y * gridW + x] = true;
            tiles.Add(Str.Key(x, y));
        }

        public void Add(string key)
        {
            if (tiles.Add(key) && tileGrid != null)
            {
                var t = Str.ParseKey(key);
                int x = t.CellX, y = t.CellY;
                if (x >= 0 && x < gridW && y >= 0 && y < gridH) tileGrid[y * gridW + x] = true;
            }
        }

        public bool Has(string key) => tiles.Contains(key);
        public bool HasCell(int x, int y) =>
            tileGrid != null ? (x >= 0 && x < gridW && y >= 0 && y < gridH && tileGrid[y * gridW + x]) : tiles.Contains(Str.Key(x, y));
        public bool HasFastPosts => postGrid != null;
        public void AddPost(Tile p)
        {
            posts.Add(p);
            int x = (int)p.x, y = (int)p.y;
            if (postGrid != null && x >= 0 && x < gridW && y >= 0 && y < gridH) postGrid[y * gridW + x] = true;
        }
        public bool HasPost(int x, int y) => postGrid != null && x >= 0 && x < gridW && y >= 0 && y < gridH && postGrid[y * gridW + x];
        /// <summary>The blocked cells in ordinal order.</summary>
        public List<string> Sorted()
        {
            var list = new List<string>(tiles);
            list.Sort(string.CompareOrdinal);
            return list;
        }
    }

    public static class Los
    {
        private const double Eps = 1e-9;
        /// <summary>Sample points inside the target tile: centre, then four points near the corners.</summary>
        private static readonly double[][] TargetSamples = { new[] { 0.5, 0.5 }, new[] { 0.15, 0.15 }, new[] { 0.85, 0.15 }, new[] { 0.15, 0.85 }, new[] { 0.85, 0.85 } };

        public const double PostRadius = 0.28;
        /// <summary>round posts block sight as a cylinder, not as a whole tile</summary>
        public static bool IsPost(Entity e) => e.tags.Contains("post")
            || e.asset != null && (e.asset.StartsWith("int_column", StringComparison.Ordinal) || e.asset.StartsWith("dng_column", StringComparison.Ordinal));

        public static Blockers OpaqueTiles(EngineState s)
        {
            var list = new Blockers();
            list.InitPosts(s.grid.w, s.grid.h);
            foreach (var e in s.entities.Values)
            {
                if (!e.opaque) continue;
                if (IsPost(e)) list.AddPost(e.pos.Cell);
                else
                {
                    int x0 = e.pos.CellX, y0 = e.pos.CellY, w = e.size?.w ?? 1, h = e.size?.h ?? 1;
                    for (int dy = 0; dy < h; dy++)
                        for (int dx = 0; dx < w; dx++)
                            list.AddCell(x0 + dx, y0 + dy);
                }
            }
            if (s.clouds.Count > 0)
                foreach (var kv in s.clouds)
                    if (kv.Value > 0) list.Add(kv.Key); // smoke blocks sight through it
            return list;
        }

        private static bool OrthoClear(EngineState s, Tile a, Tile b) => !Grid.EdgeOpaque(Grid.EdgeBetween(s.grid, a, b));

        private static bool BlockedCell(EngineState s, Tile target, Blockers opaque, double cx, double cy) =>
            (cx != target.x || cy != target.y) && (Grid.CellAt(s.grid, cx, cy) == CellKind.Void || opaque.HasCell((int)cx, (int)cy));

        /// <summary>
        /// One sight line (in tile units) from the centre of `from` to point (tx, ty). Grid traversal after Amanatides and
        /// Woo; an exact corner crossing is allowed when either of the two routes round the corner is clear.
        /// </summary>
        private static bool TraceLine(EngineState s, Tile from, double ox, double oy, double tx, double ty, Tile target, Blockers opaque)
        {
            Tile segA = new Tile(ox - 0.5, oy - 0.5), segB = new Tile(tx - 0.5, ty - 0.5);
            int fx = (int)from.x, fy = (int)from.y, gx = (int)target.x, gy = (int)target.y;
            double postR2 = PostRadius * PostRadius;
            if (!opaque.HasFastPosts && opaque.posts.Count > 0)
            {
                foreach (var p in opaque.posts)
                    if (p != target && p != from && Navigation.SegPointDist2(p, segA, segB) < postR2) return false;
            }
            bool PostAt(int cx, int cy) =>
                opaque.HasFastPosts && (cx != fx || cy != fy) && (cx != gx || cy != gy)
                && opaque.HasPost(cx, cy) && Navigation.SegPointDist2(new Tile(cx, cy), segA, segB) < postR2;

            double dx = tx - ox, dy = ty - oy;
            double x = from.x, y = from.y;
            int stepX = dx > 0 ? 1 : dx < 0 ? -1 : 0, stepY = dy > 0 ? 1 : dy < 0 ? -1 : 0;
            double tDX = stepX != 0 ? Math.Abs(1 / dx) : double.PositiveInfinity, tDY = stepY != 0 ? Math.Abs(1 / dy) : double.PositiveInfinity;
            double tMaxX = stepX != 0 ? ((stepX > 0 ? x + 1 : x) - ox) / dx : double.PositiveInfinity;
            double tMaxY = stepY != 0 ? ((stepY > 0 ? y + 1 : y) - oy) / dy : double.PositiveInfinity;
            for (int guard = 0; guard < 256; guard++)
            {
                if (x == target.x && y == target.y)
                    return s.grid.heights == null || Grid.HasHeightSight(s.grid, segA.x, segA.y, segB.x, segB.y);
                var cur = new Tile(x, y);
                if (Math.Abs(tMaxX - tMaxY) < Eps)
                {
                    if (tMaxX > 1 + Eps) return false;
                    // passing exactly through a corner: one orthogonal route must be clear
                    double nx = x + stepX, ny = y + stepY;
                    Tile c1 = new Tile(nx, y), c2 = new Tile(x, ny), nxt = new Tile(nx, ny);
                    bool r1 = !BlockedCell(s, target, opaque, c1.x, c1.y) && !PostAt((int)c1.x, (int)c1.y) && OrthoClear(s, cur, c1) && OrthoClear(s, c1, nxt);
                    bool r2 = !BlockedCell(s, target, opaque, c2.x, c2.y) && !PostAt((int)c2.x, (int)c2.y) && OrthoClear(s, cur, c2) && OrthoClear(s, c2, nxt);
                    if (!r1 && !r2) return false;
                    x = nx; y = ny; tMaxX += tDX; tMaxY += tDY;
                }
                else if (tMaxX < tMaxY)
                {
                    if (tMaxX > 1 + Eps) return false;
                    var nxt = new Tile(x + stepX, y);
                    if (!OrthoClear(s, cur, nxt)) return false;
                    x = nxt.x; tMaxX += tDX;
                }
                else
                {
                    if (tMaxY > 1 + Eps) return false;
                    var nxt = new Tile(x, y + stepY);
                    if (!OrthoClear(s, cur, nxt)) return false;
                    y = nxt.y; tMaxY += tDY;
                }
                if (!Grid.InBounds(s.grid, x, y)) return false;
                if (BlockedCell(s, target, opaque, x, y) || PostAt((int)x, (int)y)) return false;
            }
            return false;
        }


        /// <summary>
        /// Can a blow or a blast get from one spot to the other? The straight line must not pass a wall, window, closed
        /// door or the void. A line through an exact corner needs one of the two ways round it to be open.
        /// </summary>
        public static bool CanReach(EngineState s, Tile from, Tile to)
        {
            int steps = Math.Max(1, (int)Math.Ceiling(from.Dist(to) * 16));
            var cur = from.Cell;
            bool Open(Tile a, Tile b) => Grid.CellAt(s.grid, b) != CellKind.Void && Grid.EdgePassable(Grid.EdgeBetween(s.grid, a, b));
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
            return true;
        }

        // samples stay inside the cell they belong to
        private static double Into(double v, double c) => Math.Min(c + 0.95, Math.Max(c + 0.05, v));

        public static bool HasLineOfSight(EngineState s, Tile from, Tile to, Blockers opaque = null)
        {
            opaque = opaque ?? OpaqueTiles(s);
            Tile a = from.Cell, b = to.Cell;
            if (a == b) return true;
            if (!Grid.InBounds(s.grid, to.x, to.y)) return false;
            // centre -> each sample in the target, and each sample in the viewer -> target centre: the set of lines is
            // the same whichever end looks, so sight is symmetric up to traversal tie-breaking
            double cx = from.x + 0.5, cy = from.y + 0.5, tx = to.x + 0.5, ty = to.y + 0.5;
            foreach (var f in TargetSamples)
                if (TraceLine(s, a, cx, cy, Into(to.x + f[0], b.x), Into(to.y + f[1], b.y), b, opaque)) return true;
            foreach (var f in TargetSamples)
                if (TraceLine(s, a, Into(from.x + f[0], a.x), Into(from.y + f[1], a.y), tx, ty, b, opaque)) return true;
            return false;
        }

        /// <summary>One straight look from exactly here to exactly there: what a vision cone shows is what its owner sees.</summary>
        public static bool SightLine(EngineState s, Tile from, Tile to, Blockers opaque = null)
        {
            opaque = opaque ?? OpaqueTiles(s);
            Tile a = from.Cell, b = to.Cell;
            if (!Grid.InBounds(s.grid, to.x, to.y)) return false;
            return TraceLine(s, a, from.x + 0.5, from.y + 0.5, to.x + 0.5, to.y + 0.5, b, opaque);
        }

        /// <summary>How far a look in direction (dx, dy) (unit length) gets before a wall, door, pit wall, post or smoke stops it.</summary>
        public static double CastRay(EngineState s, Tile from, double dx, double dy, double max, Blockers opaque = null)
        {
            opaque = opaque ?? OpaqueTiles(s);
            double best = max, r2 = PostRadius * PostRadius;
            var home = from.Cell;
            if (!opaque.HasFastPosts)
            {
                foreach (var p in opaque.posts)
                {
                    double px = p.x - from.x, py = p.y - from.y, along = px * dx + py * dy, off2 = px * px + py * py - along * along;
                    if (along <= 0 || off2 >= r2 || p == home) continue;
                    double tp = along - Math.Sqrt(r2 - off2);
                    if (tp > 0 && tp < best) best = tp;
                }
            }
            double x = home.x, y = home.y, ox = from.x + 0.5, oy = from.y + 0.5;
            int sx = Math.Sign(dx), sy = Math.Sign(dy);
            double ddx = sx != 0 ? Math.Abs(1 / dx) : double.PositiveInfinity, ddy = sy != 0 ? Math.Abs(1 / dy) : double.PositiveInfinity;
            double mx = sx != 0 ? ((sx > 0 ? x + 1 : x) - ox) / dx : double.PositiveInfinity, my = sy != 0 ? ((sy > 0 ? y + 1 : y) - oy) / dy : double.PositiveInfinity;
            for (int i = 0; i < 256; i++)
            {
                if (opaque.HasFastPosts && (x != home.x || y != home.y) && opaque.HasPost((int)x, (int)y))
                {
                    double px = x - from.x, py = y - from.y, along = px * dx + py * dy, off2 = px * px + py * py - along * along;
                    if (along > 0 && off2 < r2)
                    {
                        double tp = along - Math.Sqrt(r2 - off2);
                        if (tp > 0 && tp < best) best = tp;
                    }
                }
                bool horiz = mx < my;
                double t = horiz ? mx : my;
                if (t >= best) return best;
                var n = horiz ? new Tile(x + sx, y) : new Tile(x, y + sy);
                if (Grid.EdgeOpaque(Grid.EdgeBetween(s.grid, new Tile(x, y), n)) || Grid.CellAt(s.grid, n) == CellKind.Void || opaque.HasCell((int)n.x, (int)n.y)) return t;
                x = n.x; y = n.y;
                if (horiz) mx += ddx; else my += ddy;
            }
            return best;
        }

        /// <summary>Every tile visible from `at` within the radius (centre to centre), in row order.</summary>
        public static List<string> VisibleTiles(EngineState s, Tile at, int radius, Blockers opaque = null)
        {
            opaque = opaque ?? OpaqueTiles(s);
            var list = new List<string>();
            var from = at.Cell;
            double r2 = (double)radius * radius;
            for (int y = Math.Max(0, (int)from.y - radius); y <= Math.Min(s.grid.h - 1, (int)from.y + radius); y++)
                for (int x = Math.Max(0, (int)from.x - radius); x <= Math.Min(s.grid.w - 1, (int)from.x + radius); x++)
                {
                    if ((x - from.x) * (x - from.x) + (y - from.y) * (y - from.y) > r2) continue;
                    if (HasLineOfSight(s, at, new Tile(x, y), opaque)) list.Add(Str.Key(x, y));
                }
            return list;
        }

        /// <summary>Everything any member of a faction can see (the party's shared fog of war).</summary>
        public static KeySet FactionVision(EngineState s, string faction, int radius)
        {
            var opaque = OpaqueTiles(s);
            var seen = new KeySet();
            foreach (var e in s.entities.Values)
            {
                if (e.faction != faction || e.kind == "prop") continue;
                foreach (var k in VisibleTiles(s, e.pos, radius, opaque)) seen.Add(k);
            }
            return seen;
        }
    }
}
