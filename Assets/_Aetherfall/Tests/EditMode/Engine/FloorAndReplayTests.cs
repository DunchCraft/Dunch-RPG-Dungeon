// The authored rooms, seeds 1 to 50 of the floor builder, and replay parity.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    public sealed class FloorTests
    {
        [Test]
        public void TheFourteenAuthoredRoomsAreSound()
        {
            var rooms = RoomCatalog.All();
            Assert.That(rooms.Select(r => r.id).Distinct().Count(), Is.EqualTo(14));
            foreach (var t in rooms) Assert.That(Rooms.Check(t), Is.Empty, t.id);
        }

        [Test]
        public void EveryAssetNamedByARoomWasForged()
        {
            var catalog = (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText("Assets/_Aetherfall/Art/asset-catalog.json"))["assets"];
            var assets = RoomCatalog.Ids.SelectMany(id => RoomCatalog.Get(id).props.Select(p => p.asset).Concat(RoomCatalog.Dressing(id).items.Select(d => d.asset)))
                .Where(a => a != null).Distinct().ToList();
            Assert.That(assets, Is.Not.Empty);
            Assert.That(assets.Where(a => catalog[a] == null), Is.Empty);
        }

        [Test]
        public void TheStandaloneSanctumKeepsItsWardEvenWithTwoAdventurers()
        {
            var s = Encounters.BuildEncounter(RoomCatalog.Get("t14_ashcrown_sanctum"), 1, new EncounterOpts { partyMode = "solo_duo" });
            Assert.That(s.entities.Values.First(e => e.rank == "boss").wardLinks, Is.EqualTo(new[] { "soul_brazier_0", "soul_brazier_1" }));
        }

        [Test]
        public void SeedsOneThroughFiftyGiveSealedTraversableReplayableFloors()
        {
            var sides = new HashSet<string>();
            var gates = new HashSet<string>();
            var used = new HashSet<string>();
            for (long seed = 1; seed <= 50; seed++)
            {
                var f = FloorBuilder.Build(seed);
                var t = f.template;
                Assert.That(f.rooms.Select(r => r.role), Is.EqualTo(new[] { "entry", "main", "main", "main", "branch", "antechamber", "sanctum" }), "seed " + seed);
                Assert.That(f.rooms.Select(r => r.id).Distinct().Count(), Is.EqualTo(7));
                Assert.That(f.connections, Has.Count.EqualTo(6));
                Assert.That(Rooms.Check(t), Is.Empty, "seed " + seed);

                var s = Encounters.BuildEncounter(t, seed);
                Assert.That(Canon.Hash(Encounters.BuildEncounter(FloorBuilder.Build(seed).template, seed)), Is.EqualTo(Canon.Hash(s)), "seed " + seed + " is deterministic");

                var blocked = new HashSet<string>(s.entities.Values.Where(e => e.kind == "prop" && e.blocks).SelectMany(e => Entities.Footprint(e)).Select(p => Str.Key(p)));
                var reachable = new HashSet<string>(Rooms.FloodFill(s.grid, s.E("fighter").pos, blocked, breakableOpen: true).Ordered);
                for (int i = 0; i < f.rooms.Count; i++)
                {
                    var r = f.rooms[i];
                    used.Add(r.id);
                    foreach (var b in f.rooms.Skip(i + 1))
                        Assert.That(r.x + r.w <= b.x || b.x + b.w <= r.x || r.y + r.h <= b.y || b.y + b.h <= r.y, Is.True, "rooms overlap, seed " + seed);
                    var spawn = RoomCatalog.Get(r.id).spawns.party[0];
                    var pos = new Tile(spawn.x + r.x, spawn.y + r.y);
                    Assert.That(f.RoomAt(pos), Is.SameAs(r));
                    Assert.That(reachable, Has.Member(Str.Key(pos)), "seed " + seed + " " + r.id);
                    var leaked = Rooms.FloodFill(s.grid, pos, new HashSet<string>(), doorsBlock: true).Ordered.Where(k => f.RoomAt(Str.ParseKey(k)) != r);
                    Assert.That(leaked, Is.Empty, "unsealed seam, seed " + seed);
                }
                foreach (var c in f.connections)
                {
                    sides.Add(c.side);
                    gates.Add(c.kind);
                    var edge = s.grid.edges[Str.EdgeKey(c.x, c.y, c.dir)];
                    if (c.kind == "secret")
                    {
                        Assert.That(edge.secret.dc, Is.EqualTo(14));
                        Assert.That(edge.breakable.hp, Is.EqualTo(20));
                    }
                    else Assert.That(edge.door.state, Is.EqualTo(c.kind == "locked" ? "locked" : "closed"));
                }
                foreach (var link in t.props.Where(p => p.links != null).SelectMany(p => p.links)) Assert.That(s.E(link)?.trap, Is.Not.Null, link);
                var boss = s.entities.Values.First(e => e.rank == "boss");
                Assert.That(boss.wardLinks, Is.EqualTo(new[] { "r6_soul_brazier_0", "r6_soul_brazier_1" }));
                Assert.That(boss.wardLinks.Select(id => s.E(id).hp), Is.All.EqualTo(16));

                var st = new Store(s);
                st.Dispatch(new In.EnterTactical());
                Assert.That(st.state.initiative.Select(i => i.id).OrderBy(x => x, StringComparer.Ordinal), Is.EqualTo(new[] { "cleric", "fighter", "rogue", "wizard" }));
                Assert.That(Canon.Hash(Store.Replay(s, st.log)), Is.EqualTo(st.Hash()));
            }
            Assert.That(used.Count, Is.EqualTo(14), "every room appears");
            Assert.That(sides.Count, Is.EqualTo(4));
            Assert.That(gates.Count, Is.EqualTo(3));
        }
    }

    public sealed class ReplayTests
    {
        /// <summary>A fixed 200-command script (moves, doors, rolls, turns) generated from its own seed, as the reference does.</summary>
        static List<Intent> Script()
        {
            var r = Rng.Seed(7);
            var ids = new[] { "fighter", "rogue", "wizard", "cleric", "skel_0", "skel_2" };
            var script = new List<Intent>();
            for (int i = 0; i < 200; i++)
            {
                double k = Rng.Next(r);
                var id = ids[Rng.Int(r, 0, ids.Length - 1)];
                if (k < 0.45) script.Add(new In.Move { entity = id, to = new Tile(Rng.Int(r, 0, 11), Rng.Int(r, 0, 13)) });
                else if (k < 0.6) script.Add(new In.ToggleDoor { x = 5, y = 2, dir = "S", via = "magic" });
                else if (k < 0.65) script.Add(new In.SetDoor { x = 6, y = 2, dir = "S", state = Rng.Next(r) < 0.5 ? "open" : "locked" });
                else if (k < 0.85) script.Add(new In.Roll { sides = 20, tag = "test" });
                else if (k < 0.95) script.Add(new In.StartTurn { entity = id });
                else script.Add(new In.EndTurn());
            }
            return script;
        }

        static Store Play(long seed)
        {
            var st = new Store(Encounters.BuildEncounter(RoomCatalog.Get("t06_pillared_crypt"), seed));
            foreach (var intent in Script()) st.Dispatch(intent);
            return st;
        }

        static string Rolls(Store st) => string.Join(",", st.log.OfType<Ev.Rolled>().Select(e => e.value));

        [Test]
        public void SameSeedAndIntentsGiveTheSameStateAndAnotherSeedOtherDice()
        {
            var a = Play(42);
            var b = Play(42);
            Assert.That(a.log.Count, Is.GreaterThanOrEqualTo(200));
            Assert.That(b.Hash(), Is.EqualTo(a.Hash()));
            Assert.That(b.log.Select(Canon.Stringify), Is.EqualTo(a.log.Select(Canon.Stringify)));
            Assert.That(Rolls(Play(43)), Is.Not.EqualTo(Rolls(a)));
        }

        [Test]
        public void ReplayFromTheStartOrFromASnapshotReproducesTheHash()
        {
            var st = Play(42);
            AssertReplays(st);
            Assert.That(st.snapshots.ContainsKey(100), Is.True);
            Assert.That(st.snapshots.Keys.All(k => k % Store.SnapshotEvery == 0), Is.True);
            Assert.That(Canon.Hash(Store.Replay(st.SnapshotAt(100), st.log.Where(e => e.seq > 100))), Is.EqualTo(st.Hash()));
        }

        [Test]
        public void AnEventOutOfOrderIsRejected()
        {
            var st = Play(42);
            Assert.That(() => Store.Replay(st.SnapshotAt(0), new[] { st.log[3] }), Throws.Exception);
        }
    }
}
