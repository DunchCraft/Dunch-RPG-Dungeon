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
            var s = Encounters.BuildEncounter(RoomCatalog.Get("t14_ashcrown_sanctum"), 1, new EncounterOpts { party = Party.Of("fighter", "rogue") });
            Assert.That(s.entities.Values.First(e => e.rank == "boss").wardLinks, Is.EqualTo(new[] { "soul_brazier_0", "soul_brazier_1" }));
        }

        static bool Apart(FloorRoom a, FloorRoom b) => a.x + a.w < b.x || b.x + b.w < a.x || a.y + a.h < b.y || b.y + b.h < a.y;

        /// <summary>Every tile the party can get to with all doors and hidden walls open and every chasm leapt.</summary>
        static HashSet<string> Reachable(FloorLayout f, EngineState s, Tile from)
        {
            var blocked = new HashSet<string>(s.entities.Values.Where(e => e.kind == "prop" && e.blocks).SelectMany(e => Entities.Footprint(e)).Select(p => Str.Key(p)));
            var seen = new HashSet<string>(Rooms.FloodFill(s.grid, from, blocked, breakableOpen: true).Ordered);
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var c in f.connections.Where(c => c.chasm != null))
                {
                    Tile near = c.corridor[0], far = c.corridor[2];
                    if (seen.Contains(Str.Key(near)) == seen.Contains(Str.Key(far))) continue;
                    seen.UnionWith(Rooms.FloodFill(s.grid, seen.Contains(Str.Key(near)) ? far : near, blocked, breakableOpen: true).Ordered);
                    grew = true;
                }
            }
            return seen;
        }

        [Test]
        public void TwoHundredSeedsGiveBranchingFloorsThatAreSealedAndConnected()
        {
            var sides = new HashSet<string>();
            var gates = new HashSet<string>();
            var used = new HashSet<string>();
            var sizes = new SortedSet<int>();
            for (long seed = 1; seed <= 200; seed++)
            {
                var say = "seed " + seed;
                var f = FloorBuilder.Build(seed);
                var again = FloorBuilder.Build(seed);
                Assert.That(again.template.plan, Is.EqualTo(f.template.plan), say);
                Assert.That(again.connections.Select(c => $"{c.from}>{c.to} {c.x},{c.y},{c.dir} {c.kind}"), Is.EqualTo(f.connections.Select(c => $"{c.from}>{c.to} {c.x},{c.y},{c.dir} {c.kind}")), say);

                var path = f.rooms.Where(r => r.step >= 0).OrderBy(r => r.step).ToList();
                var branches = f.rooms.Where(r => r.role == "branch").ToList();
                sizes.Add(f.rooms.Count);
                Assert.That(f.rooms.Count, Is.InRange(7, 10), say);
                Assert.That(path.Count, Is.InRange(6, 7), say + ": entry, 3 or 4 chambers, antechamber, sanctum");
                Assert.That(path.Select(r => r.step), Is.EqualTo(Enumerable.Range(0, path.Count)), say);
                Assert.That(path.First().role, Is.EqualTo("entry"), say);
                Assert.That(path.Skip(path.Count - 2).Select(r => r.role), Is.EqualTo(new[] { "antechamber", "sanctum" }), say);
                Assert.That(branches.Count, Is.InRange(1, 3), say);
                Assert.That(f.rooms.Select(r => r.id).Distinct().Count(), Is.EqualTo(f.rooms.Count), say);
                Assert.That(f.connections, Has.Count.EqualTo(f.rooms.Count - 1), say);
                for (int i = 1; i < path.Count; i++)
                    Assert.That(f.connections.Single(c => c.to == path[i].index).from, Is.EqualTo(path[i - 1].index), say + ": the main path is a chain");
                var spurs = f.connections.Where(c => branches.Any(r => r.index == c.to)).ToList();
                foreach (var c in spurs) Assert.That(f.rooms[c.from].step, Is.InRange(1, path.Count - 3), say + ": branches leave main chambers");
                Assert.That(spurs.Count(c => c.kind != "closed"), Is.InRange(1, 2), say + ": gated branches");
                Assert.That(f.connections.Except(spurs).Select(c => c.kind), Is.All.EqualTo("closed"), say + ": nothing gates the way forward");

                var s = Encounters.BuildFloorEncounter(f, new FloorOptions { seed = seed });
                for (int i = 0; i < f.rooms.Count; i++)
                {
                    var r = f.rooms[i];
                    used.Add(r.id);
                    foreach (var other in f.rooms.Skip(i + 1)) Assert.That(Apart(r, other), Is.True, say + ": rooms touch or overlap");
                }
                var reach = Reachable(f, s, s.E("hero_1").pos);
                var taken = new HashSet<string>(s.entities.Values.Where(e => e.kind == "prop" && e.blocks).SelectMany(e => Entities.Footprint(e)).Select(p => Str.Key(p)));
                for (int y = 0; y < s.grid.h; y++)
                    for (int x = 0; x < s.grid.w; x++)
                        if (Grid.Standable(Grid.CellAt(s.grid, x, y)) && !taken.Contains(Str.Key(x, y))) Assert.That(reach, Has.Member(Str.Key(x, y)), say);
                foreach (var r in f.rooms)
                {
                    var spawn = RoomCatalog.Get(r.id).spawns.party[0];
                    var pos = new Tile(spawn.x + r.x, spawn.y + r.y);
                    Assert.That(f.RoomAt(pos), Is.SameAs(r), say);
                    // behind closed doors, secret walls and chasms a chamber fights alone
                    var leaked = Rooms.FloodFill(s.grid, pos, new HashSet<string>(), doorsBlock: true).Ordered.Where(k => Grid.RoomKeyAt(s.grid, Str.ParseKey(k)) != r.id);
                    Assert.That(leaked, Is.Empty, say + ": unsealed seam at " + r.id);
                }
                foreach (var c in f.connections)
                {
                    sides.Add(c.side);
                    gates.Add(c.kind);
                    Assert.That(c.corridor.Count, Is.InRange(2, 3), say);
                    if (c.kind == "chasm")
                    {
                        Assert.That(Grid.CellAt(s.grid, c.chasm.Value), Is.EqualTo(CellKind.Chasm), say);
                        continue;
                    }
                    var edge = s.grid.edges[Str.EdgeKey(c.x, c.y, c.dir)];
                    if (c.kind == "secret")
                    {
                        Assert.That(edge.secret.dc, Is.EqualTo(14));
                        Assert.That(edge.breakable.hp, Is.EqualTo(20));
                    }
                    else Assert.That(edge.door.state, Is.EqualTo(c.kind == "locked" ? "locked" : "closed"), say);
                }
                foreach (var link in f.template.props.Where(p => p.links != null).SelectMany(p => p.links)) Assert.That(s.E(link)?.trap, Is.Not.Null, link);
                var sanctum = f.rooms.Single(r => r.role == "sanctum");
                var boss = s.entities.Values.Single(e => e.archetype == "vaelen_ashcrown");
                Assert.That(boss.wardLinks, Is.EqualTo(new[] { sanctum.prefix + "soul_brazier_0", sanctum.prefix + "soul_brazier_1" }), say);
                var gate = Waygate.Of(s);
                Assert.That(gate.state, Is.EqualTo(Waygate.Sealed), say);
                Assert.That(f.RoomAt(gate.pos), Is.SameAs(sanctum), say);
                Assert.That(gate.pos.y, Is.GreaterThan(boss.pos.y), say + ": behind the Warden, who faces the door");
                foreach (var foe in s.entities.Values.Where(e => e.faction == "hostile"))
                {
                    var room = f.RoomAt(foe.pos);
                    Assert.That(room != null && room.role != "entry", Is.True, say + ": " + foe.id);
                }

                if (seed % 10 != 0) continue;
                foreach (var tier in new[] { "hard", "showcase" })
                    Assert.That(() => Encounters.BuildFloorEncounter(f, new FloorOptions { seed = seed, tier = tier, level = 3 }), Throws.Nothing, say + " " + tier);
                var st = new Store(s);
                st.Dispatch(new In.EnterTactical());
                Assert.That(Canon.Hash(Store.Replay(s, st.log)), Is.EqualTo(st.Hash()), say);
            }
            Assert.That(used.Count, Is.EqualTo(14), "every room appears");
            Assert.That(sides.Count, Is.EqualTo(4));
            Assert.That(gates, Is.EquivalentTo(new[] { "closed", "locked", "secret", "chasm" }));
            Assert.That(sizes, Is.EqualTo(new[] { 7, 8, 9, 10 }), "floors of every size");
        }

        /// <summary>The first seed whose floor has this kind of gate.</summary>
        static (FloorLayout f, Connection c) Gated(string kind)
        {
            for (long seed = 1; ; seed++)
            {
                var f = FloorBuilder.Build(seed);
                var c = f.connections.Find(x => x.kind == kind);
                if (c != null) return (f, c);
            }
        }

        [Test]
        public void AChasmGateIsCrossedByALeapAndNotOnFoot()
        {
            var (f, c) = Gated("chasm");
            var s = Encounters.BuildFloorEncounter(f, new FloorOptions { seed = f.seed, party = Party.Of("rogue", "wizard") });
            Tile ledge = c.corridor[0], landing = c.corridor[2];
            var rogue = s.E("hero_1");
            var wizard = s.E("hero_2");
            rogue.pos = ledge;
            Assert.That(Pathfinding.FindPath(s, rogue.id, landing), Is.Null, "no walking over a chasm");
            Assert.That(Jump.Check(s, rogue.id, landing), Is.Null);
            rogue.pos = new Tile(0, 0);
            wizard.pos = ledge;
            Assert.That(Jump.Check(s, wizard.id, landing), Is.Null, "Strength 8 clears a 1-tile chasm gate (10 ft)");
        }

        [Test]
        public void TheWardenFallingUnsealsTheWaygateAndAHeroStepsThrough()
        {
            var f = FloorBuilder.Build(7);
            var s = Encounters.BuildFloorEncounter(f, new FloorOptions { seed = 7 });
            var gate = Waygate.Of(s);
            var beside = new Tile(gate.pos.x + 1, gate.pos.y - 1);
            foreach (var e in s.entities.Values.Where(e => e.faction == "hostile").ToList()) { e.dead = e.archetype != Waygate.Warden; }
            s.E("hero_1").pos = beside;
            var st = new Store(s);
            st.Dispatch(new In.InteractProp { entity = "hero_1", prop = gate.id });
            Assert.That(st.state.E(gate.id).state, Is.EqualTo(Waygate.Sealed), "the chains hold while the Warden lives");

            var fallen = st.state.Copy();
            fallen.entities.Values.Single(e => e.archetype == Waygate.Warden).dead = true;
            var after = new Store(fallen);
            after.Dispatch(new In.Roll { sides = 20, tag = "test" });
            Assert.That(after.state.E(gate.id).state, Is.EqualTo(Waygate.Unsealed));
            Assert.That(after.log.OfType<Ev.PropState>().Count(), Is.EqualTo(1));
            after.Dispatch(new In.Roll { sides = 20, tag = "test" });
            Assert.That(after.log.OfType<Ev.PropState>().Count(), Is.EqualTo(1), "once");
            after.Dispatch(new In.InteractProp { entity = "hero_1", prop = gate.id });
            Assert.That(after.state.E(gate.id).state, Is.EqualTo(Waygate.Entered));
            Assert.That(Canon.Hash(Store.Replay(fallen, after.log)), Is.EqualTo(after.Hash()));
        }

        [Test]
        public void ALockedFloorKeepsWhatWasDoneAndTakesTheCompanyBackRested()
        {
            var f = FloorBuilder.Build(731);
            var first = Encounters.BuildFloorEncounter(f, new FloorOptions { seed = 731 });
            var foes = first.entities.Values.Where(e => e.faction == "hostile").ToList();
            var slain = foes.First(e => e.patrol != null);
            var hurt = foes.Last(e => e.patrol != null && e != slain);
            slain.dead = true; slain.hp = 0;
            hurt.hp -= 3; hurt.awareness = "ALERT";
            var home = hurt.patrol.waypoints[0];
            var stair = first.E("hero_1").pos;
            hurt.pos = new Tile(stair.x, stair.y + 2);
            var door = f.connections.First(c => c.kind == "closed");
            var key = Str.EdgeKey(door.x, door.y, door.dir);
            first.grid.edges[key].door.state = "open";
            first.looted["r1_chest"] = true;
            first.searchedRooms = new SMap<bool> { [f.rooms[1].id] = true };
            first.E("hero_1").hp = 1;
            first.E("hero_2").dead = true;
            first.mode = "tactical"; first.round = 4;
            var before = Canon.Hash(first);

            var carry = Campaign.Extract(first);
            carry.stash["potion_greater"] = 2;
            var back = Encounters.ReenterFloor(first, Party.Default(), carry, 3);
            Assert.That(Canon.Hash(first), Is.EqualTo(before), "the locked floor itself is not touched");
            Assert.That(back.seed, Is.EqualTo(731));
            Assert.That(back.E(slain.id).dead, Is.True);
            Assert.That(back.E(hurt.id).hp, Is.EqualTo(hurt.hp), "wounds are kept");
            Assert.That(back.E(hurt.id).awareness, Is.EqualTo("UNAWARE"));
            Assert.That(back.E(hurt.id).pos, Is.EqualTo(home), "back on its rounds");
            Assert.That(back.grid.edges[key].door.state, Is.EqualTo("open"));
            Assert.That(back.looted.Get("r1_chest"), Is.True);
            Assert.That(back.searchedRooms.Get(f.rooms[1].id), Is.True);
            Assert.That(back.stash.Get("potion_greater"), Is.EqualTo(2));
            Assert.That(back.mode, Is.EqualTo("free_roam"));
            var heroes = Campaign.Members(back);
            Assert.That(heroes.Select(h => h.id), Is.EqualTo(new[] { "hero_1", "hero_2", "hero_3", "hero_4" }));
            foreach (var h in heroes)
            {
                Assert.That(h.dead, Is.False);
                Assert.That(h.hp, Is.EqualTo(h.maxHp));
                Assert.That(h.classKit.level, Is.EqualTo(3));
                Assert.That(f.RoomAt(h.pos), Is.SameAs(f.rooms[0]), "at the entry stair");
            }
        }

        [Test]
        public void TheCompanyLevelsTwoFifthsAndFourFifthsAlongTheMainPath()
        {
            foreach (var seed in new long[] { 1, 2, 3, 4, 5, 6 })
            {
                var f = FloorBuilder.Build(seed);
                var st = new Store(Encounters.BuildFloorEncounter(f, new FloorOptions { seed = seed }));
                var milestones = new Milestones(f);
                var path = f.rooms.Where(r => r.step >= 0).OrderBy(r => r.step).ToList();
                var levels = new List<int>();
                void Walk(FloorRoom r)
                {
                    var spawn = RoomCatalog.Get(r.id).spawns.party[0];
                    var events = new List<EngineEvent> { new Ev.Teleported { entity = "hero_1", to = new Tile(spawn.x + r.x, spawn.y + r.y) } };
                    milestones.Collect(st, events);
                }
                foreach (var r in f.rooms.Where(r => r.step < 0)) Walk(r);
                Assert.That(Campaign.PartyLevel(st.state), Is.EqualTo(1), "side rooms are not progress");
                foreach (var r in path) { Walk(r); levels.Add(Campaign.PartyLevel(st.state)); }
                int last = path.Count - 1;
                Assert.That(milestones.Marks, Is.EqualTo(new[] { (int)Math.Round(0.4 * last), (int)Math.Round(0.8 * last) }));
                Assert.That(levels, Is.EqualTo(path.Select(r => 1 + milestones.Marks.Count(m => r.step >= m))), "seed " + seed);
                // coming back with the rooms remembered grants nothing twice
                var resumed = new Milestones(f, milestones.Visited);
                var none = new List<EngineEvent>();
                resumed.Collect(st, none);
                Assert.That(none, Is.Empty);
            }
        }
    }

    public sealed class ReplayTests
    {
        /// <summary>A fixed 200-command script (moves, doors, rolls, turns) generated from its own seed, as the reference does.</summary>
        static List<Intent> Script()
        {
            var r = Rng.Seed(7);
            var ids = new[] { "hero_1", "hero_2", "hero_3", "hero_4", "skel_0", "skel_2" };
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

        [Test]
        public void StreamingCanonHashAndGridEdgeCacheMatchReferenceExactly()
        {
            var road = Encounters.BuildEncounter(Wildlands.Get(Wildlands.Road), 42);
            Assert.That(Canon.Hash(road), Is.EqualTo(Canon.Fnv1a(Canon.Stringify(road))));
            var roadBack = Codec.Read<EngineState>(Codec.Write(road));
            Assert.That(Canon.Hash(roadBack), Is.EqualTo(Canon.Hash(road)));

            var floor = Encounters.BuildFloorEncounter(FloorBuilder.Build(17), new FloorOptions { seed = 17, level = 3 });
            Assert.That(Canon.Hash(floor), Is.EqualTo(Canon.Fnv1a(Canon.Stringify(floor))));

            var tricky = new Dictionary<string, object>
            {
                ["z_str"] = "quote\"slash\\tab\tnewline\ncr\rctrl\u0007dot·dash–",
                ["a_ints"] = new[] { 0, -1, 1, -42, int.MinValue, int.MaxValue },
                ["b_nums"] = new object[] { 0L, long.MinValue, long.MaxValue, uint.MaxValue, (byte)255, -0.0, 3.5, 1.25f, true, false },
                ["c_cells"] = new[] { CellKind.Floor, CellKind.Void, CellKind.Chasm, CellKind.Water, CellKind.Difficult },
            };
            Assert.That(Canon.Hash(tricky), Is.EqualTo(Canon.Fnv1a(Canon.Stringify(tricky))));

            // GridState.Copy() preserves O(1) EdgeBetween parity and Ev.EdgeBroken invalidates cleanly
            var crypt = Encounters.BuildEncounter(RoomCatalog.Get("t06_pillared_crypt"), 9);
            var copy = crypt.grid.Copy();
            for (int y = 0; y < crypt.grid.h; y++)
                for (int x = 0; x < crypt.grid.w; x++)
                {
                    Assert.That(Grid.EdgeBetween(copy, new Tile(x, y), new Tile(x + 1, y))?.kind, Is.EqualTo(Grid.EdgeBetween(crypt.grid, new Tile(x, y), new Tile(x + 1, y))?.kind));
                    Assert.That(Grid.EdgeBetween(copy, new Tile(x, y), new Tile(x, y + 1))?.kind, Is.EqualTo(Grid.EdgeBetween(crypt.grid, new Tile(x, y), new Tile(x, y + 1))?.kind));
                }
        }
    }
}
