// Free-space pathfinding. A* over a half-unit lattice finds the way round, then the path is pulled tight into
// straight any-angle legs. Cost is plain Euclidean length (1 unit = 5 ft), doubled inside rubble and water. Allies
// can be walked past but not stopped on; standing enemies and blocking props cannot be entered. Closed or locked
// doors stop movement until opened. Deterministic: ties break by insertion order.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    /// <summary>The corners walked to, ending on the goal.</summary>
    public sealed class PathResult
    {
        public List<Tile> path = new List<Tile>();
        public double cost;
    }

    public sealed class ReachField
    {
        public int nx, ny;
        /// <summary>movement cost to lattice node (i / 2, j / 2); infinity when out of reach</summary>
        public double[] cost;
        /// <summary>the corner each node is walked to from</summary>
        public Tile?[] root;
    }

    public static class Pathfinding
    {
        private const double Touch = Navigation.Body - 0.01;

        private static bool Near(Tile a, Tile b, double d) => a.Dist2(b) < d * d;
        private static bool Lying(Entity o) => o.dead || (o.conditions != null && o.conditions.Exists(c => c.id == "downed" || c.id == "shade"));

        internal static List<Tile> BlockersFor(EngineState s, string excludeId)
        {
            var list = new List<Tile>(16);
            foreach (var kv in s.entities)
            {
                var o = kv.Value;
                if (kv.Key != excludeId && Entities.IsCreature(o) && !o.dead) list.Add(o.pos);
            }
            return list;
        }

        internal static bool CanStandFast(Nav nav, Tile p, List<Tile> blockers)
        {
            if (!Navigation.ClearLine(nav, p.x, p.y, p.x, p.y)) return false;
            const double touch2 = Touch * Touch;
            for (int i = 0; i < blockers.Count; i++)
                if (blockers[i].Dist2(p) < touch2) return false;
            return true;
        }

        /// <summary>May this creature stop here? Clear of walls and furniture, and not on top of anyone living.</summary>
        public static bool CanStand(EngineState s, string id, Tile p, Nav nav = null)
        {
            nav = nav ?? Navigation.Of(s);
            if (!Navigation.ClearLine(nav, p.x, p.y, p.x, p.y)) return false;
            foreach (var kv in s.entities)
            {
                var o = kv.Value;
                if (kv.Key != id && Entities.IsCreature(o) && !o.dead && Near(o.pos, p, Touch)) return false;
            }
            return true;
        }

        /// <summary>The nearest spot to p where the creature may stop (cursor help near walls and other bodies).</summary>
        public static Tile? NearestStand(EngineState s, string id, Tile p, double radius = 0.75)
        {
            var nav = Navigation.Of(s);
            var blockers = BlockersFor(s, id);
            var at = new Tile(Quantize.Round2(p.x), Quantize.Round2(p.y));
            if (CanStandFast(nav, at, blockers)) return at;
            for (double r = 0.1; r <= radius + 1e-9; r += 0.1)
                for (int i = 0; i < 16; i++)
                {
                    double a = i * Math.PI / 8;
                    var t = new Tile(Quantize.Round2(p.x + Math.Cos(a) * r), Quantize.Round2(p.y + Math.Sin(a) * r));
                    if (CanStandFast(nav, t, blockers)) return t;
                }
            return null;
        }

        /// <summary>Zero-allocation array-backed binary min-heap on (priority, insertion order) + generation-stamped A* scratch buffers.</summary>
        private sealed class SearchScratch
        {
            public double[] g = Array.Empty<double>();
            public int[] from = Array.Empty<int>();
            public int[] gGen = Array.Empty<int>();
            public int[] shutGen = Array.Empty<int>();
            public int[] exitGen = Array.Empty<int>();
            public int gen;

            private double[] hf = new double[256];
            private int[] hv = new int[256];
            private int[] ho = new int[256];
            private int count, seq;

            public int Size => count;
            public double Top => hf[0];

            public int Begin(int size)
            {
                if (g.Length < size)
                {
                    int cap = Math.Max(size, g.Length * 2);
                    g = new double[cap];
                    from = new int[cap];
                    gGen = new int[cap];
                    shutGen = new int[cap];
                    exitGen = new int[cap];
                }
                if (++gen == int.MaxValue)
                {
                    Array.Clear(gGen, 0, gGen.Length);
                    Array.Clear(shutGen, 0, shutGen.Length);
                    Array.Clear(exitGen, 0, exitGen.Length);
                    gen = 1;
                }
                count = 0;
                seq = 0;
                return gen;
            }

            private bool Lt(int a, int b) => hf[a] != hf[b] ? hf[a] < hf[b] : ho[a] < ho[b];

            public void Push(double priority, int value)
            {
                if (count == hf.Length)
                {
                    int next = hf.Length * 2;
                    Array.Resize(ref hf, next);
                    Array.Resize(ref hv, next);
                    Array.Resize(ref ho, next);
                }
                int c = count++;
                hf[c] = priority; hv[c] = value; ho[c] = seq++;
                while (c > 0)
                {
                    int p = (c - 1) >> 1;
                    if (!Lt(c, p)) break;
                    (hf[c], hf[p]) = (hf[p], hf[c]);
                    (hv[c], hv[p]) = (hv[p], hv[c]);
                    (ho[c], ho[p]) = (ho[p], ho[c]);
                    c = p;
                }
            }

            public int Pop()
            {
                int value = hv[0];
                int e = --count;
                if (e > 0)
                {
                    hf[0] = hf[e]; hv[0] = hv[e]; ho[0] = ho[e];
                    int c = 0;
                    for (; ; )
                    {
                        int l = (c << 1) + 1, r = l + 1, m = c;
                        if (l < e && Lt(l, m)) m = l;
                        if (r < e && Lt(r, m)) m = r;
                        if (m == c) break;
                        (hf[c], hf[m]) = (hf[m], hf[c]);
                        (hv[c], hv[m]) = (hv[m], hv[c]);
                        (ho[c], ho[m]) = (ho[m], ho[c]);
                        c = m;
                    }
                }
                return value;
            }
        }

        [ThreadStatic] private static SearchScratch pathScratch;
        [ThreadStatic] private static SearchScratch fieldScratch;

        /// <summary>Everything one creature's walk must respect right now.</summary>
        private sealed class Walk
        {
            public readonly Nav nav;
            public readonly List<Tile> foes = new List<Tile>();
            private readonly bool[] ring;                       // a foe is near enough to need the exact test
            private readonly List<Tile> avoid = new List<Tile>();
            private readonly bool[] shun;
            public readonly Entity mover;

            public Walk(EngineState s, Entity mover, ICollection<string> avoidCells = null, Tile? goal = null)
            {
                this.mover = mover;
                nav = Navigation.Of(s);
                var n = nav;
                var start = mover.pos;
                foreach (var kv in s.entities)
                {
                    var o = kv.Value;
                    if (kv.Key != mover.id && Entities.IsCreature(o) && Entities.Relation(mover, o) == "enemy" && !Lying(o) && !Near(o.pos, start, Touch)) foes.Add(o.pos);
                }
                ring = new bool[foes.Count > 0 ? n.nx * n.ny : 0];
                foreach (var f in foes)
                    for (int j = Math.Max(0, (int)Math.Floor(f.y * 2) - 2); j <= Math.Min(n.ny - 1, (int)Math.Floor(f.y * 2) + 3); j++)
                        for (int i = Math.Max(0, (int)Math.Floor(f.x * 2) - 2); i <= Math.Min(n.nx - 1, (int)Math.Floor(f.x * 2) + 3); i++) ring[j * n.nx + i] = true;
                if (avoidCells != null && avoidCells.Count > 0)
                {
                    var skip = new HashSet<string>(StringComparer.Ordinal) { Str.Key(start) };
                    if (goal != null) skip.Add(Str.Key(goal.Value));
                    var keys = new List<string>(avoidCells);
                    keys.Sort(string.CompareOrdinal);
                    foreach (var k in keys)
                        if (!skip.Contains(k)) avoid.Add(Str.ParseKey(k));
                    if (avoid.Count > 0)
                    {
                        shun = new bool[n.nx * n.ny];
                        foreach (var t in avoid)
                            for (int j = Math.Max(0, (int)t.y * 2 - 1); j <= Math.Min(n.ny - 1, (int)t.y * 2 + 1); j++)
                                for (int i = Math.Max(0, (int)t.x * 2 - 1); i <= Math.Min(n.nx - 1, (int)t.x * 2 + 1); i++) shun[j * n.nx + i] = true;
                    }
                }
            }

            public bool Bodies(Tile a, Tile b)
            {
                foreach (var f in foes)
                    if (Navigation.SegPointDist2(f, a, b) < Touch * Touch) return false;
                return true;
            }
            public bool Clear(Tile a, Tile b)
            {
                if (!Navigation.ClearLine(nav, a.x, a.y, b.x, b.y) || !Bodies(a, b)) return false;
                foreach (var t in avoid)
                    if (Navigation.CrossesCell(a, b, t.x, t.y)) return false;
                return true;
            }
            public Tile At(int k)
            {
                int i = k % nav.nx;
                return new Tile(i / 2.0, (k - i) / nav.nx / 2.0);
            }
            /// <summary>The lattice step k -> m (static links already checked).</summary>
            public bool Step(int k, int m)
            {
                if (ring.Length > 0 && (ring[k] || ring[m]) && !Bodies(At(k), At(m))) return false;
                if (shun != null && (shun[k] || shun[m]))
                {
                    Tile a = At(k), b = At(m);
                    foreach (var t in avoid)
                        if (Navigation.CrossesCell(a, b, t.x, t.y)) return false;
                }
                return true;
            }
            /// <summary>Lattice nodes a creature at p can step onto directly.</summary>
            public List<int> Entry(Tile p)
            {
                var n = nav;
                var list = new List<int>();
                int i0 = Quantize.RoundHalfUp(p.x * 2), j0 = Quantize.RoundHalfUp(p.y * 2);
                if (i0 / 2.0 == p.x && j0 / 2.0 == p.y && i0 >= 0 && j0 >= 0 && i0 < n.nx && j0 < n.ny)
                {
                    list.Add(j0 * n.nx + i0);
                    return list;
                }
                for (int j = Math.Max(0, j0 - 1); j <= Math.Min(n.ny - 1, j0 + 1); j++)
                    for (int i = Math.Max(0, i0 - 1); i <= Math.Min(n.nx - 1, i0 + 1); i++)
                        if (Clear(p, new Tile(i / 2.0, j / 2.0))) list.Add(j * n.nx + i);
                return list;
            }
        }

        private static PathResult Done(Nav n, List<Tile> pts, double budget)
        {
            double c = 0;
            for (int i = 1; i < pts.Count; i++) c += Navigation.LineCost(n, pts[i - 1], pts[i]);
            c = Quantize.Round2(c);
            return c > budget ? null : new PathResult { path = pts.GetRange(1, pts.Count - 1), cost = c };
        }

        /// <summary>avoid: cells to route round unless they hold the goal (known traps).</summary>
        public static PathResult FindPath(EngineState s, string entityId, Tile goalIn, double budget = double.PositiveInfinity, ICollection<string> avoid = null)
        {
            var mover = s.E(entityId);
            if (mover == null) return null;
            Tile start = mover.pos, goal = new Tile(Quantize.Round2(goalIn.x), Quantize.Round2(goalIn.y));
            if (start == goal) return new PathResult { cost = 0 };
            if (!CanStand(s, entityId, goal)) return null;
            var w = new Walk(s, mover, avoid, goal);
            var n = w.nav;
            double len = start.Dist(goal);
            if (w.Clear(start, goal) && Navigation.LineCost(n, start, goal) <= len + 1e-9) return Done(n, new List<Tile> { start, goal }, budget);
            // A* over the lattice (zero-allocation generation-stamped buffers)
            int size = n.nx * n.ny;
            var sc = pathScratch ?? (pathScratch = new SearchScratch());
            int gen = sc.Begin(size);
            var g = sc.g;
            var gGen = sc.gGen;
            var from = sc.from;
            var shutGen = sc.shutGen;
            var exitGen = sc.exitGen;
            double H(int k)
            {
                int i = k % n.nx, j = (k - i) / n.nx;
                double x = i / 2.0 - goal.x, y = j / 2.0 - goal.y;
                return Math.Sqrt(x * x + y * y);
            }
            foreach (var k in w.Entry(start))
            {
                g[k] = Navigation.LineCost(n, start, w.At(k));
                gGen[k] = gen;
                from[k] = -1;
                sc.Push(g[k] + H(k), k);
            }
            double best = w.Clear(start, goal) ? Navigation.LineCost(n, start, goal) : double.PositiveInfinity;
            int last = -1;
            foreach (var ex in w.Entry(goal)) exitGen[ex] = gen;
            while (sc.Size > 0 && sc.Top < best)
            {
                int k = sc.Pop();
                if (shutGen[k] == gen) continue;
                shutGen[k] = gen;
                if (exitGen[k] == gen)
                {
                    double c = g[k] + Navigation.LineCost(n, w.At(k), goal);
                    if (c < best) { best = c; last = k; }
                }
                int m = Navigation.LinksOf(n, k);
                if (m == 0) continue;
                var a = w.At(k);
                for (int d = 0; d < 8; d++)
                {
                    if ((m & (1 << d)) == 0) continue;
                    int q = k + Navigation.Dirs[d][0] + Navigation.Dirs[d][1] * n.nx;
                    if (shutGen[q] == gen || !w.Step(k, q)) continue;
                    double c = g[k] + (n.rough ? Navigation.LineCost(n, a, w.At(q)) : d < 4 ? 0.5 : Math.Sqrt(0.5));
                    double curG = gGen[q] == gen ? g[q] : double.PositiveInfinity;
                    if (c < curG - 1e-12) { g[q] = c; gGen[q] = gen; from[q] = k; sc.Push(c + H(q), q); }
                }
            }
            if (double.IsPositiveInfinity(best)) return null;
            var pts = new List<Tile> { goal };
            for (int k = last; k >= 0; k = from[k])
            {
                var p = w.At(k);
                if (p != pts[0]) pts.Insert(0, p);
            }
            if (pts[0] != start) pts.Insert(0, start);
            return Done(n, Tighten(w, Pull(w, pts)), budget);
        }

        /// <summary>Slide each bend in toward the straight line until the body brushes the corner it goes round.</summary>
        private static List<Tile> Tighten(Walk w, List<Tile> pts)
        {
            var list = new List<Tile>(pts);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 1; i < list.Count - 1; i++)
                {
                    Tile a = list[i - 1], b = list[i], c = list[i + 1];
                    double dx = c.x - a.x, dy = c.y - a.y, l = dx * dx + dy * dy;
                    if (l == 0) continue;
                    double t = Math.Max(0, Math.Min(1, ((b.x - a.x) * dx + (b.y - a.y) * dy) / l));
                    var m = new Tile(a.x + dx * t, a.y + dy * t);
                    Tile At(double u) => new Tile(Quantize.Round2(b.x + (m.x - b.x) * u), Quantize.Round2(b.y + (m.y - b.y) * u));
                    double lo = 0, hi = 1;
                    for (int k = 0; k < 6; k++)
                    {
                        double u = (lo + hi) / 2;
                        var q = At(u);
                        if (w.Clear(a, q) && w.Clear(q, c)) lo = u; else hi = u;
                    }
                    var p = At(lo);
                    if (lo != 0 && Navigation.LineCost(w.nav, a, p) + Navigation.LineCost(w.nav, p, c) < Navigation.LineCost(w.nav, a, b) + Navigation.LineCost(w.nav, b, c) - 1e-6) list[i] = p;
                }
            return list;
        }

        /// <summary>String-pulling: skip every corner a straight walk can skip without costing more.</summary>
        private static List<Tile> Pull(Walk w, List<Tile> pts)
        {
            var acc = new double[pts.Count];
            for (int i = 1; i < pts.Count; i++) acc[i] = acc[i - 1] + Navigation.LineCost(w.nav, pts[i - 1], pts[i]);
            var list = new List<Tile> { pts[0] };
            for (int i = 0; i < pts.Count - 1;)
            {
                int j = pts.Count - 1;
                while (j > i + 1 && !(Navigation.LineCost(w.nav, pts[i], pts[j]) <= acc[j] - acc[i] + 1e-6 && w.Clear(pts[i], pts[j]))) j--;
                list.Add(pts[j]);
                i = j;
            }
            return list;
        }

        /// <summary>How far the creature can get: any-angle cost to every half-unit node within the budget.</summary>
        public static ReachField Field(EngineState s, string entityId, double budget)
        {
            var mover = s.E(entityId);
            var w = new Walk(s, mover);
            var n = w.nav;
            int size = n.nx * n.ny;
            var cost = new double[size];
            var root = new Tile?[size];
            for (int i = 0; i < size; i++) cost[i] = double.PositiveInfinity;
            var sc = fieldScratch ?? (fieldScratch = new SearchScratch());
            int gen = sc.Begin(size);
            var shutGen = sc.shutGen;
            var start = mover.pos;
            foreach (var k in w.Entry(start))
            {
                double c = Navigation.LineCost(n, start, w.At(k));
                if (c > budget + 1e-9) continue;
                cost[k] = c;
                root[k] = start;
                sc.Push(c, k);
            }
            while (sc.Size > 0)
            {
                int k = sc.Pop();
                if (shutGen[k] == gen) continue;
                shutGen[k] = gen;
                int m = Navigation.LinksOf(n, k);
                var a = w.At(k);
                var r = root[k].Value;
                double rBaseCost = r == start ? 0 : cost[(int)(r.y * 2) * n.nx + (int)(r.x * 2)];
                for (int d = 0; d < 8; d++)
                {
                    if ((m & (1 << d)) == 0) continue;
                    int q = k + Navigation.Dirs[d][0] + Navigation.Dirs[d][1] * n.nx;
                    if (shutGen[q] == gen || !w.Step(k, q)) continue;
                    var b = w.At(q);
                    double direct = rBaseCost + Navigation.LineCost(n, r, b), old = cost[q];
                    if (direct > budget + 1e-9 || direct >= old - 1e-12) continue;
                    double c = cost[k] + (n.rough ? Navigation.LineCost(n, a, b) : d < 4 ? 0.5 : Math.Sqrt(0.5));
                    var via = a;
                    if (direct <= c + 1e-9 && w.Clear(r, b)) { c = direct; via = r; }
                    if (c > budget + 1e-9 || c >= old - 1e-12) continue;
                    cost[q] = c;
                    root[q] = via;
                    sc.Push(c, q);
                }
            }
            return new ReachField { nx = n.nx, ny = n.ny, cost = cost, root = root };
        }

        /// <summary>The route the reach field promises, for when the quick search comes back a hair longer than the move left.</summary>
        public static PathResult ReachPath(EngineState s, string id, Tile goal, double budget)
        {
            if (!CanStand(s, id, goal)) return null;
            var f = Field(s, id, budget);
            var w = new Walk(s, s.E(id));
            double best = budget + 1e-9;
            int at = -1;
            foreach (var k in w.Entry(goal))
            {
                double c = f.cost[k] + Navigation.LineCost(w.nav, w.At(k), goal);
                if (c <= best) { best = c; at = k; }
            }
            if (at < 0) return null;
            var pts = new List<Tile> { goal };
            Tile? p = w.At(at);
            while (p != null)
            {
                var v = p.Value;
                if (v != pts[0]) pts.Insert(0, v);
                if (Math.Floor(v.x * 2) != v.x * 2 || Math.Floor(v.y * 2) != v.y * 2) break;
                p = f.root[(int)(v.y * 2) * f.nx + (int)(v.x * 2)];
                if (p != null && p.Value == pts[0]) break;
            }
            var start = s.E(id).pos;
            if (pts[0] != start) return null;
            return new PathResult { path = pts.GetRange(1, pts.Count - 1), cost = Quantize.Round2(best) };
        }

        /// <summary>Every cell centre the entity can stop on within the budget, with its cost. Its own cell is always 0.</summary>
        public static SMap<double> ReachableTiles(EngineState s, string entityId, double budget)
        {
            var mover = s.E(entityId);
            var list = new SMap<double>();
            if (mover == null) return list;
            var own = mover.pos.Cell;
            list[Str.Key(own)] = 0;
            var f = Field(s, entityId, budget);
            var nav = Navigation.Of(s);
            var blockers = BlockersFor(s, entityId);
            for (int y = 0; y < s.grid.h; y++)
                for (int x = 0; x < s.grid.w; x++)
                {
                    double c = f.cost[y * 2 * f.nx + x * 2];
                    if (double.IsPositiveInfinity(c) || (x == own.x && y == own.y)) continue;
                    if (CanStandFast(nav, new Tile(x, y), blockers)) list[Str.Key(x, y)] = Quantize.Round2(c);
                }
            return list;
        }

        /// <summary>The edge of the reachable area as segments [x0, y0, x1, y1, ...] (marching squares over the field).</summary>
        public static List<double> ReachOutline(ReachField f, double budget)
        {
            double V(int i, int j) => i < 0 || j < 0 || i >= f.nx || j >= f.ny ? budget + 0.5 : Math.Min(f.cost[j * f.nx + i], budget + 0.5);
            var list = new List<double>();
            bool On(double q) => q <= budget;
            double Mix(double p, double q) => Math.Max(0, Math.Min(1, (budget - p) / (q - p == 0 ? 1 : q - p)));
            var pts = new List<(double x, double y)>(4);
            for (int j = -1; j < f.ny; j++)
                for (int i = -1; i < f.nx; i++)
                {
                    double a = V(i, j), b = V(i + 1, j), c = V(i + 1, j + 1), d = V(i, j + 1);
                    pts.Clear();
                    if (On(a) != On(b)) pts.Add((i + Mix(a, b), j));
                    if (On(b) != On(c)) pts.Add((i + 1, j + Mix(b, c)));
                    if (On(d) != On(c)) pts.Add((i + Mix(d, c), j + 1));
                    if (On(a) != On(d)) pts.Add((i, j + Mix(a, d)));
                    for (int q = 0; q + 1 < pts.Count; q += 2)
                    {
                        list.Add(pts[q].x / 2); list.Add(pts[q].y / 2); list.Add(pts[q + 1].x / 2); list.Add(pts[q + 1].y / 2);
                    }
                }
            return list;
        }

        /// <summary>Total cost of walking an explicit list of corners.</summary>
        public static double PathCost(EngineState s, Tile from, IEnumerable<Tile> path)
        {
            var n = Navigation.Of(s);
            double c = 0;
            var cur = from;
            foreach (var t in path) { c += Navigation.LineCost(n, cur, t); cur = t; }
            return Quantize.Round2(c);
        }

        /// <summary>The part of a route that fits the budget, cut at the exact spot and moved back to where the creature may stop.</summary>
        public static List<Tile> TrimPath(EngineState s, string id, Tile from, IEnumerable<Tile> path, double budget)
        {
            var n = Navigation.Of(s);
            var list = new List<Tile>();
            var cur = from;
            double left = budget;
            foreach (var t in path)
            {
                double c = Navigation.LineCost(n, cur, t);
                if (c <= left + 1e-9) { list.Add(t); left -= c; cur = t; continue; }
                Tile At(double u) => new Tile(Quantize.Round2(cur.x + (t.x - cur.x) * u), Quantize.Round2(cur.y + (t.y - cur.y) * u));
                double lo = 0, hi = 1;
                for (int i = 0; i < 14; i++)
                {
                    double m = (lo + hi) / 2;
                    if (Navigation.LineCost(n, cur, At(m)) <= left) lo = m; else hi = m;
                }
                var p = At(lo);
                if (p != cur) list.Add(p);
                break;
            }
            while (list.Count > 0)
            {
                // back up off an ally's toes
                Tile end = list[list.Count - 1], prev = list.Count > 1 ? list[list.Count - 2] : from;
                if (CanStand(s, id, end)) return list;
                double d = end.Dist(prev);
                if (d <= 0.1) { list.RemoveAt(list.Count - 1); continue; }
                list[list.Count - 1] = new Tile(Quantize.Round2(end.x + (prev.x - end.x) * 0.1 / d), Quantize.Round2(end.y + (prev.y - end.y) * 0.1 / d));
            }
            return list;
        }

        /// <summary>
        /// The next short piece of a longer walk: about <paramref name="pace"/> units, a little more when an ally stands on
        /// the stopping point, and all of it when what is left is hardly longer.
        /// </summary>
        public static List<Tile> NextStride(EngineState s, string id, List<Tile> route, double pace = 1.25)
        {
            var at = s.E(id).pos;
            double total = PathCost(s, at, route);
            foreach (var n in new[] { pace, pace + 0.4, pace + 0.8, pace + 1.25 })
            {
                if (total <= n + 0.35) break;
                var c = TrimPath(s, id, at, route, n);
                if (c.Count > 0 && PathCost(s, at, c) > n - 0.3) return c;
            }
            return route;
        }
    }
}
