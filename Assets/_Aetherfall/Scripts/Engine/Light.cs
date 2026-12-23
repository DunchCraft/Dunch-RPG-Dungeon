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

        /// <summary>
        /// The light map. It is asked for on every step of every walk and depends only on the room, the ambient level, the
        /// sources, fires, opaque blockers and doors, so results are memoised on that signature.
        /// </summary>
        public static LightGrid Map(EngineState s)
        {
            var opaque = Los.OpaqueTiles(s);
            var sig = new StringBuilder();
            sig.Append(s.ambient).Append('|');
            foreach (var l in All(s)) sig.Append(Str.Num(l.pos.x)).Append(',').Append(Str.Num(l.pos.y)).Append(',').Append(Str.Num(l.bright)).Append(',').Append(Str.Num(l.dim)).Append(';');
            sig.Append('|');
            foreach (var k in opaque.Sorted()) sig.Append(k).Append(';');
            sig.Append('|');
            foreach (var p in opaque.posts) sig.Append(Str.Num(p.x)).Append(',').Append(Str.Num(p.y)).Append(';');
            sig.Append('|');
            foreach (var kv in s.grid.edges) sig.Append(kv.Key).Append(kv.Value.kind[0]).Append(kv.Value.door?.state?[0] ?? '-').Append(kv.Value.secret != null && kv.Value.secret.found ? 'f' : '-');
            var key = sig.ToString();
            var bucket = s.grid.Cache.light;
            if (bucket.TryGetValue(key, out var hit)) return hit;
            var res = Compute(s, opaque);
            if (bucket.Count > 256) bucket.Clear();
            bucket[key] = res;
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
