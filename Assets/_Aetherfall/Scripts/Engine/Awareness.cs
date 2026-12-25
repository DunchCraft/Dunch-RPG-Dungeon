// Vision cones, stealth against passive Perception, noise and the three-state awareness ladder.
//   UNAWARE --noise or dim glimpse--> SUSPICIOUS --clear sight, failed stealth or loud noise close by--> ALERT
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class FoliageMask
    {
        public readonly int w, h;
        public readonly bool[] cells;
        public readonly bool any;
        public FoliageMask(int w, int h, bool[] cells, bool any) { this.w = w; this.h = h; this.cells = cells; this.any = any; }
        public bool Has(Tile t)
        {
            if (!any) return false;
            int x = t.CellX, y = t.CellY;
            return x >= 0 && y >= 0 && x < w && y < h && cells[y * w + x];
        }
    }

    public sealed class SightCtx
    {
        private readonly EngineState state;
        private LightGrid map;
        private readonly Func<Tile, string> at;
        public readonly Blockers opaque;
        private readonly FoliageMask foliage;
        /// <summary>Undergrowth here: whoever stands in it is never clearly seen from more than a step away.</summary>
        public bool Foliage(Tile t) => foliage.Has(t);
        internal static FoliageMask CollectFoliage(EngineState s)
        {
            int gw = s.grid.w, gh = s.grid.h;
            bool[] mask = null;
            bool any = false;
            foreach (var e in s.entities.Values)
            {
                if (e.kind != "prop" || !e.tags.Contains("foliage")) continue;
                mask ??= new bool[Math.Max(0, gw * gh)];
                int x0 = e.pos.CellX, y0 = e.pos.CellY, ew = e.size?.w ?? 1, eh = e.size?.h ?? 1;
                for (int dy = 0; dy < eh; dy++)
                    for (int dx = 0; dx < ew; dx++)
                    {
                        int x = x0 + dx, y = y0 + dy;
                        if (x >= 0 && y >= 0 && x < gw && y < gh) { mask[y * gw + x] = true; any = true; }
                    }
            }
            return new FoliageMask(gw, gh, mask, any);
        }
        internal SightCtx(EngineState s, Blockers opaque, FoliageMask sharedFoliage = null)
        {
            state = s;
            this.opaque = opaque;
            foliage = sharedFoliage ?? CollectFoliage(s);
            at = Lighting.Field(s, opaque);
        }
        /// <summary>light of every tile</summary>
        public LightGrid LightMap => map ?? (map = Lighting.Map(state));
        /// <summary>light at an exact spot</summary>
        public string At(Tile p) => at(p);
    }

    public sealed class SightDetail
    {
        /// <summary>none, dim or bright</summary>
        public string sight;
        public string raw;
        public double dist;
        public int penalty;
        public string reason;
    }

    public sealed class SightRun
    {
        public double from, to;
        /// <summary>bright or dim</summary>
        public string kind;
    }

    public sealed class SightFan
    {
        /// <summary>ray headings in radians (0 = north, clockwise)</summary>
        public List<double> rays = new List<double>();
        /// <summary>per ray: runs of clear or obscured sight, in units</summary>
        public List<List<SightRun>> runs = new List<List<SightRun>>();
        public double reach;
    }

    public sealed class FanView
    {
        public Tile? pos;
        public double? heading;
        public int rays = 96;
        public double step = 0.2;
        /// <summary>leave out what the party has never seen</summary>
        public Func<Tile, bool> known;
    }

    public sealed class Detection
    {
        public string awareness;
        public bool spotted;
    }

    public static class Awareness
    {
        private static readonly Vision DefaultVision = new Vision(360, 24, 24);

        /// <summary>Unit vector for a heading in eighths of a turn (0 = north = -y).</summary>
        public static Tile FacingVec(double f) => new Tile(
            Math.Floor(Math.Sin(f * Math.PI / 4) * 1e6 + 0.5) / 1e6 + 0.0,
            Math.Floor(-Math.Cos(f * Math.PI / 4) * 1e6 + 0.5) / 1e6 + 0.0);

        public static bool InCone(Entity obs, Tile t, double? coneDeg = null)
        {
            double cone = coneDeg ?? (obs.vision ?? DefaultVision).coneDeg;
            if (cone >= 360) return true;
            double dx = t.x - obs.pos.x, dy = t.y - obs.pos.y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d == 0) return true;
            var f = FacingVec(Entities.Heading(obs));
            double cos = (dx * f.x + dy * f.y) / d;
            return cos >= Math.Cos(cone / 2 * Math.PI / 180) - 1e-9;
        }

        public static SightCtx Context(EngineState s, Blockers opaque = null, FoliageMask foliage = null) =>
            new SightCtx(s, opaque ?? Los.OpaqueTiles(s), foliage);

        /// <summary>
        /// How well `obs` sees tile `t`:
        ///   clear sight = the tile is truly bright and within brightRange: auto-spots, even hidden heroes
        ///   obscured    = dim light in range, or darkness seen through darkvision: a Stealth contest
        ///                 (full passive Perception for dim + darkvision; -5 for darkness + darkvision or dim without it)
        /// Darkvision never turns a tile into clear sight: it only decides whether darkness can be seen at all.
        /// </summary>
        public static SightDetail Detail(EngineState s, Entity obs, Tile t, SightCtx ctx)
        {
            var v = obs.vision ?? DefaultVision;
            double dist = t.Dist(obs.pos);
            var raw = ctx.At(t);
            SightDetail Make(string sight, int penalty, string reason) => new SightDetail { sight = sight, raw = raw, dist = dist, penalty = penalty, reason = reason };
            var none = Make("none", 0, "");
            double range = Conditions.Has(obs, "blinded") ? 1 : Math.Max(v.brightRange, v.dimRange);
            if (dist > range || !InCone(obs, t, v.coneDeg)) return none;
            if (v.tremor) return Make("bright", 0, "tremorsense (feels every step within range)"); // light and walls don't matter
            if (dist > 1 && s.clouds.Count > 0 && s.clouds.Get(Str.Key(t)) > 0) return none; // heavily obscured inside smoke
            if (!Los.SightLine(s, obs.pos, t, ctx.opaque)) return none;
            double dv = obs.darkvision ?? 0;
            if (raw == "bright")
            {
                if (dist > 1.5 && ctx.Foliage(t)) return Make("dim", 3, "half hidden in the undergrowth");
                return dist <= v.brightRange ? Make("bright", 0, "clear sight in bright light") : Make("dim", 0, "bright light at the edge of sight");
            }
            if (raw == "dim") return dv >= dist ? Make("dim", 0, "dim light seen with darkvision") : Make("dim", 5, "dim light (disadvantage)");
            if (dv >= dist) return Make("dim", 5, "darkness seen with darkvision (disadvantage)");
            return none;
        }
        public static string SightOf(EngineState s, Entity obs, Tile t, SightCtx ctx) => Detail(s, obs, t, ctx).sight;

        /// <summary>The party's shared sight for fog of war: all round, needs light or darkvision, always 1 tile round each hero.</summary>
        public static KeySet PartyVision(EngineState s, int range = 24)
        {
            var opaque = Los.OpaqueTiles(s);
            var lightMap = Lighting.Map(s);
            int gw = s.grid.w, gh = s.grid.h;
            var seenMask = new bool[gw * gh];
            var seen = new KeySet();
            foreach (var e in s.entities.Values)
            {
                if (e.faction != "party" || e.kind == "prop") continue;
                int cx = e.pos.CellX, cy = e.pos.CellY;
                int y0 = Math.Max(0, cy - range), y1 = Math.Min(gh - 1, cy + range);
                int x0 = Math.Max(0, cx - range), x1 = Math.Min(gw - 1, cx + range);
                for (int y = y0; y <= y1; y++)
                {
                    int row = y * gw;
                    for (int x = x0; x <= x1; x++)
                    {
                        int idx = row + x;
                        if (seenMask[idx]) continue;
                        if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) <= 1)
                        {
                            seenMask[idx] = true;
                            seen.Add(Str.Key(x, y));
                            continue;
                        }
                        // a lit tile is visible from anywhere in sight; walls and rock next to a lit tile show too
                        if (Lighting.Perceived(lightMap.At(x, y), e, new Tile(x, y)) == "dark") continue;
                        if (Los.HasLineOfSight(s, e.pos, new Tile(x, y), opaque))
                        {
                            seenMask[idx] = true;
                            seen.Add(Str.Key(x, y));
                        }
                    }
                }
            }
            return seen;
        }

        /// <summary>Tiles an observer covers with its cone, labelled bright or dim (for the cone overlay and tests).</summary>
        public static SMap<string> ConeTiles(EngineState s, Entity obs, SightCtx ctx = null)
        {
            ctx = ctx ?? Context(s);
            var map = new SMap<string>();
            var v = obs.vision ?? DefaultVision;
            int r = (int)Math.Ceiling(Math.Max(v.brightRange, v.dimRange)), cx = obs.pos.CellX, cy = obs.pos.CellY;
            for (int y = Math.Max(0, cy - r); y <= Math.Min(s.grid.h - 1, cy + r); y++)
                for (int x = Math.Max(0, cx - r); x <= Math.Min(s.grid.w - 1, cx + r); x++)
                {
                    if (Grid.CellAt(s.grid, x, y) == CellKind.Void || (x == cx && y == cy)) continue;
                    var si = SightOf(s, obs, new Tile(x, y), ctx);
                    if (si != "none") map[Str.Key(x, y)] = si;
                }
            return map;
        }

        /// <summary>
        /// The exact shape a watcher sees, as a fan of rays cut off by walls, doors, posts and smoke. It uses the same light,
        /// range and darkvision rules as Detail, so a hero standing outside the drawn shape really is unseen.
        /// </summary>
        public static SightFan Fan(EngineState s, Entity obs, SightCtx ctx, FanView view = null)
        {
            view = view ?? new FanView();
            var v = obs.vision ?? DefaultVision;
            var pos = view.pos ?? obs.pos;
            double mid = (view.heading ?? Entities.Heading(obs)) * Math.PI / 4, step = view.step;
            int n = view.rays;
            double reach = Conditions.Has(obs, "blinded") ? 1 : Math.Max(v.brightRange, v.dimRange), dv = obs.darkvision ?? 0;
            double half = Math.Min(180, v.coneDeg / 2) * Math.PI / 180;
            var fan = new SightFan { reach = reach };
            for (int i = 0; i <= n; i++)
            {
                double a = mid - half + 2 * half * i / n, dx = Math.Sin(a), dy = -Math.Cos(a);
                double end = v.tremor ? reach : Los.CastRay(s, pos, dx, dy, reach, ctx.opaque);
                var runs = new List<SightRun>();
                double from = 0;
                var cur = "none";
                string KindAt(double d)
                {
                    var p = new Tile(pos.x + dx * d, pos.y + dy * d);
                    if (view.known != null && !view.known(p)) return "none";
                    if (v.tremor) return "bright";
                    if (s.grid.heights != null && !Grid.HasHeightSight(s.grid, pos.x, pos.y, p.x, p.y)) return "none";
                    var raw = ctx.At(p);
                    return raw == "bright" ? (d <= v.brightRange && !(d > 1.5 && ctx.Foliage(p)) ? "bright" : "dim") : raw == "dim" || dv >= d ? "dim" : "none";
                }
                for (double d = step / 2; d < end; d += step)
                {
                    var k = KindAt(d);
                    if (k == cur) continue;
                    double lo = d - step, hi = d;
                    if (lo > 0)
                        for (int q = 0; q < 4; q++)
                        {
                            double m = (lo + hi) / 2;
                            if (KindAt(m) == cur) lo = m; else hi = m;
                        }
                    double at = Math.Max(0, (lo + hi) / 2);
                    if (cur != "none") runs.Add(new SightRun { from = from, to = at, kind = cur });
                    from = at;
                    cur = k;
                }
                if (cur != "none") runs.Add(new SightRun { from = from, to = end, kind = cur });
                fan.rays.Add(a);
                fan.runs.Add(runs);
            }
            return fan;
        }

        private static List<Entity> HostilesOf(EngineState s, string faction)
        {
            var list = new List<Entity>();
            foreach (var e in s.entities.Values)
                if (e.kind != "prop" && e.faction != faction && e.faction != "neutral" && (e.hp ?? 1) > 0) list.Add(e);
            return list;
        }
        public static bool IsWatcher(Entity e) => e.faction == "hostile" && e.kind != "prop" && (e.hp ?? 1) > 0 && !e.disguised && !e.dead;

        /// <summary>
        /// Passive Perception against a hidden hero's Stealth total, emitting the "Why?" record when the watcher notices.
        /// Returns the new awareness (a margin of 3 or less only makes an unaware watcher suspicious), or null.
        /// </summary>
        public static Detection ContestStealth(Sim sim, string obsId, string targetId, int stealth, SightDetail d, string ruleTag)
        {
            var obs = sim.s.entities[obsId];
            var cur = obs.awareness ?? "UNAWARE";
            int pp = Stats.Passive(obs, "perception") - d.penalty;
            if (pp < stealth) return null;
            var mods = new List<Mod> { new Mod("WIS", Stats.Mod(obs, "WIS")) };
            var skill = Stats.SkillMods(obs, "perception");
            for (int i = 1; i < skill.Count; i++) mods.Add(skill[i]);
            if (d.penalty != 0) mods.Add(new Mod(d.raw == "dark" ? "Darkness via darkvision (disadvantage)" : "Dim light (disadvantage)", -d.penalty));
            int margin = pp - stealth;
            sim.Emit(new Ev.CheckRolled
            {
                check = new CheckResult
                {
                    actor = obsId, kind = "passive", skillOrSave = "Perception", die = 10, modifiers = mods, total = pp, dc = stealth, targetId = targetId,
                    advantage = d.penalty != 0 ? "dis" : "normal", outcome = "success", ruleTag = $"{ruleTag} · {d.reason}{(margin <= 3 ? " · narrow (suspicious)" : "")}",
                },
            });
            return margin <= 3 && cur == "UNAWARE" ? new Detection { awareness = "SUSPICIOUS", spotted = false } : new Detection { awareness = "ALERT", spotted = true };
        }

        /// <summary>
        /// One observer looks at one target. Returns the awareness the observer should move to, or null for no change.
        ///  - clear sight (bright, in range): spotted, hidden or not
        ///  - obscured, target not hidden: noticed. A first glimpse from an unaware watcher more than 4 tiles away only makes
        ///    it suspicious; closer, or already suspicious, means spotted.
        ///  - obscured, target hidden: Stealth total against passive Perception
        /// </summary>
        public static Detection Detect(Sim sim, string obsId, string targetId, SightCtx ctx)
        {
            var s = sim.s;
            Entity obs = s.entities[obsId], tgt = s.entities[targetId];
            if ((obs.hp ?? 1) <= 0) return null;
            var v = obs.vision ?? DefaultVision;
            double maxRange = Conditions.Has(obs, "blinded") ? 1 : Math.Max(v.brightRange, v.dimRange);
            double dx = tgt.pos.x - obs.pos.x, dy = tgt.pos.y - obs.pos.y;
            if (dx * dx + dy * dy > maxRange * maxRange + 1e-9) return null;
            if (Parley.Holds(s, obsId)) return null;
            var d = Detail(s, obs, tgt.pos, ctx);
            if (d.sight == "none") return null;
            var cur = obs.awareness ?? "UNAWARE";
            if (d.sight == "bright") return tgt.hidden || cur != "ALERT" ? new Detection { awareness = "ALERT", spotted = true } : null;
            if (!tgt.hidden)
            {
                if (cur == "ALERT") return null;
                if (cur == "UNAWARE" && d.dist > 4) return new Detection { awareness = "SUSPICIOUS", spotted = false };
                return new Detection { awareness = "ALERT", spotted = true };
            }
            return ContestStealth(sim, obsId, targetId, tgt.stealthRoll ?? 0, d, "Passive Perception vs Stealth");
        }

        [ThreadStatic] private static int[] soundDistScratch;
        [ThreadStatic] private static int[] soundGenScratch;
        [ThreadStatic] private static int soundGen;

        /// <summary>Sound distance from a spot to every reachable tile; each wall or closed door crossed costs 4 extra (flat-array Dial bucket queue).</summary>
        public static SMap<int> SoundField(EngineState s, Tile at, double maxDist)
        {
            int gw = s.grid.w, gh = s.grid.h, nCells = gw * gh;
            int sx = at.CellX, sy = at.CellY;
            var dist = new SMap<int>();
            if (maxDist < 0 || sx < 0 || sy < 0 || sx >= gw || sy >= gh)
            {
                if (maxDist >= 0) dist[Str.Key(at.Cell)] = 0;
                return dist;
            }
            int limit = (int)Math.Floor(maxDist);
            if (soundDistScratch == null || soundDistScratch.Length < nCells)
            {
                soundDistScratch = new int[Math.Max(nCells, 1024)];
                soundGenScratch = new int[soundDistScratch.Length];
            }
            if (++soundGen == int.MaxValue) { Array.Clear(soundGenScratch, 0, soundGenScratch.Length); soundGen = 1; }
            int gen = soundGen;

            var buckets = new List<int>[limit + 1];
            int startIdx = sy * gw + sx;
            soundDistScratch[startIdx] = 0;
            soundGenScratch[startIdx] = gen;
            buckets[0] = new List<int>(16) { startIdx };

            var reached = new List<int>(32) { startIdx };
            for (int d = 0; d <= limit; d++)
            {
                var b = buckets[d];
                if (b == null) continue;
                for (int bi = 0; bi < b.Count; bi++)
                {
                    int idx = b[bi];
                    if (soundDistScratch[idx] != d) continue;
                    int x = idx % gw, y = (idx - x) / gw;
                    var t = new Tile(x, y);
                    for (int dir = 0; dir < 4; dir++)
                    {
                        int nx = dir == 0 ? x + 1 : dir == 1 ? x - 1 : x;
                        int ny = dir == 2 ? y + 1 : dir == 3 ? y - 1 : y;
                        if (nx < 0 || ny < 0 || nx >= gw || ny >= gh) continue;
                        int nIdx = ny * gw + nx;
                        if (s.grid.cells[nIdx] == CellKind.Void) continue;
                        var nt = new Tile(nx, ny);
                        int nd = d + 1 + (Grid.EdgeOpaque(Grid.EdgeBetween(s.grid, t, nt)) ? 4 : 0);
                        if (nd > limit) continue;
                        int cur = soundGenScratch[nIdx] == gen ? soundDistScratch[nIdx] : int.MaxValue;
                        if (nd < cur)
                        {
                            if (cur == int.MaxValue) reached.Add(nIdx);
                            soundDistScratch[nIdx] = nd;
                            soundGenScratch[nIdx] = gen;
                            var nb = buckets[nd] ?? (buckets[nd] = new List<int>(16));
                            nb.Add(nIdx);
                        }
                    }
                }
            }
            for (int i = 0; i < reached.Count; i++)
            {
                int idx = reached[i];
                int x = idx % gw, y = (idx - x) / gw;
                dist[Str.Key(x, y)] = soundDistScratch[idx];
            }
            return dist;
        }

        /// <summary>Would an ordinary sound here make anyone prick up their ears?</summary>
        public static bool WouldHear(EngineState s, Tile at, int level)
        {
            var near = HostilesOf(s, "party").FindAll(e => (e.awareness ?? "UNAWARE") == "UNAWARE" && e.id != s.parley?.npcId && Math.Abs(e.pos.x - at.x) + Math.Abs(e.pos.y - at.y) <= level + 2);
            if (near.Count == 0) return false;
            var f = SoundField(s, at, level);
            return near.Exists(e => f.ContainsKey(Str.Key(e.pos)));
        }

        /// <summary>
        /// A noise. Unaware listeners in range become SUSPICIOUS and come to look; suspicious listeners within 4 tiles of a
        /// noise of level 4 or more become ALERT. With quietUnlessChange, ordinary footsteps only produce events when someone
        /// actually reacts. Returns the ids that turned ALERT.
        /// </summary>
        public static List<string> ProcessNoise(Sim sim, Tile at, int level, string label, bool quietUnlessChange = false, string sourceFaction = "party")
        {
            var alerted = new List<string>();
            if (level <= 0) return alerted;
            var s = sim.s;
            var field = SoundField(s, at, level);
            var heard = new List<string>();
            var changes = new List<Ev.AwarenessChanged>();
            foreach (var e in HostilesOf(s, sourceFaction))
            {
                if (s.parley?.npcId == e.id && label == "footsteps") continue;
                if (!field.TryGetValue(Str.Key(e.pos), out var d) || d > level) continue;
                heard.Add(e.id);
                var cur = e.awareness ?? "UNAWARE";
                if (cur == "UNAWARE") changes.Add(new Ev.AwarenessChanged { entity = e.id, awareness = "SUSPICIOUS", investigateTile = at, cause = $"heard {label}" });
                else if (cur == "SUSPICIOUS" && level >= 4 && d <= 4)
                {
                    changes.Add(new Ev.AwarenessChanged { entity = e.id, awareness = "ALERT", investigateTile = at, cause = $"loud {label} close by" });
                    alerted.Add(e.id);
                }
                else if (cur == "SUSPICIOUS") changes.Add(new Ev.AwarenessChanged { entity = e.id, awareness = "SUSPICIOUS", investigateTile = at, cause = $"heard {label} again" });
            }
            if (quietUnlessChange && !changes.Exists(c => c.awareness != s.entities[c.entity].awareness)) return new List<string>();
            sim.Emit(new Ev.Noise { at = at, level = level, label = label, heardBy = heard });
            foreach (var c in changes) sim.Emit(c);
            return alerted;
        }
    }
}
