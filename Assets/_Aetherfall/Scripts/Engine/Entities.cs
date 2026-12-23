// Entity helpers: footprints, occupancy, factions, headings.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Entities
    {
        public static List<Tile> Footprint(Tile pos, Size size)
        {
            var list = new List<Tile>(size.w * size.h);
            Tile at = pos.Cell;
            for (int dy = 0; dy < size.h; dy++)
                for (int dx = 0; dx < size.w; dx++) list.Add(new Tile(at.x + dx, at.y + dy));
            return list;
        }
        public static List<Tile> Footprint(Entity e) => Footprint(e.pos, e.size);

        /// <summary>Cell key -> ids of the entities whose footprint covers it.</summary>
        public static SMap<List<string>> Occupancy(EngineState s, string ignore = null)
        {
            var at = new SMap<List<string>>();
            foreach (var kv in s.entities)
            {
                if (kv.Key == ignore) continue;
                foreach (var t in Footprint(kv.Value))
                {
                    var k = Str.Key(t);
                    if (!at.TryGetValue(k, out var l)) at[k] = l = new List<string>();
                    l.Add(kv.Key);
                }
            }
            return at;
        }

        /// <summary>Summons (Spiritual Weapon) are not creatures: they can't be targeted, don't block and take no turns.</summary>
        public static bool IsCreature(Entity e) => e.kind == "pc" || e.kind == "monster" || e.kind == "npc";

        /// <summary>Allies can be walked through (not ended on); hostile creatures and blocking props stop you.</summary>
        public static string Relation(Entity mover, Entity other)
        {
            if (mover.faction == other.faction) return "ally";
            if (mover.faction == "neutral" || other.faction == "neutral") return "neutral";
            return "enemy";
        }

        /// <summary>Default hit points of breakable furniture, by asset.</summary>
        public static int PropHp(string asset)
        {
            switch (asset)
            {
                case "crate_dng": return 8;
                case "barrel_dng": return 10;
                case "barrel": return 10;
                case "powder_keg": return 6;
                case "table_dng": return 15;
                case "table_long": return 15;
                case "spiderweb": return 1;
                case "coffin": return 12;
                case "chest_wood": return 12;
                default: return 10;
            }
        }

        private static readonly string[] HasHp = { "breakable", "flammable", "barrel_oil", "barrel_water", "powder_keg", "flippable", "movable", "heavy" };

        public static Entity MakeProp(PropDef p)
        {
            var tags = p.tags == null ? new List<string>() : new List<string>(p.tags);
            bool Has(string t) => tags.Contains(t);
            var e = new Entity
            {
                id = p.id,
                kind = p.kind ?? "prop",
                asset = p.asset,
                name = p.name ?? p.asset ?? p.id,
                faction = p.faction ?? "neutral",
                pos = p.pos,
                size = p.size == null ? new Size() : new Size(p.size.w, p.size.h),
                facing = p.facing ?? 0,
                tags = tags,
                blocks = p.blocks ?? (!Has("rug") && !Has("difficult_terrain") && !Has("pressure_plate") && !Has("deco")),
                opaque = p.opaque ?? Has("blocks_los"),
                move = p.move,
                state = p.state,
                tetheredTo = p.tetheredTo,
                trap = p.trap?.Copy(),
                light = p.light == null ? null : new LightSpec(p.light.bright, p.light.dim),
                links = p.links == null ? null : new List<string>(p.links),
                hp = p.hp,
                maxHp = p.maxHp,
            };
            if (p.hp == null && tags.Exists(t => Array.IndexOf(HasHp, t) >= 0)) e.hp = PropHp(p.asset ?? "");
            return e;
        }

        /// <summary>Heading of a step (dx, dy) in eighths of a turn, clockwise from north, to 0.01; a zero step keeps the fallback.</summary>
        public static double HeadingOf(double dx, double dy, double fallback = 0)
        {
            if (dx == 0 && dy == 0) return fallback;
            return (Quantize.RoundHalfUp(Math.Atan2(dx, -dy) / (Math.PI / 4) * 100) / 100.0 + 8) % 8;
        }
        /// <summary>The way a creature looks: its exact heading, or its facing.</summary>
        public static double Heading(Entity e) => e.yaw ?? e.facing;
        /// <summary>Facing (0 = north, clockwise in 45 degree steps) after a step; a zero step keeps the fallback.</summary>
        public static int FacingFromDelta(double dx, double dy, int fallback = 0) =>
            dx == 0 && dy == 0 ? fallback : Quantize.RoundHalfUp(HeadingOf(dx, dy)) % 8;
        /// <summary>Turn an entity to a heading (keeps yaw only when it falls between two facings).</summary>
        public static void TurnTo(Entity e, double h)
        {
            e.facing = Quantize.RoundHalfUp(h) % 8;
            e.yaw = Math.Floor(h) == h ? (double?)null : h;
        }

        private static readonly Tile[] Step =
        {
            new Tile(0, -1), new Tile(1, -1), new Tile(1, 0), new Tile(1, 1), new Tile(0, 1), new Tile(-1, 1), new Tile(-1, 0), new Tile(-1, -1),
        };
        /// <summary>The 8-way step that points from a toward b.</summary>
        public static Tile StepDir(Tile a, Tile b) => a == b ? new Tile(0, 0) : Step[FacingFromDelta(b.x - a.x, b.y - a.y)];
        /// <summary>The cell one step from where something stands: pushes, pulls and slides always land on a cell centre.</summary>
        public static Tile NextCell(Tile from, Tile d) => new Tile(from.CellX + d.x, from.CellY + d.y);
    }
}
