using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    /// <summary>The quiet way a talked-round wandering band marks toward a camp.</summary>
    public sealed class TrailsTests
    {
        static EngineState Road(long seed) =>
            Encounters.BuildEncounter(Wildlands.Get(Wildlands.Road), seed, new EncounterOpts { party = Party.Of("fighter", "rogue", "cleric", "wizard") });

        static List<Entity> Stones(EngineState s) => s.entities.Values.Where(e => e.tags.Contains(Trails.Tag))
            .OrderBy(e => int.Parse(e.id.Substring(e.id.LastIndexOf('_') + 1))).ToList();

        static bool Wanders(Entity e) => Bands.Of(e)?.StartsWith(Bands.WanderPrefix) == true;
        static bool Camps(Entity e) => Bands.Of(e)?.StartsWith(Bands.CampPrefix) == true;

        /// <summary>One hero walked up to a wandering band's chief and talking; a neutral chief needs only one good line.</summary>
        static Store Talking(string chiefId, long roll, int patience)
        {
            var s = Road(42);
            var chief = s.E(chiefId);
            var hero = s.E("hero_1");
            foreach (var (dx, dy) in new[] { (-3, 0), (3, 0), (0, -3), (0, 3), (-2, -2), (2, 2) })
            {
                var at = Pathfinding.NearestStand(s, hero.id, new Tile(chief.pos.x + dx, chief.pos.y + dy), 1);
                if (at == null) continue;
                hero.pos = at.Value;
                if (Parley.Participants(s, chief.id).Contains(hero.id)) break;
            }
            chief.persona.disposition = "neutral";
            chief.persona.patience = chief.persona.maxPatience = patience;
            s.rng = Rng.Seed(roll);
            var store = new Store(s);
            store.Dispatch(new In.StartParley { entity = hero.id, target = chief.id });
            Assert.That(store.state.parley, Is.Not.Null, "they would not talk");
            return store;
        }

        static List<string> Talkers() =>
            Road(42).entities.Values.Where(e => Wanders(e) && e.tags.Contains(Bands.Leader) && e.persona != null).Select(e => e.id).ToList();

        /// <summary>The first talk on the road that comes out as asked.</summary>
        static (Store store, string chief) Talk(bool lands, int patience, System.Func<EngineState, bool> also = null)
        {
            foreach (var chief in Talkers())
                for (long roll = 1; roll <= 40; roll++)
                {
                    var store = Talking(chief, roll, patience);
                    store.Dispatch(new In.ParleyAction { entity = "hero_1", approach = "persuade" });
                    var check = store.log.OfType<Ev.CheckRolled>().Last().check;
                    if (check.Passed != lands) continue;
                    if (also == null || also(store.state)) return (store, chief);
                    break; // the roll does not change where the stones go
                }
            Assert.Fail("no talk came out that way");
            return default;
        }

        [Test]
        public void ABandTalkedRoundMarksAQuietWayTowardOneCamp()
        {
            var (store, _) = Talk(true, 2, s => Stones(s).Count > 0);
            var stones = Stones(store.state);
            var camp = stones[0].tags.Single(t => t.StartsWith(Trails.CampTag));
            Assert.That(stones.All(e => e.tags.Contains(camp) && e.kind == "prop" && !e.blocks && !e.opaque), "stones must not change a fight");
            Assert.That(Act1.Told(stones[0]), Is.Not.Null.And.Contains("quiet way"));
            Assert.That(Act1.Told(stones[0]).Split(' ').Length, Is.LessThanOrEqualTo(22));
            Assert.That(stones.Skip(1).All(e => Act1.Told(e) == null), "said once");
            AssertReplays(store);
        }

        [Test]
        public void TheStonesCanBeWalkedUnseenWhileTheSentriesGoTheirRounds()
        {
            var walked = 0;
            foreach (var seed in new long[] { 42, 1, 2 })
                foreach (var camp in Act1StoryConfig.Camps)
                {
                    var s = Road(seed);
                    // only this camp is left to watch; a wanderer well off to one side does the telling
                    var teller = s.entities.Values.First(Wanders);
                    var leader = s.entities.Values.First(e => Bands.Of(e) == camp.chamber && e.tags.Contains(Bands.Leader));
                    teller.pos = new Tile(leader.pos.x - 12, leader.pos.y + 8);
                    foreach (var e in s.entities.Values)
                        if (e.faction == "hostile" && Bands.Of(e) != camp.chamber) e.faction = "neutral";
                    var sim = new Sim(s);
                    Trails.Offer(sim, teller, "hero_1");
                    var stones = sim.events.OfType<Ev.Spawned>().Select(x => x.entity.pos).ToList();
                    if (stones.Count == 0) continue;
                    walked++;

                    foreach (var other in new[] { "hero_2", "hero_3", "hero_4" }) sim.s.entities.Remove(other);
                    sim.s.E("hero_1").pos = stones[0];
                    var store = new Store(sim.s);
                    void Quiet(string when)
                    {
                        Assert.That(store.state.mode, Is.EqualTo("free_roam"), when);
                        Assert.That(store.state.parley, Is.Null, when);
                        foreach (var e in store.state.entities.Values.Where(e => Bands.Of(e) == camp.chamber))
                            Assert.That(e.awareness ?? "UNAWARE", Is.EqualTo("UNAWARE"), $"{when}: {e.name} at {e.pos.x},{e.pos.y}");
                    }
                    for (var i = 1; i < stones.Count; i++)
                    {
                        store.Move("hero_1", stones[i].x, stones[i].y);
                        var where = $"seed {seed}, {camp.name}, stone {i} of {stones.Count}";
                        if (store.state.parley != null) { var v = store.state.E(store.state.parley.npcId); Assert.Fail($"{where}: {v.name} {v.pos.x},{v.pos.y} f{v.facing} saw hero at {store.state.E("hero_1").pos.x},{store.state.E("hero_1").pos.y}; stones {string.Join(";", stones.Select(p => p.x + "," + p.y))}; v={v.vision?.coneDeg}/{v.vision?.brightRange}/{v.vision?.dimRange} dist {v.pos.Dist(store.state.E("hero_1").pos)}"); }
                        Quiet(where);
                        Assert.That(store.state.E("hero_1").pos, Is.EqualTo(stones[i]), where);
                        for (var beat = 0; beat < 6; beat++) { store.Dispatch(new In.AdvanceWorldBeat()); Quiet(where); }
                    }
                    // and waiting at the end of it for whole rounds is safe too
                    for (var beat = 0; beat < 60; beat++) { store.Dispatch(new In.AdvanceWorldBeat()); Quiet($"seed {seed}, {camp.name}, waiting"); }
                }
            Assert.That(walked, Is.GreaterThanOrEqualTo(6), "too few camps have a quiet way"); // Rattlefen never has one: its palisade leaves only the watched gate
        }

        [Test]
        public void ARefusalOrAWalkAwayMarksNothingAndTheFightIsAsItWas()
        {
            var (refused, chief) = Talk(false, 1);
            Assert.That(refused.state.mode, Is.EqualTo("tactical"));
            Assert.That(refused.state.E(chief).faction, Is.EqualTo("hostile"));
            Assert.That(Stones(refused.state), Is.Empty);
            AssertReplays(refused);

            var left = Talking(chief, 1, 2);
            left.Dispatch(new In.ParleyAction { entity = "hero_1", approach = "leave" });
            Assert.That(left.state.parley, Is.Null);
            Assert.That(Stones(left.state), Is.Empty);
        }

        [Test]
        public void TalkingAgainMarksNothingMoreAndTheStonesAreSaved()
        {
            var (store, chief) = Talk(true, 2, s => Stones(s).Count > 0);
            var before = Stones(store.state).Select(e => e.id).ToList();

            // the same band again, through one who laid down arms with the chief
            var mate = store.state.entities.Values.First(e => Bands.Of(e) == Bands.Of(store.state.E(chief)) && e.id != chief);
            var sim = new Sim(store.state.Copy());
            Trails.Offer(sim, sim.s.E(mate.id), "hero_1");
            Assert.That(sim.events, Is.Empty);

            // another band beside the same camp: that camp is not marked twice
            var camp = Stones(store.state)[0].tags.Single(t => t.StartsWith(Trails.CampTag));
            var other = sim.s.entities.Values.First(e => Wanders(e) && Bands.Of(e) != Bands.Of(mate));
            other.pos = store.state.E(chief).pos;
            Trails.Offer(sim, other, "hero_1");
            Assert.That(sim.events.OfType<Ev.Spawned>().All(x => !x.entity.tags.Contains(camp)));

            var world = new WorldCampaignState { zone = Zones.Overworld };
            world.Keep(store.state);
            var save = new SoloSave { world = world, scenario = new SaveScenario { roomKey = "tavern", level = 1, encounterTier = "room" } };
            var read = SaveCodec.Read(SaveCodec.Write(save));
            Assert.That(read, Is.Not.Null);
            var road = read.world.zones[Zones.Overworld];
            Assert.That(Canon.Hash(road), Is.EqualTo(Canon.Hash(world.zones[Zones.Overworld])));
            Assert.That(Stones(road).Select(e => e.id), Is.EqualTo(before));

            var back = read.world.Arrive(Zones.Overworld, read.world.Arrive(Zones.SmallTown, road));
            Assert.That(Stones(back).Select(e => e.id), Is.EqualTo(before), "gone after a visit to town");
            AssertReplays(store);
        }
    }
}
