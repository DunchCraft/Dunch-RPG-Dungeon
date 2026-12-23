// Vision cones, stealth against passive Perception, noise and the three-state awareness ladder.
//   UNAWARE --noise or dim glimpse--> SUSPICIOUS --clear sight, failed stealth or loud noise close by--> ALERT
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class SightCtx
    {
        private readonly EngineState state;
        private LightGrid map;
        private readonly Func<Tile, string> at;
        public readonly Blockers opaque;
        internal SightCtx(EngineState s, Blockers opaque)
        {
            state = s;
            this.opaque = opaque;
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

        public static SightCtx Context(EngineState s, Blockers opaque = null) => new SightCtx(s, opaque ?? Los.OpaqueTiles(s));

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
            if (dist > 1 && s.clouds.Get(Str.Key(t)) > 0) return none; // heavily obscured inside smoke
            if (!Los.SightLine(s, obs.pos, t, ctx.opaque)) return none;
            double dv = obs.darkvision ?? 0;
            if (raw == "bright") return dist <= v.brightRange ? Make("bright", 0, "clear sight in bright light") : Make("dim", 0, "bright light at the edge of sight");
            if (raw == "dim") return dv >= dist ? Make("dim", 0, "dim light seen with darkvision") : Make("dim", 5, "dim light (disadvantage)");
            if (dv >= dist) return Make("dim", 5, "darkness seen with darkvision (disadvantage)");
            return none;
        }
        public static string SightOf(EngineState s, Entity obs, Tile t, SightCtx ctx) => Detail(s, obs, t, ctx).sight;

        /// <summary>The party's shared sight for fog of war: all round, needs light or darkvision, always 1 tile round each hero.</summary>
        public static KeySet PartyVision(EngineState s, int range = 24)
        {
            var ctx = Context(s);
            var seen = new KeySet();
            foreach (var e in s.entities.Values)
            {
                if (e.faction != "party" || e.kind == "prop") continue;
                int cx = e.pos.CellX, cy = e.pos.CellY;
                for (int y = Math.Max(0, cy - range); y <= Math.Min(s.grid.h - 1, cy + range); y++)
                    for (int x = Math.Max(0, cx - range); x <= Math.Min(s.grid.w - 1, cx + range); x++)
                    {
                        var k = Str.Key(x, y);
                        if (seen.Has(k)) continue;
                        if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) <= 1) { seen.Add(k); continue; }
                        if (!Los.HasLineOfSight(s, e.pos, new Tile(x, y), ctx.opaque)) continue;
                        // a lit tile is visible from anywhere in sight; walls and rock next to a lit tile show too
                        if (Lighting.Perceived(ctx.LightMap.At(x, y), e, new Tile(x, y)) != "dark") seen.Add(k);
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
                    var raw = ctx.At(p);
                    return raw == "bright" ? (d <= v.brightRange ? "bright" : "dim") : raw == "dim" || dv >= d ? "dim" : "none";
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
            if (Parley.Holds(sim.s, obsId)) return null;
            var s = sim.s;
            Entity obs = s.entities[obsId], tgt = s.entities[targetId];
            if ((obs.hp ?? 1) <= 0) return null;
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

        /// <summary>Sound distance from a spot to every reachable tile; each wall or closed door crossed costs 4 extra.</summary>
        public static SMap<int> SoundField(EngineState s, Tile at, double maxDist)
        {
            var from = at.Cell;
            var dist = new SMap<int> { { Str.Key(from), 0 } };
            var q = new List<(int d, Tile t)> { (0, from) };
            while (q.Count > 0)
            {
                int best = 0;
                for (int i = 1; i < q.Count; i++)
                {
                    int c = q[i].d - q[best].d;
                    if (c == 0) c = q[i].t.y.CompareTo(q[best].t.y);
                    if (c == 0) c = q[i].t.x.CompareTo(q[best].t.x);
                    if (c < 0) best = i;
                }
                var (d, t) = q[best];
                q.RemoveAt(best);
                if (d > (dist.TryGetValue(Str.Key(t), out var known) ? known : int.MaxValue)) continue;
                for (int dir = 0; dir < 4; dir++)
                {
                    var n = dir == 0 ? new Tile(t.x + 1, t.y) : dir == 1 ? new Tile(t.x - 1, t.y) : dir == 2 ? new Tile(t.x, t.y + 1) : new Tile(t.x, t.y - 1);
                    if (!Grid.InBounds(s.grid, n.x, n.y) || Grid.CellAt(s.grid, n) == CellKind.Void) continue;
                    int nd = d + 1 + (Grid.EdgeOpaque(Grid.EdgeBetween(s.grid, t, n)) ? 4 : 0);
                    if (nd > maxDist) continue;
                    var k = Str.Key(n);
                    if (nd < (dist.TryGetValue(k, out var cur) ? cur : int.MaxValue)) { dist[k] = nd; q.Add((nd, n)); }
                }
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
