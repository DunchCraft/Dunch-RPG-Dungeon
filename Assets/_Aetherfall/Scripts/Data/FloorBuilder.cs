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
        public bool Inside(Tile p) => p.x >= x && p.x < x + w && p.y >= y && p.y < y + h;
    }

    public sealed class Connection
    {
        public int from, to;
        public int x, y;
        /// <summary>E or S</summary>
        public string dir;
        public string side;
        /// <summary>closed, locked or secret</summary>
        public string kind;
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
        private static readonly string[] Roles = { "entry", "main", "main", "main", "branch", "antechamber", "sanctum" };

        private static string Opposite(string side) => side == "N" ? "S" : side == "S" ? "N" : side == "E" ? "W" : "E";
        private static (int dx, int dy) Delta(string side) => side == "N" ? (0, -1) : side == "S" ? (0, 1) : side == "E" ? (1, 0) : (-1, 0);

        private static FloorRoom Box(RoomTemplate t, int i, int x, int y) => new FloorRoom
        {
            id = t.id, index = i, name = t.name, prefix = "r" + Str.Num(i) + "_", role = t.role ?? "main", x = x, y = y, w = t.plan[0].Length, h = t.plan.Count,
        };

        public static FloorLayout Build(long seed, string branch = null)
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
            var gate = branch ?? (Rng.Int(rng, 0, 1) != 0 ? "locked" : "secret");
            var all = RoomCatalog.All();
            var start = all.Find(t => t.role == "entry");
            var rooms = new List<FloorRoom> { Box(start, 0, 0, 0) };
            var templates = new List<RoomTemplate> { start };
            var connections = new List<Connection>();
            var used = new HashSet<string>(StringComparer.Ordinal);

            // A branch can attach to any main chamber. Continue the spine from the third main.
            bool Place(int i)
            {
                if (i == Roles.Length) return true;
                var parents = i == 4 ? Shuffle(new List<int> { 1, 2, 3 }) : new List<int> { i == 5 ? 3 : i - 1 };
                var choices = Shuffle(all.FindAll(t => t.role == Roles[i] && !templates.Contains(t)));
                foreach (var from in parents)
                    foreach (var t in choices)
                        foreach (var a in Shuffle(new List<Socket>(templates[from].sockets)))
                        {
                            var key = Str.Num(from) + ":" + a.id;
                            if (used.Contains(key)) continue;
                            int px = a.x + rooms[from].x, py = a.y + rooms[from].y;
                            var (dx, dy) = Delta(a.side);
                            foreach (var b in Shuffle(t.sockets.FindAll(s => s.side == Opposite(a.side))))
                            {
                                var r = Box(t, i, px + dx - b.x, py + dy - b.y);
                                if (rooms.Exists(o => r.x < o.x + o.w && o.x < r.x + r.w && r.y < o.y + o.h && o.y < r.y + r.h)) continue;
                                var incoming = Str.Num(i) + ":" + b.id;
                                rooms.Add(r); templates.Add(t); used.Add(key); used.Add(incoming);
                                connections.Add(new Connection
                                {
                                    from = from, to = i, x = px + Math.Min(0, dx), y = py + Math.Min(0, dy),
                                    dir = dx != 0 ? "E" : "S", side = a.side, kind = i == 4 ? gate : "closed",
                                });
                                if (Place(i + 1)) return true;
                                connections.RemoveAt(connections.Count - 1);
                                rooms.RemoveAt(rooms.Count - 1);
                                templates.RemoveAt(templates.Count - 1);
                                used.Remove(key);
                                used.Remove(incoming);
                            }
                        }
                return false;
            }
            if (!Place(1)) throw new InvalidOperationException("No legal Act I floor for seed " + seed);

            int left = int.MaxValue, top = int.MaxValue;
            foreach (var r in rooms) { left = Math.Min(left, r.x); top = Math.Min(top, r.y); }
            foreach (var r in rooms) { r.x -= left; r.y -= top; }
            foreach (var c in connections) { c.x -= left; c.y -= top; }
            int width = 0, height = 0;
            foreach (var r in rooms) { width = Math.Max(width, r.x + r.w); height = Math.Max(height, r.y + r.h); }
            var cells = new char[height][];
            for (int y = 0; y < height; y++) cells[y] = new string('#', width).ToCharArray();

            var template = new RoomTemplate
            {
                id = "t00_act1_floor", name = "Act I Seeded Floor", ambient = "dark",
                lights = new List<TemplateLight>(), surfaces = new List<TemplateSurface>(), anchors = new SMap<List<Tile>>(),
            };
            template.spawns.party = Shift.At(start.spawns.party, rooms[0].x, rooms[0].y);
            var opening = RoomCatalog.Dressing(start.id);
            var dressing = new RoomDressing
            {
                theme = opening.theme, ambient = opening.ambient, hemi = opening.hemi, fill = opening.fill, exposure = opening.exposure,
            };
            foreach (var r in rooms)
            {
                var t = templates[r.index];
                for (int y = 0; y < t.plan.Count; y++) t.plan[y].CopyTo(0, cells[r.y + y], r.x, r.w);
                foreach (var e in t.edges) template.edges.Add(Shift.Edge(e, r.x, r.y));
                foreach (var p in t.props) template.props.Add(Shift.Prop(p, r.prefix, r.x, r.y));
                foreach (var e in t.spawns.enemies) template.spawns.enemies.Add(Shift.Enemy(e, r.x, r.y));
                if (t.lights != null) foreach (var l in t.lights) template.lights.Add(Shift.Light(l, r.x, r.y));
                if (t.surfaces != null) foreach (var s in t.surfaces) template.surfaces.Add(Shift.Surface(s, r.x, r.y));
                if (t.anchors != null) foreach (var kv in t.anchors) template.anchors[r.prefix + kv.Key] = Shift.At(kv.Value, r.x, r.y);
            }
            foreach (var row in cells) template.plan.Add(new string(row));

            // Seal every touching boundary, including incidental adjacencies between unrelated rooms.
            var joins = new SMap<Connection>();
            foreach (var c in connections) joins[Str.EdgeKey(c.x, c.y, c.dir)] = c;
            bool Solid(int x, int y) => y < 0 || y >= height || x < 0 || x >= width || cells[y][x] == '#';

            // Only high perimeter walls can support hangings. Check the completed footprint, including incidental
            // contacts and the recessed perimeter of irregular rooms.
            foreach (var r in rooms)
            {
                var d = RoomCatalog.Dressing(r.id);
                bool Supported(double px, double py, string wall)
                {
                    if (wall == null) return true;
                    int x = Math.Min(r.x + r.w - 1, Math.Max(r.x, (int)Math.Floor(px)));
                    int y = Math.Min(r.y + r.h - 1, Math.Max(r.y, (int)Math.Floor(py)));
                    var (dx, dy) = Delta(wall);
                    var key = Str.EdgeKey(x + Math.Min(0, dx), y + Math.Min(0, dy), dx != 0 ? "E" : "S");
                    return Solid(x + dx, y + dy) && !joins.ContainsKey(key);
                }
                // the dressing is a fresh copy, so it can be moved in place
                foreach (var p in d.items) { p.x += r.x; p.y += r.y; if (Supported(p.x, p.y, p.wall)) dressing.items.Add(p); }
                foreach (var p in d.lights) { p.x += r.x; p.y += r.y; if (Supported(p.x, p.y, p.wall)) dressing.lights.Add(p); }
            }
            void Seam(int x, int y, string dir)
            {
                int nx = x + (dir == "E" ? 1 : 0), ny = y + (dir == "S" ? 1 : 0);
                if (Solid(nx, ny) || cells[y][x] == '#') return;
                var c = joins.Get(Str.EdgeKey(x, y, dir));
                if (c == null) template.edges.Add(new TemplateEdge { x = x, y = y, dir = dir, kind = "wall" });
                else if (c.kind == "secret")
                    template.edges.Add(new TemplateEdge { x = x, y = y, dir = dir, kind = "wall", secret = new SecretInfo { dc = 14, found = false }, breakable = new Breakable { hp = 20 } });
                else
                    template.edges.Add(new TemplateEdge
                    {
                        x = x, y = y, dir = dir, kind = "door",
                        door = c.kind == "locked" ? new DoorInfo { state = "locked", lockDC = 14 } : new DoorInfo { state = "closed" },
                    });
            }
            foreach (var r in rooms)
            {
                for (int y = r.y; y < r.y + r.h; y++) Seam(r.x + r.w - 1, y, "E");
                for (int x = r.x; x < r.x + r.w; x++) Seam(x, r.y + r.h - 1, "S");
            }
            return new FloorLayout { seed = seed, rooms = rooms, connections = connections, template = template, dressing = dressing };
        }
    }

    /// <summary>The party levels up as it reaches its third and sixth chambers.</summary>
    public sealed class Milestones
    {
        private readonly FloorLayout layout;
        private readonly List<string> seen = new List<string>();

        public Milestones(FloorLayout layout, IEnumerable<string> visited = null)
        {
            this.layout = layout;
            See(layout.rooms[0].id);
            if (visited != null) foreach (var id in visited) See(id);
        }

        public IReadOnlyList<string> Visited => seen;

        private bool See(string id)
        {
            if (seen.Contains(id)) return false;
            seen.Add(id);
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
                if (room == null || !See(room.id)) continue;
                if ((seen.Count == 3 || seen.Count == 6) && Campaign.PartyLevel(store.state) < 5)
                    events.AddRange(store.Dispatch(new In.LevelUpParty()));
            }
        }
    }
}
