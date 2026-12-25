// Tile illumination: bright, dim or dark from light sources (placed props, carried lights, fire), with walls and
// closed doors stopping the spill (light needs line of sight from the source).
using System;
using System.Collections.Generic;
using System.Text;

namespace Aetherfall.Engine
{
    /// <summary>The light of every tile. Read only: results are shared between callers.</summary>
    public sealed class LightGrid
    {
        public readonly int w, h;
        private readonly byte[] rank;
        public LightGrid(int w, int h) { this.w = w; this.h = h; rank = new byte[w * h]; }
        public int Rank(int x, int y) => x < 0 || y < 0 || x >= w || y >= h ? 0 : rank[y * w + x];
        public void Set(int x, int y, int value) => rank[y * w + x] = (byte)value;
        /// <summary>bright, dim or dark; dark outside the board</summary>
        public string At(int x, int y) => Lighting.Levels[Rank(x, y)];
    }

    public static class Lighting
    {
        public static readonly string[] Levels = { "dark", "dim", "bright" };
        public static int RankOf(string level) => level == "bright" ? 2 : level == "dim" ? 1 : 0;

        private sealed class Source
        {
            public Tile pos;
            public double bright, dim;
        }

        public static List<Entity> Sources(EngineState s)
        {
            var list = new List<Entity>();
            foreach (var e in s.entities.Values)
                if (e.light != null && !e.lightOff && !e.dead && e.state != "broken" && (e.light.bright > 0 || e.light.dim > 0)) list.Add(e);
            return list;
        }

        private static List<Source> All(EngineState s)
        {
            var list = new List<Source>();
            foreach (var e in Sources(s)) list.Add(new Source { pos = e.pos, bright = e.light.bright, dim = e.light.dim });
            foreach (var t in Surfaces.FireCells(s)) list.Add(new Source { pos = t, bright = 2, dim = 4 });
            return list;
        }

        private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);
        private static ulong MixStr(ulong h, string s)
        {
            if (s == null) return Mix(h, 0);
            for (int i = 0; i < s.Length; i++) h = unchecked((h ^ s[i]) * 1099511628211UL);
            return Mix(h, 0xff);
        }

        /// <summary>
        /// The light map. It is asked for on every step of every walk and depends only on the room, the ambient level, the
        /// sources, fires, opaque blockers and doors, so results are memoised on a zero-allocation 64-bit FNV-1a signature.
        /// </summary>
        public static LightGrid Map(EngineState s)
        {
            if ((s.ambient ?? "dark") == "bright")
            {
                ulong bSig = MixStr(Mix(Mix(14695981039346656037UL, (ulong)s.grid.w), (ulong)s.grid.h), s.grid.roomId);
                var bBucket = s.grid.Cache.lightFast;
                if (bBucket.TryGetValue(bSig, out var bHit)) return bHit;
                var brightMap = new LightGrid(s.grid.w, s.grid.h);
                for (int y = 0; y < s.grid.h; y++)
                    for (int x = 0; x < s.grid.w; x++)
                        brightMap.Set(x, y, Grid.CellAt(s.grid, x, y) == CellKind.Void ? 0 : 2);
                if (bBucket.Count > 256) bBucket.Clear();
                bBucket[bSig] = brightMap;
                return brightMap;
            }

            ulong sig = MixStr(14695981039346656037UL, s.ambient ?? "dark");
            sig = Mix(Mix(sig, (ulong)s.grid.w), (ulong)s.grid.h);
            foreach (var e in s.entities.Values)
            {
                if (e.light != null && !e.lightOff && !e.dead && e.state != "broken" && (e.light.bright > 0 || e.light.dim > 0))
                {
                    sig = Mix(sig, unchecked((ulong)BitConverter.DoubleToInt64Bits(e.pos.x)));
                    sig = Mix(sig, unchecked((ulong)BitConverter.DoubleToInt64Bits(e.pos.y)));
                    sig = Mix(sig, unchecked((ulong)BitConverter.DoubleToInt64Bits(e.light.bright)));
                    sig = Mix(sig, unchecked((ulong)BitConverter.DoubleToInt64Bits(e.light.dim)));
                }
                if (e.opaque)
                {
                    sig = Mix(sig, unchecked((ulong)BitConverter.DoubleToInt64Bits(e.pos.x)));
                    sig = Mix(sig, unchecked((ulong)BitConverter.DoubleToInt64Bits(e.pos.y)));
                    sig = Mix(sig, (ulong)(((e.size?.w ?? 1) << 10) | ((e.size?.h ?? 1) << 2) | (Los.IsPost(e) ? 2 : 1)));
                }
            }
            if (s.surfaces.Count > 0)
                foreach (var kv in s.surfaces)
                    if (kv.Value.kind == "fire") sig = MixStr(sig, kv.Key);
            sig = Mix(sig, 0x55aa);
            if (s.clouds.Count > 0)
                foreach (var kv in s.clouds)
                    if (kv.Value > 0) sig = MixStr(sig, kv.Key);
            sig = Mix(sig, 0xaa55);
            foreach (var kv in s.grid.edges)
            {
                sig = MixStr(sig, kv.Key);
                sig = Mix(sig, kv.Value.kind?[0] ?? 0u);
                sig = Mix(sig, kv.Value.door?.state?[0] ?? 0u);
                sig = Mix(sig, kv.Value.secret != null && kv.Value.secret.found ? 1UL : 0UL);
            }

            var bucket = s.grid.Cache.lightFast;
            if (bucket.TryGetValue(sig, out var hit)) return hit;
            var res = Compute(s, Los.OpaqueTiles(s));
            if (bucket.Count > 256) bucket.Clear();
            bucket[sig] = res;
            return res;
        }

        private static LightGrid Compute(EngineState s, Blockers opaque)
        {
            var map = new LightGrid(s.grid.w, s.grid.h);
            int amb = RankOf(s.ambient ?? "dark");
            for (int y = 0; y < s.grid.h; y++)
                for (int x = 0; x < s.grid.w; x++) map.Set(x, y, Grid.CellAt(s.grid, x, y) == CellKind.Void ? 0 : amb);
            foreach (var src in All(s))
            {
                double r = Math.Max(src.bright, src.dim);
                Tile o = src.pos, c = o.Cell;
                // tile loops run over whole cells, so a fractional radius covers every centre it can reach
                for (int y = (int)Math.Max(0, Math.Ceiling(c.y - r)); y <= Math.Min(s.grid.h - 1, c.y + r); y++)
                    for (int x = (int)Math.Max(0, Math.Ceiling(c.x - r)); x <= Math.Min(s.grid.w - 1, c.x + r); x++)
                    {
                        if (Grid.CellAt(s.grid, x, y) == CellKind.Void) continue;
                        double d = new Tile(x, y).Dist(o);
                        int lvl = d <= src.bright ? 2 : d <= src.dim ? 1 : 0;
                        if (lvl <= map.Rank(x, y)) continue;
                        if (!Los.HasLineOfSight(s, o, new Tile(x, y), opaque)) continue;
                        map.Set(x, y, lvl);
                    }
            }
            return map;
        }

        /// <summary>
        /// Light at any exact spot: the same rule as the tile map (and the same answer at tile centres), but pools of light
        /// are true circles. Which cells a source reaches is worked out once per source and cell.
        /// </summary>
        public static Func<Tile, string> Field(EngineState s, Blockers opaque)
        {
            int w = s.grid.w, h = s.grid.h, amb = RankOf(s.ambient ?? "dark");
            if (amb == 2) return p => Grid.CellAt(s.grid, p.CellX, p.CellY) == CellKind.Void ? "dark" : "bright";
            var srcs = All(s);
            var lit = new byte[srcs.Count][];
            return p =>
            {
                int x = p.CellX, y = p.CellY;
                if (Grid.CellAt(s.grid, x, y) == CellKind.Void) return "dark";
                int best = amb;
                for (int n = 0; n < srcs.Count; n++)
                {
                    if (best == 2) break;
                    var l = srcs[n];
                    double r = Math.Max(l.bright, l.dim), dx = p.x - l.pos.x, dy = p.y - l.pos.y, d2 = dx * dx + dy * dy;
                    if (d2 > r * r + 1e-9) continue;
                    int rank = d2 <= l.bright * l.bright + 1e-9 ? 2 : 1;
                    if (rank <= best) continue;
                    var cells = lit[n] ?? (lit[n] = new byte[w * h]);
                    int i = y * w + x;
                    if (cells[i] == 0) cells[i] = (byte)(Los.HasLineOfSight(s, l.pos, new Tile(x, y), opaque) ? 1 : 2);
                    if (cells[i] == 1) best = rank;
                }
                return Levels[best];
            };
        }

        /// <summary>What a viewer effectively sees there: darkvision treats dark as dim and dim as bright within its range.</summary>
        public static string Perceived(string level, Entity viewer, Tile target)
        {
            double dv = viewer.darkvision ?? 0;
            if (dv > 0 && target.Dist(viewer.pos) <= dv) return Levels[Math.Min(2, RankOf(level) + 1)];
            return level;
        }
    }
}
