// The room's light: one lamp and flame for each light the room was dressed with, a pool of flickering lamps for what moves
// or burns (carried torches, fire on the ground, spells), and a coarse light-and-shadow map, four texels to a tile, which
// the full-screen pass multiplies over the board. A door or a broken brazier repaints only the part of the map it touches.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Aetherfall.Engine;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Grid = Aetherfall.Engine.Grid;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    public sealed class RoomLightingController : MonoBehaviour
    {
        public const int Subtexels = 4;
        public const int PoolSize = 16;
        const int ShadowedLamps = 8;

        static readonly int MapId = Shader.PropertyToID("_AetherLight"), OnId = Shader.PropertyToID("_AetherLightOn"), BoardId = Shader.PropertyToID("_AetherBoard");

        sealed class Lamp
        {
            public RoomLight source;
            public Light light;
            public GameObject flame;
            public float seed;
            public bool on = true;
            // what this lamp adds to the map, kept so a change elsewhere never recomputes it
            public int x0, y0, w, h;
            public float[] cells;
            public float tileX, tileY, reach;
        }

        sealed class Flash { public Vector3 at; public Color colour; public float age, life, intensity; }

        /// <summary>A carried light, asked for afresh each frame.</summary>
        public struct Torch { public Vector3 at; public float seed; }

        readonly List<Lamp> lamps = new List<Lamp>();
        readonly List<Light> pool = new List<Light>();
        readonly List<Flash> flashes = new List<Flash>();
        readonly List<Torch> torches = new List<Torch>(), fires = new List<Torch>();
        readonly Dictionary<(int, int), GameObject> flameCards = new Dictionary<(int, int), GameObject>();

        GridState grid;
        PrefabCatalog catalog;
        Texture2D map;
        byte[] pixels;
        float[] total;
        bool[] vertical, horizontal, rock;
        readonly List<Vector2> posts = new List<Vector2>();
        int width, height;

        public Texture2D Map => map;
        public int LampCount => lamps.Count;
        /// <summary>How long the last repaint of a changed part of the map took.</summary>
        public double LastPatchMs { get; private set; }
        public int LastPatchTexels { get; private set; }
        /// <summary>Brightness of the map at a layout point, 0 to 1.</summary>
        public float LightAt(float x, float y)
        {
            int i = Mathf.Clamp((int)(x * Subtexels), 0, width - 1), j = Mathf.Clamp((int)(y * Subtexels), 0, height - 1);
            return pixels[j * width + i] / 255f;
        }

        /// <param name="daylight">how much of the board's colour survives where no lamp reaches; null to go by the ambient level</param>
        public void Setup(EngineState state, IEnumerable<RoomLight> roomLights, PrefabCatalog prefabs, float? daylight = null)
        {
            grid = state.grid; catalog = prefabs;
            width = grid.w * Subtexels; height = grid.h * Subtexels;
            foreach (var l in lamps) { Kill.Object(l.light.gameObject); Kill.Object(l.flame); }
            lamps.Clear();

            var shadows = 0;
            foreach (var source in roomLights)
            {
                var at = source.at;
                // a lamp on a wall sits a little way into the room, so it lights the floor and not the back of the wall
                if (source.wall != null) { var (dx, dy) = RoomPlan.Normal(source.wall.Value); at += new Vector3(-dx, 0, dy) * 0.35f; }
                var lamp = new Lamp { source = source, seed = (source.at.x * 7.31f + source.at.z * 3.77f) % 100 };
                lamp.light = NewLight("Lamp", source.color, source.intensity, source.range);
                lamp.light.transform.position = at;
                if (source.flame && shadows < ShadowedLamps) { Shadowed(lamp.light); shadows++; }
                if (source.flame) lamp.flame = FlameAt(source.at - Vector3.up * 0.12f, 0.38f);
                lamp.tileX = at.x / Coords.Tile; lamp.tileY = -at.z / Coords.Tile;
                lamp.reach = source.range / Coords.Tile;
                lamps.Add(lamp);
            }
            while (pool.Count < PoolSize)
            {
                var l = NewLight("Torch pool", Coords.Hex(0xff9a48), 0, 10);
                l.enabled = false;
                pool.Add(l);
            }
            Shadowed(pool[0]); Shadowed(pool[1]);

            Kill.Object(map);
            map = new Texture2D(width, height, TextureFormat.R8, false, true) { name = "Room light", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            pixels = new byte[width * height]; total = new float[width * height];
            ReadWalls(state);
            if (lamps.Count > 1)
                System.Threading.Tasks.Parallel.For(0, lamps.Count, idx => Paint(lamps[idx], null));
            else if (lamps.Count == 1)
                Paint(lamps[0], null);
            Gather(0, 0, width, height);
            var bright = state.ambient != "dark";
            Shader.SetGlobalTexture(MapId, map);
            Shader.SetGlobalFloat(OnId, 1);
            var board = Shader.GetGlobalVector(BoardId);
            board.z = daylight ?? (bright ? 0.85f : 0.55f);
            Shader.SetGlobalVector(BoardId, board);
        }

        Light NewLight(string name, Color colour, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point; l.color = colour; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None;
            return l;
        }

        static void Shadowed(Light l)
        {
            l.shadows = LightShadows.Soft; l.shadowStrength = 0.9f; l.shadowBias = 0.05f; l.shadowNormalBias = 0.6f;
            var data = l.GetUniversalAdditionalLightData();
            data.additionalLightsShadowResolutionTier = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;
        }

        GameObject FlameAt(Vector3 at, float size)
        {
            if (!catalog.TryGet("fx_flame", out var entry)) return null;
            var go = Instantiate(entry.prefab, transform);
            go.transform.position = at;
            go.transform.localScale = Vector3.one * size;
            return go;
        }

        // ---------------------------------------------------------------- the light map

        void ReadWalls(EngineState s)
        {
            vertical = new bool[(grid.w + 1) * grid.h];
            horizontal = new bool[grid.w * (grid.h + 1)];
            rock = new bool[grid.w * grid.h];
            for (var y = 0; y < grid.h; y++) for (var x = 0; x < grid.w; x++) rock[y * grid.w + x] = grid.cells[y * grid.w + x] == CellKind.Void;
            foreach (var kv in grid.edges)
            {
                if (!Grid.EdgeOpaque(kv.Value)) continue;
                var parts = kv.Key.Split(',');
                int x = int.Parse(parts[0]), y = int.Parse(parts[1]);
                if (parts[2] == "E") vertical[y * (grid.w + 1) + x + 1] = true;
                else horizontal[(y + 1) * grid.w + x] = true;
            }
            posts.Clear();
            var blockers = Los.OpaqueTiles(s);
            foreach (var key in blockers.Sorted())
            {
                var t = Str.ParseKey(key);
                if (t.CellX >= 0 && t.CellY >= 0 && t.CellX < grid.w && t.CellY < grid.h) rock[t.CellY * grid.w + t.CellX] = true;
            }
            foreach (var p in blockers.posts) posts.Add(new Vector2((float)p.x + 0.5f, (float)p.y + 0.5f));
        }

        /// <summary>Whether a straight line in layout tiles reaches its end: walk the cells it crosses, stopping at walls.</summary>
        bool Reaches(float ax, float ay, float bx, float by)
        {
            int x = Mathf.FloorToInt(ax), y = Mathf.FloorToInt(ay), ex = Mathf.FloorToInt(bx), ey = Mathf.FloorToInt(by);
            float dx = bx - ax, dy = by - ay;
            int sx = dx > 0 ? 1 : -1, sy = dy > 0 ? 1 : -1;
            var tdx = dx != 0 ? Mathf.Abs(1 / dx) : float.PositiveInfinity;
            var tdy = dy != 0 ? Mathf.Abs(1 / dy) : float.PositiveInfinity;
            var tx = dx != 0 ? (dx > 0 ? x + 1 - ax : ax - x) * tdx : float.PositiveInfinity;
            var ty = dy != 0 ? (dy > 0 ? y + 1 - ay : ay - y) * tdy : float.PositiveInfinity;
            for (var guard = 0; (x != ex || y != ey) && guard < 64; guard++)
            {
                if (tx < ty)
                {
                    var line = sx > 0 ? x + 1 : x;
                    if (y >= 0 && y < grid.h && line >= 0 && line <= grid.w && vertical[y * (grid.w + 1) + line]) return false;
                    x += sx; tx += tdx;
                }
                else
                {
                    var line = sy > 0 ? y + 1 : y;
                    if (x >= 0 && x < grid.w && line >= 0 && line <= grid.h && horizontal[line * grid.w + x]) return false;
                    y += sy; ty += tdy;
                }
                if ((x != ex || y != ey) && x >= 0 && y >= 0 && x < grid.w && y < grid.h && rock[y * grid.w + x]) return false;
            }
            var length = dx * dx + dy * dy;
            foreach (var p in posts)
            {
                var t = length > 0 ? Mathf.Clamp01(((p.x - ax) * dx + (p.y - ay) * dy) / length) : 0;
                float ox = ax + dx * t - p.x, oy = ay + dy * t - p.y;
                // the post itself is lit on the side facing the lamp
                if (ox * ox + oy * oy < 0.06f && (bx - p.x) * (bx - p.x) + (by - p.y) * (by - p.y) > 0.09f) return false;
            }
            return true;
        }

        /// <summary>Work out what one lamp adds. With a filter, only the texels it selects are recomputed.</summary>
        int Paint(Lamp l, Func<float, float, bool> filter)
        {
            if (filter == null)
            {
                l.x0 = Mathf.Max(0, Mathf.FloorToInt((l.tileX - l.reach) * Subtexels));
                l.y0 = Mathf.Max(0, Mathf.FloorToInt((l.tileY - l.reach) * Subtexels));
                l.w = Mathf.Max(0, Mathf.Min(width, Mathf.CeilToInt((l.tileX + l.reach) * Subtexels)) - l.x0);
                l.h = Mathf.Max(0, Mathf.Min(height, Mathf.CeilToInt((l.tileY + l.reach) * Subtexels)) - l.y0);
                l.cells = new float[l.w * l.h];
            }
            var painted = 0;
            var strength = Mathf.Clamp(l.source.intensity / 18f, 0.45f, 1.3f);
            for (var j = 0; j < l.h; j++)
            {
                var y = (l.y0 + j + 0.5f) / Subtexels;
                for (var i = 0; i < l.w; i++)
                {
                    var x = (l.x0 + i + 0.5f) / Subtexels;
                    if (filter != null && !filter(x, y)) continue;
                    painted++;
                    var d = Mathf.Sqrt((x - l.tileX) * (x - l.tileX) + (y - l.tileY) * (y - l.tileY)) / l.reach;
                    l.cells[j * l.w + i] = d >= 1 || !Reaches(l.tileX, l.tileY, x, y) ? 0 : strength * Mathf.SmoothStep(0, 1, (1 - d) * 1.4f);
                }
            }
            return painted;
        }

        void Gather(int x0, int y0, int x1, int y1)
        {
            for (var y = y0; y < y1; y++) Array.Clear(total, y * width + x0, x1 - x0);
            foreach (var l in lamps)
            {
                if (!l.on) continue;
                for (var y = Mathf.Max(y0, l.y0); y < Mathf.Min(y1, l.y0 + l.h); y++)
                    for (var x = Mathf.Max(x0, l.x0); x < Mathf.Min(x1, l.x0 + l.w); x++)
                        total[y * width + x] += l.cells[(y - l.y0) * l.w + x - l.x0];
            }
            for (var y = y0; y < y1; y++) for (var x = x0; x < x1; x++) pixels[y * width + x] = (byte)(Mathf.Clamp01(total[y * width + x]) * 255);
            map.SetPixelData(pixels, 0);
            map.Apply(false);
        }

        /// <summary>A door swung, a wall broke: repaint only the texels on the far side of what changed, from each lamp in reach.</summary>
        public void EdgeChanged(EngineState state, string key)
        {
            var watch = Stopwatch.StartNew();
            var parts = key.Split(',');
            int ex = int.Parse(parts[0]), ey = int.Parse(parts[1]);
            var east = parts[2] == "E";
            grid = state.grid;
            if (grid.edges.TryGetValue(key, out var edge))
            {
                var opaque = Grid.EdgeOpaque(edge);
                if (east) vertical[ey * (grid.w + 1) + ex + 1] = opaque; else horizontal[(ey + 1) * grid.w + ex] = opaque;
            }
            float line = (east ? ex : ey) + 1, from = east ? ey : ex;
            int x0 = width, y0 = height, x1 = 0, y1 = 0, texels = 0;
            foreach (var l in lamps)
            {
                float across = east ? l.tileX : l.tileY, along = east ? l.tileY : l.tileX;
                if (Mathf.Abs(across - line) > l.reach || along < from - l.reach || along > from + 1 + l.reach) continue;
                texels += Paint(l, (x, y) =>
                {
                    float a = east ? x : y, b = east ? y : x;
                    if ((a - line) * (across - line) > 0) return false;      // same side as the lamp: the edge cannot shade it
                    // only rays that pass through this one-tile gap are affected
                    var t = (line - across) / (a - across);
                    var hit = along + (b - along) * t;
                    return hit >= from - 0.05f && hit <= from + 1.05f;
                });
                x0 = Mathf.Min(x0, l.x0); y0 = Mathf.Min(y0, l.y0); x1 = Mathf.Max(x1, l.x0 + l.w); y1 = Mathf.Max(y1, l.y0 + l.h);
            }
            if (x1 > x0 && y1 > y0) Gather(x0, y0, x1, y1);
            LastPatchTexels = texels;
            LastPatchMs = watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>A brazier or other light-giving prop was broken or put out.</summary>
        public void Extinguish(Vector3 at, float within = 2.4f)
        {
            var watch = Stopwatch.StartNew();
            int x0 = width, y0 = height, x1 = 0, y1 = 0;
            foreach (var l in lamps)
            {
                var d = l.source.at - at; d.y = 0;
                if (!l.on || d.magnitude > within) continue;
                l.on = false;
                l.light.enabled = false;
                if (l.flame != null) l.flame.SetActive(false);
                x0 = Mathf.Min(x0, l.x0); y0 = Mathf.Min(y0, l.y0); x1 = Mathf.Max(x1, l.x0 + l.w); y1 = Mathf.Max(y1, l.y0 + l.h);
            }
            if (x1 > x0 && y1 > y0) Gather(x0, y0, x1, y1);
            LastPatchMs = watch.Elapsed.TotalMilliseconds;
        }

        // ---------------------------------------------------------------- moving light

        /// <summary>Flames show only where the party has been and while their wall stands.</summary>
        public void ShowFlames(Func<int, int, bool> explored, Func<Side, bool> cut)
        {
            foreach (var l in lamps)
                if (l.flame != null) l.flame.SetActive(l.on && explored(l.source.cellX, l.source.cellY) && (l.source.wall == null || !cut(l.source.wall.Value)));
        }

        public void SetTorches(IEnumerable<Torch> value) { torches.Clear(); torches.AddRange(value); }

        /// <summary>Cells that are burning: each gets a flame, and the pool lights as many as it can.</summary>
        public void SetFires(IEnumerable<(int x, int y)> cells)
        {
            var wanted = new HashSet<(int, int)>(cells);
            foreach (var key in flameCards.Keys.Where(k => !wanted.Contains(k)).ToList()) { Kill.Object(flameCards[key]); flameCards.Remove(key); }
            fires.Clear();
            foreach (var (x, y) in cells)
            {
                var at = Coords.Corner(x + 0.5f, y + 0.5f, (float)Grid.HeightAt(grid, x, y));
                if (!flameCards.ContainsKey((x, y))) flameCards[(x, y)] = FlameAt(at, 1.1f);
                fires.Add(new Torch { at = at + Vector3.up * 0.9f, seed = x * 17 + y * 31 });
            }
        }

        public void Burst(Vector3 at, Color colour, float life = 0.6f, float intensity = 30) => flashes.Add(new Flash { at = at, colour = colour, life = life, intensity = intensity });

        public int ActivePoolLights => pool.Count(l => l.enabled);

        static float Flicker(float time, float seed, float k) => 1 - k + k * (0.6f + 0.4f * Mathf.Sin(time * 9 + seed) * Mathf.Sin(time * 13.7f + seed * 2));

        public void Tick(float dt, float time)
        {
            foreach (var l in lamps)
                if (l.on && l.source.flicker > 0) l.light.intensity = l.source.intensity * Flicker(time, l.seed, l.source.flicker);
            var next = 0;
            Light Take() => next < pool.Count ? pool[next++] : null;
            foreach (var t in torches)
            {
                var light = Take();
                if (light == null) break;
                light.transform.position = t.at; light.color = Coords.Hex(0xffa050); light.range = 11; light.intensity = 14 * Flicker(time, t.seed, 0.22f); light.enabled = true;
            }
            for (var i = flashes.Count - 1; i >= 0; i--)
            {
                var f = flashes[i];
                f.age += dt;
                if (f.age >= f.life) { flashes.RemoveAt(i); continue; }
                var light = Take();
                if (light == null) continue;
                light.transform.position = f.at; light.color = f.colour; light.range = 12; light.intensity = f.intensity * (1 - f.age / f.life); light.enabled = true;
            }
            foreach (var t in fires)
            {
                var light = Take();
                if (light == null) break;
                light.transform.position = t.at; light.color = Coords.Hex(0xff7a30); light.range = 7; light.intensity = 9 * Flicker(time, t.seed, 0.3f); light.enabled = true;
            }
            for (var i = next; i < pool.Count; i++) pool[i].enabled = false;
        }

        void OnDestroy()
        {
            Shader.SetGlobalFloat(OnId, 0);
            Kill.Object(map);
        }
    }
}
