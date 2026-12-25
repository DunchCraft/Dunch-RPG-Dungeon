// Cosmetic room dressing (no gameplay effect). Coordinates are in tiles from the room's top-left corner; h is height in
// metres; r is quarter turns; `wall` ties an item to a boundary wall side so it hides when that wall is cut away.
using System.Collections.Generic;
using Aetherfall.Engine;

namespace Aetherfall.Data
{
    public sealed class DressItem
    {
        public string asset;
        public double x, y, h;
        public int r;
        public double? s;
        public string wall;
    }

    public sealed class DressLight
    {
        public double x, y, h;
        public int color;
        public double intensity, distance;
        public bool flame;
        public double? flicker;
        public string wall;
    }

    public sealed class Hemi
    {
        public int sky, ground;
        public double intensity;
        public Hemi() { }
        public Hemi(int sky, int ground, double intensity) { this.sky = sky; this.ground = ground; this.intensity = intensity; }
    }

    public sealed class RoomDressing
    {
        /// <summary>dungeon (default), tavern, wildlands or village</summary>
        public string theme;
        /// <summary>Under the open sky: no walls, grass underfoot and a sun or a low evening light.</summary>
        public bool Outdoors => theme == "wildlands" || theme == "village";
        public List<DressItem> items = new List<DressItem>();
        public List<DressLight> lights = new List<DressLight>();
        public int ambient;
        public Hemi hemi;
        public double fill, exposure;
    }

    public static partial class RoomCatalog
    {
        /// <summary>The fourteen Act I rooms in authored order; a room that names no role is a main chamber.</summary>
        public static List<RoomTemplate> All()
        {
            var list = new List<RoomTemplate>();
            foreach (var id in Ids)
            {
                var t = Get(id);
                if (t.role == null) t.role = "main";
                list.Add(t);
            }
            return list;
        }
    }
}
