// Three states of knowledge, one texel a tile: never seen (black), remembered (dim), in the party's sight now (full).
// The full-screen pass in FogOfWar.shader samples this by world position and eases are done here, on the CPU.
using System.Collections.Generic;
using Aetherfall.Engine;
using UnityEngine;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    public sealed class FogOfWarVolume : MonoBehaviour
    {
        public const float Unseen = 0, Explored = 0.43f, Seen = 1;

        static readonly int MapId = Shader.PropertyToID("_AetherFog"), OnId = Shader.PropertyToID("_AetherFogOn"), BoardId = Shader.PropertyToID("_AetherBoard");
        static readonly int HeightMapId = Shader.PropertyToID("_AetherHeight"), HasHeightId = Shader.PropertyToID("_AetherHasHeight");

        GridState grid;
        Texture2D map, heightTex;
        byte[] pixels;
        float[] shown, goal;
        bool[] visible, explored;
        bool dirty, easing;

        public Texture2D Map => map;

        public void Setup(GridState value, System.Func<double, double, float> sampleGround = null)
        {
            grid = value;
            Kill.Object(map);
            Kill.Object(heightTex);
            map = new Texture2D(grid.w, grid.h, TextureFormat.R8, false, true) { name = "Fog of war", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var n = grid.w * grid.h;
            pixels = new byte[n]; shown = new float[n]; goal = new float[n]; visible = new bool[n]; explored = new bool[n];
            Upload();
            Shader.SetGlobalTexture(MapId, map);
            Shader.SetGlobalFloat(OnId, 1);
            Shader.SetGlobalVector(BoardId, new Vector4(1f / (grid.w * Coords.Tile), 1f / (grid.h * Coords.Tile), 0.55f, 0));
            if (grid.heights != null && grid.heights.Length >= n)
            {
                heightTex = new Texture2D(grid.w, grid.h, TextureFormat.RFloat, false, true) { name = "Terrain height", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var hData = new float[n];
                for (int y = 0; y < grid.h; y++)
                    for (int x = 0; x < grid.w; x++)
                        hData[y * grid.w + x] = sampleGround != null ? sampleGround(x, y) : grid.heights[y * grid.w + x] * 0.01f;
                heightTex.SetPixelData(hData, 0);
                heightTex.Apply(false, true);
                Shader.SetGlobalTexture(HeightMapId, heightTex);
                Shader.SetGlobalFloat(HasHeightId, 1f);
            }
            else
            {
                Shader.SetGlobalFloat(HasHeightId, 0f);
            }
        }

        bool In(int x, int y) => grid != null && x >= 0 && y >= 0 && x < grid.w && y < grid.h;
        public bool IsVisible(double x, double y) { var c = new Tile(x, y); return In(c.CellX, c.CellY) && visible[c.CellY * grid.w + c.CellX]; }
        public bool IsExplored(double x, double y) { var c = new Tile(x, y); return In(c.CellX, c.CellY) && explored[c.CellY * grid.w + c.CellX]; }
        public float Shown(int x, int y) => shown[y * grid.w + x];

        /// <summary>What the party can see now, as "x,y" cell keys. Everything seen once stays remembered.</summary>
        public void SetVisible(IEnumerable<string> keys, bool instant = false)
        {
            System.Array.Clear(visible, 0, visible.Length);
            foreach (var key in keys)
            {
                var t = Str.ParseKey(key);
                var i = t.CellY * grid.w + t.CellX;
                if (In(t.CellX, t.CellY)) visible[i] = explored[i] = true;
            }
            Refresh(instant);
        }

        void Refresh(bool instant)
        {
            for (var y = 0; y < grid.h; y++) for (var x = 0; x < grid.w; x++)
            {
                var i = y * grid.w + x;
                var v = visible[i] ? Seen : explored[i] ? Explored : Unseen;
                // rock and the outside take after their best neighbour, so wall faces are lit with their room
                if (grid.cells[i] == CellKind.Void)
                    for (var dy = -1; dy <= 1; dy++) for (var dx = -1; dx <= 1; dx++)
                    {
                        if (!In(x + dx, y + dy)) continue;
                        var j = (y + dy) * grid.w + x + dx;
                        v = Mathf.Max(v, visible[j] ? Seen : explored[j] ? Explored : Unseen);
                    }
                goal[i] = v;
                if (instant) shown[i] = v;
                else if (shown[i] != v) easing = true;
            }
            dirty = true;
        }

        public void Tick(float dt)
        {
            if (grid == null || (!easing && !dirty)) return;
            if (easing)
            {
                var k = Mathf.Min(1, dt * 4);
                bool stillEasing = false;
                for (var i = 0; i < shown.Length; i++)
                {
                    if (shown[i] == goal[i]) continue;
                    shown[i] += (goal[i] - shown[i]) * k;
                    if (Mathf.Abs(goal[i] - shown[i]) < 0.005f) shown[i] = goal[i];
                    else stillEasing = true;
                    dirty = true;
                }
                easing = stillEasing;
            }
            if (dirty) Upload();
        }

        void Upload()
        {
            for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)Mathf.RoundToInt(shown[i] * 255);
            map.SetPixelData(pixels, 0);
            map.Apply(false);
            dirty = false;
        }

        void OnDestroy()
        {
            Shader.SetGlobalFloat(OnId, 0);
            Shader.SetGlobalFloat(HasHeightId, 0);
            Kill.Object(map);
            Kill.Object(heightTex);
        }
    }
}
