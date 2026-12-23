// Builds a 3D room from engine data (grid + prop entities) plus a cosmetic dressing list. Boundary walls are grouped by
// side so the walls facing the camera can sink to their base trim as it turns; doors, breakable walls and props stay
// separate so the event stream can animate them.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using UnityEngine;
using UnityEngine.Rendering;
using Grid = Aetherfall.Engine.Grid;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    /// <summary>A light the room wants, in world space. The lighting controller turns these into lamps.</summary>
    public sealed class RoomLight
    {
        public Vector3 at;
        public Color color;
        public float intensity, range, flicker;
        public bool flame;
        public Side? wall;
        /// <summary>The cell it belongs to, for hiding flames the party has not found.</summary>
        public int cellX, cellY;
    }

    public sealed class RoomView
    {
        public const float OpenAngle = 90;

        sealed class SideView { public Transform full, cut; public bool down; public float up = 1; }
        sealed class DoorView { public InteriorEdge plan; public Transform pivot; public GameObject leaf; public float angle, goal; public string state; public Glow glow; }
        sealed class BreakView { public InteriorEdge plan; public GameObject group; public bool revealed, broken; public Glow glow; }
        sealed class PropView
        {
            public Transform root, model;
            public Glow glow;
            public bool trap, revealed, disarmed, broken;
            public List<Tile> tiles;
            public string state;
        }
        sealed class Mote { public Transform t; public Vector3 velocity; public float age; }

        public readonly Transform Root;
        public readonly List<RoomLight> Lights = new List<RoomLight>();
        public RoomPlan Plan { get; private set; }
        public bool Cutaway { get; private set; } = true;

        readonly PrefabCatalog catalog;
        readonly TabletopMaterials materials;
        readonly GridState grid;
        readonly Dictionary<Side, SideView> sides = new Dictionary<Side, SideView>();
        readonly SortedDictionary<string, DoorView> doors = new SortedDictionary<string, DoorView>(StringComparer.Ordinal);
        readonly SortedDictionary<string, BreakView> breakables = new SortedDictionary<string, BreakView>(StringComparer.Ordinal);
        readonly SortedDictionary<string, PropView> props = new SortedDictionary<string, PropView>(StringComparer.Ordinal);
        readonly List<Mote> dust = new List<Mote>();
        readonly GameObject gridLines;
        readonly bool timber;
        Mesh moteMesh, gridMesh;

        static float Hash(int x, int y, int k)
        {
            unchecked
            {
                var h = x * 374761393 + y * 668265263 + k * (int)2147483647;
                h = (h ^ (int)((uint)h >> 13)) * 1274126177;
                return (uint)(h ^ (int)((uint)h >> 16)) / 4294967296f;
            }
        }

        public RoomView(Transform parent, PrefabCatalog catalog, TabletopMaterials materials, GridState grid, IEnumerable<Entity> propEntities, RoomDressing dressing)
        {
            this.catalog = catalog; this.materials = materials; this.grid = grid;
            Root = new GameObject("Room").transform; Root.SetParent(parent, false);
            Plan = RoomPlan.Of(grid);
            timber = dressing.theme == "tavern";
            var floor = Group("Floor", Root);
            var kit = timber ? "int" : "dng";

            foreach (var s in Plan.slabs) Place(floor, kit + "_floor_4x4", s.x, s.y, 0, 0, new Vector3(s.size / 2f, 1, s.size / 2f));
            foreach (var (x, y) in Plan.rough)
                for (var i = 0; i < 3; i++)
                    Place(floor, i == 2 ? "dirtpile" : "rubble", x + 0.2f + 0.6f * Hash(x, y, i), y + 0.2f + 0.6f * Hash(y, x, i + 7), (int)(Hash(x, y, i + 3) * 4), 0, Vector3.one * 1.1f);

            // ---- boundary walls by side (full height + base trim, or trim only when cut) ----
            foreach (Side s in new[] { Side.N, Side.S, Side.E, Side.W })
                sides[s] = new SideView { full = Group("Wall " + s, Root), cut = Group("Trim " + s, Root) };
            foreach (var w in Plan.walls)
            {
                var (x, y, r) = Face(w.side, w.x, w.y, w.len);
                var scale = new Vector3(w.len / 2f, 1, 1);
                var full = sides[w.side].full;
                Place(full, kit + "_wall_4", x, y, r, 0, scale);
                Place(full, kit + "_walltrim_4", x, y, r, 0, scale);
                if (timber && w.len == 2) Place(full, (w.x + w.y) % 4 != 0 ? "int_wall_beams_a" : "int_wall_beams_b", x, y, r, 0, Vector3.one);
                Place(sides[w.side].cut, kit + "_walltrim_4", x, y, r, 0, scale);
            }
            // corner posts: full on a back corner, a stub when every wall meeting there is cut
            foreach (var c in Plan.corners)
            {
                var back = c.sides.Where(s => s == Side.N || s == Side.W).Cast<Side?>().FirstOrDefault() ?? c.sides[0];
                if (timber) { Place(sides[back].full, "int_wall_corner_post", c.x, c.y, 0, 0, Vector3.one); continue; }
                Place(sides[back].full, "dng_column", c.x, c.y, 0, 0, new Vector3(0.42f, 1.02f, 0.42f));
                Place(sides[c.sides[0]].cut, "dng_column_base", c.x, c.y, 0, 0, new Vector3(0.42f, 0.55f, 0.42f));
            }

            // ---- interior walls (low, trimmed both sides) and jamb posts ----
            var interior = Group("Interior walls", Root);
            foreach (var e in Plan.interior) EdgeWall(interior, e);
            var jambs = new SortedSet<(int, int)>();
            foreach (var e in Plan.interior.Concat(Plan.doors).Concat(Plan.breakables))
            {
                if (e.dir == "S") { jambs.Add((e.x, e.y + 1)); jambs.Add((e.x + 1, e.y + 1)); }
                else { jambs.Add((e.x + 1, e.y)); jambs.Add((e.x + 1, e.y + 1)); }
            }
            foreach (var (x, y) in jambs) Place(interior, "dng_column", x, y, 0, 0, new Vector3(0.3f, 0.66f, 0.3f));

            // ---- dressing ----
            var dress = Group("Dressing", Root);
            foreach (var d in dressing.items)
            {
                var into = d.wall != null ? sides[RoomPlan.Parse(d.wall)].full : dress;
                var go = Place(into, d.asset, (float)d.x, (float)d.y, d.r, (float)d.h, Vector3.one * (float)(d.s ?? 1));
                // a lamp must not throw its own shadow across the light that stands in for its flame
                if (go != null && IsLamp(d.asset)) NoShadows(go);
            }
            foreach (var l in dressing.lights)
            {
                var at = Coords.Corner((float)l.x, (float)l.y, (float)l.h);
                Side? wall = l.wall != null ? RoomPlan.Parse(l.wall) : (Side?)null;
                Lights.Add(new RoomLight
                {
                    at = at, wall = wall,
                    color = Color.Lerp(Coords.Hex(l.color), Color.white, 0.18f),
                    intensity = (float)l.intensity * 2.5f, range = (float)l.distance * 1.3f,
                    flicker = l.flame || l.flicker != null ? (float)(l.flicker ?? 0.18) : 0, flame = l.flame,
                    cellX = Mathf.Clamp(Mathf.FloorToInt((float)l.x), 0, grid.w - 1), cellY = Mathf.Clamp(Mathf.FloorToInt((float)l.y), 0, grid.h - 1),
                });
            }

            // ---- props (from engine entities) ----
            var furniture = Group("Props", Root);
            foreach (var e in propEntities) AddProp(furniture, e);

            // ---- doors and breakable walls ----
            foreach (var d in Plan.doors) AddDoor(d);
            foreach (var b in Plan.breakables) AddBreakable(b);
            gridLines = BuildGrid();
            SetCutaway(new Vector3(1, 0, -1).normalized, true, true);
        }

        static Transform Group(string name, Transform parent)
        {
            var t = new GameObject(name).transform; t.SetParent(parent, false);
            return t;
        }

        static bool IsLamp(string asset) => asset != null && (asset.Contains("torch") || asset.Contains("candle") || asset.Contains("lantern") || asset.Contains("brazier") || asset.Contains("chandelier") || asset.Contains("fireplace"));

        static void NoShadows(GameObject go) { foreach (var r in go.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off; }

        GameObject Spawn(Transform parent, string id)
        {
            if (!catalog.TryGet(id, out var entry)) { Debug.LogWarning($"Room: no prefab '{id}'"); return null; }
            var go = UnityEngine.Object.Instantiate(entry.prefab, parent);
            go.name = id;
            return go;
        }

        /// <summary>Places a model by its artist's origin, in layout tiles and quarter turns, as the source layouts do.</summary>
        GameObject Place(Transform parent, string id, float x, float y, int turns, float height, Vector3 scale)
        {
            var go = Spawn(parent, id);
            if (go == null) return null;
            var rot = Quaternion.Euler(0, 180 - 90 * turns, 0);
            go.transform.SetPositionAndRotation(Coords.Corner(x, y, height) - rot * Vector3.Scale(catalog.Get(id).sourcePivot, scale), rot);
            go.transform.localScale = scale;
            return go;
        }

        static (float x, float y, int turns) Face(Side side, int x, int y, int len)
        {
            switch (side)
            {
                case Side.N: return (x, y, 0);
                case Side.S: return (x + len, y + 1, 2);
                case Side.W: return (x, y + len, 1);
                default: return (x + 1, y, 3);
            }
        }

        void EdgeWall(Transform parent, InteriorEdge e)
        {
            var south = e.dir == "S";
            var a = south ? Face(Side.S, e.x, e.y, 1) : Face(Side.E, e.x, e.y, 1);
            var b = south ? Face(Side.N, e.x, e.y + 1, 1) : Face(Side.W, e.x + 1, e.y, 1);
            var half = new Vector3(0.5f, 1, 1);
            Place(parent, "dng_wall_4_low", a.x, a.y, a.turns, 0, half);
            Place(parent, "dng_walltrim_4", a.x, a.y, a.turns, 0, half);
            Place(parent, "dng_walltrim_4", b.x, b.y, b.turns, 0, half);
        }

        // ---------------------------------------------------------------- props

        void AddProp(Transform parent, Entity e)
        {
            if (string.IsNullOrEmpty(e.asset) || e.asset == "dng_door_iron") return;
            var w = e.size.w; var h = e.size.h;
            var centre = Coords.Corner((float)e.pos.x + w / 2f, (float)e.pos.y + h / 2f);
            var root = Group("Prop " + e.id, parent);
            root.position = centre;
            var view = new PropView { root = root, state = e.state };

            if (e.asset == "dng_column" || e.asset == "int_column")
            {
                if (e.asset == "int_column") Spawn(root, "int_column")?.transform.SetPositionAndRotation(centre, Quaternion.identity);
                else foreach (var (id, y) in new[] { ("dng_column_base", 0f), ("dng_column", 0f), ("dng_column_capital", 3.6f) })
                    Spawn(root, id)?.transform.SetPositionAndRotation(centre + Vector3.up * y, Quaternion.identity);
                view.model = root;
            }
            else if (e.tags.Contains("quest_board")) view.model = QuestBoard(root);
            else
            {
                var id = e.tags.Contains("cellar_hatch") && catalog.TryGet("prop_cellar_stairwell", out _) ? "prop_cellar_stairwell" : e.asset;
                var go = Spawn(root, id);
                if (go == null) { Kill.Object(root.gameObject); return; }
                var entry = catalog.Get(id);
                var size = entry.bounds.size;
                var turn = w != h && (w > h) != (size.x > size.z);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.Euler(0, turn ? 90 : w == 1 && h == 1 ? 180 + e.facing * 45 : 180, 0);
                if (e.tags.Contains("rug"))
                {
                    go.transform.localPosition = Vector3.up * 0.012f;
                    go.transform.localScale = new Vector3((turn ? h : w) * Coords.Tile * 0.92f / size.x, 1, (turn ? w : h) * Coords.Tile * 0.92f / size.z);
                    NoShadows(go);
                }
                if (e.tags.Contains("hanging")) go.transform.localPosition = Vector3.up * (3.5f - (entry.bounds.center.y - entry.bounds.extents.y));
                if (IsLamp(e.asset)) NoShadows(go);
                view.model = go.transform;
            }

            if (e.trap != null)
            {
                view.trap = true; view.revealed = e.trap.revealed;
                view.tiles = Entities.Footprint(e);
                root.gameObject.SetActive(view.revealed);
            }
            view.glow = new Glow(root.gameObject, materials.Rim);
            props[e.id] = view;
            if (e.state != null && (e.state == "flipped" || e.state == "pulled" || e.state == "broken" || e.state == "exploded" || e.state == "burning"))
                SetPropState(e.id, e.state, null, e.facing, true);
        }

        /// <summary>A notice board on its own two posts, so hiding the north wall never hides it.</summary>
        Transform QuestBoard(Transform root)
        {
            var board = Group("quest_board", root);
            var trim = catalog.Get("int_walltrim_4").bounds.size;
            void Beam(float bx, float by, float length, bool upright)
            {
                var go = Spawn(board, "int_walltrim_4");
                if (go == null) return;
                var b = go.transform;
                b.localScale = new Vector3(length / trim.x, 0.6f, 1);
                b.localPosition = upright ? new Vector3(bx - 0.09f, by, 0.08f) : new Vector3(bx, by - 0.09f, 0.08f);
                b.localRotation = Quaternion.Euler(0, 180, upright ? 90 : 0);
            }
            Beam(-0.74f, 1.2f, 2.4f, true); Beam(0.74f, 1.2f, 2.4f, true); Beam(0, 2.36f, 1.75f, false); Beam(0, 0.62f, 1.5f, false);
            var face = Spawn(board, "painting");
            if (face != null)
            {
                face.transform.localScale = Vector3.one * 1.7f;
                face.transform.SetLocalPositionAndRotation(new Vector3(0, 1.5f - catalog.Get("painting").bounds.size.y * 0.85f, -0.08f), Quaternion.Euler(0, 180, 0));
            }
            return board;
        }

        public bool HasProp(string id) => id != null && props.ContainsKey(id);
        public IEnumerable<string> PropIds => props.Keys;
        public Bounds? PropBounds(string id) => props.TryGetValue(id, out var p) && p.root.gameObject.activeSelf ? BoundsOf(p.root) : null;
        public Glow PropGlow(string id) => props.TryGetValue(id, out var p) ? p.glow : null;

        public static Bounds? BoundsOf(Transform t)
        {
            Bounds? b = null;
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (r.name == "rim" || !r.enabled) continue;
                if (b == null) b = r.bounds; else { var x = b.Value; x.Encapsulate(r.bounds); b = x; }
            }
            return b;
        }

        public void RevealTrap(string id)
        {
            if (!props.TryGetValue(id, out var p)) return;
            p.revealed = true; p.root.gameObject.SetActive(true);
        }

        public void DisarmTrap(string id)
        {
            if (!props.TryGetValue(id, out var p)) return;
            RevealTrap(id); p.disarmed = true;
        }

        public IEnumerable<Tile> RevealedTrapTiles() => props.Values.Where(p => p.trap && p.revealed && !p.disarmed).SelectMany(p => p.tiles);

        /// <summary>Flipped tables tip onto an edge, broken things turn to debris, levers pull. Returns how long it takes.</summary>
        public float SetPropState(string id, string state, Tile? pos, double facing, bool instant = false)
        {
            if (!props.TryGetValue(id, out var p)) return 0;
            if (pos != null) p.root.position += new Vector3((float)(pos.Value.x - Math.Floor(p.root.position.x / Coords.Tile)) * Coords.Tile, 0, -(float)(pos.Value.y - Math.Floor(-p.root.position.z / Coords.Tile)) * Coords.Tile);
            p.state = state;
            if (state == "flipped" && p.model != null)
            {
                var a = (float)facing * Mathf.PI / 4;
                p.model.rotation = Quaternion.AngleAxis(90, new Vector3(-Mathf.Cos(a), 0, Mathf.Sin(a))) * p.model.rotation;
                p.model.position += Vector3.up * 0.45f;
                return 0.5f;
            }
            if ((state == "pulled" || state == "up") && p.model != null)
            {
                var yaw = p.model.localEulerAngles.y;
                p.model.localRotation = Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(state == "pulled" ? 46 : 0, 0, 0);
                return 0.3f;
            }
            if (state == "broken" || state == "exploded")
            {
                if (p.broken) return 0;
                p.broken = true;
                var c = p.root.position;
                var states = p.root.GetComponentInChildren<PropStates>();
                if (states != null && states.States.Any(s => s.name == "shattered")) { states.Show("shattered"); p.glow.Reset(); }
                else
                {
                    foreach (var r in p.root.GetComponentsInChildren<Renderer>()) r.enabled = false;
                    var rubble = Group("Debris " + id, Root);
                    for (var i = 0; i < 3; i++)
                    {
                        var go = Spawn(rubble, i % 2 != 0 ? "rubble" : "dirtpile");
                        if (go == null) continue;
                        go.transform.SetPositionAndRotation(new Vector3(c.x + (Hash(i, 7, 2) - 0.5f) * 1.2f, 0, c.z + (Hash(i, 3, 9) - 0.5f) * 1.2f), Quaternion.Euler(0, i * 115, 0));
                        go.transform.localScale = Vector3.one * 0.6f;
                    }
                }
                if (!instant) Burst(c + Vector3.up * 0.8f);
                return state == "exploded" ? 0.9f : 0.5f;
            }
            if (state == "burning")
            {
                var block = new MaterialPropertyBlock();
                foreach (var r in p.root.GetComponentsInChildren<Renderer>()) { block.SetColor("_BaseColor", new Color(0.35f, 0.28f, 0.24f)); r.SetPropertyBlock(block); }
            }
            return 0.2f;
        }

        // ---------------------------------------------------------------- doors and breakable walls

        void AddDoor(InteriorEdge d)
        {
            float x, y; int turns;
            if (d.dir == "S") { x = d.hinge == "W" ? d.x : d.x + 1; y = d.y + 1; turns = d.hinge == "W" ? 0 : 2; }
            else { x = d.x + 1; y = d.hinge == "N" ? d.y : d.y + 1; turns = d.hinge == "N" ? 3 : 1; }
            var pivot = Group("Door " + d.key, Root);
            pivot.position = Coords.Corner(x, y);
            var leaf = Place(pivot, "dng_door_iron", x, y, turns, 0, new Vector3(0.5f, 0.62f, 0.6f));
            var v = new DoorView { plan = d, pivot = pivot, leaf = leaf, state = d.edge.door.state, glow = new Glow(leaf, materials.Rim) };
            v.angle = v.goal = Goal(v);
            doors[d.key] = v;
            ApplyDoor(v);
        }

        static float Goal(DoorView v) => v.state != "open" ? 0 : v.plan.hinge == "W" || v.plan.hinge == "S" ? -OpenAngle : OpenAngle;

        static void ApplyDoor(DoorView v)
        {
            v.leaf.SetActive(v.state != "broken");
            v.glow.Rest(v.state == "locked" ? Tone.Locked : Tone.None, 0.6f);
            v.pivot.localRotation = Quaternion.Euler(0, v.angle, 0);
        }

        /// <summary>Swing to the new state. Returns how long the swing takes.</summary>
        public float SetDoor(string key, string state, bool instant = false)
        {
            if (!doors.TryGetValue(key, out var v)) return 0;
            v.state = state; v.goal = Goal(v);
            if (instant) v.angle = v.goal;
            ApplyDoor(v);
            return instant || Mathf.Abs(v.goal - v.angle) < 0.1f ? 0.15f : 0.55f;
        }

        public string DoorState(string key) => doors.TryGetValue(key, out var v) ? v.state : null;
        public float DoorAngle(string key) => doors.TryGetValue(key, out var v) ? v.angle : 0;
        public Glow DoorGlow(string key) => doors.TryGetValue(key, out var v) ? v.glow : null;

        void AddBreakable(InteriorEdge b)
        {
            var group = Group("Breakable " + b.key, Root);
            EdgeWall(group, b);
            var v = new BreakView { plan = b, group = group.gameObject, revealed = b.edge.secret == null || b.edge.secret.found, glow = new Glow(group.gameObject, materials.Rim) };
            if (v.revealed) v.glow.Rest(Tone.Secret, 0.55f);
            breakables[b.key] = v;
        }

        public float RevealEdge(string key)
        {
            if (breakables.TryGetValue(key, out var v)) { v.revealed = true; v.glow.Rest(Tone.Secret, 0.8f); }
            return 0.6f;
        }

        public float BreakEdge(string key, bool instant = false)
        {
            if (!breakables.TryGetValue(key, out var v) || v.broken) return 0;
            v.broken = true; v.group.SetActive(false);
            var b = v.plan;
            var c = b.dir == "E" ? Coords.Corner(b.x + 1, b.y + 0.5f) : Coords.Corner(b.x + 0.5f, b.y + 1);
            var rubble = Group("Debris " + key, Root);
            for (var i = 0; i < 4; i++)
            {
                var go = Spawn(rubble, i % 2 != 0 ? "rubble" : "dirtpile");
                if (go == null) continue;
                go.transform.SetPositionAndRotation(c + new Vector3((Hash(i, 1, 2) - 0.5f) * 1.2f, 0, (Hash(i, 3, 4) - 0.5f) * 1.6f), Quaternion.Euler(0, i * 57, 0));
                go.transform.localScale = Vector3.one * (0.9f + Hash(i, 5, 6) * 0.5f);
            }
            if (!instant) Burst(c + Vector3.up);
            return 0.9f;
        }

        /// <summary>The door or breakable wall a ray meets first, or null.</summary>
        public string PickEdge(Ray ray, out float distance)
        {
            string best = null;
            distance = float.PositiveInfinity;
            foreach (var kv in doors)
                if (kv.Value.state != "broken") Try(kv.Key, kv.Value.leaf.transform);
            foreach (var kv in breakables)
                if (!kv.Value.broken && kv.Value.revealed) Try(kv.Key, kv.Value.group.transform);
            return best;

            void Try(string key, Transform t)
            {
                if (BoundsOf(t) is Bounds b && b.IntersectRay(ray, out var d) && d < nearest) { nearest = d; best = key; }
            }
        }
        float nearest;

        /// <summary>Puts every door, wall and trap as the state has them, without animation.</summary>
        public void Sync(EngineState s)
        {
            foreach (var kv in doors)
                if (s.grid.edges.TryGetValue(kv.Key, out var e) && e.door != null && e.door.state != kv.Value.state) SetDoor(kv.Key, e.door.state, true);
        }

        // ---------------------------------------------------------------- walls facing the camera

        public bool IsSideCut(Side s) => sides[s].down;

        /// <summary>Cut the boundary walls whose outward side faces the camera.</summary>
        public void SetCutaway(Vector3 toCamera, bool enabled, bool instant = false)
        {
            Cutaway = enabled;
            foreach (var kv in sides)
            {
                var (dx, dy) = RoomPlan.Normal(kv.Key);
                var v = kv.Value;
                // a little slack, so a wall never flickers at the turning point
                v.down = enabled && dx * toCamera.x - dy * toCamera.z > (v.down ? 0.02f : 0.1f);
                if (instant) v.up = v.down ? 0 : 1;
                Raise(v);
            }
        }

        static void Raise(SideView v)
        {
            v.full.gameObject.SetActive(v.up > 0.02f);
            v.full.localScale = new Vector3(1, Mathf.Max(0.02f, v.up), 1);
            v.cut.gameObject.SetActive(v.down || v.up < 0.12f);
        }

        // ---------------------------------------------------------------- grid lines and dust

        public bool GridVisible => gridLines.activeSelf;
        public void ShowGrid(bool on) => gridLines.SetActive(on);

        GameObject BuildGrid()
        {
            var points = new List<Vector3>();
            void Line(float ax, float ay, float bx, float by) { points.Add(Coords.Corner(ax, ay, 0.02f)); points.Add(Coords.Corner(bx, by, 0.02f)); }
            bool Open(int x, int y) => Grid.CellAt(grid, x, y) != CellKind.Void;
            for (var y = 0; y < grid.h; y++) for (var x = 0; x < grid.w; x++)
            {
                if (!Open(x, y)) continue;
                Line(x, y, x + 1, y); Line(x, y, x, y + 1);
                if (!Open(x, y + 1)) Line(x, y + 1, x + 1, y + 1);
                if (!Open(x + 1, y)) Line(x + 1, y, x + 1, y + 1);
            }
            gridMesh = new Mesh { name = "grid", indexFormat = IndexFormat.UInt32 };
            gridMesh.SetVertices(points);
            gridMesh.SetColors(Enumerable.Repeat(Coords.Hex(0xe8c37d, 0.13f), points.Count).ToList());
            gridMesh.SetIndices(Enumerable.Range(0, points.Count).ToArray(), MeshTopology.Lines, 0);
            var go = new GameObject("Grid lines", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(Root, false);
            go.GetComponent<MeshFilter>().sharedMesh = gridMesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = materials.Overlay; r.shadowCastingMode = ShadowCastingMode.Off;
            go.SetActive(false);
            return go;
        }

        void Burst(Vector3 at)
        {
            if (moteMesh == null)
            {
                moteMesh = new Mesh { name = "mote" };
                moteMesh.SetVertices(new List<Vector3> { new Vector3(0, 0.1f, 0), new Vector3(0.09f, -0.05f, 0.05f), new Vector3(-0.09f, -0.05f, 0.05f), new Vector3(0, -0.05f, -0.1f) });
                moteMesh.SetColors(Enumerable.Repeat(Coords.Hex(0xb8a68a, 0.8f), 4).ToList());
                moteMesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3, 0, 3, 1, 1, 3, 2 }, 0);
            }
            for (var i = 0; i < 24; i++)
            {
                var go = new GameObject("dust", typeof(MeshFilter), typeof(MeshRenderer));
                go.transform.SetParent(Root, false);
                go.transform.position = at + Vector3.up * Hash(i, 11, 3);
                go.GetComponent<MeshFilter>().sharedMesh = moteMesh;
                var r = go.GetComponent<MeshRenderer>();
                r.sharedMaterial = materials.Overlay; r.shadowCastingMode = ShadowCastingMode.Off;
                dust.Add(new Mote { t = go.transform, velocity = new Vector3((Hash(i, 1, 1) - 0.5f) * 3, Hash(i, 2, 2) * 2.5f, (Hash(i, 3, 3) - 0.5f) * 3) });
            }
        }

        public void Tick(float dt, float time)
        {
            foreach (var p in props.Values) p.glow.Tick(time);
            foreach (var v in sides.Values)
            {
                var goal = v.down ? 0 : 1;
                if (v.up == goal) continue;
                v.up += (goal - v.up) * Mathf.Min(1, dt * 9);
                if (Mathf.Abs(goal - v.up) < 0.01f) v.up = goal;
                Raise(v);
            }
            foreach (var v in doors.Values)
            {
                v.glow.Tick(time);
                if (Mathf.Abs(v.goal - v.angle) <= 0.05f) continue;
                v.angle += (v.goal - v.angle) * Mathf.Min(1, dt * 7);
                if (Mathf.Abs(v.goal - v.angle) < 0.5f) v.angle = v.goal;
                ApplyDoor(v);
            }
            foreach (var v in breakables.Values) v.glow.Tick(time);
            for (var i = dust.Count - 1; i >= 0; i--)
            {
                var m = dust[i];
                m.age += dt; m.velocity.y -= 4 * dt;
                var p = m.t.position + m.velocity * dt;
                p.y = Mathf.Max(0.05f, p.y);
                m.t.position = p;
                m.t.localScale = Vector3.one * Mathf.Max(0, 1 - m.age / 1.6f);
                if (m.age < 1.6f) continue;
                Kill.Object(m.t.gameObject);
                dust.RemoveAt(i);
            }
        }

        public void Dispose()
        {
            Kill.Object(Root.gameObject);
            Kill.Object(moteMesh);
            Kill.Object(gridMesh);
        }
    }
}
