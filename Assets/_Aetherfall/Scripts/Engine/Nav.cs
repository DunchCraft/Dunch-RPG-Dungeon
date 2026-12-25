// Free-space geometry. Positions are continuous: (3, 4) is still the centre of cell (3, 4), and a cell spans half a
// unit either way. Everything solid is a rectangle (void cells, blocking props, and walls with no thickness); a
// creature is a disc. A spot or a straight walk is legal when the disc clears every rectangle. Only +, *, sqrt are
// used, so every machine computes the same answer.
using System;
using System.Collections.Generic;
using System.Text;

namespace Aetherfall.Engine
{
    public sealed class Nav
    {
        public int w, h;
        public bool[] solid, wallE, wallS;
        public int[] mult;
        public bool rough;
        /// <summary>half-unit lattice: node (i, j) sits at (i / 2, j / 2); links are filled on demand (bit d = direction d is clear)</summary>
        public int nx, ny;
        public byte[] links;
        public bool[] known;
    }

    public static class Navigation
    {
        public const double CreatureRadius = 0.31;
        /// <summary>two bodies may not overlap: centres at least this far apart</summary>
        public const double Body = CreatureRadius * 2;
        private const double Slack = 0.01;   // positions are rounded to 0.01, so allow that much
        private const double R2 = (CreatureRadius - Slack) * (CreatureRadius - Slack);

        public static readonly int[][] Dirs =
        {
            new[] { 0, -1 }, new[] { 1, 0 }, new[] { 0, 1 }, new[] { -1, 0 },
            new[] { 1, -1 }, new[] { 1, 1 }, new[] { -1, 1 }, new[] { -1, -1 },
        };

        private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);
        private static ulong MixStr(ulong h, string s)
        {
            if (s == null) return Mix(h, 0);
            for (int i = 0; i < s.Length; i++) h = unchecked((h ^ s[i]) * 1099511628211UL);
            return Mix(h, 0xff);
        }

        /// <summary>The fixed obstacles of this moment (doors, furniture), memoised via zero-allocation 64-bit FNV-1a signature.</summary>
        public static Nav Of(EngineState s)
        {
            var g = s.grid;
            ulong sig = 14695981039346656037UL;
            sig = Mix(Mix(sig, (ulong)g.w), (ulong)g.h);
            foreach (var kv in g.edges)
                if (!Grid.EdgePassable(kv.Value)) sig = MixStr(sig, kv.Key);
            sig = Mix(sig, 0x7f7f);
            foreach (var e in s.entities.Values)
                if (e.kind == "prop" && e.blocks)
                {
                    sig = Mix(sig, unchecked((ulong)BitConverter.DoubleToInt64Bits(e.pos.x)));
                    sig = Mix(sig, unchecked((ulong)BitConverter.DoubleToInt64Bits(e.pos.y)));
                    sig = Mix(sig, (ulong)((e.size?.w ?? 1) * 1024 + (e.size?.h ?? 1)));
                }
            var bucket = g.Cache.navFast;
            if (bucket.TryGetValue(sig, out var nav)) return nav;
            var props = new List<Tile>();
            foreach (var e in s.entities.Values)
                if (e.kind == "prop" && e.blocks)
                    foreach (var t in Entities.Footprint(e)) props.Add(t);
            nav = Build(g, props);
            if (bucket.Count > 64) bucket.Clear();
            bucket[sig] = nav;
            return nav;
        }

        private static Nav Build(GridState g, List<Tile> props)
        {
            int n = g.w * g.h;
            var nav = new Nav { w = g.w, h = g.h, solid = new bool[n], wallE = new bool[n], wallS = new bool[n], mult = new int[n] };
            for (int i = 0; i < n; i++)
            {
                var c = g.cells[i];
                nav.solid[i] = !Grid.Standable(c);
                nav.mult[i] = Grid.CellCostMult(c);
                if (nav.mult[i] > 1) nav.rough = true;
            }
            foreach (var t in props)
                if (t.x >= 0 && t.y >= 0 && t.x < g.w && t.y < g.h) nav.solid[(int)t.y * g.w + (int)t.x] = true;
            foreach (var kv in g.edges)
            {
                if (Grid.EdgePassable(kv.Value)) continue;
                var parts = kv.Key.Split(',');
                int x = int.Parse(parts[0]), y = int.Parse(parts[1]), i = y * g.w + x;
                if (x >= 0 && y >= 0 && i < n) (parts[2] == "E" ? nav.wallE : nav.wallS)[i] = true;
            }
            if (g.heights != null && g.heights.Length >= n)
                for (int y = 0; y < g.h; y++)
                    for (int x = 0; x < g.w; x++)
                    {
                        int i = y * g.w + x, h0 = g.heights[i];
                        if (x + 1 < g.w && Math.Abs(h0 - g.heights[i + 1]) >= Grid.CliffStepCm) nav.wallE[i] = true;
                        if (y + 1 < g.h && Math.Abs(h0 - g.heights[i + g.w]) >= Grid.CliffStepCm) nav.wallS[i] = true;
                    }
            nav.nx = g.w * 2 - 1;
            nav.ny = g.h * 2 - 1;
            nav.links = new byte[nav.nx * nav.ny];
            nav.known = new bool[nav.nx * nav.ny];
            return nav;
        }

        private static double PtSeg2(double px, double py, double ax, double ay, double bx, double by)
        {
            double dx = bx - ax, dy = by - ay, l = dx * dx + dy * dy;
            double t = l != 0 ? ((px - ax) * dx + (py - ay) * dy) / l : 0;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            double x = ax + dx * t - px, y = ay + dy * t - py;
            return x * x + y * y;
        }
        public static double SegPointDist2(Tile p, Tile a, Tile b) => PtSeg2(p.x, p.y, a.x, a.y, b.x, b.y);

        private static bool Clip(double p, double d, double lo, double hi, ref double t0, ref double t1)
        {
            if (d == 0) return !(p < lo || p > hi);
            double u = (lo - p) / d, v = (hi - p) / d;
            if (u > v) { double w = u; u = v; v = w; }
            if (u > t0) t0 = u;
            if (v < t1) t1 = v;
            return !(t0 > t1);
        }

        /// <summary>Does the segment pass closer than sqrt(r2) to the rectangle?</summary>
        private static bool HitsRect(double ax, double ay, double bx, double by, double x0, double y0, double x1, double y1, double r2)
        {
            // the segment enters the rectangle itself
            double t0 = 0, t1 = 1;
            if (Clip(ax, bx - ax, x0, x1, ref t0, ref t1) && Clip(ay, by - ay, y0, y1, ref t0, ref t1)) return true;
            if (r2 <= 0) return false;
            if (EndNear(ax, ay, x0, y0, x1, y1, r2) || EndNear(bx, by, x0, y0, x1, y1, r2)) return true;
            return PtSeg2(x0, y0, ax, ay, bx, by) < r2 || PtSeg2(x1, y0, ax, ay, bx, by) < r2 || PtSeg2(x0, y1, ax, ay, bx, by) < r2 || PtSeg2(x1, y1, ax, ay, bx, by) < r2;
        }
        private static bool EndNear(double px, double py, double x0, double y0, double x1, double y1, double r2)
        {
            double ex = px < x0 ? x0 - px : px > x1 ? px - x1 : 0, ey = py < y0 ? y0 - py : py > y1 ? py - y1 : 0;
            return ex * ex + ey * ey < r2;
        }

        /// <summary>Can the disc slide straight from a to b (a == b: stand there) without touching anything solid?</summary>
        public static bool ClearLine(Nav n, double ax, double ay, double bx, double by)
        {
            double lx = Math.Min(ax, bx), hx = Math.Max(ax, bx), ly = Math.Min(ay, by), hy = Math.Max(ay, by), r = CreatureRadius;
            int cx0 = (int)Math.Floor(lx - r + 0.5), cx1 = (int)Math.Floor(hx + r + 0.5), cy0 = (int)Math.Floor(ly - r + 0.5), cy1 = (int)Math.Floor(hy + r + 0.5);
            for (int y = cy0 - 1; y <= cy1; y++)
                for (int x = cx0 - 1; x <= cx1; x++)
                {
                    bool outside = x < 0 || y < 0 || x >= n.w || y >= n.h;
                    int i = y * n.w + x;
                    if (x >= cx0 && y >= cy0 && (outside || n.solid[i]))
                    {
                        if (HitsRect(ax, ay, bx, by, x - 0.5, y - 0.5, x + 0.5, y + 0.5, R2)) return false;
                        continue;
                    }
                    if (outside) continue;
                    if (n.wallE[i] && HitsRect(ax, ay, bx, by, x + 0.5, y - 0.5, x + 0.5, y + 0.5, R2)) return false;
                    if (n.wallS[i] && HitsRect(ax, ay, bx, by, x - 0.5, y + 0.5, x + 0.5, y + 0.5, R2)) return false;
                }
            return true;
        }

        /// <summary>Does the bare line cross or touch this cell? Known traps and fire are walked round, not brushed past.</summary>
        public static bool CrossesCell(Tile a, Tile b, double x, double y) => HitsRect(a.x, a.y, b.x, b.y, x - 0.505, y - 0.505, x + 0.505, y + 0.505, 0);

        /// <summary>Which of the 8 lattice steps from node k are clear.</summary>
        public static int LinksOf(Nav n, int k)
        {
            if (n.known[k]) return n.links[k];
            int i = k % n.nx, j = (k - i) / n.nx;
            double x = i / 2.0, y = j / 2.0;
            int m = 0;
            if (ClearLine(n, x, y, x, y))
                for (int d = 0; d < 8; d++)
                {
                    int ii = i + Dirs[d][0], jj = j + Dirs[d][1];
                    if (ii < 0 || jj < 0 || ii >= n.nx || jj >= n.ny) continue;
                    if (ClearLine(n, x, y, ii / 2.0, jj / 2.0)) m |= 1 << d;
                }
            n.known[k] = true;
            n.links[k] = (byte)m;
            return m;
        }

        [ThreadStatic] private static double[] cutScratch;

        /// <summary>Movement cost of a straight walk: its length, twice over inside rubble and water.</summary>
        public static double LineCost(Nav n, Tile a, Tile b)
        {
            double dx = b.x - a.x, dy = b.y - a.y, len = Math.Sqrt(dx * dx + dy * dy);
            if (!n.rough || len == 0) return len;
            var ts = cutScratch ?? (cutScratch = new double[64]);
            int count = 2;
            ts[0] = 0; ts[1] = 1;
            count = Cuts(ref ts, count, a.x, dx);
            count = Cuts(ref ts, count, a.y, dy);
            if (ts != cutScratch) cutScratch = ts;
            if (count <= 12)
            {
                for (int i = 1; i < count; i++)
                {
                    double v = ts[i];
                    int j = i - 1;
                    while (j >= 0 && ts[j] > v) { ts[j + 1] = ts[j]; j--; }
                    ts[j + 1] = v;
                }
            }
            else Array.Sort(ts, 0, count);
            double cost = 0;
            for (int i = 1; i < count; i++)
            {
                double t = (ts[i - 1] + ts[i]) / 2;
                int x = (int)Math.Floor(a.x + dx * t + 0.5), y = (int)Math.Floor(a.y + dy * t + 0.5);
                cost += (ts[i] - ts[i - 1]) * len * (x < 0 || y < 0 || x >= n.w || y >= n.h ? 1 : n.mult[y * n.w + x]);
            }
            return cost;
        }
        private static int Cuts(ref double[] ts, int count, double p, double d)
        {
            if (d == 0) return count;
            double lo = Math.Min(p, p + d), hi = Math.Max(p, p + d);
            for (double k = Math.Ceiling(lo - 0.5) + 0.5; k < hi; k++)
            {
                double t = (k - p) / d;
                if (t > 0 && t < 1)
                {
                    if (count == ts.Length) Array.Resize(ref ts, ts.Length * 2);
                    ts[count++] = t;
                }
            }
            return count;
        }
    }
}
