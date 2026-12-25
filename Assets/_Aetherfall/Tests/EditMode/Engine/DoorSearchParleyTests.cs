// Doors are worked from the doorway, a chamber is searched once, wary guards call out, and a leader speaks for his band.
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    public sealed class DoorTests
    {
        static TemplateEdge Door(int x, string state) =>
            new TemplateEdge { x = x, y = 0, dir = "S", kind = "door", door = new DoorInfo { state = state, lockDC = 14 } };

        // a double door on the seam below row 0 at x 2..3, and a single one at x 6
        static Store Make(double x, double y, string state = "closed") =>
            new Store(Arena(Open(8), new[] { Hero("fighter", x, y) }, "dark", new[] { Door(2, state), Door(3, state), Door(6, state) }, 3));

        static EngineEvent Toggle(Store st, int x = 6, string via = null) => st.Dispatch(new In.ToggleDoor { entity = "fighter", x = x, y = 0, dir = "S", via = via })[0];
        static void Refused(EngineEvent e, string reason) => Assert.That((e as Ev.Rejected)?.reason, Is.EqualTo(reason));

        [Test]
        public void NeedsAThresholdTile()
        {
            Assert.That(Toggle(Make(6, 0)), Is.TypeOf<Ev.Door>());
            Assert.That(Toggle(Make(6, 1)), Is.TypeOf<Ev.Door>());
            foreach (var (x, y) in new[] { (6, 2), (5, 0), (7, 1), (0, 0) }) Refused(Toggle(Make(x, y)), "Move to the doorway first");
        }

        [Test]
        public void EitherLeafOfADoubleDoorCountsButNotANeighbourOfASingleOne()
        {
            Assert.That(Toggle(Make(3, 1), 2), Is.TypeOf<Ev.Door>());
            Assert.That(Toggle(Make(2, 0), 3), Is.TypeOf<Ev.Door>());
            Assert.That(Toggle(Make(4, 1), 2), Is.TypeOf<Ev.Rejected>());
            Assert.That(Grid.AtDoorway(Make(0, 0).state.grid, new Tile(3, 0), 2, 0, "S"), Is.True);
        }

        [Test]
        public void MagicAndRangedReachFurtherThanAHand()
        {
            EngineEvent Unlock(Store st, string via = null) => st.Dispatch(new In.UnlockDoor { entity = "fighter", x = 6, y = 0, dir = "S", method = "pick", via = via })[0];
            Refused(Unlock(Make(6, 2, "locked")), "Move to the doorway first");
            Assert.That(Unlock(Make(6, 1, "locked")), Is.TypeOf<Ev.CheckRolled>());
            Assert.That(Unlock(Make(0, 2, "locked"), "ranged"), Is.TypeOf<Ev.CheckRolled>());
            foreach (var via in new[] { "magic", "ranged" }) Assert.That(Toggle(Make(0, 2), 6, via), Is.TypeOf<Ev.Door>(), via);
            Assert.That(Toggle(Make(0, 2), 6, "hand"), Is.TypeOf<Ev.Rejected>());
        }

        [Test]
        public void WithoutANamedHeroWhoeverStandsThereDoesItAndInCombatOnlyTheActiveOne()
        {
            var unnamed = new In.ToggleDoor { x = 6, y = 0, dir = "S" };
            Assert.That(Make(6, 1).Dispatch(unnamed)[0], Is.TypeOf<Ev.Door>());
            Assert.That(Make(0, 0).Dispatch(unnamed)[0], Is.TypeOf<Ev.Rejected>());
            var st = Make(6, 1);
            st.state.mode = "tactical";
            st.state.turn.active = "someone";
            Refused(Toggle(st), "Not your turn");
            st.state.turn.active = "fighter";
            st.state.turn.res["fighter"] = Resources.Fresh();
            Assert.That(Toggle(st), Is.TypeOf<Ev.Door>());
        }
    }

    public sealed class SearchTests
    {
        static void Sharp(Entity e) { e.stats = new Abilities(10, 10, 10, 30, 40, 10); e.skills = new SMap<string> { { "perception", "expert" } }; }
        static void Dull(Entity e) { e.stats = new Abilities(10, 10, 10, 1, 1, 10); e.skills = new SMap<string>(); }

        static Store Make(System.Action<Entity> wits, params Entity[] extra)
        {
            var wall = new TemplateEdge { x = 4, y = 1, dir = "E", kind = "wall", secret = new SecretInfo { dc = 14, found = false } };
            return new Store(Arena(Open(14), new[] { Hero("fighter", 2, 1, wits) }.Concat(extra), "bright", new[] { wall }));
        }

        static System.Collections.Generic.List<EngineEvent> Search(Store st, string actor = "fighter", string focus = null, string target = null) =>
            st.Dispatch(new In.ResolveStunt { actor = actor, prompt = "search the room", stuntKey = "sensory_check", focus = focus, target = target });

        [Test]
        public void OneRollRevealsWhatItBeatsWithinSixTiles()
        {
            var st = Make(Sharp, Plate("plate_3", 3, 1, 13), Plate("plate_12", 12, 1, 13));
            var events = Search(st);
            Assert.That(events.Of<Ev.CheckRolled>(), Has.Count.EqualTo(1));
            Assert.That(events.Of<Ev.TrapRevealed>().Select(e => e.trap), Is.EqualTo(new[] { "plate_3" }));
            Assert.That(events.Of<Ev.EdgeRevealed>(), Has.Count.EqualTo(1));
            AssertReplays(st);
        }

        [Test]
        public void APoorRollStillUsesTheSearchUpForEveryone()
        {
            var st = Make(Dull, Plate("plate_3", 3, 1, 25), Hero("rogue", 1, 1));
            Search(st);
            Assert.That(st.state.E("plate_3").trap.revealed, Is.False);
            var again = Search(st, "rogue");
            Assert.That(again, Has.Count.EqualTo(1));
            Assert.That((again[0] as Ev.Rejected)?.reason, Is.EqualTo("This chamber has already been searched."));
        }

        [Test]
        public void LookingAtAChestExposesAMimicWithoutABiteAndCannotBeRepeated()
        {
            var st = Make(Sharp, Foe("treasure_mimic", "box", 6, 1));
            var events = Search(st, focus: "chest", target: "box");
            Assert.That(events.Select(e => e.type), Has.Member("REVEALED"));
            Assert.That(events.Select(e => e.type), Has.No.Member("ATTACKED").And.No.Member("DAMAGED"));
            Assert.That(st.state.mode, Is.EqualTo("tactical"));

            var miss = Make(Dull, Foe("treasure_mimic", "box", 6, 1));
            Assert.That(Search(miss, focus: "chest", target: "box").Select(e => e.type), Has.No.Member("REVEALED"));
            Assert.That((Search(miss, focus: "chest", target: "box")[0] as Ev.Rejected)?.reason, Is.EqualTo("The chest has already been checked."));
            Assert.That(Search(miss)[0], Is.TypeOf<Ev.CheckRolled>(), "the room search is still there");
        }

        /// <summary>A stunt aimed at a prop that is not in the room is refused before any die is rolled.</summary>
        [Test]
        public void APhantomPropCostsNoDice()
        {
            var st = Make(Sharp);
            var before = st.state.rng.s;
            var events = st.Dispatch(new In.ResolveStunt { actor = "fighter", prompt = "drop the chandelier", stuntKey = "drop_prop", target = "chandelier" });
            Assert.That(events.Single(), Is.TypeOf<Ev.Rejected>());
            Assert.That(st.state.rng.s, Is.EqualTo(before));
        }

        [Test]
        public void KnowsWhichChamberItIsInOnStitchedAndSeededFloors()
        {
            var mini = Encounters.BuildMiniDungeon(RoomCatalog.Get("t04_guardhouse_barracks"), RoomCatalog.Get("t06_pillared_crypt"), 1).state;
            Assert.That(Grid.RoomKeyAt(mini.grid, new Tile(3, 3)), Is.EqualTo("t04_guardhouse_barracks"));
            Assert.That(Grid.RoomKeyAt(mini.grid, new Tile(6, 18)), Is.EqualTo("t06_pillared_crypt"));
            var layout = FloorBuilder.Build(42);
            var st = new Store(Encounters.BuildFloorEncounter(layout, new FloorOptions { level = 1, seed = 42 }));
            // every chamber has its box, and the passages count as part of one or another
            Assert.That(st.state.grid.rooms.Select(r => r.id).Distinct(), Is.EquivalentTo(layout.rooms.Select(r => r.id)));
            Search(st, "hero_1");
            Assert.That(st.state.searchedRooms.Keys, Is.EqualTo(new[] { layout.rooms[0].id }));
        }
    }

    public sealed class ParleyTruceTests
    {
        static Entity Priest(double x = 1, int facing = 2, System.Action<Entity> change = null) => Foe("cult_cinder_priest", "priest", x, 1, facing, change);
        static void Leave(Store st) => st.Dispatch(new In.ParleyAction { entity = "fighter", approach = "leave" });

        [Test]
        public void FirstSightHaltsTheHeroAndTheSecondTrespassIsAFight()
        {
            var st = Hall(Priest(), Hero("fighter", 12, 1));
            var events = st.Move("fighter", 4, 1);
            Assert.That(st.state.mode, Is.EqualTo("free_roam"));
            Assert.That(events.Of<Ev.Moved>().Last().stoppedEarly, Is.EqualTo("challenged"));
            Assert.That(events.Of<Ev.NpcChallenged>().Single().entity, Is.EqualTo("priest"));
            Assert.That(st.state.parley.npcId, Is.EqualTo("priest"));
            Assert.That(st.state.E("fighter").pos.x, Is.EqualTo(9), "eight tiles: talking range, not the far edge of his sight");
            Leave(st);
            Assert.That(st.state.mode, Is.EqualTo("free_roam"));
            st.Move("fighter", 7, 1);
            Assert.That(st.state.mode, Is.EqualTo("tactical"));
            Assert.That(st.state.E("priest").awareness, Is.EqualTo("ALERT"));
            AssertReplays(st);
        }

        [Test]
        public void AGuardWhoWalksIntoThePartyOnPatrolCallsOutToo()
        {
            var st = Hall(Priest(12, 6, e => e.patrol = new Patrol { waypoints = { new Tile(12, 1), new Tile(4, 1) }, index = 1 }), Hero("fighter", 2, 1));
            for (int i = 0; i < 6 && st.state.parley == null; i++) st.Dispatch(new In.AdvanceWorldBeat());
            Assert.That(st.state.parley?.npcId, Is.EqualTo("priest"));
            Assert.That(st.state.mode, Is.EqualTo("free_roam"));
        }

        [Test]
        public void NoChallengeFromTheWoundedOrTheMindless()
        {
            EngineState Go(Entity watcher)
            {
                var st = Hall(watcher, Hero("fighter", 12, 1));
                st.Move("fighter", 4, 1);
                return st.state;
            }
            Assert.That(Go(Priest(change: e => e.hp = 5)).mode, Is.EqualTo("tactical"));
            Assert.That(Go(Foe("bone_thrall", "thrall", 1, 1, 2)).mode, Is.EqualTo("tactical"));
        }

        [Test]
        public void UndeadBesideAWillingTalkerHoldUntilHeHasCalledOutOnce()
        {
            var st = Hall(Priest(), Foe("bone_thrall", "thrall", 4, 0, 2), Hero("fighter", 8, 1));
            st.Move("fighter", 6, 1);
            Assert.That(st.state.parley?.npcId, Is.EqualTo("priest"));
            Assert.That(st.state.mode, Is.EqualTo("free_roam"));
            Leave(st);
            st.Move("fighter", 6, 2);
            Assert.That(st.state.mode, Is.EqualTo("tactical"));
        }

        [Test]
        public void WhileTheyTalkThePatrolsInThatChamberHoldStill()
        {
            // the walker heads away from the hero, who stands behind the priest's back
            Store Make() => Hall(Priest(5, 6), Foe("bone_thrall", "walker", 10, 2, 2, e => e.patrol = new Patrol { waypoints = { new Tile(10, 2), new Tile(13, 2) }, index = 1 }),
                Hero("fighter", 7, 0));
            var idle = Make();
            idle.Dispatch(new In.AdvanceWorldBeat());
            Assert.That(idle.state.E("walker").pos, Is.Not.EqualTo(new Tile(10, 2)), "it walks when nobody is talking");
            var talking = Make();
            talking.Dispatch(new In.StartParley { entity = "fighter", target = "priest" });
            Assert.That(talking.state.parley, Is.Not.Null);
            talking.Dispatch(new In.AdvanceWorldBeat());
            Assert.That(talking.state.E("walker").pos, Is.EqualTo(new Tile(10, 2)));
            Assert.That(talking.state.mode, Is.EqualTo("free_roam"));
        }

        [Test]
        public void WhileTheyTalkTheOtherGuardsOfThatChamberDoNotStartAFightBySight()
        {
            Store Make() => Hall(Priest(1, 6), Foe("bone_thrall", "other", 13, 1, 6), Hero("fighter", 3, 0));
            // alone, the thrall starts the fight; beside a talker who has not yet spoken, the talker would call out for it
            var walking = Hall(Foe("bone_thrall", "other", 13, 1, 6), Hero("fighter", 3, 0));
            walking.Move("fighter", 8, 0);
            Assert.That(walking.state.mode, Is.EqualTo("tactical"), "the thrall is looking this way");
            var talking = Make();
            talking.Dispatch(new In.StartParley { entity = "fighter", target = "priest" });
            talking.Move("fighter", 8, 0);
            Assert.That(talking.state.parley, Is.Not.Null);
            Assert.That(talking.state.mode, Is.EqualTo("free_roam"));
        }

        static Store Band(params Entity[] band)
        {
            var hero = Hero("fighter", 5, 1, e => e.stats = new Abilities(20, 10, 10, 10, 10, 40));
            return new Store(Arena(Open(16), new[] { hero }.Concat(band)));
        }

        /// <summary>Talk until he stands down (the hero is very persuasive).</summary>
        static void Win(Store st, string npc)
        {
            st.Dispatch(new In.StartParley { entity = "fighter", target = npc });
            for (int i = 0; i < 6 && st.state.parley != null; i++) st.Dispatch(new In.ParleyAction { entity = "fighter", approach = "persuade" });
            Assert.That(st.state.E(npc).persona.resolved, Is.EqualTo("stood_down"));
        }

        static string Sides(Store st) => string.Join(" ", st.state.entities.Values.Where(e => e.kind == "monster").Select(e => e.id + ":" + e.faction));

        [Test]
        public void HisUndeadLowerTheirBladesWithHim()
        {
            var st = Band(Foe("cult_initiate", "boss", 8, 1, 6), Foe("bone_thrall", "a", 10, 0, 6), Foe("ossuary_shield_guard", "b", 11, 2, 6));
            Win(st, "boss");
            Assert.That(Sides(st), Is.EqualTo("a:neutral b:neutral boss:neutral"));
            st.Move("fighter", 14, 1);
            Assert.That(st.state.E("fighter").pos.x, Is.EqualTo(14));
            Assert.That(st.state.mode, Is.EqualTo("free_roam"));
            AssertReplays(st);
        }

        [Test]
        public void AnUnderlingSpeaksOnlyForHimselfWhileHisSuperiorStands()
        {
            Store Make() => Band(Foe("cult_cinder_priest", "priest", 8, 1, 6), Foe("cult_initiate", "novice", 7, 0, 6), Foe("bone_thrall", "bones", 10, 2, 6));
            var low = Make();
            Assert.That(Parley.Followers(low.state, "novice"), Is.Empty);
            Win(low, "novice");
            Assert.That(Sides(low), Is.EqualTo("bones:hostile novice:neutral priest:hostile"));
            var high = Make();
            Win(high, "priest");
            Assert.That(Sides(high), Is.EqualTo("bones:neutral novice:neutral priest:neutral"));
        }

        [Test]
        public void AttackingAnyOfThemBreaksTheTruceForAll()
        {
            var st = Band(Foe("cult_initiate", "boss", 8, 1, 6), Foe("bone_thrall", "a", 10, 1, 6), Foe("bone_thrall", "b", 13, 1, 6));
            Win(st, "boss");
            st.Move("fighter", 9, 0);
            st.Dispatch(new In.Attack { entity = "fighter", target = "a" });
            Assert.That(st.state.E("boss").faction, Is.EqualTo("hostile"));
            Assert.That(st.state.E("b").faction, Is.EqualTo("hostile"));
            Assert.That(st.state.mode, Is.EqualTo("tactical"));
            Assert.That(st.state.E("b").awareness, Is.EqualTo("ALERT"));
            Assert.That(st.state.initiative.Select(i => i.id), Is.SupersetOf(new[] { "boss", "b" }));
            AssertReplays(st);
        }

        [Test]
        public void ReallyHappensInTheShippedRoomsThatHaveATalker([Values("t04_guardhouse_barracks", "t07_ashen_shrine", "t13_wardens_antechamber")] string id)
        {
            var st = new Store(Encounters.BuildEncounter(RoomCatalog.Get(id), 3));
            var speaker = st.state.entities.Values.First(e => e.persona != null).pos;
            foreach (var (dx, dy) in new[] { (2, 0), (-2, 0), (0, 2), (0, -2), (1, 0), (0, 1), (-1, 0), (0, -1) })
                if (st.state.mode == "free_roam" && st.state.parley == null) st.Move("hero_1", speaker.x + dx, speaker.y + dy);
            Assert.That(st.state.mode, Is.EqualTo("free_roam"));
            Assert.That(st.state.parley, Is.Not.Null);
        }
    }
}
