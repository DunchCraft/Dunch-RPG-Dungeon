// The boards that can be put on the table: the tavern, a whole seeded floor, and each authored room on its own.
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using UnityEngine;

namespace Aetherfall.View
{
    public sealed class Scenario
    {
        public string key, title;
        public EngineState state;
        public RoomDressing dressing;
        /// <summary>The part of the board, in tiles, the camera opens on.</summary>
        public Rect? focus;
    }

    public static class Scenarios
    {
        public const string Tavern = "tavern", Floor = "floor";

        public static IReadOnlyList<string> Keys => new[] { Tavern, Floor }.Concat(Wildlands.Ids).Concat(RoomCatalog.Ids).ToList();

        public static string NameOf(string key) =>
            key == Tavern ? "The Boar and Bone" : key == Floor ? "Act I floor" : Wildlands.Has(key) ? Wildlands.Get(key).name : RoomCatalog.Get(key).name;

        static RoomTemplate TemplateOf(string id) => Wildlands.Has(id) ? Wildlands.Get(id) : RoomCatalog.Get(id);
        static RoomDressing DressingOf(string id) => Wildlands.Has(id) ? Wildlands.Dressing(id) : RoomCatalog.Dressing(id);

        /// <summary>A whole floor as the quest board offers it.</summary>
        public static Scenario Contract(FloorOptions options)
        {
            var layout = FloorBuilder.Build(options.seed);
            var state = Encounters.BuildFloorEncounter(layout, options);
            var start = layout.rooms[0];
            return new Scenario { key = Floor, title = $"Act I floor, seed {options.seed}", state = state, dressing = layout.dressing, focus = new Rect(start.x, start.y, start.w, start.h) };
        }

        /// <summary>The table's setting for a state that already exists: a saved run, or one the host sent.</summary>
        public static Scenario For(EngineState state)
        {
            var id = state.grid.roomId;
            if (id == "t00_act1_floor")
            {
                var layout = FloorBuilder.Build(state.seed);
                var start = layout.rooms[0];
                return new Scenario { key = Floor, title = $"Act I floor, seed {state.seed}", state = state, dressing = layout.dressing, focus = new Rect(start.x, start.y, start.w, start.h) };
            }
            if (id == "t00_boar_and_bone") return new Scenario { key = Tavern, title = "The Boar and Bone", state = state, dressing = RoomCatalog.Dressing(id) };
            var outdoor = Wildlands.Has(id) ? new Rect?(Around(state)) : null;
            return new Scenario { key = id, title = TemplateOf(id).name, state = state, dressing = DressingOf(id), focus = outdoor };
        }

        public static Scenario Build(string key, long seed = 42, List<HeroSlot> party = null, int? level = null)
        {
            if (key == Tavern)
                return new Scenario { key = key, title = "The Boar and Bone", state = Encounters.BuildTavernState(seed, new EncounterOpts { party = party, level = level }), dressing = RoomCatalog.Dressing("t00_boar_and_bone") };
            if (key == Floor) return Contract(new FloorOptions { seed = seed, party = party, level = level ?? 1 });
            var room = TemplateOf(key);
            var built = Encounters.BuildEncounter(room, seed, new EncounterOpts { party = party, level = level });
            return new Scenario { key = key, title = room.name, state = built, dressing = DressingOf(key), focus = Wildlands.Has(key) ? new Rect?(Around(built)) : null };
        }

        /// <summary>A large board opens on the company, not on the whole map.</summary>
        static Rect Around(EngineState s)
        {
            var party = s.entities.Values.Where(e => e.faction == "party" && e.kind == "pc").ToList();
            float x = 0, y = 0;
            foreach (var e in party) { x += (float)e.pos.x + 0.5f; y += (float)e.pos.y + 0.5f; }
            if (party.Count > 0) { x /= party.Count; y /= party.Count; }
            return new Rect(x - 6, y - 8, 12, 12);
        }
    }
}
