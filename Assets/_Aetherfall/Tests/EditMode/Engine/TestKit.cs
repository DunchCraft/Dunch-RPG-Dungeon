using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using NUnit.Framework;

namespace Aetherfall.Tests.EditMode
{
    /// <summary>Small boards for rule tests, mirroring the reference's test helpers.</summary>
    static class TestKit
    {
        public static string[] Open(int w, int h = 3) => Enumerable.Repeat(new string('.', w), h).ToArray();

        public static EngineState Arena(string[] plan, IEnumerable<Entity> entities, string ambient = "bright", IEnumerable<TemplateEdge> edges = null, long seed = 7) =>
            Store.CreateState(seed, Grid.FromPlan(plan, edges), entities, ambient);

        public static Store Hall(params Entity[] entities) => new Store(Arena(Open(14), entities));

        public static Entity Hero(string cls, double x, double y, Action<Entity> change = null)
        {
            var e = Creatures.Pc(cls, new Tile(x, y));
            e.light = null;
            change?.Invoke(e);
            return e;
        }

        public static Entity Skeleton(string id, double x, double y, int facing, Action<Entity> change = null)
        {
            var e = Creatures.Skeleton(id, new Tile(x, y), false, facing);
            change?.Invoke(e);
            return e;
        }

        public static Entity Foe(string kind, string id, double x, double y, int facing = 4, Action<Entity> change = null)
        {
            var e = Creatures.Enemy(kind, id, new Tile(x, y), facing);
            change?.Invoke(e);
            return e;
        }

        public static Entity Prop(string id, string asset, double x, double y, params string[] tags) =>
            Entities.MakeProp(new PropDef { id = id, asset = asset, pos = new Tile(x, y), tags = tags.ToList() });

        public static Entity Plate(string id, double x, double y, int detectDC, int noise = 6) => Entities.MakeProp(new PropDef
        {
            id = id, asset = "trap_spikes", pos = new Tile(x, y), tags = new List<string> { "trap", "pressure_plate" },
            trap = new TrapSpec { kind = "spikes", detectDC = detectDC, saveDC = 13, damage = new Dice(1, 4), armed = true, noise = noise },
        });

        /// <summary>Put a state straight into combat with a fixed initiative order.</summary>
        public static EngineState InCombat(EngineState s, params string[] order)
        {
            s.mode = "tactical";
            s.round = 1;
            s.initiative = order.Select((id, i) => new InitEntry { id = id, total = 20 - i, dex = 10 }).ToList();
            foreach (var id in order)
            {
                s.turn.res[id] = Resources.Fresh();
                if (s.E(id).faction == "hostile") s.E(id).awareness = "ALERT";
            }
            var first = order[0];
            s.turn.active = first;
            s.turn.moveLeft[first] = s.E(first).move ?? 6;
            s.turn.diagParity[first] = 0;
            return s;
        }

        public static List<T> Of<T>(this IEnumerable<EngineEvent> events) where T : EngineEvent => events.OfType<T>().ToList();

        public static List<EngineEvent> Move(this Store st, string id, double x, double y) => st.Dispatch(new In.Move { entity = id, to = new Tile(x, y) });

        public static void AssertReplays(Store st) =>
            Assert.That(Canon.Hash(Store.Replay(st.SnapshotAt(0), st.log)), Is.EqualTo(st.Hash()), "replaying the log from the start must give the same state");
    }
}
