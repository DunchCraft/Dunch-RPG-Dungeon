// The outdoor zones: what hides behind a tree or in a thicket, the two boards themselves, walking between zones and saving.
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    public sealed class WildlandsTests
    {
        static string Seen(Entity watcher, Tile at, params Entity[] props)
        {
            var s = Arena(Open(12, 5), props.Concat(new[] { watcher }));
            return Awareness.SightOf(s, s.E(watcher.id), at, Awareness.Context(s));
        }

        static Entity Trunk(int x, int y) { var e = Prop("oak", "wld_tree_pine_a", x, y, "tree", "post"); e.opaque = true; return e; }

        [Test]
        public void ATrunkHidesWhatIsBehindItAndAThicketHidesWhoIsInIt()
        {
            var watcher = Skeleton("watcher", 1, 2, 2);
            var far = new Tile(6, 2);
            Assert.That(Seen(watcher, far), Is.EqualTo("bright"));
            Assert.That(Seen(watcher, far, Trunk(3, 2)), Is.Not.EqualTo("bright").And.Not.EqualTo("dim"));
            Assert.That(Seen(watcher, far, Prop("thicket", "wld_bush_a", 6, 2, "foliage")), Is.EqualTo("dim"));
            // nobody is hidden from someone standing on top of them
            Assert.That(Seen(watcher, new Tile(2, 2), Prop("near", "wld_bush_a", 2, 2, "foliage")), Is.EqualTo("bright"));
        }

        static IEnumerable<Entity> Foes(EngineState s) => s.entities.Values.Where(e => e.faction == "hostile" && e.kind != "prop");

        static EngineState Built(string id) => Encounters.BuildEncounter(Wildlands.Get(id), 11, new EncounterOpts { party = Party.Of("fighter", "rogue", "cleric", "wizard") });

        [Test]
        public void EveryOutdoorBoardCanBeWalkedAndNobodyIsSeenOnArrival([Values(Wildlands.Road, Wildlands.Hamlet, Wildlands.Town)] string id)
        {
            var t = Wildlands.Get(id);
            var s = Built(id);
            var blocked = new HashSet<string>(s.entities.Values.Where(e => e.kind == "prop" && e.blocks).SelectMany(e => Entities.Footprint(e)).Select(p => Str.Key(p)));
            var reach = new HashSet<string>(Rooms.FloodFill(s.grid, t.spawns.party[0], blocked).Ordered);
            bool Walkable(Tile at) => reach.Contains(Str.Key(at));

            var exits = s.entities.Values.Where(e => e.kind == "prop" && e.tags.Contains(Exits.Tag)).ToList();
            Assert.That(exits, Is.Not.Empty);
            foreach (var exit in exits)
                Assert.That(reach.Any(k => Combat.DistTo(new Entity { pos = Str.ParseKey(k), size = new Size(1, 1) }, exit) <= 1), exit.name + " cannot be reached");
            var arrivals = t.anchors.Values.SelectMany(a => a).Concat(t.spawns.party).ToList();
            Assert.That(arrivals.Where(a => !Walkable(a)).Select(a => Str.Key(a)), Is.Empty, "arrival tiles");
            foreach (var one in s.entities.Values.Where(e => e.kind == "npc"))
                Assert.That(Walkable(one.pos), one.id + " is walled in");
            // the template's own foes; the wandering bands are the seed's business
            foreach (var foe in Foes(s).Where(e => Bands.Of(e)?.StartsWith("wild_") != true))
            {
                Assert.That(Walkable(foe.pos), foe.id + " is walled in");
                var ctx = Awareness.Context(s);
                Assert.That(arrivals.Where(a => Awareness.SightOf(s, foe, a, ctx) != "none").Select(a => Str.Key(a)), Is.Empty, foe.id + " sees the way in");
            }
            foreach (var spawn in t.spawns.enemies)
                Assert.That((spawn.patrol ?? new List<Tile>()).Where(p => !Walkable(p)).Select(p => Str.Key(p)), Is.Empty, spawn.kind + " patrol");
            Assert.That(Foes(s).Count(), id == Wildlands.Road ? Is.GreaterThan(3) : Is.EqualTo(0));
        }

        [Test]
        public void EveryOutdoorModelExistsAndEveryOverlandKindHasABody()
        {
            var assets = (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText("Assets/_Aetherfall/Art/asset-catalog.json"))["assets"];
            var prefabs = UnityEditor.AssetDatabase.LoadAssetAtPath<Aetherfall.View.PrefabCatalog>("Assets/_Aetherfall/Prefabs/PrefabCatalog.asset");
            var named = Wildlands.Ids.SelectMany(id => Wildlands.Get(id).props.Select(p => p.asset).Concat(Wildlands.Dressing(id).items.Select(d => d.asset)))
                .Concat(new[] { "ground_grass_4x4", "ground_dirt_2x2" }).Distinct().ToList();
            Assert.That(named.Where(a => !prefabs.TryGet(a, out _)), Is.Empty, "no prefab");
            foreach (var kind in Creatures.Overland)
            {
                var asset = Creatures.Enemy(kind, "x", new Tile(0, 0), 0).asset;
                Assert.That(prefabs.TryGet(asset, out _) || prefabs.TryGet("chr_" + asset, out _), kind + " has no model: " + asset);
            }
            Assert.That(assets.Count, Is.GreaterThan(0));
        }

        static List<Entity> Band(EngineState s, string band) => Foes(s).Where(e => Bands.Of(e) == band).ToList();

        [Test]
        public void FiveCampsEachHaveALeaderWhoSpeaksSentriesAStrongboxAndACompanyThatStandsDownWithThem()
        {
            var s = Built(Wildlands.Road);
            Assert.That(Act1StoryConfig.Camps, Has.Length.EqualTo(5));
            foreach (var camp in Act1StoryConfig.Camps)
            {
                var members = Band(s, camp.chamber);
                Assert.That(members.Count, Is.GreaterThanOrEqualTo(3), camp.name);
                var chief = members.Single(e => e.tags.Contains(Encounters.Leader));
                Assert.That(chief.name, Is.EqualTo(camp.leader));
                Assert.That(chief.persona?.disposition, Is.EqualTo("wary"), "a wary leader calls Halt! before drawing");
                Assert.That(Parley.CanTalk(chief), camp.name);
                Assert.That(members.Any(e => e.patrol != null), camp.name + " posts no walking sentry");
                Assert.That(members.All(e => Grid.RoomKeyAt(s.grid, e.pos) == camp.chamber), camp.name + " has someone outside it");
                Assert.That(Parley.Followers(s, chief.id), Is.EquivalentTo(members.Where(e => e != chief).Select(e => e.id)), camp.name);
                var box = s.E(camp.strongbox);
                Assert.That(Equipment.ContainerProp(box), camp.name + " has no strongbox");
                Assert.That(Grid.RoomKeyAt(s.grid, box.pos), Is.EqualTo(camp.chamber));
            }
        }

        [Test]
        public void EveryRunMeetsTenWanderingBandsAndTheSeedDecidesWhich([Values(1L, 42L, 9001L)] long seed)
        {
            var s = Encounters.BuildEncounter(Wildlands.Get(Wildlands.Road), seed, new EncounterOpts { party = Party.Default() });
            var bands = Foes(s).Where(e => Bands.Of(e).StartsWith("wild_")).GroupBy(e => Bands.Of(e)).ToList();
            Assert.That(bands.Count, Is.EqualTo(Wildlands.Wandering));
            var blocked = new HashSet<string>(s.entities.Values.Where(e => e.kind == "prop" && e.blocks).SelectMany(e => Entities.Footprint(e)).Select(p => Str.Key(p)));
            var reach = new HashSet<string>(Rooms.FloodFill(s.grid, Wildlands.Get(Wildlands.Road).spawns.party[0], blocked).Ordered);
            foreach (var foe in Foes(s).Where(e => Bands.Of(e).StartsWith("wild_")))
            {
                Assert.That(foe.patrol, Is.Not.Null, foe.id);
                foreach (var p in foe.patrol.waypoints)
                {
                    Assert.That(reach.Contains(Str.Key(p)), foe.id + " walks into " + Str.Key(p));
                    Assert.That(Grid.RoomKeyAt(s.grid, p), Is.EqualTo(Bands.Of(foe)));
                }
            }
            string Shape(EngineState state) => string.Join(";", Foes(state).Select(e => e.archetype + "@" + Str.Key(e.pos)));
            var again = Encounters.BuildEncounter(Wildlands.Get(Wildlands.Road), seed, new EncounterOpts { party = Party.Default() });
            var other = Encounters.BuildEncounter(Wildlands.Get(Wildlands.Road), seed + 1, new EncounterOpts { party = Party.Default() });
            Assert.That(Shape(again), Is.EqualTo(Shape(s)));
            Assert.That(Shape(other), Is.Not.EqualTo(Shape(s)));
        }

        [Test]
        public void ALoneHeroMeetsFewerButEveryLeaderStays()
        {
            var s = Encounters.BuildEncounter(Wildlands.Get(Wildlands.Road), 5, new EncounterOpts { party = Party.Of("fighter") });
            var four = Built(Wildlands.Road);
            Assert.That(Foes(s).Count(), Is.LessThan(Foes(four).Count()));
            foreach (var camp in Act1StoryConfig.Camps) Assert.That(Band(s, camp.chamber).Count(e => e.name == camp.leader), Is.EqualTo(1));
        }

        [Test]
        public void AFightInOpenCountryDrawsInOnlyTheBandsItReaches()
        {
            var s = Built(Wildlands.Road);
            var hero = s.entities.Values.First(e => e.faction == "party" && e.kind == "pc");
            hero.pos = new Tile(16, 40);                      // a couple of paces from the two at the wagon
            var store = new Store(s);
            store.Dispatch(new In.EnterTactical());
            var now = store.state;
            Assert.That(now.mode, Is.EqualTo("tactical"));
            var fighting = now.initiative.Select(i => now.E(i.id)).Where(e => e.faction == "hostile").ToList();
            Assert.That(fighting, Is.Not.Empty);
            Assert.That(fighting.Select(e => Bands.Of(e)).Distinct(), Is.EquivalentTo(new[] { Wildlands.Hook }));
            Assert.That(fighting.Count, Is.EqualTo(Band(now, Wildlands.Hook).Count));
            AssertReplays(store);
        }

        [Test]
        public void WalkingUpToACampIsMetWithHaltFromItsLeader()
        {
            var s = Built(Wildlands.Road);
            var hero = s.entities.Values.First(e => e.faction == "party" && e.kind == "pc");
            hero.pos = new Tile(22, 35);                      // on the road, west of the toll
            var store = new Store(s);
            store.Move(hero.id, 31, 35);
            Assert.That(store.state.mode, Is.EqualTo("free_roam"), "they drew without a word");
            Assert.That(store.state.parley, Is.Not.Null, "nobody called out");
            var voice = store.state.E(store.state.parley.npcId);
            Assert.That(Bands.Of(voice), Is.EqualTo("camp_bridge"));
            // and whoever called, standing down stands the whole camp down
            Assert.That(Parley.Followers(store.state, voice.id), Is.EquivalentTo(Band(store.state, "camp_bridge").Where(e => e.id != voice.id).Select(e => e.id)));
            AssertReplays(store);
        }

        static Entity Gate(EngineState s) => s.entities.Values.Single(e => e.tags.Contains(Exits.Gate));

        [Test]
        public void HighcairnsGateWantsASealOrAWonOverWarden()
        {
            var s = Built(Wildlands.Road);
            var hero = s.entities.Values.First(e => e.faction == "party" && e.kind == "pc");
            hero.pos = new Tile(62, 30);
            var store = new Store(s);
            var events = store.Dispatch(new In.InteractProp { entity = hero.id, prop = Gate(store.state).id });
            Assert.That(events.Of<Ev.Rejected>(), Is.Not.Empty);
            Assert.That(Exits.Destination(store.state), Is.Null);
            foreach (var key in new[] { "cache_bridge", "cache_tower" })
            {
                var sealed_ = store.state.Copy();
                sealed_.looted[key] = true;
                Assert.That(Exits.Passable(sealed_, Gate(sealed_)), key);
            }
            var useless = store.state.Copy();
            useless.looted["cache_quarry"] = true;
            Assert.That(Exits.Passable(useless, Gate(useless)), Is.False);
            var talked = store.state.Copy();
            talked.E(Wildlands.Warden).persona.resolved = "stood_down";
            Assert.That(Exits.Passable(talked, Gate(talked)));
        }

        [Test]
        public void TheCotHealsAndTheStallRestocksButNeitherRestsAnyone()
        {
            var s = Built(Wildlands.Hamlet);
            var hero = s.entities.Values.First(e => e.faction == "party" && e.kind == "pc");
            var cot = s.entities.Values.Single(e => e.tags.Contains(Services.Mend));
            var stall = s.entities.Values.Single(e => e.tags.Contains(Services.Supply));
            hero.hp = 2; hero.trauma = 2;
            hero.pos = new Tile(cot.pos.x, cot.pos.y - 1);
            s.inventory["oil_flask"] = 0;
            var store = new Store(s);
            store.Dispatch(new In.InteractProp { entity = hero.id, prop = cot.id });
            var mended = store.state.E(hero.id);
            Assert.That(mended.hp, Is.EqualTo(mended.maxHp - 2), "lasting wounds wait for the tavern");
            var walked = store.state.Copy();
            walked.E(hero.id).pos = new Tile(stall.pos.x, stall.pos.y + 1);
            walked.seq = 0;                                   // a store of its own, replayed from here
            store = new Store(walked);
            store.Dispatch(new In.InteractProp { entity = hero.id, prop = stall.id });
            Assert.That(store.state.inventory.Get("oil_flask"), Is.EqualTo(Props.StartingPouch().Get("oil_flask")));
            AssertReplays(store);
        }

        [Test]
        public void WhatIsTakenFromTheCampsChangesTheCellar()
        {
            var country = Built(Wildlands.Road);
            EngineState Floor() => Encounters.BuildFloorEncounter(FloorBuilder.Build(731), new FloorOptions { seed = 731 });
            var plain = Floor();
            foreach (var camp in Act1StoryConfig.Camps) country.looted[camp.strongbox] = true;
            var helped = Floor();
            Act1.Boons(helped, country);
            Assert.That(helped.grid.edges.Values.Where(e => e.secret != null).All(e => e.secret.found));
            Assert.That(helped.entities.Values.Where(e => e.trap != null).All(e => e.trap.revealed));
            var brazier = helped.entities.Values.First(e => e.wardLinks != null).wardLinks[0];
            Assert.That(helped.E(brazier).hp, Is.EqualTo(plain.E(brazier).hp / 2));
        }

        static Entity Exit(EngineState s, string zone) => s.entities.Values.First(e => e.kind == "prop" && e.tags.Contains(Exits.ToPrefix + zone));

        static Store BesideTheSign(EngineState s, string zone)
        {
            var hero = s.entities.Values.First(e => e.faction == "party" && e.kind == "pc");
            var sign = Exit(s, zone);
            hero.pos = new Tile(sign.pos.x, sign.pos.y - 1);
            return new Store(s);
        }

        [Test]
        public void ASignpostSendsTheCompanyOnButNotOutOfAFight()
        {
            var s = Built(Wildlands.Road);
            var hero = s.entities.Values.First(e => e.faction == "party" && e.kind == "pc").id;
            var store = BesideTheSign(s, Zones.SmallTown);
            store.Dispatch(new In.InteractProp { entity = hero, prop = Exit(store.state, Zones.SmallTown).id });
            Assert.That(Exits.Destination(store.state), Is.EqualTo(Zones.SmallTown));
            AssertReplays(store);

            var fight = BesideTheSign(InCombat(Built(Wildlands.Road), hero), Zones.SmallTown);
            fight.Dispatch(new In.InteractProp { entity = hero, prop = Exit(fight.state, Zones.SmallTown).id });
            Assert.That(Exits.Destination(fight.state), Is.Null);
        }

        [Test]
        public void TheCountryStaysAsItWasLeftAndTheWoundsComeWithYou()
        {
            var world = new WorldCampaignState { zone = Zones.Overworld };
            var road = Built(Wildlands.Road);
            var hurt = road.entities.Values.First(e => e.faction == "party" && e.kind == "pc");
            hurt.hp = 3;
            var slain = Foes(road).First().id;
            road.looted["cache_goblin"] = true;
            road.entities[slain].hp = 0; road.entities[slain].dead = true;
            Exit(road, Zones.SmallTown).state = Exits.Taken;

            var hamlet = world.Arrive(Zones.SmallTown, road);
            Assert.That(world.zone, Is.EqualTo(Zones.SmallTown));
            Assert.That(hamlet.grid.roomId, Is.EqualTo(Wildlands.Hamlet));
            Assert.That(hamlet.E(hurt.id).hp, Is.EqualTo(3));
            Assert.That(Wildlands.Get(Wildlands.Hamlet).anchors[Zones.Overworld], Has.Member(hamlet.E(hurt.id).pos));

            var back = world.Arrive(Zones.Overworld, hamlet);
            Assert.That(back.E(slain) == null || back.E(slain).dead, "the dead stay dead");
            Assert.That(Exits.Destination(back), Is.Null, "a taken signpost can be taken again");
            Assert.That(back.E(hurt.id).hp, Is.EqualTo(3));
            Assert.That(Act1.Seals(back).Select(c => c.strongbox), Is.EquivalentTo(new[] { "cache_goblin" }));
            var town = world.Arrive(Zones.LargeTown, back);
            Assert.That(town.grid.roomId, Is.EqualTo(Wildlands.Town));
            back = world.Arrive(Zones.Overworld, town);
            Assert.That(back.entities.Values.Count(e => e.faction == "party" && e.kind == "pc"), Is.EqualTo(4));

            var save = new SoloSave { world = world, scenario = new SaveScenario { roomKey = "tavern", level = 3, encounterTier = "room" } };
            var json = SaveCodec.Write(save);
            Assert.That(world.zones[Zones.Overworld].grid.heights, Is.Not.Null, "in-memory terrain heights stay attached after save");
            var read = SaveCodec.Read(json);
            Assert.That(read, Is.Not.Null);
            Assert.That(read.world.zone, Is.EqualTo(Zones.Overworld));
            Assert.That(read.world.zones[Zones.Overworld].grid.heights, Is.EqualTo(Wildlands.Heights(Wildlands.Road)));
            Assert.That(Canon.Hash(read.world.zones[Zones.Overworld]), Is.EqualTo(Canon.Hash(world.zones[Zones.Overworld])));
        }

        [Test]
        public void OutdoorPreviewStrideAndPartyVisionStayFastWithLitTorch()
        {
            var road = Built(Wildlands.Road);
            var hero = road.E("hero_1");
            Assert.That(hero.light != null && !hero.lightOff, Is.True, "Fighter carries a lit torch by default");
            var goal = Pathfinding.NearestStand(road, hero.id, new Tile(hero.pos.x + 18, hero.pos.y - 4)) ?? new Tile(hero.pos.x + 12, hero.pos.y);
            var eval = Stepper.Evaluate(road, hero.id, new List<Tile> { goal });
            Assert.That(eval.reachable, Is.True);
            var route = eval.legs.SelectMany(l => l.path).ToList();

            // Warm JIT once, then measure hot-path calls that run during mouse hover and walking
            StealthPreview.AlongPath(road, hero.id, route);
            Awareness.PartyVision(road);
            Aetherfall.UI.HudModel.StuntChips(road, hero);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var forecast = StealthPreview.AlongPath(road, hero.id, route);
            var previewMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            var vision = Awareness.PartyVision(road);
            var visionMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            var chips = Aetherfall.UI.HudModel.StuntChips(road, hero);
            var chipsMs = sw.Elapsed.TotalMilliseconds;

            var store = new Store(road);
            var cut = Pathfinding.NextStride(store.state, hero.id, route, 1.25);
            sw.Restart();
            store.Dispatch(new In.Move { entity = hero.id, to = cut[cut.Count - 1], stride = 0 });
            var strideMs = sw.Elapsed.TotalMilliseconds;

            Assert.That(forecast, Is.Not.Null);
            Assert.That(vision.Count, Is.GreaterThan(50));
            Assert.That(chips, Is.Not.Null);
            Assert.That(previewMs, Is.LessThan(12.0), $"StealthPreview took {previewMs:F2} ms");
            Assert.That(visionMs, Is.LessThan(20.0), $"PartyVision took {visionMs:F2} ms");
            Assert.That(chipsMs, Is.LessThan(4.0), $"StuntChips took {chipsMs:F2} ms");
            Assert.That(strideMs, Is.LessThan(12.0), $"Stride Move dispatch took {strideMs:F2} ms");
            AssertReplays(store);
        }
    }
}
