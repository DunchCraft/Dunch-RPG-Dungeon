using Aetherfall.Engine;
using UnityEngine;

namespace Aetherfall.View
{
    /// <summary>
    /// Engine board units to Unity metres. The board runs x east and y south; Unity x east and z north, so a layout corner
    /// (x, y) is at (2x, h, -2y) and the engine position (x, y), which names a cell's centre, is half a tile further in.
    /// </summary>
    public static class Coords
    {
        public const float Tile = 2;

        /// <summary>Where something standing at this engine position is.</summary>
        public static Vector3 World(Engine.Tile p, float height = 0) => new Vector3(((float)p.x + 0.5f) * Tile, height, -((float)p.y + 0.5f) * Tile);

        /// <summary>A point in layout coordinates, where whole numbers are tile corners.</summary>
        public static Vector3 Corner(float x, float y, float height = 0) => new Vector3(x * Tile, height, -y * Tile);

        /// <summary>The engine position under a world point, in the rules' 0.01 steps.</summary>
        public static Engine.Tile Position(Vector3 w) => new Engine.Tile(Quantize.Round2(w.x / Tile - 0.5), Quantize.Round2(-w.z / Tile - 0.5));

        public static Engine.Tile Cell(Engine.Tile p) => new Engine.Tile(p.CellX, p.CellY);

        /// <summary>Models face +Z at yaw 0; engine heading 0 is north, counted clockwise in eighths of a turn.</summary>
        public static float Yaw(double heading) => (float)heading * 45;

        public static double Heading(float yaw) => Mathf.Repeat(yaw, 360) / 45;

        public static Color Hex(int rgb, float alpha = 1) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);
    }
}
