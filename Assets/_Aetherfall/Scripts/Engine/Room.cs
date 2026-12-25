// Room templates as authored, how they become engine state, and the structural checks on them.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class TemplateEdge
    {
        public int x, y;
        public string dir;
        public string kind;
        public DoorInfo door;
        public Breakable breakable;
        public SecretInfo secret;
        public Edge ToEdge() => new Edge { kind = kind, door = door, breakable = breakable, secret = secret }.Copy();
    }

    public sealed class Socket
    {
        public string id;
        public int x, y;
        /// <summary>N, S, E or W</summary>
        public string side;
    }

    /// <summary>A prop as authored: everything but the id and position is optional.</summary>
    public sealed class PropDef
    {
        public string id, kind, asset, name, faction, state, tetheredTo;
        public Tile pos;
        public Size size;
        public int? facing, move, hp, maxHp;
        public List<string> tags;
        public bool? blocks, opaque;
        public TrapSpec trap;
        public LightSpec light;
        public List<string> links;
    }

    public sealed class EnemySpawn
    {
        public int x, y;
        public string kind;
        public int? facing;
        public List<Tile> patrol;
        /// <summary>out of doors: the chamber whose foes fight, talk and stand down together</summary>
        public string band;
        /// <summary>speaks for the band, and is kept however small the company</summary>
        public bool leader;
        /// <summary>keeps its post and walks no round</summary>
        public bool anchored;
    }

    public sealed class Spawns
    {
        public List<Tile> party = new List<Tile>();
        public List<EnemySpawn> enemies = new List<EnemySpawn>();
    }

    public sealed class TemplateSurface { public int x, y; public string kind; }
    public sealed class TemplateLight { public int x, y; public double bright, dim; public string note; }

    public sealed class RoomTemplate
    {
        /// <summary>entry, main, branch, antechamber or sanctum</summary>
        public string role;
        public string id;
        public string name;
        /// <summary>rows of cells: '#' void, '.' floor, '~' water, ':' difficult, 'X' chasm</summary>
        public List<string> plan = new List<string>();
        /// <summary>optional row-major ground heights in centimetres (w * h)</summary>
        public int[] heights;
        public List<TemplateEdge> edges = new List<TemplateEdge>();
        /// <summary>doorway sockets on the room boundary where another room may connect</summary>
        public List<Socket> sockets = new List<Socket>();
        public List<PropDef> props = new List<PropDef>();
        public Spawns spawns = new Spawns();
        public string ambient;
        public List<TemplateSurface> surfaces;
        public List<TemplateLight> lights;
        public SMap<List<Tile>> anchors;
    }

    /// <summary>Cell keys in the order they were found.</summary>
    public sealed class KeySet
    {
        private readonly HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<string> Ordered = new List<string>();
        public bool Add(string k)
        {
            if (!set.Add(k)) return false;
            Ordered.Add(k);
            return true;
        }
        public bool Has(string k) => set.Contains(k);
        public int Count => Ordered.Count;
    }

    public static class Rooms
    {
        public static (GridState grid, List<Entity> props) Instantiate(RoomTemplate t)
        {
            var grid = Grid.FromPlan(t.plan, t.edges, t.id, t.name, t.heights);
            var props = new List<Entity>();
            foreach (var p in t.props) props.Add(Entities.MakeProp(p));
            if (t.lights != null)
                for (int i = 0; i < t.lights.Count; i++)
                {
                    var l = t.lights[i];
                    props.Add(Entities.MakeProp(new PropDef { id = "light_" + i.ToString("00"), pos = new Tile(l.x, l.y), light = new LightSpec(l.bright, l.dim), tags = new List<string> { "light", "deco" }, blocks = false }));
                }
            return (grid, props);
        }

        /// <summary>Flood fill over terrain only (doors are passable unless doorsBlock).</summary>
        public static KeySet FloodFill(GridState g, Tile origin, ICollection<string> blocked, bool doorsBlock = false, bool breakableOpen = false)
        {
            Tile from = origin.Cell;
            var seen = new KeySet();
            seen.Add(Str.Key(from));
            var q = new Queue<Tile>();
            q.Enqueue(from);
            bool PassEdge(Tile a, Tile b)
            {
                if (Grid.IsCliff(g, a, b)) return false;
                var k = b.x != a.x ? Str.EdgeKey(Math.Min(a.x, b.x), a.y, "E") : Str.EdgeKey(a.x, Math.Min(a.y, b.y), "S");
                var e = g.edges.Get(k);
                if (e == null) return true;
                if (e.kind == "door") return !doorsBlock || Grid.EdgePassable(e);
                if (e.breakable != null && breakableOpen) return true;
                return Grid.EdgePassable(e);
            }
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                for (int i = 0; i < 4; i++)
                {
                    var d = Grid.Neighbours[i];
                    var n = new Tile(c.x + d.x, c.y + d.y);
                    var k = Str.Key(n);
                    if (seen.Has(k) || !Grid.Standable(Grid.CellAt(g, n)) || (blocked != null && blocked.Contains(k)) || !PassEdge(c, n)) continue;
                    seen.Add(k);
                    q.Enqueue(n);
                }
            }
            return seen;
        }

        /// <summary>Human-readable problems; an empty list means the template is sound.</summary>
        public static List<string> Check(RoomTemplate t)
        {
            var errs = new List<string>();
            var (grid, props) = Instantiate(t);
            var occupied = new SMap<string>();
            foreach (var p in props)
                foreach (var f in Entities.Footprint(p))
                {
                    if (!Grid.InBounds(grid, f.x, f.y) || !Grid.Standable(Grid.CellAt(grid, f))) errs.Add($"{p.id}: footprint tile {Str.Key(f)} is not floor");
                    var k = Str.Key(f);
                    if (p.blocks)
                    {
                        if (occupied.ContainsKey(k)) errs.Add($"{p.id} overlaps {occupied[k]} at {k}");
                        occupied[k] = p.id;
                    }
                }
            foreach (var e in t.edges)
                if (!Grid.InBounds(grid, e.x, e.y)) errs.Add($"edge {e.x},{e.y},{e.dir} owner cell outside grid");
            var spawns = new List<Tile>(t.spawns.party);
            foreach (var s in t.spawns.enemies) spawns.Add(new Tile(s.x, s.y));
            foreach (var s in spawns)
            {
                if (!Grid.Standable(Grid.CellAt(grid, s))) errs.Add($"spawn {s} not floor");
                if (occupied.ContainsKey(Str.Key(s))) errs.Add($"spawn {s} occupied by {occupied[Str.Key(s)]}");
            }
            foreach (var s in t.sockets)
            {
                bool onEdge = (s.side == "N" && s.y == 0) || (s.side == "S" && s.y == grid.h - 1) || (s.side == "W" && s.x == 0) || (s.side == "E" && s.x == grid.w - 1);
                if (!onEdge) errs.Add($"socket {s.id} not on the {s.side} boundary");
                if (!Grid.Standable(Grid.CellAt(grid, s.x, s.y))) errs.Add($"socket {s.id} not floor");
            }
            // With doors and breakable walls open, every floor tile not under a blocking prop must be reachable
            // from the first party spawn, and every socket must be reachable.
            var blocked = new HashSet<string>(occupied.Keys, StringComparer.Ordinal);
            var reach = FloodFill(grid, t.spawns.party[0], blocked, breakableOpen: true);
            for (int y = 0; y < grid.h; y++)
                for (int x = 0; x < grid.w; x++)
                {
                    var k = Str.Key(x, y);
                    if (Grid.Standable(Grid.CellAt(grid, x, y)) && !blocked.Contains(k) && !reach.Has(k)) errs.Add($"floor tile {k} is unreachable");
                }
            foreach (var s in t.sockets)
                if (!reach.Has(Str.Key(s.x, s.y))) errs.Add($"socket {s.id} unreachable");
            return errs;
        }
    }
}
