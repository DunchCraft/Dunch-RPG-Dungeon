// Seeded Act I floors and the two-room stitcher. Layout decisions use only the seed: no encounter or narration code
// consumes this RNG stream.
using System;
using System.Collections.Generic;
using Aetherfall.Engine;

namespace Aetherfall.Data
{
    public sealed class FloorRoom
    {
        public int index;
        public string id, name, role, prefix;
        public int x, y, w, h;
        /// <summary>place along the main path, the entry being 0; -1 for a side branch</summary>
        public int step = -1;
        public bool Inside(Tile p) => p.x >= x && p.x < x + w && p.y >= y && p.y < y + h;
    }

    /// <summary>A stone passage from one room's socket to another's, with its gate where it leaves the first room.</summary>
    public sealed class Connection
    {
        public int from, to;
        /// <summary>the gate's edge: the owning cell and E or S</summary>
        public int x, y;
        public string dir;
        /// <summary>the wall of the first room the passage leaves by</summary>
        public string side;
        /// <summary>closed, locked, secret or chasm</summary>
        public string kind;
        /// <summary>the passage's cells, from the first room to the second</summary>
        public List<Tile> corridor = new List<Tile>();
        /// <summary>where the floor is missing, on a chasm gate</summary>
        public Tile? chasm;
    }

    public sealed class FloorLayout
    {
        public long seed;
        public List<FloorRoom> rooms;
        public List<Connection> connections;
        public RoomTemplate template;
        public RoomDressing dressing;

        /// <summary>The room whose floor this position is on, or null.</summary>
        public FloorRoom RoomAt(Tile at)
        {
            var tile = at.Cell;
            int x = (int)tile.x, y = (int)tile.y;
            if (y >= 0 && y < template.plan.Count && x >= 0 && x < template.plan[y].Length && template.plan[y][x] == '#') return null;
            return rooms.Find(r => r.Inside(tile));
        }
    }

    public sealed class Stitched
    {
        public RoomTemplate template;
        public List<Tile> offsets;
        public Tile door;
        public List<string> rooms;
    }

    /// <summary>Moving copies of authored data from room coordinates to floor coordinates.</summary>
    internal static class Shift
    {
        public static Tile At(Tile p, int ox, int oy) => new Tile(p.x + ox, p.y + oy);
        public static List<Tile> At(List<Tile> p, int ox, int oy) => p?.ConvertAll(t => At(t, ox, oy));

        public static TemplateEdge Edge(TemplateEdge e, int ox, int oy) => new TemplateEdge
        {
            x = e.x + ox, y = e.y + oy, dir = e.dir, kind = e.kind, door = e.door?.Copy(),
            breakable = e.breakable == null ? null : new Breakable { hp = e.breakable.hp },
            secret = e.secret == null ? null : new SecretInfo { dc = e.secret.dc, found = e.secret.found },
        };

        public static PropDef Prop(PropDef p, string prefix, int ox, int oy) => new PropDef
        {
            id = prefix + p.id, kind = p.kind, asset = p.asset, name = p.name, faction = p.faction, state = p.state, pos = At(p.pos, ox, oy),
            size = p.size == null ? null : new Size(p.size.w, p.size.h), facing = p.facing, move = p.move, hp = p.hp, maxHp = p.maxHp,
            tags = p.tags == null ? null : new List<string>(p.tags), blocks = p.blocks, opaque = p.opaque, trap = p.trap?.Copy(),
            light = p.light == null ? null : new LightSpec(p.light.bright, p.light.dim),
            links = p.links?.ConvertAll(id => prefix + id), tetheredTo = p.tetheredTo == null ? null : prefix + p.tetheredTo,
        };

        public static EnemySpawn Enemy(EnemySpawn e, int ox, int oy) =>
            new EnemySpawn { x = e.x + ox, y = e.y + oy, kind = e.kind, facing = e.facing, patrol = At(e.patrol, ox, oy) };
        public static TemplateLight Light(TemplateLight l, int ox, int oy) =>
            new TemplateLight { x = l.x + ox, y = l.y + oy, bright = l.bright, dim = l.dim, note = l.note };
        public static TemplateSurface Surface(TemplateSurface s, int ox, int oy) => new TemplateSurface { x = s.x + ox, y = s.y + oy, kind = s.kind };
        public static Socket Socket(Socket s, int ox, int oy) => new Socket { id = s.id, x = s.x + ox, y = s.y + oy, side = s.side };
    }

    /// <summary>Two room templates become one: room A on top, room B below, joined by a closed iron door.</summary>
    public static class Stitching
    {
        public static Stitched Rooms(RoomTemplate a, RoomTemplate b, string id = null)
        {
            var sa = a.sockets.Find(s => s.side == "S");
            var sb = b.sockets.Find(s => s.side == "N");
            if (sa == null || sb == null) throw new ArgumentException("stitch: " + a.id + " needs a south socket and " + b.id + " a north socket");
            int ha = a.plan.Count, wa = a.plan[0].Length, wb = b.plan[0].Length;
            int oxA = Math.Max(0, sb.x - sa.x), oxB = oxA + sa.x - sb.x;
            int W = Math.Max(oxA + wa, oxB + wb);
            string Pad(string row, int ox) => (new string('#', ox) + row).PadRight(W, '#');
            var plan = new List<string>();
            foreach (var r in a.plan) plan.Add(Pad(r, oxA));
            foreach (var r in b.plan) plan.Add(Pad(r, oxB));
            var door = new Tile(sa.x + oxA, ha - 1);
            var seam = new List<TemplateEdge>();
            for (int x = 0; x < W; x++)
            {
                if (plan[ha - 1][x] == '#' || plan[ha][x] == '#') continue;
                if (x == door.x) seam.Add(new TemplateEdge { x = x, y = ha - 1, dir = "S", kind = "door", door = new DoorInfo { state = "closed" } });
                else seam.Add(new TemplateEdge { x = x, y = ha - 1, dir = "S", kind = "wall" });
            }
            string preA = a.id.Substring(0, 3), preB = b.id.Substring(0, 3);
            var t = new RoomTemplate
            {
                id = id ?? preA + "_to_" + preB + "_minidungeon", name = a.name + " → " + b.name, plan = plan, ambient = a.ambient ?? "dark",
                lights = new List<TemplateLight>(), surfaces = new List<TemplateSurface>(),
            };
            void Add(RoomTemplate part, int ox, int oy, string prefix, string closedSide)
            {
                foreach (var e in part.edges) t.edges.Add(Shift.Edge(e, ox, oy));
                foreach (var s in part.sockets) if (s.side != closedSide) t.sockets.Add(Shift.Socket(s, ox, oy));
                foreach (var p in part.props) t.props.Add(Shift.Prop(p, prefix, ox, oy));
                foreach (var e in part.spawns.enemies) t.spawns.enemies.Add(Shift.Enemy(e, ox, oy));
                if (part.lights != null) foreach (var l in part.lights) t.lights.Add(Shift.Light(l, ox, oy));
                if (part.surfaces != null) foreach (var s in part.surfaces) t.surfaces.Add(Shift.Surface(s, ox, oy));
            }
            Add(a, oxA, 0, preA + "_", "S");
            Add(b, oxB, ha, preB + "_", "N");
            t.edges.AddRange(seam);
            t.spawns.party = Shift.At(a.spawns.party, oxA, 0);
            return new Stitched { template = t, offsets = new List<Tile> { new Tile(oxA, 0), new Tile(oxB, ha) }, door = door, rooms = new List<string> { a.id, b.id } };
        }
    }

    public static class FloorBuilder
    {
        /// <summary>
        /// Whether a full-height wall on this side of a cell would stand between the camera and floor beyond the rock behind
        /// it. Such walls are built half height, so no chamber or passage is hidden by its neighbour.
        /// </summary>
        public static bool Hides(Func<int, int, bool> open, int x, int y, int dx, int dy)
        {
            // at the default tilt a full wall covers nearly three tiles of ground behind it, and the camera looks at it cornerwise
            for (int k = 2; k <= 4; k++)
                for (int j = -2; j <= 2; j++)
                    if (open(x + dx * k + dy * j, y + dy * k + dx * j)) return true;
            return false;
        }

        /// <summary>the floors this builder makes; a saved run from an older one cannot be rebuilt</summary>
        public const int Version = 2;
        public const string FloorId = "t00_act1_floor";
        public const string ExitStairTag = "cellar_exit";

        private static readonly string[] Gates = { "locked", "secret", "chasm" };

        private static string Opposite(string side) => side == "N" ? "S" : side == "S" ? "N" : side == "E" ? "W" : "E";
        private static (int dx, int dy) Delta(string side) => side == "N" ? (0, -1) : side == "S" ? (0, 1) : side == "E" ? (1, 0) : (-1, 0);

        private readonly struct Box
        {
            public readonly int x, y, w, h;
            public Box(int x, int y, int w, int h) { this.x = x; this.y = y; this.w = w; this.h = h; }
            /// <summary>Overlapping, or closer than one tile of rock.</summary>
            public bool Crowds(Box o) => x - 1 < o.x + o.w && o.x < x + w + 1 && y - 1 < o.y + o.h && o.y < y + h + 1;
        }

        private sealed class Draft
        {
            public readonly List<FloorRoom> rooms = new List<FloorRoom>();
            public readonly List<RoomTemplate> templates = new List<RoomTemplate>();
            public readonly List<Connection> connections = new List<Connection>();
            public readonly HashSet<string> sockets = new HashSet<string>(StringComparer.Ordinal);

            private static Box Of(FloorRoom r) => new Box(r.x, r.y, r.w, r.h);
            private static Box Of(List<Tile> line)
            {
                Tile a = line[0], b = line[line.Count - 1];
                return new Box((int)Math.Min(a.x, b.x), (int)Math.Min(a.y, b.y), (int)Math.Abs(a.x - b.x) + 1, (int)Math.Abs(a.y - b.y) + 1);
            }

            public void Start(RoomTemplate t) => Add(t, 0, 0);

            private FloorRoom Add(RoomTemplate t, int x, int y)
            {
                var r = new FloorRoom { id = t.id, index = rooms.Count, name = t.name, role = t.role ?? "main", x = x, y = y, w = t.plan[0].Length, h = t.plan.Count };
                rooms.Add(r);
                templates.Add(t);
                return r;
            }

            /// <summary>Join a new room to `from` by a straight passage, trying the free sockets in a random order.</summary>
            public bool Attach(int from, RoomTemplate t, List<string> sides, int[] lengths, string kind, Func<List<Socket>, List<Socket>> shuffle)
            {
                var parent = rooms[from];
                foreach (var a in shuffle(new List<Socket>(templates[from].sockets)))
                {
                    var key = Str.Num(from) + ":" + a.id;
                    if (sockets.Contains(key) || sides != null && !sides.Contains(a.side)) continue;
                    var (dx, dy) = Delta(a.side);
                    int px = a.x + parent.x, py = a.y + parent.y;
                    foreach (var b in shuffle(t.sockets.FindAll(s => s.side == Opposite(a.side))))
                        foreach (var length in lengths)
                        {
                            var line = new List<Tile>();
                            for (int k = 1; k <= length; k++) line.Add(new Tile(px + dx * k, py + dy * k));
                            int cx = px + dx * (length + 1), cy = py + dy * (length + 1);
                            var room = new Box(cx - b.x, cy - b.y, t.plan[0].Length, t.plan.Count);
                            var passage = Of(line);
                            if (rooms.Exists(o => room.Crowds(Of(o)) || o != parent && passage.Crowds(Of(o)))) continue;
                            if (connections.Exists(c => room.Crowds(Of(c.corridor)) || passage.Crowds(Of(c.corridor)))) continue;
                            var child = Add(t, room.x, room.y);
                            sockets.Add(key);
                            sockets.Add(Str.Num(child.index) + ":" + b.id);
                            connections.Add(new Connection
                            {
                                from = from, to = child.index, x = px + Math.Min(0, dx), y = py + Math.Min(0, dy),
                                dir = dx != 0 ? "E" : "S", side = a.side, kind = kind, corridor = line,
                                chasm = kind == "chasm" ? line[1] : (Tile?)null,
                            });
                            return true;
                        }
                }
                return false;
            }
        }

        public static FloorLayout Build(long seed)
        {
            var rng = Rng.Seed(seed);
            List<T> Shuffle<T>(List<T> values)
            {
                for (int i = values.Count - 1; i > 0; i--)
                {
                    int j = Rng.Int(rng, 0, i);
                    var held = values[i];
                    values[i] = values[j];
                    values[j] = held;
                }
                return values;
            }
            // a shape that paints itself into a corner is thrown away and drawn again from the same stream
            for (int attempt = 0; attempt < 500; attempt++)
            {
                var draft = TryDraft(rng, Shuffle, Shuffle);
                if (draft != null) return Finish(seed, draft);
            }
            throw new InvalidOperationException("No legal Act I floor for seed " + seed);
        }

        private static Draft TryDraft(RngState rng, Func<List<RoomTemplate>, List<RoomTemplate>> rooms, Func<List<Socket>, List<Socket>> sockets)
        {
            var all = RoomCatalog.All();
            var draft = new Draft();
            draft.Start(all.Find(t => t.role == "entry"));
            var mains = rooms(all.FindAll(t => t.role == "main"));
            int spine = Rng.Int(rng, 3, 4), branches = Rng.Int(rng, 1, 3);
            int[] Lengths() => Rng.Int(rng, 0, 1) == 0 ? new[] { 2, 3 } : new[] { 3, 2 };

            // the main path: entry, three or four chambers, the Warden's antechamber and the sanctum
            var path = new List<int> { 0 };
            bool Extend(List<RoomTemplate> choices)
            {
                foreach (var t in choices)
                    if (!draft.templates.Contains(t) && draft.Attach(path[path.Count - 1], t, null, Lengths(), "closed", sockets))
                    {
                        path.Add(draft.rooms.Count - 1);
                        return true;
                    }
                return false;
            }
            for (int i = 0; i < spine; i++)
                if (!Extend(mains)) return null;
            if (!Extend(all.FindAll(t => t.role == "antechamber")) || !Extend(all.FindAll(t => t.role == "sanctum"))) return null;
            for (int i = 0; i < path.Count; i++) draft.rooms[path[i]].step = i;

            // side branches off the main chambers, one or two of them behind a gate
            var kinds = new List<string>(Gates);
            for (int i = kinds.Count - 1; i > 0; i--)
            {
                int j = Rng.Int(rng, 0, i);
                (kinds[i], kinds[j]) = (kinds[j], kinds[i]);
            }
            int gated = Math.Min(branches, Rng.Int(rng, 1, 2)), placed = 0;
            var offshoots = rooms(all.FindAll(t => t.role == "branch"));
            foreach (var t in mains)
                if (!offshoots.Contains(t)) offshoots.Add(t);
            foreach (var t in offshoots)
            {
                if (placed >= branches) break;
                if (draft.templates.Contains(t)) continue;
                var kind = placed < gated ? kinds[placed] : "closed";
                var parents = new List<int>();
                for (int i = 1; i <= spine; i++) parents.Add(path[i]);
                while (parents.Count > 0)
                {
                    int pick = Rng.Int(rng, 0, parents.Count - 1);
                    var from = parents[pick];
                    parents.RemoveAt(pick);
                    if (!draft.Attach(from, t, null, kind == "chasm" ? new[] { 3 } : Lengths(), kind, sockets)) continue;
                    draft.rooms[draft.rooms.Count - 1].role = "branch";
                    placed++;
                    break;
                }
            }
            return placed > 0 ? draft : null;
        }

        private static FloorLayout Finish(long seed, Draft draft)
        {
            // rooms in the order they are walked: the main path up to the antechamber, the branches, then the end
            var order = new List<FloorRoom>(draft.rooms);
            int Rank(FloorRoom r) => r.role == "antechamber" ? 2 : r.role == "sanctum" ? 3 : r.role == "branch" ? 1 : 0;
            order.Sort((a, b) => Rank(a) != Rank(b) ? Rank(a) - Rank(b) : a.index - b.index);
            var templates = order.ConvertAll(r => draft.templates[r.index]);
            var moved = new int[order.Count];
            for (int i = 0; i < order.Count; i++) moved[order[i].index] = i;
            var rooms = order;
            var connections = draft.connections;
            foreach (var c in connections) { c.from = moved[c.from]; c.to = moved[c.to]; }
            connections.Sort((a, b) => a.to - b.to);
            for (int i = 0; i < rooms.Count; i++) { rooms[i].index = i; rooms[i].prefix = "r" + Str.Num(i) + "_"; }

            int left = int.MaxValue, top = int.MaxValue;
            foreach (var r in rooms) { left = Math.Min(left, r.x); top = Math.Min(top, r.y); }
            foreach (var r in rooms) { r.x -= left; r.y -= top; }
            foreach (var c in connections)
            {
                c.x -= left; c.y -= top;
                c.corridor = c.corridor.ConvertAll(t => new Tile(t.x - left, t.y - top));
                if (c.chasm != null) c.chasm = new Tile(c.chasm.Value.x - left, c.chasm.Value.y - top);
            }
            int width = 0, height = 0;
            foreach (var r in rooms) { width = Math.Max(width, r.x + r.w); height = Math.Max(height, r.y + r.h); }
            var cells = new char[height][];
            var owner = new int[height, width];
            for (int y = 0; y < height; y++) cells[y] = new string('#', width).ToCharArray();

            var template = new RoomTemplate
            {
                id = FloorId, name = "Act I Seeded Floor", ambient = "dark",
                lights = new List<TemplateLight>(), surfaces = new List<TemplateSurface>(), anchors = new SMap<List<Tile>>(),
            };
            var start = templates[0];
            template.spawns.party = Shift.At(start.spawns.party, rooms[0].x, rooms[0].y);
            var opening = RoomCatalog.Dressing(start.id);
            var dressing = new RoomDressing
            {
                theme = opening.theme, ambient = opening.ambient, hemi = opening.hemi, fill = opening.fill, exposure = opening.exposure,
            };
            foreach (var r in rooms)
            {
                var t = templates[r.index];
                for (int y = 0; y < t.plan.Count; y++)
                {
                    t.plan[y].CopyTo(0, cells[r.y + y], r.x, r.w);
                    for (int x = 0; x < r.w; x++) owner[r.y + y, r.x + x] = r.index + 1;
                }
                foreach (var e in t.edges) template.edges.Add(Shift.Edge(e, r.x, r.y));
                foreach (var p in t.props) template.props.Add(Shift.Prop(p, r.prefix, r.x, r.y));
                foreach (var e in t.spawns.enemies) template.spawns.enemies.Add(Shift.Enemy(e, r.x, r.y));
                if (t.lights != null) foreach (var l in t.lights) template.lights.Add(Shift.Light(l, r.x, r.y));
                if (t.surfaces != null) foreach (var s in t.surfaces) template.surfaces.Add(Shift.Surface(s, r.x, r.y));
                if (t.anchors != null) foreach (var kv in t.anchors) template.anchors[r.prefix + kv.Key] = Shift.At(kv.Value, r.x, r.y);
                if (r.role == "entry") template.props.Add(EntryStair(r));
                if (r.role == "sanctum") template.props.Add(Waygate(r));
            }
            for (int i = 0; i < connections.Count; i++)
            {
                var c = connections[i];
                foreach (var t in c.corridor)
                {
                    cells[(int)t.y][(int)t.x] = c.chasm == t ? 'X' : '.';
                    owner[(int)t.y, (int)t.x] = -(i + 1);
                }
            }
            foreach (var row in cells) template.plan.Add(new string(row));

            // Each passage is open at its far end and gated where it leaves; everything else that touches is sealed.
            var openings = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in connections)
            {
                var (dx, dy) = Delta(c.side);
                var end = c.corridor[c.corridor.Count - 1];
                openings.Add(Str.EdgeKey((int)end.x + Math.Min(0, dx), (int)end.y + Math.Min(0, dy), c.dir));
                openings.Add(Str.EdgeKey(c.x, c.y, c.dir));
                if (c.kind == "secret")
                    template.edges.Add(new TemplateEdge { x = c.x, y = c.y, dir = c.dir, kind = "wall", secret = new SecretInfo { dc = 14, found = false }, breakable = new Breakable { hp = 20 } });
                else if (c.kind != "chasm")
                    template.edges.Add(new TemplateEdge
                    {
                        x = c.x, y = c.y, dir = c.dir, kind = "door",
                        door = c.kind == "locked" ? new DoorInfo { state = "locked", lockDC = 14 } : new DoorInfo { state = "closed" },
                    });
            }
            bool Solid(int x, int y) => y < 0 || y >= height || x < 0 || x >= width || cells[y][x] == '#';
            void Seam(int x, int y, string dir)
            {
                int nx = x + (dir == "E" ? 1 : 0), ny = y + (dir == "S" ? 1 : 0);
                if (Solid(x, y) || Solid(nx, ny) || owner[y, x] == owner[ny, nx] || openings.Contains(Str.EdgeKey(x, y, dir))) return;
                template.edges.Add(new TemplateEdge { x = x, y = y, dir = dir, kind = "wall" });
            }
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) { Seam(x, y, "E"); Seam(x, y, "S"); }

            // Only high perimeter walls can support hangings.
            foreach (var r in rooms)
            {
                var d = RoomCatalog.Dressing(r.id);
                // null when there is no wall behind it, true when that wall is only half height
                bool? Low(double px, double py, string wall)
                {
                    if (wall == null) return false;
                    int x = Math.Min(r.x + r.w - 1, Math.Max(r.x, (int)Math.Floor(px)));
                    int y = Math.Min(r.y + r.h - 1, Math.Max(r.y, (int)Math.Floor(py)));
                    var (dx, dy) = Delta(wall);
                    if (!Solid(x + dx, y + dy)) return null;
                    return Hides((i, j) => !Solid(i, j), x, y, dx, dy);
                }
                // the dressing is a fresh copy, so it can be moved in place; a torch comes down with a low wall, banners go
                foreach (var p in d.items)
                {
                    p.x += r.x; p.y += r.y;
                    var low = Low(p.x, p.y, p.wall);
                    if (low == null || low == true && p.asset != "torch_wall") continue;
                    if (low == true) p.h = LowTorch;
                    dressing.items.Add(p);
                }
                foreach (var p in d.lights)
                {
                    p.x += r.x; p.y += r.y;
                    var low = Low(p.x, p.y, p.wall);
                    if (low == null) continue;
                    if (low == true) p.h = Math.Min(p.h, LowTorch + 0.6);
                    dressing.lights.Add(p);
                }
            }
            bool Open(int x, int y) => !Solid(x, y);
            foreach (var c in connections) Torch(c, template, dressing, Open);
            return new FloorLayout { seed = seed, rooms = rooms, connections = connections, template = template, dressing = dressing };
        }

        private const double LowTorch = 1.1;

        /// <summary>A wall torch over the first sound footing of a passage.</summary>
        private static void Torch(Connection c, RoomTemplate template, RoomDressing dressing, Func<int, int, bool> open)
        {
            var at = c.corridor[c.chasm != null ? 0 : c.corridor.Count / 2];
            bool across = c.dir == "E";
            var wall = across ? "N" : "W";
            var (dx, dy) = Delta(wall);
            double h = Hides(open, (int)at.x, (int)at.y, dx, dy) ? LowTorch : 2.4;
            dressing.items.Add(new DressItem { asset = "torch_wall", x = at.x + (across ? 0.5 : 0.03), y = at.y + (across ? 0.03 : 0.5), h = h, r = across ? 0 : 1, wall = wall });
            dressing.lights.Add(new DressLight { x = at.x + (across ? 0.5 : 0.25), y = at.y + (across ? 0.25 : 0.5), h = h + 0.5, color = 0xff8a3c, intensity = 9, distance = 7, flame = true, flicker = 0.35, wall = wall });
            template.lights.Add(new TemplateLight { x = (int)at.x, y = (int)at.y, bright = 1, dim = 3, note = "passage torch" });
        }

        /// <summary>The stairs back up to the Boar &amp; Bone, in the entry chamber where the party comes down.</summary>
        private static PropDef EntryStair(FloorRoom entry) => new PropDef
        {
            id = entry.prefix + "exit_stair", asset = "dng_floor_stone", name = "Stairs to the Boar & Bone",
            pos = new Tile(entry.x + 4, entry.y), size = new Size(1, 1),
            tags = new List<string> { ExitStairTag, Exits.Tag, Exits.ToPrefix + Zones.Tavern }, blocks = true,
        };

        /// <summary>The sealed gate to Act II, against the far wall behind the Warden's place.</summary>
        private static PropDef Waygate(FloorRoom sanctum) => new PropDef
        {
            id = sanctum.prefix + "waygate", asset = "prop_waygate_act2", name = "Chained Waygate", state = Engine.Waygate.Sealed,
            pos = new Tile(sanctum.x + 6, sanctum.y + sanctum.h - 1), size = new Size(3, 1),
            tags = new List<string> { Engine.Waygate.Tag }, blocks = true,
        };
    }

    /// <summary>The party levels up as it gets about two fifths and four fifths of the way along the main path.</summary>
    public sealed class Milestones
    {
        private readonly FloorLayout layout;
        private readonly List<string> seen = new List<string>();
        private readonly int[] marks;
        private int furthest;

        public Milestones(FloorLayout layout, IEnumerable<string> visited = null)
        {
            this.layout = layout;
            int last = 0;
            foreach (var r in layout.rooms) last = Math.Max(last, r.step);
            marks = new[] { (int)Math.Round(0.4 * last), (int)Math.Round(0.8 * last) };
            See(layout.rooms[0].id);
            if (visited != null) foreach (var id in visited) See(id);
        }

        public IReadOnlyList<string> Visited => seen;

        /// <summary>the places on the main path at which the party levels</summary>
        public IReadOnlyList<int> Marks => marks;

        private int Passed()
        {
            int n = 0;
            foreach (var m in marks)
                if (furthest >= m) n++;
            return n;
        }

        private bool See(string id)
        {
            if (seen.Contains(id)) return false;
            seen.Add(id);
            var room = layout.rooms.Find(r => r.id == id);
            if (room != null) furthest = Math.Max(furthest, room.step);
            return true;
        }

        /// <summary>Looks at where the party has walked; any level-up events are appended to `events`.</summary>
        public void Collect(Store store, List<EngineEvent> events)
        {
            var members = Campaign.Members(store.state);
            var tiles = new List<Tile>();
            foreach (var ev in events)
            {
                if (ev is Ev.Moved moved && members.Exists(e => e.id == moved.entity)) tiles.AddRange(moved.path);
                else if (ev is Ev.Teleported tp && members.Exists(e => e.id == tp.entity)) tiles.Add(tp.to);
            }
            foreach (var e in members) tiles.Add(e.pos);
            foreach (var tile in tiles)
            {
                var room = layout.RoomAt(tile);
                int before = Passed();
                if (room == null || !See(room.id)) continue;
                for (int owed = Passed() - before; owed > 0 && Campaign.PartyLevel(store.state) < 5; owed--)
                    events.AddRange(store.Dispatch(new In.LevelUpParty()));
            }
        }
    }
}
