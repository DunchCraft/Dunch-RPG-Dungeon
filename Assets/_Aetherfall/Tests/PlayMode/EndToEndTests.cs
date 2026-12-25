#if UNITY_EDITOR
// The last gate, played through the shipped bootstrap: tavern, a contract for seed 731, a quit and a resume from the
// save, victory in the sanctum, and the long rest back at the Boar and Bone. Plus a co-op table over loopback.
using System.Collections;
using System.IO;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.Net;
using Aetherfall.UI;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Aetherfall.Tests.PlayMode
{
    public class EndToEndTests
    {
        string folder;
        readonly System.Collections.Generic.List<GameObject> made = new System.Collections.Generic.List<GameObject>();

        [SetUp]
        public void Begin()
        {
            folder = Path.Combine(Application.temporaryCachePath, "e2e-" + System.Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void End()
        {
            foreach (var go in made) if (go != null) Object.DestroyImmediate(go);
            made.Clear();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        /// <summary>
        /// Start the game. A new campaign sets out on the road; most of these stories begin at the Boar and Bone, so by
        /// default a fresh one walks in there first.
        /// </summary>
        IEnumerator Launch(System.Action<TabletopBootstrap> done, bool saves = true, bool tavern = true)
        {
            var fresh = !File.Exists(Path.Combine(folder, SaveCodec.FileName));
            var go = new GameObject("bootstrap");
            go.SetActive(false);
            var b = go.AddComponent<TabletopBootstrap>();
            b.assets = AssetDatabase.LoadAssetAtPath<TabletopAssets>("Assets/_Aetherfall/Settings/TabletopAssets.asset");
            b.ui = AssetDatabase.LoadAssetAtPath<UiAssets>("Assets/_Aetherfall/UI/UiAssets.asset");
            b.saves = saves;
            b.saveDirectory = folder;
            go.SetActive(true);
            yield return null;
            made.Add(go);
            made.Add(b.Board.gameObject);
            if (saves && fresh && tavern)
            {
                b.Hud.Travel(Scenarios.Tavern);
                yield return null;
            }
            done(b);
        }

        void Quit(TabletopBootstrap b)
        {
            b.Solo?.Flush();
            Object.DestroyImmediate(b.Board.gameObject);
            Object.DestroyImmediate(b.gameObject);
        }

        static void Put(TabletopBootstrap b, EngineState state)
        {
            var s = Scenarios.For(state);
            b.Board.Load(s.state, s.dressing, s.title, s.focus);
        }

        /// <summary>Until the board has finished playing what happened.</summary>
        static IEnumerator Idle(TabletopBootstrap b)
        {
            var limit = Time.realtimeSinceStartup + 30;
            while (!b.Board.Idle && Time.realtimeSinceStartup < limit) yield return null;
            Assert.That(b.Board.Busy, Is.False, "the board never finished");
        }

        [UnityTest]
        public IEnumerator TheLockedFloorSurvivesTheTavernAndTheWaygateEndsTheAct()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b, tavern: false);
            Assert.That(game.Hud.Modals.Top, Is.EqualTo("guide"), "a first visit opens the Primer");
            game.Hud.Modals.Close("guide");
            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"));

            game.Hud.Put(Scenarios.Contract(new FloorOptions { seed = 731 }));
            yield return null;
            Assert.That(game.Board.State.seed, Is.EqualTo(731));
            Assert.That(game.Codex().Pages.Any(p => p.kind == "discovery"), Is.True, "the first chamber is noted");

            // leave a mark on the floor: a sentry dead, a door open, a chest emptied, a hero hurt
            game.Board.AiEnabled = false;
            var marked = game.Board.State.Copy();
            var slain = marked.entities.Values.First(e => e.faction == "hostile" && e.patrol != null);
            slain.dead = true; slain.hp = 0;
            var door = marked.grid.edges.KeyList().First(k => marked.grid.edges[k].door?.state == "closed");
            marked.grid.edges[door].door.state = "open";
            var chest = marked.entities.Values.First(Equipment.ContainerProp).id;
            marked.looted[chest] = true;
            marked.stash["potion_greater"] = 2;
            marked.E("hero_1").hp = 1;
            Put(game, marked);
            yield return null;

            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            var tavern = game.Board.State;
            Assert.That(tavern.grid.roomId, Is.EqualTo("t00_boar_and_bone"));
            Assert.That(tavern.E("hero_1").hp, Is.EqualTo(tavern.E("hero_1").maxHp), "a long rest");
            Assert.That(tavern.stash.Get("potion_greater"), Is.EqualTo(2), "what was found comes home");
            Assert.That(game.Solo.ResumeLabel, Does.Contain("Seed 731"));
            game.Hud.Modals.Ledger();
            Assert.That(game.Hud.Modals.Top, Is.Null, "the company cannot change in the middle of a run");
            Quit(game);
            Assert.That(File.Exists(Path.Combine(folder, SaveCodec.FileName)), Is.True);

            yield return Launch(b => game = b);
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"), "the game always opens in the tavern");
            Assert.That(game.Hud.Modals.Top, Is.Null, "the Primer is shown once");
            game.Hud.Modals.Quest();
            yield return null;
            Assert.That(game.Hud.Root.Q("descend"), Is.Null, "no new contract while a run is under way");
            Click(game, "resume-contract");
            yield return null;
            var back = game.Board.State;
            Assert.That(back.grid.roomId, Is.EqualTo("t00_act1_floor"));
            Assert.That(back.seed, Is.EqualTo(731));
            Assert.That(back.E(slain.id).dead, Is.True, "the slain stay dead");
            Assert.That(back.grid.edges[door].door.state, Is.EqualTo("open"));
            Assert.That(back.looted.Get(chest), Is.True);
            var layout = FloorBuilder.Build(731);
            foreach (var hero in Campaign.Members(back))
            {
                Assert.That(layout.RoomAt(hero.pos), Is.Not.Null);
                Assert.That(layout.RoomAt(hero.pos).role, Is.EqualTo("entry"));
                Assert.That(hero.hp, Is.EqualTo(hero.maxHp));
            }
            var hash = game.Board.Store.Hash();
            game.Hud.Travel(Scenarios.Floor);
            yield return null;
            Assert.That(game.Board.Store.Hash(), Is.EqualTo(hash), "already down there: nothing is rebuilt or rested");

            // the sanctum: stand the fighter beside Vaelen, leave Vaelen at one hit point and no other foes, and strike
            game.Board.AiEnabled = false;
            var state = game.Board.State.Copy();
            var boss = state.entities.Values.Single(e => e.archetype == "vaelen_ashcrown");
            Assert.That(boss, Is.Not.Null);
            foreach (var id in state.entities.Values.Where(e => e.faction == "hostile" && e != boss).Select(e => e.id).ToList()) state.entities.Remove(id);
            boss.hp = 1;
            boss.ac = 1;
            var fighter = state.E("hero_1");
            fighter.pos = new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1) }
                .Select(d => new Aetherfall.Engine.Tile(boss.pos.x + d.Item1, boss.pos.y + d.Item2))
                .First(t => Aetherfall.Engine.Grid.CellAt(state.grid, t.Cell) != CellKind.Void && !state.entities.Values.Any(e => e != fighter && e.pos.Cell == t.Cell));
            Put(game, state);
            var gate = Waygate.Of(state).id;
            Assert.That(game.Board.Room.HasProp(gate), Is.True);
            for (var turn = 0; turn < 60 && !game.Board.State.E(boss.id).dead; turn++)
            {
                var now = game.Board.State;
                if (now.mode == "tactical" && now.turn.active != "hero_1") game.Board.Dispatch(new In.EndTurn());
                else
                {
                    game.Board.Dispatch(new In.Attack { entity = "hero_1", target = boss.id });
                    if (game.Board.State.mode == "tactical" && !game.Board.State.E(boss.id).dead) game.Board.Dispatch(new In.EndTurn());
                }
            }
            Assert.That(game.Board.State.E(boss.id).dead, Is.True);
            if (game.Board.State.mode == "tactical") game.Board.Dispatch(new In.EndCombat { force = true });
            yield return Idle(game);
            game.Hud.Refresh();
            Assert.That(game.Board.State.E(gate).state, Is.EqualTo(Waygate.Unsealed));
            Assert.That(game.Hud.Model.summary, Is.Null, "there is looting to do before the act ends");
            var portal = game.Board.GetComponentsInChildren<PropStates>(true).Single(p => p.States.Any(x => x.name == Waygate.Unsealed));
            Assert.That(portal.Current, Is.EqualTo(Waygate.Unsealed), "the chains are gone and the portal shows");

            // home and back again: the gate stays open
            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            game.Solo.Resume();
            yield return null;
            game.Board.AiEnabled = false;
            Assert.That(game.Board.State.E(gate).state, Is.EqualTo(Waygate.Unsealed));

            var open = game.Board.State.Copy();
            var at = open.E(gate).pos;
            open.E("hero_1").pos = new Aetherfall.Engine.Tile(at.x + 1, at.y - 1);
            Put(game, open);
            yield return null;
            yield return Idle(game);
            game.Board.Select("hero_1");
            game.Board.Hover(new Ray(new Vector3((float)(at.x + 1.5) * 2, 10, -(float)(at.y + 0.5) * 2), Vector3.down));
            game.Board.Preview();
            Assert.That(game.Board.Hint, Does.Contain("complete Act I"));
            game.Board.Click();
            yield return null;
            yield return Idle(game);
            Assert.That(game.Board.State.E(gate).state, Is.EqualTo(Waygate.Entered));
            game.Hud.Refresh();
            Assert.That(game.Hud.Model.summary?.outcome, Is.EqualTo("victory"));
            Assert.That(game.Hud.Model.summary.actComplete, Is.True);
            game.Solo.Save();
            var won = SaveCodec.Read(File.ReadAllText(game.Solo.FilePath));
            Assert.That(won.activeRun, Is.Null, "a finished run is not offered again");
            Assert.That(won.actOneComplete, Is.True);
            Assert.That(won.carryover.stash.Get("potion_greater"), Is.EqualTo(2), "carried over for Act II");

            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            Assert.That(game.Solo.ResumeLabel, Is.Null);
            Assert.That(game.Solo.ActOneComplete, Is.True);
        }

        /// <summary>Stand a hero by the signpost that leads to a zone, then point at it and click as a player would.</summary>
        IEnumerator TakeTheRoad(TabletopBootstrap game, string zone)
        {
            var state = game.Board.State.Copy();
            var sign = state.entities.Values.Single(e => e.kind == "prop" && e.tags.Contains(Exits.ToPrefix + zone));
            state.E("hero_1").pos = new Aetherfall.Engine.Tile(sign.pos.x, sign.pos.y - 1);
            Put(game, state);
            yield return null;
            yield return Idle(game);
            game.Board.Select("hero_1");
            game.Board.Hover(new Ray(new Vector3((float)(sign.pos.x + 0.5) * 2, 10, -(float)(sign.pos.y + 0.5) * 2), Vector3.down));
            game.Board.Preview();
            Assert.That(game.Board.Hint, Does.Contain("set out"));
            game.Board.Click();
            var limit = Time.realtimeSinceStartup + 30;
            while (game.Board.State.grid.roomId != Zones.BoardOf(zone) && Time.realtimeSinceStartup < limit) yield return null;
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo(Zones.BoardOf(zone)), "the road led nowhere");
            game.Board.AiEnabled = false;
            yield return Idle(game);
        }

        /// <summary>Stand a hero beside a prop, on the first free tile.</summary>
        static void Beside(EngineState state, string hero, Entity prop)
        {
            var who = state.E(hero);
            who.pos = new[] { (0, -1), (-1, 0), (1, 0), (0, 1) }.Select(d => new Aetherfall.Engine.Tile(prop.pos.x + d.Item1, prop.pos.y + d.Item2))
                .First(t => Pathfinding.CanStand(state, hero, t));
        }

        [UnityTest]
        public IEnumerator ANewCampaignRunsFromTheRoadThroughTownsAndCampsToTheWaygate()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b, tavern: false);
            game.Hud.Modals.Close("guide");
            game.Board.AiEnabled = false;
            var road = game.Board.State;
            Assert.That(road.grid.roomId, Is.EqualTo(Wildlands.Road), "a new campaign starts outdoors");
            Assert.That(road.E("carter"), Is.Not.Null);
            Assert.That(road.entities.Values.Count(e => Bands.Of(e) == Wildlands.Hook), Is.GreaterThan(0), "something is wrong on the road");

            // Willowmere: somebody to talk to and a cot to be patched up on
            yield return TakeTheRoad(game, Zones.SmallTown);
            var village = game.Board.State.Copy();
            foreach (var one in new[] { "reeve", "provisioner", "healer" }) Assert.That(village.E(one), Is.Not.Null, one);
            var cot = village.entities.Values.Single(e => e.tags.Contains(Services.Mend));
            village.E("hero_1").hp = 2;
            Beside(village, "hero_1", cot);
            Put(game, village);
            yield return null;
            game.Board.Dispatch(new In.InteractProp { entity = "hero_1", prop = cot.id });
            Assert.That(game.Board.State.E("hero_1").hp, Is.EqualTo(game.Board.State.E("hero_1").maxHp));

            // back to the road: the bands abroad walk their rounds
            yield return TakeTheRoad(game, Zones.Overworld);
            var before = game.Board.State.entities.Values.Where(e => Bands.Of(e)?.StartsWith("wild_") == true).ToDictionary(e => e.id, e => e.pos);
            for (var i = 0; i < 4; i++)
            {
                game.Board.Dispatch(new In.AdvanceWorldBeat());
                yield return null;
            }
            yield return Idle(game);
            Assert.That(game.Board.State.mode, Is.EqualTo("free_roam"));
            Assert.That(before.Any(kv => game.Board.State.E(kv.Key).pos != kv.Value), Is.True, "nobody patrolled");

            // two camps: the toll's writ for the gate, the goblins' map for the cellar
            foreach (var cache in new[] { "cache_bridge", "cache_goblin" })
            {
                var camp = game.Board.State.Copy();
                var chamber = Act1.CampOf(cache).chamber;
                foreach (var foe in camp.entities.Values.Where(e => Bands.Of(e) == chamber)) { foe.dead = true; foe.hp = 0; }
                Beside(camp, "hero_1", camp.E(cache));
                Put(game, camp);
                yield return null;
                game.Board.Dispatch(new In.LootContainer { entity = "hero_1", prop = cache });
                Assert.That(game.Board.State.looted.Get(cache), Is.True, cache);
                yield return Idle(game);
            }

            yield return TakeTheRoad(game, Zones.LargeTown);
            Assert.That(game.Board.State.E("captain"), Is.Not.Null);
            yield return TakeTheRoad(game, Zones.Tavern);

            // down into the cellar, which the map has something to say about, and lock the run
            game.Hud.Modals.Quest();
            yield return null;
            Click(game, "descend");
            yield return null;
            game.Board.AiEnabled = false;
            var floor = game.Board.State;
            Assert.That(floor.grid.roomId, Is.EqualTo(FloorBuilder.FloorId));
            Assert.That(floor.grid.edges.Values.Where(e => e.secret != null).All(e => e.secret.found), Is.True, "the goblins' map marks the hidden doors");
            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            Assert.That(game.Solo.ResumeLabel, Is.Not.Null, "the floor is locked for this run");
            game.Solo.Resume();
            yield return null;
            game.Board.AiEnabled = false;

            // the Warden falls and the company steps through
            var sanctum = game.Board.State.Copy();
            var boss = sanctum.entities.Values.Single(e => e.archetype == "vaelen_ashcrown");
            boss.hp = 0; boss.dead = true;
            var gate = Waygate.Of(sanctum);
            gate.state = Waygate.Unsealed;
            sanctum.E("hero_1").pos = new Aetherfall.Engine.Tile(gate.pos.x + 1, gate.pos.y - 1);
            Put(game, sanctum);
            yield return null;
            game.Board.Dispatch(new In.InteractProp { entity = "hero_1", prop = gate.id });
            Assert.That(game.Board.State.E(gate.id).state, Is.EqualTo(Waygate.Entered));
            yield return Idle(game);
            game.Solo.Save();
            var won = SaveCodec.Read(File.ReadAllText(game.Solo.FilePath));
            Assert.That(won.actOneComplete, Is.True);
            Assert.That(won.world.zones[Zones.Overworld].looted.Get("cache_bridge"), Is.True);
        }

        [UnityTest]
        public IEnumerator TheCompanyWalksFromTheTavernToTheHamletAndBack()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b);
            game.Hud.Modals.Close("guide");
            game.Hud.Refresh();
            Click(game, "nav-road");
            yield return null;
            game.Board.AiEnabled = false;
            yield return Idle(game);
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo(Wildlands.Town));
            yield return TakeTheRoad(game, Zones.Overworld);
            Assert.That(game.Solo.World.zone, Is.EqualTo(Zones.Overworld));
            var hurt = game.Board.State.Copy();
            hurt.E("hero_1").hp = 2;
            var slain = hurt.entities.Values.First(e => e.faction == "hostile" && e.kind != "prop");
            slain.hp = 0; slain.dead = true;
            var dead = slain.id;
            Put(game, hurt);
            yield return null;

            yield return TakeTheRoad(game, Zones.SmallTown);
            Assert.That(game.Board.State.E("hero_1").hp, Is.EqualTo(2), "the road mends nothing");
            Assert.That(game.Solo.World.zone, Is.EqualTo(Zones.SmallTown));

            // quitting in the hamlet comes back to the hamlet
            game.Solo.Save();
            Quit(game);
            yield return Launch(b => game = b);
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo(Wildlands.Hamlet));
            Assert.That(game.Board.State.E("hero_1").hp, Is.EqualTo(2));
            game.Board.AiEnabled = false;

            yield return TakeTheRoad(game, Zones.Overworld);
            var road = game.Board.State;
            Assert.That(road.E(dead) == null || road.E(dead).dead, "the camp did not refill");

            var writ = game.Board.State.Copy();
            writ.looted["cache_bridge"] = true;
            Put(game, writ);
            yield return null;
            yield return TakeTheRoad(game, Zones.LargeTown);
            Assert.That(game.Board.State.E("hero_1").hp, Is.EqualTo(2), "nothing mends in the streets");
            yield return TakeTheRoad(game, Zones.Tavern);
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"));
            Assert.That(game.Board.State.E("hero_1").hp, Is.GreaterThan(2), "the tavern's rest mends the company");
        }

        [UnityTest]
        public IEnumerator AFightInTheCellarCannotBeWalkedOrQuitAwayFrom()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b);
            game.Hud.Modals.Close("guide");
            game.Hud.Put(Scenarios.Contract(new FloorOptions { seed = 731 }));
            yield return null;
            game.Board.AiEnabled = false;
            game.Board.Dispatch(new In.EnterTactical());
            var hurt = game.Board.State.Copy();
            Assert.That(hurt.mode, Is.EqualTo("tactical"));
            hurt.E("hero_1").hp = 1;
            Put(game, hurt);
            yield return null;
            yield return Idle(game);
            game.Hud.Refresh();
            var hash = game.Board.Store.Hash();

            Assert.That(game.Solo.CannotLeave, Is.True);
            Click(game, "nav-tavern");
            game.Hud.Travel(Scenarios.Tavern);
            game.Hud.Travel(RoomCatalog.Ids[1]);
            yield return null;
            Assert.That(game.Board.Store.Hash(), Is.EqualTo(hash), "neither the tavern nor a practice board is a way out");
            Assert.That(game.Board.Flash, Does.Contain("middle of a fight"));
            Quit(game);

            yield return Launch(b => game = b);
            var back = game.Board.State;
            Assert.That(back.grid.roomId, Is.EqualTo("t00_act1_floor"), "straight back into the fight");
            Assert.That(back.mode, Is.EqualTo("tactical"));
            Assert.That(back.E("hero_1").hp, Is.EqualTo(1), "nobody was rested");
            game.Board.AiEnabled = false;

            // once it is over, the way home is open again
            game.Board.Dispatch(new In.EndCombat { force = true });
            Assert.That(game.Solo.CannotLeave, Is.False);
            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"));
            Assert.That(game.Solo.ResumeLabel, Does.Contain("Seed 731"));
        }

        [UnityTest]
        public IEnumerator AbandoningARunAsksTwiceAndRollsANewContract()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b);
            game.Hud.Modals.Close("guide");
            game.Hud.Put(Scenarios.Contract(new FloorOptions { seed = 9 }));
            yield return null;
            game.Hud.Travel(Scenarios.Tavern);
            yield return null;

            game.Hud.Modals.Quest();
            yield return null;
            Click(game, "abandon-run");
            Assert.That(game.Solo.ResumeLabel, Is.Not.Null, "one click only asks");
            Click(game, "abandon-run");
            yield return null;
            Assert.That(game.Solo.ResumeLabel, Is.Null);
            Assert.That(game.Hud.Root.Q("descend"), Is.Not.Null, "and the new contract is on the table");
            Assert.That(SaveCodec.Read(File.ReadAllText(game.Solo.FilePath)).activeRun, Is.Null);
        }

        static void Click(TabletopBootstrap b, string name)
        {
            var e = b.Hud.Root.Q(name);
            Assert.That(e, Is.Not.Null, "no element named " + name);
            using (var click = ClickEvent.GetPooled())
            {
                click.target = e;
                e.SendEvent(click);
            }
        }

        static System.Collections.Generic.List<Entity> Heroes(TabletopBootstrap b) =>
            b.Board.State.entities.Values.Where(e => e.faction == "party").OrderBy(e => e.id, System.StringComparer.Ordinal).ToList();

        /// <summary>Turn the class button until this slot holds the class.</summary>
        static IEnumerator Make(TabletopBootstrap b, int slot, string cls)
        {
            for (var i = 0; i < 4 && b.Hud.Modals.Draft[slot].classId != cls; i++)
            {
                Click(b, "roster-class-" + slot);
                yield return null;
            }
            Assert.That(b.Hud.Modals.Draft[slot].classId, Is.EqualTo(cls));
        }

        [UnityTest]
        public IEnumerator TheRosterLedgerMakesALoneHeroOrFourOfAKindAndTheSaveKeepsThem()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b);
            game.Hud.Modals.Close("guide");
            yield return null;
            Click(game, "nav-roster");
            Assert.That(game.Hud.Modals.Top, Is.EqualTo("roster"));
            for (var i = 3; i > 0; i--) { Click(game, "roster-remove-" + i); yield return null; }
            yield return Make(game, 0, "rogue");
            Click(game, "roster-confirm");
            yield return null;
            Assert.That(Heroes(game).Select(e => e.id + " " + e.classKit.classId), Is.EqualTo(new[] { "hero_1 rogue" }), "no one is hired to go along");
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"));

            Quit(game);
            yield return Launch(b => game = b);
            Assert.That(Heroes(game).Select(e => e.id + " " + e.classKit.classId), Is.EqualTo(new[] { "hero_1 rogue" }), "the save keeps the roster");

            Click(game, "nav-roster");
            for (var i = 0; i < 3; i++) { Click(game, "roster-add"); yield return null; }
            for (var i = 0; i < 4; i++) yield return Make(game, i, "wizard");
            Click(game, "roster-confirm");
            yield return null;
            var four = Heroes(game);
            Assert.That(four.Select(e => e.id), Is.EqualTo(new[] { "hero_1", "hero_2", "hero_3", "hero_4" }));
            Assert.That(four.Select(e => e.classKit.classId), Is.All.EqualTo("wizard"));
            Assert.That(four.Select(e => e.name).Distinct().Count(), Is.EqualTo(4));
            Assert.That(four.Select(e => e.tint).Distinct().Count(), Is.EqualTo(4));

            game.Hud.Put(Scenarios.Contract(new FloorOptions { seed = 731, party = Party.On(game.Board.State) }));
            yield return null;
            Assert.That(Heroes(game).Count(e => e.classKit?.classId == "wizard"), Is.EqualTo(4));

            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            game.Hud.Modals.Boards();
            Click(game, "clear-save");
            Click(game, "clear-save");
            Assert.That(game.Hud.Modals.Top, Is.EqualTo("roster"), "a new campaign asks who is going");
            Click(game, "roster-confirm");
            yield return null;
            Assert.That(Heroes(game).Select(e => e.classKit.classId), Is.EqualTo(new[] { "fighter", "rogue", "wizard", "cleric" }));
        }

        [UnityTest]
        public IEnumerator ASaveFromBeforeTheRosterKeepsItsGearThoughItsFloorIsGone()
        {
            // as the old game wrote it: heroes named by class, on the saved floor and in the carry-over, no roster
            var state = Encounters.BuildFloorEncounter(FloorBuilder.Build(731), new FloorOptions { seed = 731 });
            foreach (var hero in state.entities.Values.Where(e => e.kind == "pc").ToList())
            {
                state.entities.Remove(hero.id);
                hero.id = hero.classKit.classId;
                state.entities[hero.id] = hero;
            }
            var carry = Campaign.Extract(state);
            foreach (var build in carry.heroes.Values) build.classId = null;
            state.E("rogue").equipped["main_hand"] = carry.heroes["rogue"].equipped["main_hand"] = "rapier";
            var old = SaveCodec.Write(new SoloSave
            {
                savedAt = 1, guideSeen = true, carryover = carry, partyLevel = 1,
                scenario = new SaveScenario { roomKey = "floor", seed = 731, encounterTier = "standard" },
                activeRun = new SavedRun { seed = 731, state = state, visited = new System.Collections.Generic.List<string>() },
            });
            Assert.That(old, Is.Not.Null);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, SaveCodec.FileName), old);

            TabletopBootstrap game = null;
            yield return Launch(b => game = b);
            Assert.That(Heroes(game).Select(e => e.id), Is.EqualTo(new[] { "hero_1", "hero_2", "hero_3", "hero_4" }));
            Assert.That(game.Board.State.E("hero_2").equipped["main_hand"], Is.EqualTo("rapier"));
            Assert.That(game.Solo.ResumeLabel, Is.Null, "a floor from the old builder cannot be rebuilt");
            Assert.That(game.Board.Flash, Does.Contain("kept its gear"));
            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            Assert.That(game.Board.State.E("hero_2").classKit.classId, Is.EqualTo("rogue"));
            Assert.That(game.Board.State.E("hero_2").equipped["main_hand"], Is.EqualTo("rapier"), "gear follows its owner to the new slot");
        }

        [UnityTest]
        public IEnumerator TheLobbyRebuildsThePartyAndSeatsThePlayers()
        {
            TabletopBootstrap host = null, guest = null;
            yield return Launch(b => host = b, false);
            yield return Launch(b => guest = b, false);
            const string code = "E2E9";
            var open = host.Table.HostOn(LocalLoopbackTransport.Host(code), "Host", code);
            for (var i = 0; i < 600 && !open.IsCompleted; i++) yield return null;
            var join = guest.Table.JoinOn(LocalLoopbackTransport.Join(code), "Guest");
            for (var i = 0; i < 600 && !join.IsCompleted; i++) yield return null;
            Assert.That(join.IsCompleted && !join.IsFaulted, Is.True, join.Exception?.Message);
            for (var i = 0; i < 300 && !host.Table.Players.Any(p => p.uid == guest.Table.Uid); i++) yield return null;

            host.Hud.Modals.Lobby();
            yield return null;
            Click(host, "lobby-party");
            yield return null;
            Click(host, "roster-remove-3");
            yield return null;
            for (var i = 0; i < 3; i++) yield return Make(host, i, "cleric");
            // seats cycle host, shared, then each guest
            Click(host, "roster-seat-2");
            var label = host.Hud.Root.Q("roster-seat-2").Q<UnityEngine.UIElements.Label>();
            for (var i = 0; i < 3 && label.text != "Guest"; i++) Click(host, "roster-seat-2");
            Assert.That(label.text, Is.EqualTo("Guest"));
            Click(host, "roster-confirm");
            yield return null;
            Assert.That(host.Hud.Modals.Top, Is.EqualTo("lobby"));
            Click(host, "lobby-start");
            for (var i = 0; i < 300 && (Heroes(guest).Count != 3 || guest.Table.Meta.seats.Get("hero_3") != guest.Table.Uid); i++) yield return null;
            Assert.That(Heroes(guest).Select(e => e.classKit.classId), Is.EqualTo(new[] { "cleric", "cleric", "cleric" }));
            Assert.That(guest.Table.Meta.seats.Get("hero_3"), Is.EqualTo(guest.Table.Uid));
            Assert.That(guest.Table.Meta.seats.Keys, Is.EquivalentTo(new[] { "hero_1", "hero_2", "hero_3" }), "the dismissed seat is gone");

            var seq = host.Board.State.seq;
            guest.Board.Dispatch(new In.Face { entity = "hero_3", facing = 3 });
            for (var i = 0; i < 300 && (host.Board.State.seq <= seq || guest.Board.State.seq != host.Board.State.seq); i++) yield return null;
            Assert.That(host.Board.State.E("hero_3").facing, Is.EqualTo(3));
            guest.Table.Leave();
            host.Table.Leave();
        }

        [UnityTest]
        public IEnumerator LeavingATableReturnsToYourOwnCampaign()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b);
            game.Hud.Modals.Close("guide");
            game.Board.Dispatch(new In.GrantSampleLoot());
            var mine = game.Board.State.stash.Count + game.Board.State.inventory.Values.Sum();
            const string code = "E2E8";
            var open = game.Table.HostOn(LocalLoopbackTransport.Host(code), "Host", code);
            for (var i = 0; i < 600 && !open.IsCompleted; i++) yield return null;
            game.Table.Travel(Scenarios.Build("t01_cellar_stair"));
            for (var i = 0; i < 60; i++) yield return null;
            game.Table.Leave();
            yield return null;
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"));
            Assert.That(game.Board.State.stash.Count + game.Board.State.inventory.Values.Sum(), Is.EqualTo(mine), "the campaign is as it was");
        }

        static IEnumerator Until(System.Func<bool> done, string what, float seconds = 30)
        {
            var limit = Time.realtimeSinceStartup + seconds;
            while (!done())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(limit), what);
                yield return null;
            }
        }

        static bool Level(TabletopBootstrap a, TabletopBootstrap b) =>
            a.Board.State.grid.roomId == b.Board.State.grid.roomId && a.Board.State.seq == b.Board.State.seq && a.Board.Store.Hash() == b.Board.Store.Hash();

        /// <summary>The host stands a hero it drives by a signpost and takes the road; the whole table goes.</summary>
        IEnumerator TableTakesTheRoad(TabletopBootstrap host, TabletopBootstrap guest, string zone)
        {
            var hero = host.Table.Meta.seats.Keys.First(h => host.Table.CanDrive(h));
            var state = host.Board.State.Copy();
            var sign = state.entities.Values.Single(e => e.kind == "prop" && e.tags.Contains(Exits.ToPrefix + zone));
            Beside(state, hero, sign);
            host.Put(Scenarios.For(state));      // for the whole table
            yield return Until(() => Level(host, guest) && host.Board.State.E(hero).pos.Dist(sign.pos) <= 1.5, "the hero never got to the signpost");
            host.Table.Submit(new In.InteractProp { entity = hero, prop = sign.id });
            yield return Until(() => host.Board.State.grid.roomId == Zones.BoardOf(zone) && Level(host, guest), "the road led nowhere for the table");
        }

        [UnityTest]
        public IEnumerator ATableSurvivesLostLinksAndRemembersTheCountryUnderANewHost()
        {
            TabletopBootstrap host = null, guest = null;
            yield return Launch(b => host = b, false);
            yield return Launch(b => guest = b, false);
            host.Put(Scenarios.Build(Wildlands.Road));
            yield return null;
            host.Board.AiEnabled = guest.Board.AiEnabled = false;
            const string code = "E2E6";
            var open = host.Table.HostOn(LocalLoopbackTransport.Host(code), "Host", code);
            yield return Until(() => open.IsCompleted, "hosting");
            var join = guest.Table.JoinOn(LocalLoopbackTransport.Join(code), "Guest");
            yield return Until(() => join.IsCompleted, "joining");
            Assert.That(join.IsFaulted, Is.False, join.Exception?.Message);
            var mine = (string)null;
            yield return Until(() => (mine = guest.Table.Meta.seats.Where(kv => kv.Value == guest.Table.Uid).Select(kv => kv.Key).FirstOrDefault()) != null, "no hero for the newcomer");

            // a guest asks the host for a hero and gives it back
            var spare = host.Table.Meta.seats.First(kv => kv.Value == host.Table.Uid).Key;
            guest.Table.Claim(spare);
            yield return Until(() => host.Table.Meta.seats.Get(spare) == guest.Table.Uid && guest.Table.Meta.seats.Get(spare) == guest.Table.Uid, "the claim");
            guest.Table.Release(spare);
            yield return Until(() => guest.Table.Meta.seats.Get(spare) == Protocol.Host, "the release");

            // the guest's line drops: the same player is back, in the same seat
            var who = guest.Table.Uid;
            var line = guest.Table.Transport;
            ((ReplicaTransport)line).Sever();
            yield return Until(() => guest.Table.Transport != line && !guest.Table.Reconnecting, "the guest never rejoined");
            Assert.That(guest.Table.Uid, Is.EqualTo(who));
            Assert.That(guest.Table.Meta.seats.Get(mine), Is.EqualTo(who));
            guest.Board.Dispatch(new In.Face { entity = mine, facing = 3 });
            yield return Until(() => host.Board.State.E(mine).facing == 3 && Level(host, guest), "play after the guest rejoined");

            // the host's line drops, and it was the one holding the port: it comes back and hosts again
            line = host.Table.Transport;
            ((ReplicaTransport)line).Sever();
            yield return Until(() => host.Table.Transport != line && !host.Table.Reconnecting && host.Table.IsHost, "the host never rejoined");
            Assert.That(guest.Table.IsHost, Is.False);
            guest.Board.Dispatch(new In.Face { entity = mine, facing = 5 });
            yield return Until(() => host.Board.State.E(mine).facing == 5 && Level(host, guest), "play after the host rejoined", 45);

            // something that only the road board remembers
            var road = host.Board.State.Copy();
            var gone = road.entities.Values.First(e => (Bands.Of(e) ?? "").StartsWith("wild_")).id;
            road.entities.Remove(gone);
            host.Put(Scenarios.For(road));
            yield return Until(() => guest.Board.State.E(gone) == null && Level(host, guest), "the change");
            yield return TableTakesTheRoad(host, guest, Zones.SmallTown);

            host.Table.PassHost(guest.Table.Uid);
            yield return Until(() => guest.Table.IsHost && !host.Table.IsHost, "the hand-over");
            yield return TableTakesTheRoad(guest, host, Zones.Overworld);
            Assert.That(guest.Board.State.E(gone), Is.Null, "the new host remembers the road as it was left");
            Assert.That(host.Board.State.E(gone), Is.Null);

            guest.Table.Leave();
            host.Table.Leave();
        }

        [UnityTest]
        public IEnumerator TwoCopiesShareATableOverLoopback()
        {
            TabletopBootstrap host = null, guest = null;
            yield return Launch(b => host = b, false);
            yield return Launch(b => guest = b, false);
            const string code = "E2E7";
            var open = host.Table.HostOn(LocalLoopbackTransport.Host(code), "Host", code);
            for (var i = 0; i < 600 && !open.IsCompleted; i++) yield return null;
            Assert.That(open.IsCompleted && !open.IsFaulted, Is.True);
            var link = LocalLoopbackTransport.Join(code);
            Assert.That(link, Is.Not.Null);
            var join = guest.Table.JoinOn(link, "Guest");
            for (var i = 0; i < 600 && !join.IsCompleted; i++) yield return null;
            Assert.That(join.IsCompleted && !join.IsFaulted, Is.True, join.Exception?.Message);

            var mine = (string)null;
            for (var i = 0; i < 300 && mine == null; i++)
            {
                yield return null;
                mine = guest.Table.Meta.seats.Where(kv => kv.Value == guest.Table.Uid).Select(kv => kv.Key).FirstOrDefault();
            }
            Assert.That(mine, Is.Not.Null, "a newcomer is given a hero");

            var seq = host.Board.State.seq;
            guest.Board.Dispatch(new In.Face { entity = mine, facing = 135 });
            for (var i = 0; i < 300 && (guest.Board.State.seq <= seq || guest.Board.State.seq != host.Board.State.seq); i++) yield return null;
            Assert.That(guest.Board.State.seq, Is.GreaterThan(seq));
            Assert.That(guest.Board.Store.Hash(), Is.EqualTo(host.Board.Store.Hash()));

            guest.Table.Leave();
            host.Table.Leave();
        }
    }

    static class E2e
    {
        public static CodexLog Codex(this TabletopBootstrap b) => b.Hud.Codex.Log;
    }
}
#endif
