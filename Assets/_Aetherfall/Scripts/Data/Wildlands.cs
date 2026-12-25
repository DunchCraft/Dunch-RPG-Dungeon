// The outdoor boards: the frontier road with its five camps, Willowmere and Highcairn. They are laid out here rather than
// typed as plans: a ring of forest round the edge, then what stands in the clearing. Coordinates are tiles from the
// north-west corner. A "chamber" is a stretch of country that fights, talks and patrols as one, as a room does underground.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;

namespace Aetherfall.Data
{
    /// <summary>Somebody who lives on a board and is no enemy.</summary>
    public sealed class Folk
    {
        public string id, name, asset;
        public int x, y, facing = 4;
        public Persona persona;
        /// <summary>where they stroll to and back, or null to stand</summary>
        public Tile? walkTo;
    }

    [NoAutoStaticsCleanup]     // read-only templates and deterministic height caches
    public static class Wildlands
    {
        public const string Road = "w01_frontier_road", Hamlet = "w02_hamlet", Town = "w03_highcairn";
        static readonly Dictionary<string, int[]> BuiltinHeights = new Dictionary<string, int[]>(StringComparer.Ordinal);

        /// <summary>Cells of forest round the edge that nobody walks into.</summary>
        public const int Ring = 3;
        /// <summary>the gate warden's entity id</summary>
        public const string Warden = "gate_warden";
        /// <summary>the wandering bands a run meets, out of the stretches of country they may haunt</summary>
        public const int Wandering = 10;
        /// <summary>the chamber of the trouble met on the way in</summary>
        public const string Hook = "hook";

        public static readonly IReadOnlyList<string> Ids = new[] { Road, Hamlet, Town };

        public static bool Has(string id) => id == Road || id == Hamlet || id == Town;
        public static int[] Heights(string id)
        {
            if (!Has(id)) return null;
            if (!BuiltinHeights.TryGetValue(id, out var h)) BuiltinHeights[id] = h = Make(id).t.heights;
            return h;
        }
        public static RoomTemplate Get(string id) => Make(id).t;
        public static RoomDressing Dressing(string id) => Make(id).d;
        public static List<RoomBox> Chambers(string id) => Make(id).chambers;
        public static List<Folk> People(string id) => Make(id).folk;

        static Site Make(string id)
        {
            if (id == Road) return FrontierRoad();
            if (id == Hamlet) return Willowmere();
            if (id == Town) return Highcairn();
            throw new KeyNotFoundException("no outdoor board " + id);
        }

        /// <summary>A board under construction.</summary>
        sealed class Site
        {
            public readonly RoomTemplate t;
            public readonly RoomDressing d;
            public readonly List<RoomBox> chambers = new List<RoomBox>();
            public readonly List<Folk> folk = new List<Folk>();
            readonly char[][] cells;
            readonly HashSet<(int, int)> taken = new HashSet<(int, int)>();
            /// <summary>cells the scattered woods leave open</summary>
            readonly HashSet<(int, int)> open = new HashSet<(int, int)>();
            int made;

            public Site(string id, string name, string theme, string ambient, int w, int h)
            {
                t = new RoomTemplate { id = id, name = name, ambient = ambient, role = "main", anchors = new SMap<List<Tile>>() };
                d = new RoomDressing { theme = theme };
                cells = new char[h][];
                for (var y = 0; y < h; y++)
                {
                    cells[y] = new char[w];
                    for (var x = 0; x < w; x++) cells[y][x] = x < Ring || y < Ring || x >= w - Ring || y >= h - Ring ? '#' : '.';
                }
            }

            static double Hash(int x, int y, int k)
            {
                unchecked
                {
                    var h = x * 374761393 + y * 668265263 + k * 1274126177;
                    h = (h ^ (int)((uint)h >> 13)) * 1274126177;
                    return (uint)(h ^ (int)((uint)h >> 16)) / 4294967296.0;
                }
            }

            public void Water(int x, int y)
            {
                cells[y][x] = '~'; taken.Add((x, y));
                d.items.Add(new DressItem { asset = "water_2x2", x = x + 0.5, y = y + 0.5, h = 0.008 });
            }

            /// <summary>Trodden earth from one cell to another, in a straight run.</summary>
            public void Track(int x0, int y0, int x1, int y1, int wide = 2)
            {
                for (var y = Math.Min(y0, y1); y <= Math.Max(y0, y1) + (x0 != x1 ? wide - 1 : 0); y++)
                    for (var x = Math.Min(x0, x1); x <= Math.Max(x0, x1) + (y0 != y1 ? wide - 1 : 0); x++)
                    {
                        if (cells[y][x] == '~' || !taken.Add((x, y))) continue;
                        d.items.Add(new DressItem { asset = "ground_dirt_2x2", x = x + 0.5, y = y + 0.5, h = 0.012 });
                    }
            }

            PropDef Prop(string asset, string name, int x, int y, int w, int h, int facing, params string[] tags)
            {
                for (var j = 0; j < h; j++) for (var i = 0; i < w; i++) taken.Add((x + i, y + j));
                var p = new PropDef { id = asset + "_" + Str.Num(made++), asset = asset, name = name, pos = new Tile(x, y), size = new Size(w, h), facing = facing, tags = new List<string>(tags) };
                t.props.Add(p);
                return p;
            }

            public void Tree(int x, int y)
            {
                var kinds = new[] { "wld_tree_pine_a", "wld_tree_pine_b", "wld_tree_pine_c", "wld_tree_birch_a", "wld_tree_birch_b" };
                var p = Prop(kinds[(int)(Hash(x, y, 1) * kinds.Length)], "Tree", x, y, 1, 1, (int)(Hash(x, y, 2) * 8), "tree", "post", "cover_half");
                p.blocks = true; p.opaque = true;
            }

            public void Boulder(int x, int y, string name = "Boulder")
            {
                var kinds = new[] { "wld_boulder_a", "wld_boulder_b", "wld_boulder_c", "wld_boulder_d" };
                var p = Prop(kinds[(int)(Hash(x, y, 3) * kinds.Length)], name, x, y, 1, 1, (int)(Hash(x, y, 4) * 8), "boulder", "blocks_los", "cover_full");
                p.blocks = true;
            }

            public void Bush(int x, int y)
            {
                var p = Prop(Hash(x, y, 5) < 0.5 ? "wld_bush_a" : "wld_bush_b", "Thicket", x, y, 1, 1, (int)(Hash(x, y, 6) * 8), "foliage", "cover_half");
                p.blocks = false;
            }

            public void Palisade(int x, int y, bool northSouth)
            {
                var p = Prop("wld_palisade_wall", "Palisade", x, y, 1, 1, northSouth ? 2 : 0, "palisade", "blocks_los", "cover_full");
                p.blocks = true;
            }

            /// <summary>Something solid: a building, a wagon, a stack of goods.</summary>
            public PropDef Solid(string asset, string name, int x, int y, int w, int h, bool hidesWhatIsBehind, int facing = 0, params string[] tags)
            {
                var p = Prop(asset, name, x, y, w, h, facing, tags);
                p.blocks = true; p.opaque = hidesWhatIsBehind;
                return p;
            }

            public void Open(string asset, string name, int x, int y, int w = 1, int h = 1, int facing = 0, params string[] tags) =>
                Prop(asset, name, x, y, w, h, facing, tags).blocks = false;

            public void Fire(int x, int y)
            {
                var p = Prop("wld_campfire", "Campfire", x, y, 1, 1, 0, "light", "fire_source");
                p.blocks = true; p.light = new LightSpec(3, 6);
            }

            /// <summary>A camp's strongbox: the id is fixed, because what was taken from it opens doors elsewhere.</summary>
            public void Strongbox(string id, string name, int x, int y)
            {
                var p = Solid("chest_wood", name, x, y, 1, 1, false, 0, "container", "lockable", "loot");
                p.id = id;
            }

            /// <summary>A way off the board, and where the company stands when it comes in this way.</summary>
            public PropDef Exit(int x, int y, string zone, string name, params Tile[] arrive)
            {
                var p = Prop("wld_signpost", name, x, y, 1, 1, 0, Exits.Tag, Exits.ToPrefix + zone);
                p.blocks = true;
                t.anchors[zone] = new List<Tile>(arrive);
                foreach (var a in arrive) Clear((int)a.x, (int)a.y, 3);
                Clear(x, y, 1);
                return p;
            }

            public void Foe(string chamber, string kind, int x, int y, int facing, bool leader = false, bool anchored = false) =>
                t.spawns.enemies.Add(new EnemySpawn { kind = kind, x = x, y = y, facing = facing, band = chamber, leader = leader, anchored = anchored });

            public void Person(string id, string name, string asset, int x, int y, int facing, Persona persona, Tile? walkTo = null)
            {
                folk.Add(new Folk { id = id, name = name, asset = asset, x = x, y = y, facing = facing, persona = persona, walkTo = walkTo });
                Clear(x, y, 1);
                if (walkTo != null) Clear((int)walkTo.Value.x, (int)walkTo.Value.y, 1);
            }

            public void Chamber(string id, int x, int y, int w, int h) => chambers.Add(new RoomBox { id = id, x = x, y = y, w = w, h = h });

            /// <summary>Keep the woods off a square of ground.</summary>
            public void Clear(int x, int y, int reach)
            {
                for (var j = -reach; j <= reach; j++) for (var i = -reach; i <= reach; i++) open.Add((x + i, y + j));
            }

            public void Clear(int x, int y, int w, int h)
            {
                for (var j = 0; j < h; j++) for (var i = 0; i < w; i++) open.Add((x + i, y + j));
            }

            /// <summary>Woods, thickets and the odd rock over whatever ground has not been spoken for.</summary>
            public void Scatter(int seed)
            {
                for (var y = 0; y < cells.Length; y++)
                    for (var x = 0; x < cells[0].Length; x++)
                    {
                        if (cells[y][x] != '.' || taken.Contains((x, y)) || open.Contains((x, y))) continue;
                        var r = Hash(x, y, seed);
                        if (r < 0.1) Tree(x, y);
                        else if (r < 0.17) Bush(x, y);
                        else if (r < 0.185) Boulder(x, y);
                    }
            }

            static double SmoothNoise(double x, double y, int seed)
            {
                int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
                double fx = x - x0, fy = y - y0;
                double ux = fx * fx * (3.0 - 2.0 * fx), uy = fy * fy * (3.0 - 2.0 * fy);
                double n00 = Hash(x0, y0, seed), n10 = Hash(x0 + 1, y0, seed);
                double n01 = Hash(x0, y0 + 1, seed), n11 = Hash(x0 + 1, y0 + 1, seed);
                double top = n00 + (n10 - n00) * ux, bot = n01 + (n11 - n01) * ux;
                return (top + (bot - top) * uy) * 2.0 - 1.0;
            }

            static double RidgeFalloff(double dist, double inner, double outer)
            {
                if (dist <= inner) return 1.0;
                if (dist >= outer) return 0.0;
                double u = (dist - inner) / (outer - inner);
                return 1.0 - u * u * (3.0 - 2.0 * u);
            }

            static double BoxDist(int x, int y, int x0, int y0, int x1, int y1)
            {
                double dx = x < x0 ? x0 - x : x > x1 ? x - x1 : 0;
                double dy = y < y0 ? y0 - y : y > y1 ? y - y1 : 0;
                return Math.Sqrt(dx * dx + dy * dy);
            }

            static bool RoadCliff(int ax, int ay, int bx, int by)
            {
                int lx = Math.Min(ax, bx), hx = Math.Max(ax, bx), ly = Math.Min(ay, by), hy = Math.Max(ay, by);
                // Crowwatch hilltop bluffs (north, east, and upper-west rock faces; south gate ramps down smoothly)
                if (ax == bx && ly == 3 && hy == 4 && ax >= 38 && ax <= 48) return true;
                if (ay == by && lx == 48 && hx == 49 && ay >= 4 && ay <= 12) return true;
                if (ay == by && lx == 37 && hx == 38 && ay >= 5 && ay <= 9) return true;
                // Greystone Quarry excavated pit rim (north & east sheer quarry walls; west/south haul-ramps open)
                if (ax == bx && ly == 13 && hy == 14 && ax >= 52 && ax <= 60) return true;
                if (ay == by && lx == 60 && hx == 61 && ay >= 14 && ay <= 21) return true;
                return false;
            }

            int[] BuildHeights(int seed)
            {
                int h = cells.Length, w = cells[0].Length;
                var map = new double[w * h];
                var locked = new bool[w * h];
                bool isRoad = t.id == Road, isHamlet = t.id == Hamlet, isTown = t.id == Town;

                var tracks = new HashSet<(int, int)>();
                foreach (var item in d.items)
                    if (item.asset == "ground_dirt_2x2") tracks.Add(((int)Math.Floor(item.x), (int)Math.Floor(item.y)));

                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        double n1 = SmoothNoise(x * 0.09, y * 0.09, seed + 101);
                        double n2 = SmoothNoise(x * 0.20, y * 0.20, seed + 211);
                        double z = n1 * 52.0 + n2 * 20.0;

                        if (isRoad)
                        {
                            // Regional rise from western fen toward Highcairn's eastern uplands, dipping toward the river valley
                            double eastRise = Math.Max(0.0, (x - 8.0) / 54.0) * 95.0;
                            double riverDip = RidgeFalloff(Math.Abs(x - 30.5), 1.5, 7.5) * -42.0;
                            z = z * 0.85 + eastRise + riverDip;

                            // Rattlefen (camp_goblin): sunken marsh hollow ringed by low wooded knolls
                            double gobHollow = RidgeFalloff(BoxDist(x, y, 7, 7, 14, 12), 0.5, 3.5);
                            double gobKnoll = RidgeFalloff(Math.Abs(BoxDist(x, y, 6, 6, 15, 13) - 3.2), 0.6, 3.0);
                            z = z * (1.0 - gobHollow * 0.7) - gobHollow * 42.0 + (y <= 13 || x < 9 || x > 12 ? gobKnoll * 82.0 : 0.0);

                            // Redford Toll (camp_bridge): raised east-bank river bluffs flanking the bridge approach
                            double northToll = RidgeFalloff(BoxDist(x, y, 32, 29, 36, 32), 0.5, 2.6);
                            double southToll = RidgeFalloff(BoxDist(x, y, 32, 38, 36, 40), 0.5, 2.6);
                            double toll = Math.Max(northToll, southToll);
                            if (toll > 0) z = z * (1.0 - toll * 0.75) + toll * 112.0;

                            // Boundary Stones (camp_ash): ancient circular barrow mound rising in the south-east woods
                            double barrow = RidgeFalloff(Math.Sqrt((x - 52.0) * (x - 52.0) + (y - 42.0) * (y - 42.0)), 1.8, 6.8);
                            if (barrow > 0) z = z * (1.0 - barrow * 0.7) + barrow * 130.0;

                            // Crowwatch (camp_tower): commanding +2.8m watch-ridge (+2.2m above the valley) with sheer N/E/upper-W bluffs and south gate ramp
                            if (x >= 38 && x <= 48 && y >= 4 && y <= 12)
                            {
                                z = 282.0 + n2 * 8.0 + (x >= 45 && y <= 7 ? 16.0 : 0.0);
                                locked[i] = true;
                            }
                            else if (x >= 38 && x <= 48 && y >= 13 && y <= 17)
                            {
                                double ramp = (17.5 - y) / 5.5;
                                z = z * (1.0 - ramp) + (62.0 + ramp * 218.0);
                            }
                            else if (x == 37 && y >= 10 && y <= 14)
                            {
                                double sideRamp = RidgeFalloff(Math.Abs(y - 12.0), 0.5, 3.0);
                                z = Math.Max(z, 115.0 + sideRamp * 85.0);
                            }
                            else if ((x == 49 && y >= 4 && y <= 12) || (x == 37 && y >= 5 && y <= 9))
                            {
                                z = Math.Min(z, 85.0);
                                locked[i] = true;
                            }

                            // Greystone Quarry (camp_quarry): +2.5m hillside cut away into a flat +0.20m quarry pit
                            if (x >= 52 && x <= 60 && y >= 14 && y <= 21)
                            {
                                z = 20.0 + n2 * 5.0;
                                locked[i] = true;
                            }
                            else if ((x >= 52 && x <= 62 && y >= 11 && y <= 13) || (x >= 61 && x <= 62 && y >= 14 && y <= 21))
                            {
                                z = 250.0 + n2 * 7.0;
                                locked[i] = true;
                            }
                            else if (x >= 48 && x <= 51 && y >= 11 && y <= 13)
                            {
                                double rimRamp = (x - 47.0) / 5.0;
                                z = z * (1.0 - rimRamp) + (90.0 + rimRamp * 158.0);
                            }
                            else if ((x >= 49 && x <= 51 && y >= 15 && y <= 22) || (x >= 52 && x <= 60 && y >= 22 && y <= 24))
                            {
                                double pitRamp = RidgeFalloff(BoxDist(x, y, 52, 15, 60, 21), 0.0, 4.0);
                                z = z * (1.0 - pitRamp) + 24.0 * pitRamp;
                            }
                        }
                        else if (isHamlet)
                        {
                            // Willowmere: sheltered meadow clearing sloping gently up toward the meeting hall and provisioner
                            double bowl = BoxDist(x, y, 8, 8, 20, 16) * 9.0;
                            double hallRise = RidgeFalloff(BoxDist(x, y, 16, 15, 21, 19), 1.0, 5.0) * 52.0;
                            double northRise = RidgeFalloff(BoxDist(x, y, 15, 5, 20, 9), 1.0, 5.0) * 44.0;
                            z = z * 0.55 + bowl * 0.5 + hallRise + northRise - 12.0;
                        }
                        else if (isTown)
                        {
                            // Highcairn: hill-town climbing from the west gate up to the northern tavern & guild terrace
                            double eastClimb = Math.Max(0.0, (x - 4.0) / 26.0) * 55.0;
                            double northTerrace = RidgeFalloff(Math.Max(0.0, y - 9.0), 0.0, 8.0) * 78.0;
                            z = z * 0.45 + 24.0 + eastClimb + northTerrace;
                        }

                        // Tracks settle smoothly into the landscape; river water carves a recessed channel
                        if (tracks.Contains((x, y)) && !locked[i]) z = z * 0.65 + (isRoad && x >= 29 && x <= 32 ? 18.0 : 4.0);
                        if (isRoad && x >= 30 && x <= 31)
                        {
                            if (cells[y][x] == '~') { z = -85.0; locked[i] = true; }
                            else if (y == 13 || y == 14) { z = -18.0; locked[i] = true; }
                            else if (y == 34 || y == 35) { z = 18.0; locked[i] = true; }
                        }
                        else if (isRoad && (x == 29 || x == 32) && y >= 3 && y <= 46 && y != 34 && y != 35 && !locked[i])
                        {
                            z = y == 13 || y == 14 ? 5.0 : Math.Min(z, -15.0);
                        }

                        // Outer forest ring rises into framing hillsides around every outdoor board
                        int edgeDist = Math.Min(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y));
                        if (edgeDist < Ring && !(isRoad && y == 3 && x >= 38 && x <= 48))
                        {
                            double rim = (Ring - edgeDist) / (double)Ring;
                            z = Math.Max(z, 95.0 + rim * 175.0 + (n1 + 1.0) * 35.0);
                        }
                        else if (isRoad && y <= 2 && x >= 37 && x <= 49)
                        {
                            z = 90.0 + (2 - y) * 55.0;
                            if (y == 3) locked[i] = true;
                        }

                        map[i] = z;
                    }

                if (isRoad)
                    for (int x = 38; x <= 48; x++) { map[3 * w + x] = 85.0; locked[3 * w + x] = true; }

                // Level multi-tile building & market pads so walls, roofs and stalls sit flush on flat foundations
                foreach (var p in t.props)
                {
                    if (p.size == null || (p.size.w <= 1 && p.size.h <= 1)) continue;
                    int x0 = p.pos.CellX, y0 = p.pos.CellY;
                    double sum = 0; int cnt = 0;
                    for (int py = y0; py < y0 + p.size.h; py++)
                        for (int px = x0; px < x0 + p.size.w; px++)
                            if (px >= 0 && py >= 0 && px < w && py < h) { sum += map[py * w + px]; cnt++; }
                    if (cnt == 0) continue;
                    double pad = sum / cnt;
                    for (int py = y0; py < y0 + p.size.h; py++)
                        for (int px = x0; px < x0 + p.size.w; px++)
                            if (px >= 0 && py >= 0 && px < w && py < h) { map[py * w + px] = pad; locked[py * w + px] = true; }
                }

                // Guarantee every non-authored walkable step stays comfortably below CliffStepCm (<= 105 cm)
                for (int pass = 0; pass < 16; pass++)
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            if (cells[y][x] == '#') continue;
                            for (int dir = 0; dir < 2; dir++)
                            {
                                int nx = x + (dir == 0 ? 1 : 0), ny = y + (dir == 1 ? 1 : 0);
                                if (nx >= w || ny >= h || cells[ny][nx] == '#') continue;
                                if (isRoad && RoadCliff(x, y, nx, ny)) continue;
                                int a = y * w + x, b = ny * w + nx;
                                double diff = map[b] - map[a];
                                if (Math.Abs(diff) <= 105.0) continue;
                                double excess = Math.Abs(diff) - 105.0, sign = diff > 0 ? 1.0 : -1.0;
                                if (locked[a] && locked[b]) continue;
                                if (locked[a]) map[b] -= sign * excess;
                                else if (locked[b]) map[a] += sign * excess;
                                else { map[a] += sign * excess * 0.5; map[b] -= sign * excess * 0.5; }
                            }
                        }

                var res = new int[w * h];
                for (int i = 0; i < res.Length; i++) res[i] = (int)Math.Round(map[i]);
                return res;
            }

            public Site Finish(int seed)
            {
                var h = cells.Length; var w = cells[0].Length;
                // a big board carries thinner grass, or the clumps alone would choke it
                var thick = w * h > 1600 ? 0.4 : 1.0;
                foreach (var row in cells) t.plan.Add(new string(row));
                t.heights = BuildHeights(seed);
                // the forest wall: two staggered rows of trees on the ring, undergrowth between
                for (var y = 0; y < h; y++)
                    for (var x = 0; x < w; x++)
                    {
                        if (cells[y][x] == '#')
                        {
                            var r = Hash(x, y, seed);
                            if (r < 0.42)
                                d.items.Add(new DressItem
                                {
                                    asset = r < 0.14 ? "wld_tree_pine_a" : r < 0.24 ? "wld_tree_pine_c" : r < 0.33 ? "wld_tree_birch_a" : "wld_tree_birch_c",
                                    x = x + 0.2 + 0.6 * Hash(x, y, seed + 1), y = y + 0.2 + 0.6 * Hash(x, y, seed + 2), r = (int)(Hash(x, y, seed + 3) * 4), s = 0.3 + 0.14 * Hash(x, y, seed + 4),
                                });
                            else if (r < 0.52) d.items.Add(new DressItem { asset = "wld_bush_c", x = x + 0.5, y = y + 0.5, r = (int)(Hash(x, y, seed + 5) * 4) });
                        }
                        else if (cells[y][x] == '.' && !taken.Contains((x, y)))
                        {
                            var r = Hash(x, y, seed + 6) / thick;
                            var asset = r < 0.16 ? "wld_grass_a" : r < 0.26 ? "wld_grass_b" : r < 0.29 ? "wld_flower_a" : r < 0.31 ? "wld_flower_b" : null;
                            if (asset != null) d.items.Add(new DressItem { asset = asset, x = x + 0.25 + 0.5 * Hash(x, y, seed + 7), y = y + 0.25 + 0.5 * Hash(x, y, seed + 8), r = (int)(Hash(x, y, seed + 9) * 4) });
                        }
                    }
                return this;
            }
        }

        // ---------------------------------------------------------------- the frontier road

        /// <summary>Where a wandering band may walk: the loop runs one tile inside the box.</summary>
        static readonly (int x, int y, int w, int h, bool near)[] Haunts =
        {
            (4, 18, 8, 7, true), (13, 18, 8, 7, true), (19, 5, 8, 7, false), (21, 18, 8, 7, false), (33, 18, 8, 7, false), (42, 18, 8, 7, false),
            (16, 26, 8, 7, true), (33, 41, 8, 6, false), (39, 26, 8, 7, false), (24, 41, 6, 6, true), (18, 12, 8, 6, false), (50, 3, 8, 8, false),
        };

        static Tile[] Loop(int haunt)
        {
            var (x, y, w, h, _) = Haunts[haunt];
            return new[] { new Tile(x + 1, y + 1), new Tile(x + w - 2, y + 1), new Tile(x + w - 2, y + h - 2), new Tile(x + 1, y + h - 2) };
        }

        static string ChamberOf(int haunt) => Bands.WanderPrefix + Str.Num(haunt);

        static Site FrontierRoad()
        {
            var s = new Site(Road, Act1StoryConfig.Overworld, "wildlands", "bright", 66, 50);
            // the river, north to south: a plank bridge where the road crosses, a shallow ford further up
            for (var y = 3; y <= 46; y++)
                for (var x = 30; x <= 31; x++)
                    if (y != 34 && y != 35 && y != 13 && y != 14) s.Water(x, y);
            s.Clear(28, 12, 6, 4);                              // the ford and its banks
            s.Track(12, 35, 12, 45);                            // up from where the company comes in
            s.Track(3, 34, 56, 34);                             // the main road, Willowmere to the river and on
            s.Track(56, 29, 56, 34);
            s.Track(56, 29, 62, 29);                            // and up to Highcairn's gate
            for (var x = 30; x <= 31; x++)
                for (var k = 0; k < 4; k++)
                    s.d.items.Add(new DressItem { asset = "wld_planks", x = x + 0.5, y = 34.25 + 0.5 * k, h = 0.03 + 0.002 * (k % 2), r = 1, s = 1.1 });

            foreach (var camp in Act1StoryConfig.Camps) CampAt(s, camp);
            for (var i = 0; i < Haunts.Length; i++)
            {
                var (x, y, w, h, _) = Haunts[i];
                s.Chamber(ChamberOf(i), x, y, w, h);
                s.Clear(x + 1, y + 1, w - 2, h - 2);
            }

            // the trouble on the way in: a plundered wagon and the two still picking it over
            s.Chamber(Hook, 14, 36, 7, 7);
            s.Clear(7, 36, 15, 11);
            s.Solid("wld_cart", "Plundered wagon", 15, 39, 1, 1, false, 1, "cart", "cover_half");
            s.Solid("wld_cart_barrels", "Spilled casks", 17, 40, 1, 1, false, 0, "camp", "cover_half");
            s.Foe(Hook, "goblin_skirmisher", 16, 38, 0, anchored: true);
            s.Foe(Hook, "goblin_skirmisher", 15, 37, 0, anchored: true);
            s.Person("carter", Act1StoryConfig.CarterName, "npc_m_commoner", 9, 40, 4, Friendly("Carter", Act1StoryConfig.CarterLead));

            // the gate to Highcairn and the one who minds it
            var gate = s.Exit(62, 31, Zones.LargeTown, "Highcairn's east gate", new Tile(60, 29), new Tile(60, 30), new Tile(61, 29), new Tile(61, 30));
            gate.tags.Add(Exits.Gate);
            foreach (var camp in Act1StoryConfig.Camps)
                if (camp.strongbox == "cache_bridge" || camp.strongbox == "cache_tower") gate.tags.Add(Exits.NeedsPrefix + camp.strongbox);
            gate.links = new List<string> { Warden };
            for (var y = 23; y <= 27; y++) s.Palisade(61, y, true);
            for (var y = 33; y <= 37; y++) s.Palisade(61, y, true);
            s.Solid("wld_banner", "Highcairn banner", 61, 28, 1, 1, false, 0, "banner");
            s.Person(Warden, Act1StoryConfig.WardenName, "npc_guard_m", 59, 28, 4, new Persona
            {
                role = Act1StoryConfig.WardenRole, disposition = "wary", patience = 3, maxPatience = 3,
                motive = Act1StoryConfig.WardenMotive, bestApproach = "persuade", secret = Act1StoryConfig.WardenSecret,
            });

            s.t.spawns.party = new List<Tile> { new Tile(11, 44), new Tile(12, 44), new Tile(11, 45), new Tile(12, 45) };
            s.Exit(3, 33, Zones.SmallTown, "Lane to " + Act1StoryConfig.SmallTown, new Tile(4, 34), new Tile(4, 35), new Tile(5, 34), new Tile(5, 35));
            s.Scatter(41);
            return s.Finish(17);
        }

        static Persona Friendly(string role, string lead) => new Persona { role = role, disposition = "friendly", patience = 4, maxPatience = 4, bestApproach = "persuade", secret = lead };

        /// <summary>The five camps, each on its own ground with its leader, its sentries and its strongbox.</summary>
        static void CampAt(Site s, Act1StoryConfig.Camp camp)
        {
            var id = camp.chamber;
            var box = camp.name + " strongbox";
            void Banner(int x, int y) => s.Solid("wld_banner", camp.name + " banner", x, y, 1, 1, false, 0, "banner");
            void Tent(int x, int y) => s.Solid("wld_tent", "Tent", x, y, 1, 1, true, 0, "camp", "cover_full");
            switch (id)
            {
                case "camp_bridge":
                    s.Chamber(id, 24, 28, 14, 13); s.Clear(24, 28, 14, 13);
                    foreach (var x in new[] { 27, 35 })
                    {
                        for (var y = 30; y <= 32; y++) s.Palisade(x, y, true);
                        for (var y = 37; y <= 39; y++) s.Palisade(x, y, true);
                    }
                    Tent(33, 29); Tent(35, 29); s.Fire(34, 38); Banner(28, 33); s.Strongbox(camp.strongbox, box, 34, 30);
                    s.Solid("table_dng", "Camp table", 32, 33, 1, 1, false, 0, "flippable", "breakable", "flammable");
                    s.Solid("barrel_dng", "Oil barrel", 28, 36, 1, 1, false, 0, "barrel_oil", "breakable", "movable");
                    s.Solid("barrel_dng", "Rain barrel", 35, 36, 1, 1, false, 0, "barrel_water", "breakable", "movable");
                    s.Foe(id, "road_bandit", 33, 33, 6, leader: true, anchored: true);
                    s.Foe(id, "road_bandit", 28, 37, 6);
                    s.Foe(id, "bandit_archer", 33, 38, 6);
                    s.Foe(id, "road_bandit", 26, 30, 6);
                    s.Bush(25, 39); s.Bush(36, 36); s.Tree(25, 29);
                    break;
                case "camp_goblin":
                    s.Chamber(id, 5, 5, 13, 12); s.Clear(5, 5, 13, 12);
                    for (var x = 6; x <= 15; x++) { s.Palisade(x, 6, false); if (x != 10 && x != 11) s.Palisade(x, 13, false); }
                    for (var y = 7; y <= 12; y++) { s.Palisade(6, y, true); s.Palisade(15, y, true); }
                    Tent(8, 7); Tent(9, 7); s.Fire(11, 11); Banner(8, 11); s.Strongbox(camp.strongbox, box, 13, 7);
                    s.Solid("wld_woodpile", "Scrap heap", 13, 11, 1, 1, false, 0, "camp", "cover_half", "flammable");
                    s.Solid("barrel_dng", "Oil barrel", 10, 10, 1, 1, false, 0, "barrel_oil", "breakable", "movable");
                    s.Solid("table_dng", "Camp table", 11, 9, 1, 1, false, 0, "flippable", "breakable", "flammable");
                    s.Foe(id, "goblin_skirmisher", 11, 8, 4, leader: true, anchored: true);
                    s.Foe(id, "goblin_skirmisher", 8, 10, 2);
                    s.Foe(id, "goblin_skirmisher", 13, 9, 6);
                    s.Foe(id, "goblin_skirmisher", 8, 15, 4);
                    s.Foe(id, "goblin_skirmisher", 14, 15, 4);
                    break;
                case "camp_tower":
                    s.Chamber(id, 37, 3, 13, 13); s.Clear(37, 3, 13, 13);
                    s.Solid("wld_watchtower", "Watchtower", 46, 5, 2, 2, false, 0, "tower", "cover_half");
                    for (var x = 38; x <= 47; x++) if (x != 42 && x != 43) s.Palisade(x, 13, false);
                    Tent(39, 5); Tent(41, 5); s.Fire(42, 10); Banner(44, 12); s.Strongbox(camp.strongbox, box, 43, 5);
                    s.Solid("table_dng", "Camp table", 43, 9, 1, 1, false, 0, "flippable", "breakable", "flammable");
                    s.Solid("barrel_dng", "Oil barrel", 45, 8, 1, 1, false, 0, "barrel_oil", "breakable", "movable");
                    s.Solid("barrel_dng", "Rain barrel", 40, 9, 1, 1, false, 0, "barrel_water", "breakable", "movable");
                    s.Foe(id, "army_deserter", 43, 8, 4, leader: true, anchored: true);
                    s.Foe(id, "army_deserter", 40, 11, 4);
                    s.Foe(id, "bandit_archer", 47, 8, 4);
                    s.Foe(id, "bandit_archer", 39, 8, 6);
                    s.Tree(37, 15); s.Tree(49, 14); s.Bush(45, 15); s.Bush(39, 15);
                    break;
                case "camp_quarry":
                    s.Chamber(id, 50, 12, 13, 13); s.Clear(50, 12, 13, 13);
                    foreach (var (x, y) in new[] { (51, 13), (52, 13), (53, 13), (55, 13), (61, 13), (51, 15), (51, 16), (51, 20), (51, 23), (53, 23), (56, 23), (57, 23), (61, 21), (62, 17) })
                        s.Boulder(x, y, "Quarried stone");
                    s.Solid("wld_supply_wagon", "Stone wagon", 57, 14, 2, 1, true, 0, "wagon", "blocks_los", "cover_full");
                    Tent(60, 15); s.Fire(56, 18); Banner(54, 15); s.Strongbox(camp.strongbox, box, 60, 17);
                    s.Solid("barrel_ale", "Blasting keg", 55, 17, 1, 1, false, 0, "powder_keg", "breakable", "movable");
                    s.Solid("barrel_ale", "Blasting keg", 56, 20, 1, 1, false, 0, "powder_keg", "breakable", "movable");
                    s.Solid("crate_dng", "Supply crate", 58, 19, 1, 1, false, 0, "movable", "breakable", "cover_half");
                    s.Foe(id, "orc_raider", 58, 17, 6, leader: true, anchored: true);
                    s.Foe(id, "orc_raider", 53, 17, 6);
                    s.Foe(id, "orc_raider", 54, 21, 6);
                    s.Foe(id, "goblin_skirmisher", 59, 19, 6);
                    break;
                default:
                    s.Chamber(id, 46, 37, 13, 10); s.Clear(46, 37, 13, 10);
                    foreach (var (x, y) in new[] { (52, 38), (49, 39), (55, 39), (48, 42), (56, 42), (49, 45), (55, 45) }) s.Boulder(x, y, "Boundary stone");
                    s.Fire(52, 41); Banner(50, 38); s.Strongbox(camp.strongbox, box, 54, 45);
                    s.Solid("barrel_dng", "Oil barrel", 51, 42, 1, 1, false, 0, "barrel_oil", "breakable", "movable");
                    s.Solid("barrel_dng", "Oil barrel", 53, 42, 1, 1, false, 0, "barrel_oil", "breakable", "movable");
                    s.Solid("barrel_dng", "Rain barrel", 49, 41, 1, 1, false, 0, "barrel_water", "breakable", "movable");
                    s.Foe(id, "cult_cinder_priest", 52, 43, 0, leader: true, anchored: true);
                    s.Foe(id, "cult_initiate", 50, 41, 6);
                    s.Foe(id, "cult_initiate", 54, 41, 2);
                    break;
            }
        }

        /// <summary>
        /// This run's wandering bands: ten of the haunts, who walks each, and where on its loop. A band that has someone to
        /// speak for it carries that one first, and the rest lay down arms with them.
        /// </summary>
        public static List<EnemySpawn> Wanderers(long seed)
        {
            var rng = Rng.Seed(seed ^ 0x77616e64L);
            var haunts = Enumerable.Range(0, Haunts.Length).ToList();
            while (haunts.Count > Wandering) haunts.RemoveAt(Rng.Int(rng, 0, haunts.Count - 1));
            string[][] light = { new[] { "goblin_skirmisher", "goblin_skirmisher" }, new[] { "road_bandit", "goblin_skirmisher" }, new[] { "road_bandit", "bandit_archer" } };
            string[][] mid = { new[] { "orc_raider", "goblin_skirmisher" }, new[] { "army_deserter", "road_bandit" }, new[] { "goblin_skirmisher", "goblin_skirmisher", "goblin_skirmisher" }, new[] { "orc_raider", "orc_raider" } };
            string[][] heavy = { new[] { "ogre_brute" }, new[] { "hill_troll" } };
            // one brute a run, somewhere far from the road in
            var far = haunts.Where(h => !Haunts[h].near).ToList();
            var brute = far[Rng.Int(rng, 0, far.Count - 1)];
            var list = new List<EnemySpawn>();
            foreach (var haunt in haunts)
            {
                var table = haunt == brute ? heavy : Haunts[haunt].near ? light : mid;
                var band = table[Rng.Int(rng, 0, table.Length - 1)];
                var loop = Loop(haunt);
                var first = Rng.Int(rng, 0, 3);
                for (var k = 0; k < band.Length; k++)
                {
                    var at = (first + k) % 4;
                    var patrol = Enumerable.Range(0, 4).Select(i => loop[(at + i) % 4]).ToList();
                    var next = patrol[1];
                    list.Add(new EnemySpawn
                    {
                        kind = band[k], x = (int)patrol[0].x, y = (int)patrol[0].y, patrol = patrol, band = ChamberOf(haunt), leader = k == 0,
                        facing = Entities.FacingFromDelta(next.x - patrol[0].x, next.y - patrol[0].y),
                    });
                }
            }
            return list;
        }

        // ---------------------------------------------------------------- the towns

        static Site Willowmere()
        {
            var s = new Site(Hamlet, Act1StoryConfig.SmallTown, "village", "dim", 28, 24);
            s.Track(3, 12, 24, 12);
            s.Track(12, 6, 12, 18);
            s.Solid("wld_cottage", "Cottage", 5, 7, 3, 2, true, 0, "building", "blocks_los", "cover_full");
            s.Solid("wld_cottage", "Cottage", 5, 16, 3, 2, true, 4, "building", "blocks_los", "cover_full");
            s.Solid("wld_townhouse", "Provisioner", 16, 6, 4, 3, true, 0, "building", "blocks_los", "cover_full");
            s.Solid("wld_stone_hall", "Meeting hall", 17, 16, 4, 3, true, 4, "building", "blocks_los", "cover_full");
            s.Solid("wld_market_stall", "Provisioner's stall", 9, 9, 2, 1, false, 0, "market", "cover_half", Services.Tag, Services.Supply);
            s.Open("wld_bedroll", "Healer's cot", 19, 14, 1, 1, 0, Services.Tag, Services.Mend);
            s.Solid("wld_well", "Well", 14, 15, 1, 1, false, 0, "well", "cover_half");
            s.Solid("wld_cart_barrels", "Cart of casks", 21, 10, 1, 1, false, 1, "cart", "cover_full");
            s.Solid("wld_banner", "Hamlet banner", 11, 9, 1, 1, false, 0, "banner");
            s.Fire(10, 15);
            s.Fire(20, 11);
            s.Fire(9, 11);
            foreach (var (x, y) in new[] { (4, 4), (10, 4), (13, 4), (23, 5), (4, 20), (10, 20), (15, 20), (23, 19), (23, 15), (4, 10) }) s.Tree(x, y);
            foreach (var (x, y) in new[] { (8, 6), (15, 10), (22, 8), (8, 19), (16, 14) }) s.Bush(x, y);
            foreach (var x in new[] { 5, 6, 7 }) s.Open("wld_fence_b", "Garden fence", x, 10, 1, 1, 0, "camp", "cover_half");

            s.Person("reeve", Act1StoryConfig.ReeveName, "npc_m_noble", 14, 13, 2, Friendly("Reeve", Act1StoryConfig.ReeveLead), new Tile(17, 13));
            s.Person("provisioner", Act1StoryConfig.ProvisionerName, "npc_f_merchant", 10, 10, 4, Friendly("Provisioner", Act1StoryConfig.ProvisionerLead));
            s.Person("healer", Act1StoryConfig.HealerName, "npc_m_healer", 18, 14, 2, Friendly("Healer", Act1StoryConfig.HealerLead));

            s.t.spawns.party = new List<Tile> { new Tile(22, 12), new Tile(22, 13), new Tile(23, 12), new Tile(23, 13) };
            s.Exit(24, 11, Zones.Overworld, "Lane to the frontier road", new Tile(22, 12), new Tile(22, 13), new Tile(23, 12), new Tile(23, 13));
            return s.Finish(29);
        }

        static Site Highcairn()
        {
            var s = new Site(Town, Act1StoryConfig.LargeTown, "village", "dim", 34, 28);
            s.Track(3, 14, 30, 14);
            s.Track(16, 9, 16, 23);
            s.Solid("wld_stone_hall", Act1StoryConfig.Tavern, 14, 5, 4, 3, true, 0, "building", "blocks_los", "cover_full");
            s.Solid("wld_townhouse", "Guild house", 6, 5, 4, 3, true, 0, "building", "blocks_los", "cover_full");
            s.Solid("wld_townhouse", "Chandler's", 23, 5, 4, 3, true, 0, "building", "blocks_los", "cover_full");
            s.Solid("wld_townhouse", "Almonry", 9, 19, 4, 3, true, 4, "building", "blocks_los", "cover_full");
            s.Solid("wld_cottage", "Cottage", 20, 20, 3, 2, true, 4, "building", "blocks_los", "cover_full");
            s.Solid("wld_cottage", "Cottage", 26, 19, 3, 2, true, 4, "building", "blocks_los", "cover_full");
            s.Solid("wld_market_stall", "Trader's stall", 9, 11, 2, 1, false, 0, "market", "cover_half", Services.Tag, Services.Supply);
            s.Solid("wld_market_stall", "Fruit stall", 20, 11, 2, 1, false, 0, "market", "cover_half");
            s.Solid("wld_market_stall", "Cloth stall", 24, 11, 2, 1, false, 0, "market", "cover_half");
            s.Solid("wld_well", "Town well", 20, 17, 1, 1, false, 0, "well", "cover_half");
            s.Open("wld_bedroll", "Sisters' cot", 25, 16, 1, 1, 0, Services.Tag, Services.Mend);
            s.Solid("wld_cart_barrels", "Brewer's cart", 12, 9, 1, 1, false, 1, "cart", "cover_full");
            s.Solid("wld_banner", "Town banner", 5, 12, 1, 1, false, 0, "banner");
            s.Solid("wld_banner", "Town banner", 5, 17, 1, 1, false, 0, "banner");
            for (var y = 4; y <= 11; y++) s.Palisade(4, y, true);
            for (var y = 18; y <= 23; y++) s.Palisade(4, y, true);
            s.Fire(12, 16);
            s.Fire(22, 13);
            s.Fire(14, 11);
            foreach (var (x, y) in new[] { (11, 4), (20, 4), (29, 4), (29, 10), (29, 23), (17, 23), (7, 23), (29, 17) }) s.Tree(x, y);

            s.Person("captain", Act1StoryConfig.CaptainName, "npc_guard_f", 8, 16, 2, Friendly("Captain of the watch", Act1StoryConfig.CaptainLead), new Tile(12, 13));
            s.Person("trader", Act1StoryConfig.MerchantName, "npc_f_merchant", 10, 12, 4, Friendly("Trader", Act1StoryConfig.MerchantLead));
            s.Person("sister", Act1StoryConfig.PriestessName, "npc_f_nun", 24, 16, 2, Friendly("Sister of the Lamp", Act1StoryConfig.PriestessLead));
            s.Person("watch_1", "Town Watch", "npc_guard_m", 7, 13, 2, null, new Tile(14, 13));
            s.Person("watch_2", "Town Watch", "npc_guard_f", 27, 13, 6, null, new Tile(20, 13));
            s.Person("smith", "Blacksmith", "npc_m_blacksmith", 24, 9, 4, null);
            s.Person("baker", "Cook", "npc_f_cook", 18, 17, 4, null, new Tile(18, 21));

            var door = new[] { new Tile(16, 9), new Tile(17, 9), new Tile(16, 10), new Tile(17, 10) };
            s.t.spawns.party = new List<Tile> { new Tile(4, 14), new Tile(4, 15), new Tile(5, 14), new Tile(5, 15) };
            s.Exit(18, 8, Zones.Tavern, "Door of " + Act1StoryConfig.Tavern, door);
            s.Exit(3, 13, Zones.Overworld, "East road out of " + Act1StoryConfig.LargeTown, s.t.spawns.party.ToArray());
            return s.Finish(53);
        }
    }
}
