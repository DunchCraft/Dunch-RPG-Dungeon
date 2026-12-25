// The quiet way in: a wandering band talked round knows where a camp's sentries never look. Small stones mark a walk
// in from the open country to that blind side: unseen over the camp's whole round, and out of its earshot.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aetherfall.Engine
{
    public static class Trails
    {
        public const string Tag = "trail", CampTag = "trail:", ToldTag = "told:";
        /// <summary>a camp this far from the talk is not "nearby"</summary>
        private const double Nearby = 28;
        /// <summary>how many paces from its leader a blind side must come (on foot, so a solid wall does not count)</summary>
        private const int Close = 14;
        /// <summary>steps between stones at most, and the longest walk worth marking</summary>
        private const int Stride = 8, Longest = 40;
        /// <summary>beats of patrol replayed to learn a camp's rounds: several times round the longest of them</summary>
        private const int Rounds = 80;
        /// <summary>how far from a sentry a thing can matter to its round</summary>
        private const double Ground = 20;
        /// <summary>degrees added to a sentry's cone when judging what its round can see</summary>
        private const double Slack = 24;
        /// <summary>and how far round each step must be out of sight too</summary>
        private const double Clearance = 0.45;
        /// <summary>the walk starts this far out from the leader, on open ground, and never strays past the second ring</summary>
        private const double Outside = 16, Bounds = 19;

        public static void Offer(Sim sim, Entity speaker, string by)
        {
            var s = sim.s;
            var band = Bands.Of(speaker);
            var hero = s.E(by);
            if (band == null || !band.StartsWith(Bands.WanderPrefix, StringComparison.Ordinal) || hero == null || s.mode != "free_roam") return;
            var marked = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in s.entities.Values)
            {
                if (!e.tags.Contains(Tag)) continue;
                if (e.tags.Contains(ToldTag + band)) return; // one telling to a band
                foreach (var t in e.tags)
                    if (t.StartsWith(CampTag, StringComparison.Ordinal)) marked.Add(t.Substring(CampTag.Length));
            }

            var leaders = new SMap<Entity>(); // by camp: whoever still keeps it, its leader first
            foreach (var e in s.entities.Values)
            {
                var camp = Bands.Of(e);
                if (camp == null || !camp.StartsWith(Bands.CampPrefix, StringComparison.Ordinal) || !Awareness.IsWatcher(e)) continue;
                if (!leaders.ContainsKey(camp) || e.tags.Contains(Bands.Leader)) leaders[camp] = e;
            }
            var camps = new List<string>();
            foreach (var camp in leaders.Keys)
                if (!marked.Contains(camp) && speaker.pos.Dist(leaders[camp].pos) <= Nearby) camps.Add(camp);
            if (camps.Count == 0) return;
            camps = Sorting.Stable(camps, (a, b) => speaker.pos.Dist(leaders[a].pos).CompareTo(speaker.pos.Dist(leaders[b].pos)));

            foreach (var camp in camps)
            {
                // best of all, unseen by anyone else on the road too; failing that, at least by that camp
                var rounds = Spots(s, camp);
                var others = new List<Entity>(rounds);
                foreach (var e in s.entities.Values)
                    if (Awareness.IsWatcher(e) && Bands.Of(e) != camp) others.Add(e);
                var stones = Route(s, hero, speaker.pos, leaders[camp], others) ?? Route(s, hero, speaker.pos, leaders[camp], rounds);
                if (stones == null) continue;
                for (int i = 0; i < stones.Count; i++)
                    sim.Emit(new Ev.Spawned
                    {
                        entity = new Entity
                        {
                            id = "trail_" + camp + "_" + Str.Num(i), kind = "prop", asset = "rubble", faction = "neutral", pos = stones[i],
                            name = $"Marker stones toward {leaders[camp].name}", tags = new List<string> { Tag, CampTag + camp, ToldTag + band },
                        },
                    });
                return; // one camp to a telling
            }
        }

        /// <summary>
        /// The camp's watchers everywhere their rounds take them, facing as they walk. The rounds are not guessed: the camp
        /// is walked through them on a private copy of its own ground, with nobody to see. (Wanderers keep moving and their
        /// sight is drawn on the board, so no promise is made about them: only where they stand now is kept clear of.)
        /// </summary>
        public static List<Entity> Spots(EngineState s, string camp)
        {
            var list = new List<Entity>();
            var had = new HashSet<string>(StringComparer.Ordinal);
            var men = s.entities.Values.Where(e => Awareness.IsWatcher(e) && Bands.Of(e) == camp).ToList();
            var ghost = s.Copy();
            ghost.parley = null;
            foreach (var id in ghost.entities.KeyList())
            {
                var e = ghost.entities[id];
                // only its own people, and only what stands near enough to be walked round
                if (Entities.IsCreature(e) ? Bands.Of(e) != camp : !men.Exists(m => m.pos.Dist(e.pos) <= Ground)) ghost.entities.Remove(id);
            }
            list.AddRange(men); // as they stand now
            var at = new Dictionary<string, Entity>(StringComparer.Ordinal);
            foreach (var e in ghost.entities.Values)
                if (Awareness.IsWatcher(e)) at[e.id] = e.Copy();

            var sim = new Sim(ghost);
            for (int beat = 0; beat < Rounds; beat++) WorldBeat.Run(sim);
            foreach (var ev in sim.events)
            {
                if (!(ev is Ev.Moved walk) || !at.TryGetValue(walk.entity, out var e)) continue;
                foreach (var to in walk.path)
                {
                    var from = e.pos;
                    int facing = Entities.FacingFromDelta(to.x - from.x, to.y - from.y, e.facing), n = Math.Max(1, (int)Math.Ceiling(from.Dist(to) * 2));
                    for (int k = 0; k <= n; k++)
                    {
                        var p = new Tile(Quantize.Round2(from.x + (to.x - from.x) * k / n), Quantize.Round2(from.y + (to.y - from.y) * k / n));
                        // once for every quarter tile and heading is enough: the margin below covers what lies between
                        if (!had.Add(e.id + " " + Str.Num(Math.Round(p.x * 4)) + " " + Str.Num(Math.Round(p.y * 4)) + " " + Str.Num(facing))) continue;
                        var seen = e.At(p);
                        seen.facing = facing;
                        seen.yaw = null;
                        // a little wider and longer than it really is: no one walks a round twice to the inch
                        if (e.vision is Vision v) seen.vision = new Vision(Math.Min(360, v.coneDeg + Slack), v.brightRange + 0.5, v.dimRange + 0.5, v.tremor);
                        list.Add(seen);
                    }
                    e.pos = to;
                    e.facing = facing;
                }
            }
            return list;
        }

        private static Tile Step(Tile t, int d) =>
            d == 0 ? new Tile(t.x, t.y - 1) : d == 1 ? new Tile(t.x + 1, t.y) : d == 2 ? new Tile(t.x, t.y + 1) : new Tile(t.x - 1, t.y);

        /// <summary>Paces on foot from the leader to every tile round about, watched or not.</summary>
        private static int[] Paces(EngineState s, List<Tile> blockers, Tile heart, Nav nav)
        {
            int gw = s.grid.w, gh = s.grid.h;
            var paces = new int[gw * gh];
            for (int i = 0; i < paces.Length; i++) paces[i] = int.MaxValue;
            int hx = heart.CellX, hy = heart.CellY;
            if (hx < 0 || hy < 0 || hx >= gw || hy >= gh) return paces;
            paces[hy * gw + hx] = 0;
            var queue = new Queue<Tile>();
            queue.Enqueue(heart);
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                int tx = t.CellX, ty = t.CellY;
                var n = paces[ty * gw + tx] + 1;
                if (n > Close) continue;
                for (int d = 0; d < 4; d++)
                {
                    var next = Step(t, d);
                    int nx = next.CellX, ny = next.CellY;
                    if (nx < 0 || ny < 0 || nx >= gw || ny >= gh) continue;
                    int nIdx = ny * gw + nx;
                    if (paces[nIdx] != int.MaxValue || !Pathfinding.CanStandFast(nav, next, blockers) || !Navigation.ClearLine(nav, t.x, t.y, next.x, next.y)) continue;
                    paces[nIdx] = n;
                    queue.Enqueue(next);
                }
            }
            return paces;
        }

        /// <summary>
        /// The stones from open country in to the blind side nearest the leader, or null when there is no such walk. Where
        /// several ways serve as well, the one that starts on the side the telling was done.
        /// </summary>
        private static List<Tile> Route(EngineState s, Entity hero, Tile told, Entity leader, List<Entity> spots)
        {
            int gw = s.grid.w, gh = s.grid.h, nCells = gw * gh;
            var heart = leader.pos.Cell;
            var near = spots.FindAll(o => o.pos.Dist(heart) <= Bounds + 24);
            var heard = new bool[nCells];
            var sounded = new bool[nCells];
            foreach (var o in near)
            {
                int ox = o.pos.CellX, oy = o.pos.CellY;
                if (ox < 0 || oy < 0 || ox >= gw || oy >= gh || sounded[oy * gw + ox]) continue;
                sounded[oy * gw + ox] = true;
                foreach (var k in Awareness.SoundField(s, o.pos, Stepper.Footstep).Keys)
                {
                    var ht = Str.ParseKey(k);
                    if (ht.CellX >= 0 && ht.CellY >= 0 && ht.CellX < gw && ht.CellY < gh)
                        heard[ht.CellY * gw + ht.CellX] = true;
                }
            }

            var nav = Navigation.Of(s);
            var blockers = Pathfinding.BlockersFor(s, hero.id);
            var ctx = Awareness.Context(s);
            var known = new byte[nCells]; // 0 = unknown, 1 = no, 2 = yes
            var maxReach2 = new double[near.Count];
            for (int i = 0; i < near.Count; i++)
            {
                var v = near[i].vision;
                double mr = v != null ? Math.Max(v.brightRange, v.dimRange) + Clearance : 24 + Clearance;
                maxReach2[i] = mr * mr;
            }
            bool Quiet(Tile t)
            {
                int tx = t.CellX, ty = t.CellY;
                if (tx < 0 || ty < 0 || tx >= gw || ty >= gh || t.Dist(heart) > Bounds) return false;
                int idx = ty * gw + tx;
                if (known[idx] != 0) return known[idx] == 2;
                bool yes = !heard[idx] && Pathfinding.CanStandFast(nav, t, blockers);
                for (int i = 0; yes && i < near.Count; i++)
                {
                    var o = near[i];
                    if (o.vision != null && (o.pos.Dist2(t) > maxReach2[i] || !Awareness.InCone(o, t))) continue;
                    // the whole of the ground underfoot, so no stone leans on a sliver of cover
                    yes = Awareness.SightOf(s, o, t, ctx) == "none"
                          && Awareness.SightOf(s, o, new Tile(t.x - Clearance, t.y), ctx) == "none" && Awareness.SightOf(s, o, new Tile(t.x + Clearance, t.y), ctx) == "none"
                          && Awareness.SightOf(s, o, new Tile(t.x, t.y - Clearance), ctx) == "none" && Awareness.SightOf(s, o, new Tile(t.x, t.y + Clearance), ctx) == "none";
                }
                known[idx] = (byte)(yes ? 2 : 1);
                return yes;
            }

            var open = new List<Tile>();
            for (int y = (int)(heart.y - Bounds); y <= heart.y + Bounds; y++)
                for (int x = (int)(heart.x - Bounds); x <= heart.x + Bounds; x++)
                {
                    var t = new Tile(x, y);
                    if (t.Dist(heart) >= Outside && Grid.InBounds(s.grid, x, y) && Quiet(t)) open.Add(t);
                }
            var hasBack = new bool[nCells];
            var back = new Tile[nCells];
            var queue = new Queue<Tile>();
            foreach (var t in Sorting.Stable(open, (a, b) => a.Dist(told).CompareTo(b.Dist(told))))
            {
                int idx = t.CellY * gw + t.CellX;
                hasBack[idx] = true;
                back[idx] = t;
                queue.Enqueue(t);
            }

            var paces = Paces(s, blockers, heart, nav);
            int Far(Tile t) => t.CellX >= 0 && t.CellY >= 0 && t.CellX < gw && t.CellY < gh ? paces[t.CellY * gw + t.CellX] : int.MaxValue;
            Tile? best = null;
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                if (Far(t) <= Close && (best == null || Far(t) < Far(best.Value))) best = t;
                for (int d = 0; d < 4; d++)
                {
                    var n = Step(t, d);
                    int nx = n.CellX, ny = n.CellY;
                    if (nx < 0 || ny < 0 || nx >= gw || ny >= gh) continue;
                    int nIdx = ny * gw + nx;
                    if (hasBack[nIdx] || !Quiet(n) || !Navigation.ClearLine(nav, t.x, t.y, n.x, n.y)) continue;
                    hasBack[nIdx] = true;
                    back[nIdx] = t;
                    queue.Enqueue(n);
                }
            }
            if (best == null) return null;

            var route = new List<Tile> { best.Value };
            for (; ; )
            {
                var cur = route[route.Count - 1];
                var prev = back[cur.CellY * gw + cur.CellX];
                if (prev == cur) break;
                route.Add(prev);
            }
            route.Reverse();
            if (route.Count > Longest) return null;

            // A stone is only as good as the walk the game takes to it, which cuts corners: check that walk too.
            bool Unseen(Tile a, Tile b)
            {
                var walk = Pathfinding.FindPath(s.With(hero.At(a)), hero.id, b);
                if (walk == null) return false;
                var p = a;
                foreach (var q in walk.path)
                {
                    int n = Math.Max(1, (int)Math.Ceiling(p.Dist(q) * 2));
                    for (int k = 1; k <= n; k++)
                        if (!Quiet(new Tile(p.x + (q.x - p.x) * k / n, p.y + (q.y - p.y) * k / n).Cell)) return false;
                    p = q;
                }
                return true;
            }
            var stones = new List<Tile> { route[0] };
            for (int i = 0; i < route.Count - 1;)
            {
                int next = i + 1;
                foreach (var stride in new[] { Stride, Stride / 2, Stride / 4 })
                {
                    int j = Math.Min(route.Count - 1, i + stride);
                    if (j > next && Unseen(route[i], route[j])) { next = j; break; }
                }
                stones.Add(route[next]);
                i = next;
            }
            return stones;
        }
    }
}
