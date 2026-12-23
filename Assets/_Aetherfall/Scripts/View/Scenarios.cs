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

        public static IReadOnlyList<string> Keys => new[] { Tavern, Floor }.Concat(RoomCatalog.Ids).ToList();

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
            return new Scenario { key = id, title = RoomCatalog.Get(id).name, state = state, dressing = RoomCatalog.Dressing(id) };
        }

        public static Scenario Build(string key, long seed = 42)
        {
            if (key == Tavern)
                return new Scenario { key = key, title = "The Boar and Bone", state = Encounters.BuildTavernState(seed), dressing = RoomCatalog.Dressing("t00_boar_and_bone") };
            if (key == Floor) return Contract(new FloorOptions { seed = seed });
            var room = RoomCatalog.Get(key);
            return new Scenario { key = key, title = room.name, state = Encounters.BuildEncounter(room, seed), dressing = RoomCatalog.Dressing(key) };
        }
    }
}
