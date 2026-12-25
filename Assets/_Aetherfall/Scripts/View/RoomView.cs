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
        sealed class DoorView { public InteriorEdge plan; public Transform pivot; public GameObject leaf; public float angle, goal; public string state; public Glow glow; public Bounds? cachedBounds; public bool boundsValid; }
        sealed class BreakView { public InteriorEdge plan; public GameObject group; public bool revealed, broken; public Glow glow; public Bounds? cachedBounds; public bool boundsValid; }
        sealed class PropView
        {
            public Transform root, model;
            public Glow glow;
            public bool trap, revealed, disarmed, broken, unsealed;
            public List<Tile> tiles;
            public string state;
            public Bounds? cachedBounds;
            public bool boundsValid;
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
        Mesh moteMesh, gridMesh, terrainMesh, waterMesh;
        Material terrainSplatMat;

        public bool HasTerrain => grid?.heights != null && grid.heights.Length >= grid.w * grid.h;

        // FastNoiseLite-style 2D gradient/ridged noise for organic cliff crags and rolling outer country
        static float GradNoise(float x, float y)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            float u = fx * fx * (3f - 2f * fx), v = fy * fy * (3f - 2f * fy);
            float n00 = Hash(ix, iy, 91) * 2f - 1f, n10 = Hash(ix + 1, iy, 91) * 2f - 1f;
            float n01 = Hash(ix, iy + 1, 91) * 2f - 1f, n11 = Hash(ix + 1, iy + 1, 91) * 2f - 1f;
            return Mathf.Lerp(Mathf.Lerp(n00, n10, u), Mathf.Lerp(n01, n11, u), v);
        }

        static float FbmNoise(float x, float y) =>
            GradNoise(x, y) * 0.58f + GradNoise(x * 2.07f + 13.1f, y * 2.07f - 7.3f) * 0.29f + GradNoise(x * 4.19f - 5.7f, y * 4.19f + 19.4f) * 0.13f;

        static float RidgedNoise(float x, float y)
        {
            float r0 = 1f - Mathf.Abs(GradNoise(x, y));
            float r1 = 1f - Mathf.Abs(GradNoise(x * 2.13f + 9.2f, y * 2.13f + 4.8f));
            return (r0 * r0 * 0.68f + r1 * r1 * 0.32f) * 2f - 1f;
        }

        public float GroundBoard(double bx, double by)
        {
            if (!HasTerrain) return 0f;
            float baseH = (float)Grid.HeightAt(grid, bx, by);
            float fx = (float)bx, fy = (float)by;
            double dx = bx < 0 ? -bx : bx > grid.w - 1 ? bx - (grid.w - 1) : 0;
            double dy = by < 0 ? -by : by > grid.h - 1 ? by - (grid.h - 1) : 0;
            if (dx == 0 && dy == 0)
            {
                // Subtle craggy rock micro-relief on steep slopes so cliffs don't look like flat geometric planes
                float gx = (float)(Grid.HeightAt(grid, Math.Min(grid.w - 1, bx + 0.5), by) - Grid.HeightAt(grid, Math.Max(0, bx - 0.5), by));
                float gy = (float)(Grid.HeightAt(grid, bx, Math.Min(grid.h - 1, by + 0.5)) - Grid.HeightAt(grid, bx, Math.Max(0, by - 0.5)));
                float slope = Mathf.Sqrt(gx * gx + gy * gy);
                float crag = Mathf.Clamp01((slope - 0.35f) * 0.85f) * RidgedNoise(fx * 0.85f, fy * 0.85f) * 0.11f;
                return baseH + crag;
            }
            float outDist = (float)Math.Sqrt(dx * dx + dy * dy);
            float fade = Mathf.Clamp01(outDist / 3.5f);
            fade = fade * fade * (3f - 2f * fade);
            float hills = FbmNoise(fx * 0.11f + 3.7f, fy * 0.11f - 2.1f) * 1.15f
                + Mathf.Max(0f, RidgedNoise(fx * 0.075f - 8.4f, fy * 0.075f + 5.2f)) * 0.95f
                + Mathf.Min(outDist * 0.11f, 1.85f);
            return baseH + fade * hills;
        }

        public float GroundTile(Tile p) => GroundBoard(p.x, p.y);
        public float GroundCorner(float cx, float cy) => GroundBoard(cx - 0.5, cy - 0.5);
        public float GroundWorld(float wx, float wz) => GroundBoard(wx / Coords.Tile - 0.5, -wz / Coords.Tile - 0.5);
        public Vector3 WorldAt(Tile p, float lift = 0) => Coords.World(p, GroundTile(p) + lift);

        /// <summary>Intersects a world-space ray with the 3D terrain surface (or y = 0 on flat indoor boards).</summary>
        public bool RaycastGround(Ray ray, out Vector3 hit)
        {
            hit = default;
            if (!HasTerrain)
            {
                if (ray.direction.y >= -1e-4f) return false;
                hit = ray.GetPoint(-ray.origin.y / ray.direction.y);
                return true;
            }
            const float minY = -3.0f, maxY = 7.5f;
            float tMin = 0f, tMax = 500f;
            if (Mathf.Abs(ray.direction.y) > 1e-5f)
            {
                float t1 = (minY - ray.origin.y) / ray.direction.y;
                float t2 = (maxY - ray.origin.y) / ray.direction.y;
                tMin = Mathf.Max(0f, Mathf.Min(t1, t2));
                tMax = Mathf.Min(500f, Mathf.Max(t1, t2));
            }
            else if (ray.origin.y < minY || ray.origin.y > maxY) return false;
            if (tMax < tMin) return false;

            const float step = 0.45f;
            float prevT = tMin;
            for (float t = tMin; ; t = Mathf.Min(tMax, t + step))
            {
                var p = ray.GetPoint(t);
                if (p.y <= GroundWorld(p.x, p.z))
                {
                    float lo = prevT, hi = t;
                    for (int k = 0; k < 10; k++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        var mp = ray.GetPoint(mid);
                        if (mp.y <= GroundWorld(mp.x, mp.z)) hi = mid; else lo = mid;
                    }
                    hit = ray.GetPoint((lo + hi) * 0.5f);
                    return true;
                }
                if (t >= tMax) break;
                prevT = t;
            }
            if (ray.direction.y >= -1e-4f) return false;
            hit = ray.GetPoint(-ray.origin.y / ray.direction.y);
            return true;
        }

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
            var propList = propEntities as IList<Entity> ?? propEntities.ToList();
            var hatch = propList.FirstOrDefault(p => p.tags != null && p.tags.Contains("cellar_hatch"));
            Plan = RoomPlan.Of(grid, !dressing.Outdoors && hatch != null ? ((int)hatch.pos.CellX, (int)hatch.pos.CellY) : ((int, int)?)null);
            timber = dressing.theme == "tavern";
            var floor = Group("Floor", Root);
            var kit = timber ? "int" : "dng";

            var outdoor = dressing.Outdoors;
            if (outdoor) Country(floor, dressing);
            else
            {
                foreach (var s in Plan.slabs) Place(floor, kit + "_floor_4x4", s.x, s.y, 0, 0, new Vector3(s.size / 2f, 1, s.size / 2f));
                if (Plan.hole != null && catalog.TryGet(kit + "_floor_hole", out _))
                    Spawn(floor, kit + "_floor_hole").transform.position = Coords.Corner(Plan.hole.Value.x + 0.5f, Plan.hole.Value.y + 0.5f);
            }
            foreach (var (x, y) in outdoor ? Enumerable.Empty<(int, int)>() : Plan.rough)
                for (var i = 0; i < 3; i++)
                    Place(floor, i == 2 ? "dirtpile" : "rubble", x + 0.2f + 0.6f * Hash(x, y, i), y + 0.2f + 0.6f * Hash(y, x, i + 7), (int)(Hash(x, y, i + 3) * 4), 0, Vector3.one * 1.1f);

            // ---- boundary walls by side (full height + base trim, or trim only when cut) ----
            foreach (Side s in new[] { Side.N, Side.S, Side.E, Side.W })
                sides[s] = new SideView { full = Group("Wall " + s, Root), cut = Group("Trim " + s, Root) };
            foreach (var w in outdoor ? Enumerable.Empty<WallRun>() : Plan.walls)
            {
                var (x, y, r) = Face(w.side, w.x, w.y, w.len);
                var scale = new Vector3(w.len / 2f, 1, 1);
                var full = sides[w.side].full;
                Place(full, kit + (w.low ? "_wall_4_low" : "_wall_4"), x, y, r, 0, scale);
                Place(full, kit + "_walltrim_4", x, y, r, 0, scale);
                if (timber && w.len == 2) Place(full, (w.x + w.y) % 4 != 0 ? "int_wall_beams_a" : "int_wall_beams_b", x, y, r, 0, Vector3.one);
                Place(sides[w.side].cut, kit + "_walltrim_4", x, y, r, 0, scale);
            }
            // corner posts: full on a back corner, a stub when every wall meeting there is cut
            foreach (var c in outdoor ? Enumerable.Empty<CornerPost>() : Plan.corners)
            {
                var back = c.sides.Where(s => s == Side.N || s == Side.W).Cast<Side?>().FirstOrDefault() ?? c.sides[0];
                if (timber) { Place(sides[back].full, "int_wall_corner_post", c.x, c.y, 0, 0, Vector3.one); continue; }
                Place(sides[back].full, "dng_column", c.x, c.y, 0, 0, new Vector3(0.42f, c.low ? 0.52f : 1.02f, 0.42f));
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
                if (HasTerrain && (d.asset == "ground_dirt_2x2" || d.asset == "water_2x2")) continue;
                var into = d.wall != null ? sides[RoomPlan.Parse(d.wall)].full : dress;
                var dh = (float)d.h + (HasTerrain && d.wall == null ? GroundCorner((float)d.x, (float)d.y) : 0f);
                var go = Place(into, d.asset, (float)d.x, (float)d.y, d.r, dh, Vector3.one * (float)(d.s ?? 1));
                Canopy(go);
                // a lamp must not throw its own shadow across the light that stands in for its flame
                if (go != null && IsLamp(d.asset)) NoShadows(go);
            }
            foreach (var l in dressing.lights)
            {
                var lh = (float)l.h + (HasTerrain && l.wall == null ? GroundCorner((float)l.x, (float)l.y) : 0f);
                var at = Coords.Corner((float)l.x, (float)l.y, lh);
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
            furnishings = Group("Props", Root);
            foreach (var e in propList) AddProp(furnishings, e);

            // ---- doors and breakable walls ----
            foreach (var d in Plan.doors) AddDoor(d);
            foreach (var b in Plan.breakables) AddBreakable(b);
            gridLines = BuildGrid();
            SetCutaway(new Vector3(1, 0, -1).normalized, true, true);
        }

        /// <summary>How far the country runs on past the edge of an outdoor board, in tiles.</summary>
        const int Beyond = 16;

        /// <summary>A tree on the board is drawn this much smaller than the artist made it, or it dwarfs the heroes.</summary>
        const float TreeScale = 0.36f;

        readonly List<(Renderer[] parts, Bounds crown)> trees = new List<(Renderer[], Bounds)>();
        readonly List<Vector3> lastWatched = new List<Vector3>();
        Vector3 lastToCamera;
        bool[] hidden;

        void Canopy(GameObject go)
        {
            if (go == null || !go.name.StartsWith("wld_tree", StringComparison.Ordinal)) return;
            var parts = go.GetComponentsInChildren<Renderer>();
            if (parts.Length == 0) return;
            var box = parts[0].bounds;
            foreach (var r in parts) box.Encapsulate(r.bounds);
            box.size = Vector3.Scale(box.size, new Vector3(0.8f, 1, 0.8f));
            trees.Add((parts, box));
        }

        /// <summary>Any tree standing between the camera and something worth seeing leaves only its shadow.</summary>
        public void ClearTheView(List<Vector3> watched, Vector3 toCamera)
        {
            if (trees.Count == 0) return;
            bool same = watched.Count == lastWatched.Count && (toCamera - lastToCamera).sqrMagnitude < 0.0004f;
            for (int i = 0; same && i < watched.Count; i++)
                if ((watched[i] - lastWatched[i]).sqrMagnitude > 0.0064f) same = false;
            if (same && hidden != null && hidden.Length == trees.Count) return;
            lastToCamera = toCamera;
            lastWatched.Clear();
            for (int i = 0; i < watched.Count; i++) lastWatched.Add(watched[i]);
            if (hidden == null || hidden.Length != trees.Count) hidden = new bool[trees.Count];
            for (var i = 0; i < trees.Count; i++)
            {
                var hide = false;
                for (int w = 0; w < watched.Count; w++)
                    if (trees[i].crown.IntersectRay(new Ray(watched[w], toCamera))) { hide = true; break; }
                if (hide == hidden[i]) continue;
                hidden[i] = hide;
                foreach (var r in trees[i].parts) r.shadowCastingMode = hide ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            }
        }

        /// <summary>How many trees are out of the way just now.</summary>
        public int Cleared => hidden == null ? 0 : hidden.Count(h => h);

        Material ExtractMaterial(string prefabId, Material fallback) =>
            catalog.TryGet(prefabId, out var entry) && entry.prefab != null
                ? entry.prefab.GetComponentInChildren<Renderer>(true)?.sharedMaterial ?? fallback
                : fallback;

        /// <summary>Grass under the whole board and well past it, with woods standing where the board stops.</summary>
        void Country(Transform parent, RoomDressing dressing)
        {
            if (HasTerrain) BuildTerrain(parent, dressing);
            for (var y = -Beyond; y < grid.h + Beyond; y += 2)
                for (var x = -Beyond; x < grid.w + Beyond; x += 2)
                {
                    if (!HasTerrain) Place(parent, "ground_grass_4x4", x + 1, y + 1, 0, 0, Vector3.one);
                    if (x >= -1 && y >= -1 && x < grid.w && y < grid.h || Hash(x, y, 31) > 0.45f) continue;
                    var kind = Hash(x, y, 32) < 0.6f ? "wld_tree_pine_a" : "wld_tree_birch_a";
                    float tx = x + 2 * Hash(x, y, 33), ty = y + 2 * Hash(x, y, 34);
                    float th = HasTerrain ? GroundCorner(tx, ty) - 0.04f : 0f;
                    var tree = Place(parent, kind, tx, ty, (int)(Hash(x, y, 35) * 4), th, Vector3.one * (0.3f + 0.14f * Hash(x, y, 36)));
                    if (tx >= -3f && ty >= -3f && tx <= grid.w + 3f && ty <= grid.h + 3f) Canopy(tree);
                }
        }

        void BuildTerrain(Transform parent, RoomDressing dressing)
        {
            var dirtCells = new HashSet<(int, int)>();
            var waterCells = new List<(int x, int y)>();
            foreach (var d in dressing.items)
            {
                if (d.asset == "ground_dirt_2x2") dirtCells.Add((Mathf.FloorToInt((float)d.x), Mathf.FloorToInt((float)d.y)));
                else if (d.asset == "water_2x2") waterCells.Add((Mathf.FloorToInt((float)d.x), Mathf.FloorToInt((float)d.y)));
            }

            bool isRoad = grid.roomId == Wildlands.Road;
            bool IsDirtCell(int cx, int cy) =>
                dirtCells.Contains((cx, cy)) || (isRoad && cx >= 52 && cx <= 60 && cy >= 14 && cy <= 21);

            // Smooth distance-weighted dirt mask so roads, camp clearings, and quarry floors feather into grass without grid seams
            float SampleDirtWeight(float cx, float cy)
            {
                int x0 = Mathf.FloorToInt(cx - 1.25f), x1 = Mathf.FloorToInt(cx + 1.25f);
                int y0 = Mathf.FloorToInt(cy - 1.25f), y1 = Mathf.FloorToInt(cy + 1.25f);
                float sum = 0f, total = 0f;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = cx - (x + 0.5f), dy = cy - (y + 0.5f);
                        float w = Mathf.Max(0f, 1.35f - Mathf.Sqrt(dx * dx + dy * dy));
                        if (w <= 0f) continue;
                        total += w;
                        if (IsDirtCell(x, y)) sum += w;
                    }
                return total > 0f ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(sum / total * 1.32f - 0.14f)) : 0f;
            }

            int nx = (grid.w + Beyond * 2) * 2, ny = (grid.h + Beyond * 2) * 2;
            int vxCount = nx + 1, vyCount = ny + 1;
            var verts = new Vector3[vxCount * vyCount];
            var uvs = new Vector2[vxCount * vyCount];
            var splats = new Color[vxCount * vyCount];
            for (int iy = 0; iy < vyCount; iy++)
            {
                float cy = -Beyond + iy * 0.5f;
                for (int ix = 0; ix < vxCount; ix++)
                {
                    float cx = -Beyond + ix * 0.5f;
                    var p = Coords.Corner(cx, cy, GroundCorner(cx, cy));
                    int idx = iy * vxCount + ix;
                    verts[idx] = p;
                    uvs[idx] = new Vector2((p.x + p.y * 0.38f) * 0.25f, (p.z + p.y * 0.38f) * 0.25f);
                    float dirtW = SampleDirtWeight(cx, cy);
                    float bankW = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((-p.y - 0.02f) / 0.44f));
                    float macroW = Mathf.Clamp01(0.5f + 0.5f * FbmNoise(cx * 0.09f + 4.2f, cy * 0.09f - 6.1f));
                    splats[idx] = new Color(dirtW, bankW, macroW, 1f);
                }
            }

            var grassMat = ExtractMaterial("ground_grass_4x4", materials.Overlay);
            var dirtMat = ExtractMaterial("ground_dirt_2x2", grassMat);

            terrainMesh = new Mesh { name = "OutdoorTerrain", indexFormat = IndexFormat.UInt32 };
            terrainMesh.SetVertices(verts);
            terrainMesh.SetUVs(0, uvs);
            terrainMesh.SetColors(splats);

            var go = new GameObject("Terrain", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            var mr = go.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            if (materials.TerrainShader != null)
            {
                var tris = new int[nx * ny * 6];
                int ti = 0;
                for (int iy = 0; iy < ny; iy++)
                    for (int ix = 0; ix < nx; ix++)
                    {
                        int i00 = iy * vxCount + ix, i10 = i00 + 1, i01 = i00 + vxCount, i11 = i01 + 1;
                        tris[ti++] = i00; tris[ti++] = i10; tris[ti++] = i11;
                        tris[ti++] = i00; tris[ti++] = i11; tris[ti++] = i01;
                    }
                terrainMesh.SetTriangles(tris, 0);
                terrainSplatMat = new Material(materials.TerrainShader) { name = "OutdoorTerrainSplat" };
                CopyLayerTextures(grassMat, terrainSplatMat, "_GrassMap", "_GrassNormal", "_GrassMask");
                CopyLayerTextures(dirtMat, terrainSplatMat, "_DirtMap", "_DirtNormal", "_DirtMask");
                mr.sharedMaterial = terrainSplatMat;
            }
            else
            {
                var grassTris = new List<int>(nx * ny * 6);
                var dirtTris = new List<int>(2048);
                for (int iy = 0; iy < ny; iy++)
                    for (int ix = 0; ix < nx; ix++)
                    {
                        int i00 = iy * vxCount + ix, i10 = i00 + 1, i01 = i00 + vxCount, i11 = i01 + 1;
                        float dw = (splats[i00].r + splats[i10].r + splats[i01].r + splats[i11].r) * 0.25f;
                        float bw = (splats[i00].g + splats[i10].g + splats[i01].g + splats[i11].g) * 0.25f;
                        var dst = dw >= 0.45f || bw >= 0.45f ? dirtTris : grassTris;
                        dst.Add(i00); dst.Add(i10); dst.Add(i11);
                        dst.Add(i00); dst.Add(i11); dst.Add(i01);
                    }
                terrainMesh.subMeshCount = 2;
                terrainMesh.SetTriangles(grassTris, 0);
                terrainMesh.SetTriangles(dirtTris, 1);
                mr.sharedMaterials = new[] { grassMat, dirtMat };
            }

            terrainMesh.RecalculateNormals();
            terrainMesh.RecalculateTangents();
            terrainMesh.RecalculateBounds();
            go.GetComponent<MeshFilter>().sharedMesh = terrainMesh;

            if (waterCells.Count > 0)
            {
                var wVerts = new List<Vector3>(waterCells.Count * 4);
                var wUvs = new List<Vector2>(waterCells.Count * 4);
                var wTris = new List<int>(waterCells.Count * 6);
                const float waterY = -0.28f;
                foreach (var (wx, wy) in waterCells)
                {
                    int baseIdx = wVerts.Count;
                    var a = Coords.Corner(wx - 0.18f, wy - 0.06f, waterY);
                    var b = Coords.Corner(wx + 1.18f, wy - 0.06f, waterY);
                    var c = Coords.Corner(wx + 1.18f, wy + 1.06f, waterY);
                    var d = Coords.Corner(wx - 0.18f, wy + 1.06f, waterY);
                    wVerts.Add(a); wVerts.Add(b); wVerts.Add(c); wVerts.Add(d);
                    wUvs.Add(new Vector2(a.x * 0.25f, a.z * 0.25f));
                    wUvs.Add(new Vector2(b.x * 0.25f, b.z * 0.25f));
                    wUvs.Add(new Vector2(c.x * 0.25f, c.z * 0.25f));
                    wUvs.Add(new Vector2(d.x * 0.25f, d.z * 0.25f));
                    wTris.Add(baseIdx); wTris.Add(baseIdx + 1); wTris.Add(baseIdx + 2);
                    wTris.Add(baseIdx); wTris.Add(baseIdx + 2); wTris.Add(baseIdx + 3);
                }
                waterMesh = new Mesh { name = "OutdoorWater", indexFormat = IndexFormat.UInt32 };
                waterMesh.SetVertices(wVerts);
                waterMesh.SetUVs(0, wUvs);
                waterMesh.SetTriangles(wTris, 0);
                waterMesh.RecalculateNormals();
                waterMesh.RecalculateTangents();
                waterMesh.RecalculateBounds();

                var wGo = new GameObject("Water", typeof(MeshFilter), typeof(MeshRenderer));
                wGo.transform.SetParent(parent, false);
                wGo.GetComponent<MeshFilter>().sharedMesh = waterMesh;
                var wMr = wGo.GetComponent<MeshRenderer>();
                wMr.sharedMaterial = ExtractMaterial("water_2x2", grassMat);
                wMr.shadowCastingMode = ShadowCastingMode.Off;
                wMr.receiveShadows = true;
            }
        }

        static void CopyLayerTextures(Material src, Material dst, string albedoProp, string normalProp, string maskProp)
        {
            if (src == null || dst == null) return;
            Texture albedo = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
            Texture normal = src.HasProperty("_BumpMap") ? src.GetTexture("_BumpMap") : null;
            Texture mask = src.HasProperty("_MetallicGlossMap") ? src.GetTexture("_MetallicGlossMap") : src.HasProperty("_OcclusionMap") ? src.GetTexture("_OcclusionMap") : null;
            if (albedo != null) dst.SetTexture(albedoProp, albedo);
            if (normal != null) dst.SetTexture(normalProp, normal);
            if (mask != null) dst.SetTexture(maskProp, mask);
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
            if (string.IsNullOrEmpty(e.asset) || e.asset == "dng_door_iron" && !e.tags.Contains("cellar_hatch")) return;
            var w = e.size.w; var h = e.size.h;
            float cx = (float)e.pos.x + w / 2f, cy = (float)e.pos.y + h / 2f;
            float ground = HasTerrain ? GroundCorner(cx, cy) - (e.blocks && !e.tags.Contains("container") ? 0.04f : 0f) : 0f;
            var centre = Coords.Corner(cx, cy, ground);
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
            else if (e.tags.Contains(FloorBuilder.ExitStairTag)) view.model = ExitStair(root);
            else
            {
                var id = e.tags.Contains("cellar_hatch") && catalog.TryGet("prop_cellar_stairwell", out _) ? "prop_cellar_stairwell" : e.asset;
                var go = Spawn(root, id);
                if (go == null) { Kill.Object(root.gameObject); return; }
                var entry = catalog.Get(id);
                var size = entry.bounds.size;
                var turn = w != h && (w > h) != (size.x > size.z);
                go.transform.localPosition = Vector3.zero;
                if (e.tags.Contains("tree")) go.transform.localScale *= TreeScale;
                if (e.tags.Contains(Trails.Tag)) go.transform.localScale *= 0.85f;
                go.transform.localRotation = Quaternion.Euler(0, turn ? 90 : w == 1 && h == 1 ? 180 + e.facing * 45 : 180, 0);
                Canopy(go);
                if (e.tags.Contains("rug"))
                {
                    go.transform.localPosition = Vector3.up * 0.012f;
                    go.transform.localScale = new Vector3((turn ? h : w) * Coords.Tile * 0.92f / size.x, 1, (turn ? w : h) * Coords.Tile * 0.92f / size.z);
                    NoShadows(go);
                }
                if (e.tags.Contains("hanging")) go.transform.localPosition = Vector3.up * (3.5f - (entry.bounds.center.y - entry.bounds.extents.y));
                if (IsLamp(e.asset)) NoShadows(go);
                view.model = go.transform;
                // a marker is stacked by hand: a second, smaller stone on the first is what says so
                if (e.tags.Contains(Trails.Tag) && Spawn(root, id) is GameObject top)
                {
                    top.transform.localScale *= 0.5f;
                    top.transform.SetLocalPositionAndRotation(Vector3.up * 0.2f, Quaternion.Euler(0, e.facing * 45 + 65, 0));
                    Spawn(root, id)?.transform.SetLocalPositionAndRotation(new Vector3(0.45f, 0, 0.3f), Quaternion.Euler(0, 140, 0));
                }
            }

            if (e.trap != null)
            {
                view.trap = true; view.revealed = e.trap.revealed;
                view.tiles = Entities.Footprint(e);
                root.gameObject.SetActive(view.revealed);
            }
            view.glow = new Glow(root.gameObject, materials.Rim);
            if (e.tags.Contains(Trails.Tag)) view.glow.Rest(Tone.Interact, 0.3f);
            props[e.id] = view;
            if (e.state != null && (e.state == "flipped" || e.state == "pulled" || e.state == "broken" || e.state == "exploded" || e.state == "burning" || e.state == Waygate.Unsealed || e.state == Waygate.Entered))
                SetPropState(e.id, e.state, null, e.facing, true);
        }

        Transform furnishings;

        /// <summary>A thing that turned up after the board was built.</summary>
        public void Add(Entity e)
        {
            if (!props.ContainsKey(e.id)) AddProp(furnishings, e);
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

        /// <summary>Stone steps climbing through an archway back up to the Boar &amp; Bone.</summary>
        Transform ExitStair(Transform root)
        {
            var stair = Group("exit_stair", root);
            if (catalog.TryGet("dng_arch", out var archEntry))
            {
                var arch = Spawn(stair, "dng_arch");
                if (arch != null)
                {
                    arch.transform.localScale = new Vector3(0.42f, 0.72f, 0.55f);
                    arch.transform.SetLocalPositionAndRotation(new Vector3(-archEntry.sourcePivot.x * 0.42f, 0f, 0.78f), Quaternion.identity);
                }
            }
            for (int i = 0; i < 4; i++)
            {
                var step = Spawn(stair, "dng_floor_stone");
                if (step == null) continue;
                step.transform.localScale = new Vector3(1.35f, 1.4f + i * 0.7f, 0.62f);
                step.transform.SetLocalPositionAndRotation(new Vector3(0f, i * 0.28f, -0.45f + i * 0.36f), Quaternion.identity);
            }
            return stair;
        }

        public bool HasProp(string id) => id != null && props.ContainsKey(id);
        public IEnumerable<string> PropIds => props.Keys;
        public Bounds? PropBounds(string id)
        {
            if (!props.TryGetValue(id, out var p) || !p.root.gameObject.activeSelf) return null;
            if (!p.boundsValid) { p.cachedBounds = BoundsOf(p.root); p.boundsValid = true; }
            return p.cachedBounds;
        }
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
            p.revealed = true; p.boundsValid = false; p.root.gameObject.SetActive(true);
        }

        public void DisarmTrap(string id)
        {
            if (!props.TryGetValue(id, out var p)) return;
            RevealTrap(id); p.disarmed = true;
        }

        public IEnumerable<Tile> RevealedTrapTiles() => props.Values.Where(p => p.trap && p.revealed && !p.disarmed).SelectMany(p => p.tiles);

        static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        /// <summary>The chains give way to the portal, and it throws emerald and gold across the floor before it.</summary>
        void Unseal(PropView p)
        {
            if (p.unsealed) return;
            p.unsealed = true;
            var states = p.model != null ? p.model.GetComponentInChildren<PropStates>(true) : null;
            if (states != null)
            {
                states.Show(Waygate.Unsealed);
                var block = new MaterialPropertyBlock();
                foreach (var shown in states.States.Where(x => x.name == Waygate.Unsealed))
                    foreach (var r in shown.objects.SelectMany(o => o.GetComponentsInChildren<Renderer>(true)))
                    {
                        var m = r.sharedMaterial;
                        if (m == null || !m.HasProperty(Emission)) continue;
                        var c = m.GetColor(Emission);
                        r.GetPropertyBlock(block);
                        // the painted swirl is teal and violet: this turns it to emerald arms over deep gold, and holds it low
                        // enough to keep the colour while the arms still clear the bloom threshold
                        block.SetColor(Emission, new Color(c.r * 0.42f, c.g * 0.45f, c.b * 0.1f, c.a));
                        r.SetPropertyBlock(block);
                    }
            }
            foreach (var (colour, across) in new[] { (0x3ddc84, -1.3f), (0xffc857, 1.3f) })
            {
                var light = new GameObject("Waygate glow").AddComponent<Light>();
                light.transform.SetParent(p.root, false);
                light.transform.localPosition = new Vector3(across, 2.2f, 1.1f);
                light.type = LightType.Point; light.color = Coords.Hex(colour); light.intensity = 16; light.range = 10; light.shadows = LightShadows.None;
            }
        }

        /// <summary>Flipped tables tip onto an edge, broken things turn to debris, levers pull. Returns how long it takes.</summary>
        public float SetPropState(string id, string state, Tile? pos, double facing, bool instant = false)
        {
            if (!props.TryGetValue(id, out var p)) return 0;
            p.boundsValid = false;
            if (pos != null)
            {
                p.root.position += new Vector3((float)(pos.Value.x - Math.Floor(p.root.position.x / Coords.Tile)) * Coords.Tile, 0, -(float)(pos.Value.y - Math.Floor(-p.root.position.z / Coords.Tile)) * Coords.Tile);
                if (HasTerrain) p.root.position = new Vector3(p.root.position.x, GroundWorld(p.root.position.x, p.root.position.z), p.root.position.z);
            }
            p.state = state;
            if (state == Waygate.Unsealed || state == Waygate.Entered) { Unseal(p); return instant ? 0 : 1.2f; }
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
                        float rx = c.x + (Hash(i, 7, 2) - 0.5f) * 1.2f, rz = c.z + (Hash(i, 3, 9) - 0.5f) * 1.2f;
                        go.transform.SetPositionAndRotation(new Vector3(rx, HasTerrain ? GroundWorld(rx, rz) : 0f, rz), Quaternion.Euler(0, i * 115, 0));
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
            v.boundsValid = false;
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
            v.broken = true; v.boundsValid = false; v.group.SetActive(false);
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
            nearest = float.PositiveInfinity;
            foreach (var kv in doors)
                if (kv.Value.state != "broken")
                {
                    var v = kv.Value;
                    if (!v.boundsValid) { v.cachedBounds = BoundsOf(v.leaf.transform); v.boundsValid = true; }
                    if (v.cachedBounds is Bounds b && b.IntersectRay(ray, out var d) && d < nearest) { nearest = d; best = kv.Key; }
                }
            foreach (var kv in breakables)
                if (!kv.Value.broken && kv.Value.revealed)
                {
                    var v = kv.Value;
                    if (!v.boundsValid) { v.cachedBounds = BoundsOf(v.group.transform); v.boundsValid = true; }
                    if (v.cachedBounds is Bounds b && b.IntersectRay(ray, out var d) && d < nearest) { nearest = d; best = kv.Key; }
                }
            distance = nearest;
            return best;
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
            void Seg(float ax, float ay, float bx, float by)
            {
                points.Add(Coords.Corner(ax, ay, GroundCorner(ax, ay) + 0.03f));
                points.Add(Coords.Corner(bx, by, GroundCorner(bx, by) + 0.03f));
            }
            void Line(float ax, float ay, float bx, float by)
            {
                if (!HasTerrain) { Seg(ax, ay, bx, by); return; }
                float mx = (ax + bx) * 0.5f, my = (ay + by) * 0.5f;
                Seg(ax, ay, mx, my); Seg(mx, my, bx, by);
            }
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
            foreach (var p in props.Values) if (p.glow.Current != Tone.None) p.glow.Tick(time);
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
            Kill.Object(terrainMesh);
            Kill.Object(waterMesh);
            Kill.Object(terrainSplatMat);
        }
    }
}
