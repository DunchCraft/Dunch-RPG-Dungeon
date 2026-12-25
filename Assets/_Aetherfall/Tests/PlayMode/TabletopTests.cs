#if UNITY_EDITOR
// Step 4 gate: the board is driven with a fixed time step, so every frame of movement can be inspected.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.UI;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Grid = Aetherfall.Engine.Grid;
using Object = UnityEngine.Object;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.Tests.PlayMode
{
    public class TabletopTests
    {
        const float Dt = 1f / 60;
        const string Room = "t04_guardhouse_barracks";

        TabletopAssets assets;
        readonly List<TabletopBoard> boards = new List<TabletopBoard>();

        [SetUp]
        public void Load()
        {
            assets = AssetDatabase.LoadAssetAtPath<TabletopAssets>("Assets/_Aetherfall/Settings/TabletopAssets.asset");
            Assert.That(assets, Is.Not.Null, "run Aetherfall/Build Tabletop Scene first");
        }

        [TearDown]
        public void Unload()
        {
            foreach (var b in boards) if (b != null) Object.DestroyImmediate(b.gameObject);
            boards.Clear();
        }

        TabletopBoard Make(Scenario scenario, bool quiet = true)
        {
            var board = TabletopBoard.Create(assets);
            boards.Add(board);
            board.AutoTick = false;
            if (quiet) { board.AiEnabled = false; board.WorldRuns = false; }
            board.Load(scenario.state, scenario.dressing, scenario.title, scenario.focus);
            return board;
        }

        static Scenario Peaceful(string key)
        {
            var s = Scenarios.Build(key);
            foreach (var id in s.state.entities.Values.Where(e => e.faction == "hostile").Select(e => e.id).ToList()) s.state.entities.Remove(id);
            return s;
        }

        static void Run(TabletopBoard board, float seconds, Action eachFrame = null)
        {
            for (var t = 0f; t < seconds; t += Dt) { board.Advance(Dt); eachFrame?.Invoke(); }
        }

        static void Settle(TabletopBoard board, float limit = 30, Action eachFrame = null)
        {
            for (var t = 0f; t < limit; t += Dt)
            {
                board.Advance(Dt);
                eachFrame?.Invoke();
                if (t > 0.3f && board.Idle) return;
            }
            Assert.Fail($"the board never settled (busy {board.Busy}, walking {board.Strides.Walking})");
        }

        static List<Ev.Moved> Moves(TabletopBoard b, string id) => b.Store.log.OfType<Ev.Moved>().Where(m => m.entity == id && m.path.Count > 0).ToList();

        static double Dist(Tile a, Tile b) => Math.Sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y));

        /// <summary>Cells the hero could walk to, with their cost, in a fixed order.</summary>
        static List<(Tile at, double cost)> Reachable(TabletopBoard b, string hero, double budget = 200) =>
            Pathfinding.ReachableTiles(b.State, hero, budget).Select(kv => (Str.ParseKey(kv.Key), kv.Value)).ToList();

        static void AssertStandsWhereTheRulesSay(TabletopBoard b)
        {
            foreach (var t in b.Tokens.Values)
                Assert.That(Vector3.Distance(t.Position, Coords.World(b.Director.Mirror.E(t.Id).pos)), Is.LessThan(0.03f), $"{t.Id} is drawn away from its engine position");
        }

        static Ray Down(Tile at) => new Ray(Coords.World(at, 30), Vector3.down);

        static void Point(TabletopBoard b, Tile at) { b.Hover(Down(at)); b.Preview(); }

        /// <summary>Start a fight and pass until a hero has the turn.</summary>
        static void HeroTurn(TabletopBoard b)
        {
            b.Dispatch(new In.EnterTactical());
            for (var i = 0; i < 20 && b.State.E(b.State.turn.active)?.faction != "party"; i++) b.Dispatch(new In.EndTurn());
            Settle(b);
            Assert.That(b.State.mode, Is.EqualTo("tactical"));
            Assert.That(b.State.E(b.State.turn.active).faction, Is.EqualTo("party"));
            b.Select(b.State.turn.active);
        }

        static Tile FarFromFoes(TabletopBoard b, string hero, Func<double, bool> cost)
        {
            var foes = b.State.entities.Values.Where(e => e.faction == "hostile" && e.kind != "prop").ToList();
            return Reachable(b, hero).Where(c => cost(c.cost) && foes.All(f => Dist(f.pos, c.at) > 2.5)).OrderByDescending(c => c.cost).ThenBy(c => c.at.x).ThenBy(c => c.at.y).First().at;
        }

        // ---------------------------------------------------------------- movement

        /// <summary>A fighter with a lone skeleton a short walk away, on the fighter's turn.</summary>
        (TabletopBoard board, string hero, Entity foe) Standoff()
        {
            var scenario = Peaceful(Room);
            var state = scenario.state;
            var hero = state.entities.Values.First(e => e.classKit?.classId == "fighter").id;
            var at = state.E(hero).pos;
            var spot = Pathfinding.ReachableTiles(state, hero, 4).Select(kv => (at: Str.ParseKey(kv.Key), cost: kv.Value))
                .Where(x => Grid.Span(x.at, at) >= 3).Select(x => x.at).First();
            var foe = Creatures.Skeleton("bones", spot, false, 0);
            foe.awareness = "ALERT";
            state.entities[foe.id] = foe;
            state.mode = "tactical";
            state.round = 1;
            state.initiative = new List<InitEntry> { new InitEntry { id = hero, total = 20, dex = 10 }, new InitEntry { id = foe.id, total = 5, dex = 10 } };
            state.turn.res[hero] = Aetherfall.Engine.Resources.Fresh();
            state.turn.res[foe.id] = Aetherfall.Engine.Resources.Fresh();
            state.turn.active = hero;
            state.turn.moveLeft[hero] = 6;
            state.turn.diagParity[hero] = 0;
            var board = Make(scenario);
            board.Select(hero);
            return (board, hero, foe);
        }

        [UnityTest]
        public IEnumerator AClickOnAFoeOutOfReachWalksUpAndStrikes()
        {
            var (board, hero, foe) = Standoff();
            Assert.That(Combat.PreviewAttack(board.State, hero, foe.id).ok, Is.False, "starts out of reach");
            Settle(board);
            Point(board, foe.pos);
            Assert.That(board.Hint, Does.Contain("then attack with"));
            board.Click();
            Settle(board);
            Assert.That(Moves(board, hero), Is.Not.Empty);
            Assert.That(board.Store.log.OfType<Ev.Attacked>().Count(a => a.attacker == hero && a.target == foe.id), Is.EqualTo(1));
            yield return null;
        }

        [UnityTest]
        public IEnumerator AnOpenConversationDoesNotPinTheParty([Values(false, true)] bool fighting)
        {
            var scenario = Peaceful(Room);
            var state = scenario.state;
            var hero = state.entities.Values.First(e => e.classKit?.classId == "fighter").id;
            var at = state.E(hero).pos;
            var near = Pathfinding.ReachableTiles(state, hero, 8).Select(kv => Str.ParseKey(kv.Key))
                .First(t => Grid.Span(t, at) >= 3 && Grid.Span(t, at) <= 5 && Los.HasLineOfSight(state, at, t));
            var talker = Creatures.Enemy("cult_initiate", "talker", near);
            state.entities[talker.id] = talker;
            if (fighting)
            {
                state.mode = "tactical";
                state.round = 1;
                state.initiative = new List<InitEntry> { new InitEntry { id = hero, total = 20, dex = 10 } };
                state.turn.res[hero] = Aetherfall.Engine.Resources.Fresh();
                state.turn.active = hero;
                state.turn.moveLeft[hero] = 6;
                state.turn.diagParity[hero] = 0;
            }
            var board = Make(scenario);
            board.Select(hero);
            board.Dispatch(new In.StartParley { entity = hero, target = talker.id });
            Assert.That(board.State.parley?.npcId, Is.EqualTo(talker.id), "the talk opened");
            var before = Moves(board, hero).Count;
            board.WalkTo(Reachable(board, hero, 4).First(c => c.cost >= 2).at);
            Run(board, 3);
            Assert.That(Moves(board, hero).Count, Is.GreaterThan(before), "the hero never set off");
            yield return null;
        }

        [UnityTest]
        public IEnumerator HoveringAWalkOutOfAFoesReachWarnsOfTheFreeSwing()
        {
            var (board, hero, foe) = Standoff();
            Settle(board);
            Point(board, foe.pos);
            board.Click();                                   // now toe to toe
            Settle(board);
            var away = Reachable(board, hero, board.State.turn.moveLeft.Get(hero)).Where(x => x.cost > 0)
                .OrderByDescending(x => Dist(x.at, foe.pos)).First().at;
            Point(board, away);
            Assert.That(board.Hint, Does.StartWith("OPPORTUNITY ATTACK from"));
            Assert.That(board.Threats, Is.EqualTo(new[] { foe.id }));
            Assert.That(board.Overlays.WarningText, Is.EqualTo("Opportunity attack!"));
            Point(board, board.State.E(hero).pos);
            Assert.That(board.Threats, Is.Empty);
            Assert.That(board.Overlays.WarningText, Is.Null);
            yield return null;
        }

        [UnityTest]
        public IEnumerator TenSpamClicksNeverTeleport()
        {
            var board = Make(Peaceful(Room));
            var hero = board.Selected;
            var token = board.Token(hero);
            var spots = Reachable(board, hero).Where(c => c.cost >= 3).OrderBy(c => c.at.x * 7919 % 13 + c.at.y * 104729 % 17).ThenBy(c => c.at.x).ThenBy(c => c.at.y).Select(c => c.at).ToList();
            Assert.That(spots.Count, Is.GreaterThanOrEqualTo(10));
            var before = token.Position;
            var largest = 0f;
            void Watch()
            {
                var step = Vector3.Distance(before, token.Position);
                largest = Mathf.Max(largest, step);
                before = token.Position;
                Assert.That(step, Is.LessThanOrEqualTo(TokenView.RunSpeed * Dt + 0.001f), "the hero jumped");
            }
            for (var click = 0; click < 10; click++)
            {
                board.WalkTo(spots[click * spots.Count / 10]);
                Run(board, 0.05f + click % 4 * 0.3f, Watch);
            }
            Settle(board, 40, Watch);
            Assert.That(largest, Is.GreaterThan(0), "the hero never moved");
            var at = board.Store.log.Count > 0 ? board.Director.Mirror.E(hero).pos : default;
            var goal = spots[9 * spots.Count / 10];
            Assert.That(Dist(at, Pathfinding.NearestStand(board.State, hero, goal) ?? goal), Is.LessThan(0.8), "the last click decides where the hero ends up");
            AssertStandsWhereTheRulesSay(board);
            var moves = Moves(board, hero);
            Assert.That(moves.Count, Is.GreaterThan(3), "the walk is made of strides");
            foreach (var move in moves) Assert.That(move.cost, Is.LessThanOrEqualTo(StrideController.Stride * 1.5), "a stride is about six feet");
            Assert.That(board.Store.log.OfType<Ev.Teleported>(), Is.Empty);
            yield return null;
        }

        [UnityTest]
        public IEnumerator EscBeforeTheFirstStepSpendsNothing()
        {
            var board = Make(Scenarios.Build(Room));
            HeroTurn(board);
            var hero = board.Selected;
            var start = board.State.E(hero).pos;
            var left = board.State.turn.moveLeft.Get(hero);
            var strides = Moves(board, hero).Count;
            board.WalkTo(FarFromFoes(board, hero, c => c >= 3 && c <= left));
            Run(board, StrideController.Grace - 0.08f);
            Assert.That(board.Strides.Walking, Is.True);
            board.Cancel();
            Run(board, 1);
            Assert.That(Moves(board, hero).Count, Is.EqualTo(strides));
            Assert.That(board.State.turn.moveLeft.Get(hero), Is.EqualTo(left));
            Assert.That(board.State.E(hero).pos, Is.EqualTo(start));
            Assert.That(board.Flash, Is.EqualTo("Movement cancelled"));
            AssertStandsWhereTheRulesSay(board);
            yield return null;
        }

        [UnityTest]
        public IEnumerator EscMidWalkHaltsAtTheStrideAndKeepsTheRest()
        {
            var board = Make(Scenarios.Build(Room));
            HeroTurn(board);
            var hero = board.Selected;
            var token = board.Token(hero);
            var left = board.State.turn.moveLeft.Get(hero);
            var goal = FarFromFoes(board, hero, c => c >= 3.5 && c <= left);
            board.WalkTo(goal);
            for (var i = 0; i < 120 && Moves(board, hero).Count == 0; i++) board.Advance(Dt);
            Run(board, 0.15f);
            Assert.That(token.Moving, Is.True);
            board.Cancel();
            Assert.That(board.Flash, Does.StartWith("Halted"));
            var before = token.Position;
            Run(board, 3, () =>
            {
                Assert.That(Vector3.Distance(before, token.Position), Is.LessThanOrEqualTo(TokenView.RunSpeed * Dt + 0.001f));
                before = token.Position;
            });
            var moves = Moves(board, hero);
            Assert.That(moves.Count, Is.EqualTo(1), "no further stride after Esc");
            var rest = board.State.turn.moveLeft.Get(hero);
            Assert.That(rest, Is.EqualTo(left - moves[0].cost).Within(0.011));
            Assert.That(rest, Is.GreaterThan(1));
            Assert.That(Dist(board.State.E(hero).pos, goal), Is.GreaterThan(1));
            AssertStandsWhereTheRulesSay(board);
            // the kept movement can be spent on the same walk
            board.WalkTo(goal);
            Settle(board);
            Assert.That(Dist(board.State.E(hero).pos, goal), Is.LessThan(0.8));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ClickingPastTheMovementWalksToTheClosestSpot()
        {
            var board = Make(Scenarios.Build(Room));
            HeroTurn(board);
            var hero = board.Selected;
            var left = board.State.turn.moveLeft.Get(hero);
            var goal = FarFromFoes(board, hero, c => c > left + 2);
            Point(board, goal);
            Assert.That(board.Overlays.PathShown, Is.True);
            Assert.That(board.Overlays.Stop, Is.Not.Null, "the ruler marks where the movement gives out");
            Assert.That(board.Overlays.PillText, Does.Contain($"/ {Math.Round(left * 5)} ft"));
            var stop = board.Overlays.Stop.Value;
            board.WalkTo(goal);
            Assert.That(board.Overlays.Goal, Is.Not.Null);
            Assert.That(Dist(board.Overlays.Goal.Value, stop), Is.LessThan(0.3), "the gold ring shows the stop, not the click");
            Settle(board);
            Assert.That(Dist(board.State.E(hero).pos, stop), Is.LessThan(0.3));
            Assert.That(board.State.turn.moveLeft.Get(hero), Is.LessThan(0.3));
            AssertStandsWhereTheRulesSay(board);
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheWorldDriftsOnlyAfterTheFirstAction()
        {
            var board = Make(Scenarios.Build(Scenarios.Tavern));
            board.AiEnabled = true; board.WorldRuns = true;
            Run(board, 4);
            Assert.That(board.WorldBeats, Is.Zero, "nobody has done anything yet");
            board.Dispatch(new In.UseBasicAction { entity = board.Selected, action = "dodge" });
            Run(board, 4.5f);
            Assert.That(board.WorldBeats, Is.InRange(2, 4), "one beat every 1.35 seconds of real time");
            yield return null;
        }

        // ---------------------------------------------------------------- highlights

        static int LitRims(TokenView t) => t.Root.GetComponentsInChildren<Renderer>(true).Count(r => r.name == "rim" && r.enabled);
        static Material[] Skin(TokenView t) => t.Root.GetComponentsInChildren<Renderer>(true).Where(r => r.name != "rim").SelectMany(r => r.sharedMaterials).ToArray();

        /// <summary>A lit room with two skeletons of one kind placed well apart, both in the first hero's sight and reach.</summary>
        (TabletopBoard board, string a, string b) TwoSkeletons()
        {
            var scenario = Scenarios.Build(Room);
            var s = scenario.state;
            s.ambient = "bright";
            s.inventory["alchemist_fire"] = 2;
            var pair = s.entities.Values.Where(e => e.faction == "hostile" && e.kind == "monster").GroupBy(e => e.asset).First(g => g.Count() >= 2).Take(2).Select(e => e.id).ToList();
            var hero = s.entities.Values.First(e => e.faction == "party" && e.kind == "pc").id;
            var near = Pathfinding.ReachableTiles(s, hero, 4).Keys.Select(Str.ParseKey)
                .Where(t => Grid.Span(s.E(hero).pos, t) >= 2 && Grid.Span(s.E(hero).pos, t) <= 4 && Los.HasLineOfSight(s, s.E(hero).pos, t)).OrderBy(t => t.x).ThenBy(t => t.y).ToList();
            var first = near.First();
            var second = near.First(t => Grid.Span(first, t) >= 3);
            s.E(pair[0]).pos = first;
            s.E(pair[1]).pos = second;
            var board = Make(scenario);
            board.Select(hero);
            return (board, pair[0], pair[1]);
        }

        [UnityTest]
        public IEnumerator AreaHighlightsLightOnlyWhatIsCaught()
        {
            var (board, a, b) = TwoSkeletons();
            var skin = Skin(board.Token(b));
            board.SetPending(new PendingAction { kind = "throw", item = "alchemist_fire" });
            Point(board, board.State.E(a).pos);
            Assert.That(board.Highlights.Keys, Does.Contain(a));
            Assert.That(board.Highlights.Keys, Does.Not.Contain(b));
            Assert.That(LitRims(board.Token(a)), Is.GreaterThan(0));
            Assert.That(LitRims(board.Token(b)), Is.Zero, "its twin must stay dark");
            CollectionAssert.AreEqual(Skin(board.Token(a)), skin, "the same shared materials on both, untouched");
            CollectionAssert.AreEqual(Skin(board.Token(b)), skin);
            Point(board, board.State.E(b).pos);
            Assert.That(board.Highlights.Keys, Does.Contain(b));
            Assert.That(board.Highlights.Keys, Does.Not.Contain(a));
            Assert.That(LitRims(board.Token(a)), Is.Zero);
            Assert.That(LitRims(board.Token(b)), Is.GreaterThan(0));

            // a ring spell lights everyone inside it, friends in amber
            board.SetPending(new PendingAction { kind = "ability", ability = "fireball" });
            Point(board, board.State.E(a).pos);
            var centre = board.State.E(a).pos;
            var def = AbilityDefs.Get("fireball");
            var expected = AreaPreview.Hits(board.State, board.Selected, centre, "fireball").Select(h => h.id).OrderBy(x => x, StringComparer.Ordinal);
            CollectionAssert.AreEqual(expected, board.Highlights.Keys, $"radius {def.size}");
            foreach (var t in board.Tokens.Values) Assert.That(LitRims(t) > 0, Is.EqualTo(board.Highlights.ContainsKey(t.Id)), t.Id);
            foreach (var kv in board.Highlights.Where(kv => board.State.E(kv.Key).faction == "party")) Assert.That(kv.Value, Is.EqualTo(Tone.Warn));

            board.Cancel();
            board.Unhover();
            board.Preview();
            Assert.That(board.Highlights, Is.Empty);
            Assert.That(board.Tokens.Values.Sum(LitRims), Is.Zero);
            yield return null;
        }

        // ---------------------------------------------------------------- replay

        static void Play(TabletopBoard board, int intents)
        {
            board.Dispatch(new In.EnterTactical());
            Settle(board);
            for (var i = 0; i < intents && board.State.mode == "tactical"; i++)
            {
                var actor = board.State.turn.active;
                var intent = board.State.E(actor).faction == "hostile" ? MonsterAi.Next(board.State, actor) : HeroBot.Next(board.State, actor);
                var events = board.Dispatch(intent);
                if (events.All(e => e is Ev.Rejected || e is Ev.MoveRejected)) board.Dispatch(new In.EndTurn());
                Settle(board);
            }
        }

        [UnityTest]
        public IEnumerator ReplayEndsOnTheSameBoard()
        {
            var live = Make(Scenarios.Build(Room));
            var warnings = new List<string>();
            void Log(string message, string stack, LogType type) { if (type != LogType.Log) warnings.Add(message); }
            Application.logMessageReceived += Log;
            try
            {
                Play(live, 60);
                var replay = Make(Scenarios.Build(Room));
                replay.Feed(live.Store.log);
                Settle(replay, 240);
                Assert.That(live.Store.log.Count, Is.GreaterThan(80), "the fight should be long enough to exercise the playback");
                Assert.That(Canon.Hash(replay.Director.Mirror), Is.EqualTo(live.Store.Hash()));
                Assert.That(Canon.Hash(live.Director.Mirror), Is.EqualTo(live.Store.Hash()));
                CollectionAssert.AreEqual(live.Tokens.Keys, replay.Tokens.Keys);
                foreach (var t in live.Tokens.Values)
                {
                    var r = replay.Token(t.Id);
                    Assert.That(Vector3.Distance(t.Position, r.Position), Is.LessThan(0.03f), t.Id + " position");
                    Assert.That((r.Dead, r.Down, r.Hidden, r.Shade), Is.EqualTo((t.Dead, t.Down, t.Hidden, t.Shade)), t.Id);
                }
                AssertStandsWhereTheRulesSay(replay);
            }
            finally { Application.logMessageReceived -= Log; }
            Assert.That(warnings, Is.Empty, string.Join("\n", warnings.Distinct().Take(10)));
            yield return null;
        }

        [Test]
        public void CounterspellsRevealsAndSummonClocksReachTheBoard()
        {
            var state = Scenarios.Build(Room).state;
            var director = new EventDirector(state);
            var id = state.entities.Values.First(e => e.faction == "party").id;
            string Ops(EngineEvent ev) { ev.seq = director.Mirror.seq + 1; return string.Join(",", director.Push(ev).Select(c => c.op)); }
            Assert.That(Ops(new Ev.SpellCountered { caster = id, by = id, ability = "fireball" }), Is.EqualTo("countered"));
            Assert.That(Ops(new Ev.Revealed { entity = id }), Is.EqualTo("revealed"));
            Assert.That(Ops(new Ev.SummonTick { entity = id }), Is.EqualTo("budget"));
        }

        // ---------------------------------------------------------------- the rest of the view

        [UnityTest]
        public IEnumerator EveryBoardLoadsAndRuns()
        {
            var warnings = new List<string>();
            void Log(string message, string stack, LogType type) { if (type != LogType.Log) warnings.Add(message); }
            Application.logMessageReceived += Log;
            var board = TabletopBoard.Create(assets);
            boards.Add(board);
            board.AutoTick = false;
            try
            {
                foreach (var key in Scenarios.Keys)
                {
                    var s = Scenarios.Build(key);
                    board.Load(s.state, s.dressing, s.title, s.focus);
                    Run(board, 0.5f);
                    AssertStandsWhereTheRulesSay(board);
                    Assert.That(board.Lighting.LampCount, Is.GreaterThan(0), key);
                    yield return null;
                }
            }
            finally { Application.logMessageReceived -= Log; }
            Assert.That(warnings, Is.Empty, string.Join("\n", warnings.Distinct().Take(10)));
        }

        [UnityTest]
        public IEnumerator TheCameraTiltsWithinItsRangeAndCutsTheNearWalls()
        {
            var board = Make(Scenarios.Build(Room));
            var rig = board.Rig;
            rig.Orbit(0, 5000);
            Assert.That(rig.Pitch * Mathf.Rad2Deg, Is.EqualTo(56).Within(0.1));
            rig.Orbit(0, -5000);
            Assert.That(rig.Pitch * Mathf.Rad2Deg, Is.EqualTo(24).Within(0.1));
            var cut = new List<string>();
            for (var turn = 0; turn < 4; turn++)
            {
                rig.Yaw = Mathf.PI / 4 + turn * Mathf.PI / 2;
                Run(board, 0.6f);
                var sides = new[] { Side.N, Side.S, Side.E, Side.W }.Where(board.Room.IsSideCut).ToList();
                Assert.That(sides.Count, Is.EqualTo(2), "two walls face a corner view");
                cut.Add(string.Join("", sides));
            }
            Assert.That(cut.Distinct().Count(), Is.EqualTo(4));
            var fov = rig.Camera.fieldOfView;
            Assert.That(fov, Is.EqualTo(38).Within(0.01));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FogHidesWhatTheFloorPartyHasNotSeen()
        {
            var board = Make(Scenarios.Build(Scenarios.Floor));
            Run(board, 1);
            var foes = board.Tokens.Values.Where(t => t.Faction == "hostile").ToList();
            Assert.That(foes.Count, Is.GreaterThan(0));
            Assert.That(foes.Count(t => !t.Visible), Is.GreaterThan(0), "a whole floor cannot be in sight");
            Assert.That(board.Tokens.Values.Where(t => t.Faction == "party").All(t => t.Visible), Is.True);
            var hero = board.State.E(board.Selected).pos;
            Assert.That(board.Fog.IsVisible(hero.x, hero.y), Is.True);
            var g = board.State.grid;
            var unseen = 0;
            for (var y = 0; y < g.h; y++) for (var x = 0; x < g.w; x++) if (!board.Fog.IsExplored(x, y)) unseen++;
            Assert.That(unseen, Is.GreaterThan(g.w * g.h / 3));
            yield return null;
        }

        [UnityTest]
        public IEnumerator DoorsSwingAndRepaintOnlyTheirPatch()
        {
            var board = Make(Scenarios.Build(Scenarios.Floor));
            var key = board.State.grid.edges.First(kv => kv.Value.kind == "door" && kv.Value.door.state == "closed").Key;
            var parts = key.Split(',');
            var all = board.State.grid.w * board.State.grid.h * RoomLightingController.Subtexels * RoomLightingController.Subtexels;
            var slowest = 0.0;
            foreach (var state in new[] { "open", "closed", "open", "closed", "open" })
            {
                board.Dispatch(new In.SetDoor { x = int.Parse(parts[0]), y = int.Parse(parts[1]), dir = parts[2], state = state });
                Settle(board);
                Run(board, 0.4f);       // the leaf eases the last degree after the board is free again
                Assert.That(board.Room.DoorState(key), Is.EqualTo(state));
                Assert.That(Mathf.Abs(board.Room.DoorAngle(key)), Is.EqualTo(state == "open" ? 90 : 0).Within(1));
                Assert.That(board.Lighting.LastPatchTexels, Is.InRange(1, all / 2));
                if (slowest > 0 || state != "open") slowest = Math.Max(slowest, board.Lighting.LastPatchMs);
                else slowest = 0.0001;        // the first repaint also pays for compiling it
            }
            TestContext.WriteLine($"Largest light patch: {board.Lighting.LastPatchTexels} texels of {all}, {slowest:F2} ms (editor, unoptimised)");
            Assert.That(slowest, Is.LessThan(8));
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheD20ComesToRestOnTheRolledFace()
        {
            var board = Make(Scenarios.Build(Room));
            for (var value = 1; value <= 20; value++)
            {
                board.Dice.Roll(value, Vector3.zero, new Vector3(1, 0, 1), board.Rig.transform);
                for (var t = 0f; t < DiceView.Duration + 0.1f; t += Dt) board.Dice.Tick(Dt);
                Assert.That(board.Dice.Rolling, Is.False);
                Assert.That(board.Dice.TopFace(), Is.EqualTo(value));
            }
            yield return null;
        }

        [Test]
        public void EverySoundAndBedIsAudibleAndUnclipped()
        {
            foreach (SoundId id in Enum.GetValues(typeof(SoundId)))
            {
                var samples = SoundSynth.Render(id);
                Assert.That(samples.Length, Is.InRange(SoundSynth.Rate / 25, SoundSynth.Rate * 3), id.ToString());
                Assert.That(samples.Max(Mathf.Abs), Is.InRange(0.005f, 1f), id.ToString());
                Assert.That(samples.Any(float.IsNaN), Is.False, id.ToString());
            }
            Assert.That(Enum.GetValues(typeof(SoundId)).Length, Is.EqualTo(35));
            foreach (var zone in new[] { AmbienceZone.Tavern, AmbienceZone.Dungeon, AmbienceZone.Combat })
            {
                var bed = SoundSynth.Bed(zone);
                Assert.That(bed.Length, Is.EqualTo(SoundSynth.BedRate * SoundSynth.BedSeconds));
                Assert.That(bed.Max(Mathf.Abs), Is.InRange(0.05f, 4f), zone.ToString());
                Assert.That(Mathf.Abs(bed[0]) + Mathf.Abs(bed[bed.Length - 1]), Is.LessThan(0.01f), "the loop seam is silent");
            }
        }

        // ---------------------------------------------------------------- real input

        [UnityTest]
        public IEnumerator AClickWalksAndEscStops()
        {
            var settings = InputSystem.settings;
            var background = settings.backgroundBehavior;
            var editor = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>();
            var keys = InputSystem.AddDevice<Keyboard>();
            try
            {
                var board = Make(Peaceful(Room));
                board.AutoTick = true;
                var input = board.gameObject.AddComponent<MovementInputController>();
                input.board = board;
                board.Rig.UseInsets = false;
                var hero = board.Selected;
                board.Rig.Look(board.Token(hero).Position);
                var start = board.State.E(hero).pos;
                var goal = Reachable(board, hero, 5).Where(c => c.cost >= 3).OrderBy(c => c.at.x).ThenBy(c => c.at.y).First().at;
                yield return null;
                Vector2 screen = board.Rig.Camera.WorldToScreenPoint(Coords.World(goal));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
                yield return null; yield return null;
                Assert.That(board.HoverCell, Is.EqualTo(goal.Cell), "the pointer is over the tile it was put on");
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }.WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
                yield return null; yield return null;
                Assert.That(board.Strides.Walking, Is.True, "a click starts a walk");
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Escape));
                yield return null; yield return null;
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                Assert.That(board.Strides.Walking, Is.False, "Esc stops it");
                var yaw = board.Rig.Yaw;
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.E));
                for (var i = 0; i < 20; i++) yield return null;
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                Assert.That(board.Rig.Yaw, Is.GreaterThan(yaw), "E orbits");
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keys);
                settings.backgroundBehavior = background;
                settings.editorInputBehaviorInPlayMode = editor;
            }
        }

        [UnityTest]
        public IEnumerator TheTabletopSceneStartsABoard()
        {
            var warnings = new List<string>();
            void Log(string message, string stack, LogType type) { if (type != LogType.Log) warnings.Add(message); }
            Application.logMessageReceived += Log;
            var before = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            UnityEngine.SceneManagement.Scene scene = default;
            try
            {
                yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/_Aetherfall/Scenes/Tabletop.unity",
                    new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Additive));
                scene = UnityEngine.SceneManagement.SceneManager.GetSceneByName("Tabletop");
                for (var i = 0; i < 30; i++) yield return null;
                var bootstrap = scene.GetRootGameObjects().Select(o => o.GetComponent<TabletopBootstrap>()).Single(b => b != null);
                Assert.That(bootstrap.Board, Is.Not.Null);
                boards.Add(bootstrap.Board);
                Assert.That(bootstrap.Board.Title, Is.EqualTo("The Boar and Bone"));
                Assert.That(bootstrap.Board.Tokens.Count, Is.GreaterThan(3));
                Assert.That(bootstrap.Hud, Is.Not.Null);
                Assert.That(bootstrap.Hud.Model, Is.Not.Null, "the HUD has drawn");
                Assert.That(bootstrap.Board.GetComponent<MovementInputController>(), Is.Not.Null);
                foreach (var key in new[] { Scenarios.Floor, Room, Scenarios.Tavern })
                {
                    bootstrap.Load(key);
                    for (var i = 0; i < 5; i++) yield return null;
                }
            }
            finally { Application.logMessageReceived -= Log; }
            foreach (var b in boards) if (b != null) Object.DestroyImmediate(b.gameObject);
            if (scene.IsValid()) yield return UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
            Assert.That(warnings, Is.Empty, string.Join("\n", warnings.Distinct().Take(10)));
        }

        // ---------------------------------------------------------------- pictures to look at

        static void Capture(TabletopBoard board, string name)
        {
            const int w = 1600, h = 900;
            var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = 4 };
            var camera = board.Rig.Camera;
            camera.targetTexture = target;
            board.Rig.UseInsets = false;
            board.Advance(Dt);
            camera.Render(); camera.Render();
            camera.targetTexture = null;
            var screen = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(target, screen);
            var shot = new Texture2D(w, h, TextureFormat.RGB24, false);
            var was = RenderTexture.active; RenderTexture.active = screen;
            shot.ReadPixels(new Rect(0, 0, w, h), 0, 0); shot.Apply();
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(screen);
            target.Release();
            Directory.CreateDirectory("Builds/Screenshots");
            File.WriteAllBytes($"Builds/Screenshots/{(name.StartsWith("unity_") ? name : "step4_" + name)}.png", shot.EncodeToPNG());
            var lit = shot.GetPixels32().Average(p => (p.r + p.g + p.b) / 3f);
            Object.DestroyImmediate(shot);
            Assert.That(lit, Is.InRange(3f, 200f), name + " is black or blown out");
        }

        static IEnumerator Pose(TabletopBoard board, float seconds)
        {
            for (var t = 0f; t < seconds; t += Dt) { board.Advance(Dt); if ((int)(t / Dt) % 6 == 0) yield return null; }
        }

        [UnityTest]
        public IEnumerator ATalkedRoundBandMarksAQuietWayOnTheBoard()
        {
            var async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                // a wandering band with someone to speak for it, a hero beside them, and the dice that carry the line
                Scenario Meeting(string chief, long roll)
                {
                    var scenario = Scenarios.Build(Wildlands.Road);
                    var s = scenario.state;
                    var them = s.E(chief);
                    var one = s.E("hero_1");
                    one.pos = Pathfinding.NearestStand(s, one.id, new Tile(them.pos.x - 4, them.pos.y), 3) ?? one.pos;
                    them.persona.disposition = "neutral";
                    s.rng = Rng.Seed(roll);
                    return scenario;
                }
                Intent[] Lines(string chief) => new Intent[] { new In.StartParley { entity = "hero_1", target = chief }, new In.ParleyAction { entity = "hero_1", approach = "persuade" } };

                var chiefs = Scenarios.Build(Wildlands.Road).state.entities.Values
                    .Where(e => Bands.Of(e)?.StartsWith(Bands.WanderPrefix) == true && e.tags.Contains(Bands.Leader) && e.persona != null).Select(e => e.id).ToList();
                var found = chiefs.SelectMany(chief => Enumerable.Range(1, 12).Select(roll => (chief, roll))).First(x =>
                {
                    var store = new Store(Meeting(x.chief, x.roll).state);
                    foreach (var line in Lines(x.chief)) store.Dispatch(line);
                    return store.state.entities.Values.Any(e => e.tags.Contains(Trails.Tag));
                });

                var board = Make(Meeting(found.chief, found.roll));
                yield return Pose(board, 1f);
                foreach (var line in Lines(found.chief)) board.Dispatch(line);
                Settle(board);
                yield return Pose(board, 1.5f);
                var stones = board.State.entities.Values.Where(e => e.tags.Contains(Trails.Tag)).ToList();
                Assert.That(stones.Count, Is.GreaterThan(0));
                Assert.That(stones.All(e => board.Room.HasProp(e.id)), "the stones are standing on the board");

                var xs = stones.Select(e => (float)e.pos.x).ToList();
                var ys = stones.Select(e => (float)e.pos.y).ToList();
                board.Rig.Zoom = 1;
                board.Rig.Span = Mathf.Max(30, 2.4f * Mathf.Max(xs.Max() - xs.Min(), ys.Max() - ys.Min()));
                board.Rig.Target = Coords.Corner((xs.Max() + xs.Min()) / 2, (ys.Max() + ys.Min()) / 2, 0);
                yield return Pose(board, 0.5f);
                Capture(board, "unity_quiet_way");
                board.Rig.Span = 20;
                board.Rig.Target = Coords.Corner(xs[0], ys[0], 0);
                yield return Pose(board, 0.5f);
                Capture(board, "unity_quiet_way_stone");
                Object.DestroyImmediate(board.gameObject);
            }
            finally { ShaderUtil.allowAsyncCompilation = async; }
        }

        [UnityTest]
        public IEnumerator CaptureTheOutdoorBoards()
        {
            var async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                var road = Make(Scenarios.Build(Wildlands.Road));
                yield return Pose(road, 1.5f);
                Capture(road, "unity_wildlands_looktest");
                Assert.That(road.Room.Cleared, Is.GreaterThan(0), "crowns are standing in front of the company");
                // the whole country, to judge the layout
                road.Rig.Span = 150; road.Rig.Zoom = 1; road.Rig.Target = Coords.Corner(33, 25, 0);
                yield return Pose(road, 0.5f);
                Capture(road, "unity_wildlands_overview");
                Object.DestroyImmediate(road.gameObject);

                // each camp close to, with the company looking on from outside it
                foreach (var (name, x, y, from, to) in new[]
                {
                    ("bridge", 30, 34, 21, 35), ("goblin", 11, 10, 11, 18), ("tower", 43, 9, 42, 18), ("quarry", 56, 18, 48, 19), ("ash", 52, 42, 46, 37),
                })
                {
                    var scenario = Scenarios.Build(Wildlands.Road);
                    var heroes = scenario.state.entities.Values.Where(e => e.faction == "party" && e.kind == "pc").ToList();
                    for (var i = 0; i < heroes.Count; i++)
                        heroes[i].pos = Pathfinding.NearestStand(scenario.state, heroes[i].id, new Aetherfall.Engine.Tile(from + i % 2, to + i / 2), 3) ?? heroes[i].pos;
                    var camp = Make(scenario);
                    yield return Pose(camp, 1.5f);
                    camp.Rig.Span = 34; camp.Rig.Zoom = 1; camp.Rig.Target = Coords.Corner(x, y, 0);
                    yield return Pose(camp, 0.5f);
                    Capture(camp, "unity_camp_" + name);
                    Object.DestroyImmediate(camp.gameObject);
                }

                var town = Make(Scenarios.Build(Wildlands.Town));
                yield return Pose(town, 1.5f);
                town.Rig.Span = 60; town.Rig.Zoom = 1; town.Rig.Target = Coords.Corner(17, 14, 0);
                yield return Pose(town, 0.5f);
                Capture(town, "unity_highcairn_dusk");
                Object.DestroyImmediate(town.gameObject);

                var hamlet = Make(Scenarios.Build(Wildlands.Hamlet));
                yield return Pose(hamlet, 1.5f);
                hamlet.Rig.Span = 52; hamlet.Rig.Zoom = 1; hamlet.Rig.Target = Coords.Corner(14, 12, 0);
                yield return Pose(hamlet, 0.5f);
                Capture(hamlet, "unity_hamlet_dusk");
                Object.DestroyImmediate(hamlet.gameObject);
            }
            finally { ShaderUtil.allowAsyncCompilation = async; }
        }

        [UnityTest]
        public IEnumerator CaptureScreenshots()
        {
            var async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                var tavern = Make(Scenarios.Build(Scenarios.Tavern));
                yield return Pose(tavern, 1.5f);
                Capture(tavern, "1_tavern");
                Object.DestroyImmediate(tavern.gameObject);

                var crypt = Make(Scenarios.Build(Room));
                HeroTurn(crypt);
                var hero = crypt.Selected;
                var left = crypt.State.turn.moveLeft.Get(hero);
                Point(crypt, FarFromFoes(crypt, hero, c => c > left + 2));
                yield return Pose(crypt, 1.5f);
                Capture(crypt, "2_ruler_and_reach");
                crypt.Rig.Yaw += Mathf.PI;
                yield return Pose(crypt, 1);
                Capture(crypt, "3_turned_around");
                Object.DestroyImmediate(crypt.gameObject);

                var (fight, a, _) = TwoSkeletons();
                yield return Pose(fight, 1);
                fight.SetPending(new PendingAction { kind = "ability", ability = "fireball" });
                Point(fight, fight.State.E(a).pos);
                fight.Rig.Look(fight.Token(a).Position);
                fight.Rig.ZoomBy(1.6f);
                yield return Pose(fight, 1);
                Point(fight, fight.State.E(a).pos);
                Capture(fight, "4_fireball_targets");
                Object.DestroyImmediate(fight.gameObject);

                var floor = Make(Scenarios.Build(Scenarios.Floor));
                yield return Pose(floor, 1);
                Capture(floor, "5_floor_fog");
                floor.Rig.ZoomBy(1.9f);
                floor.Rig.Look(floor.Token(floor.Selected).Position);
                floor.Rig.Orbit(0, -400);
                yield return Pose(floor, 1);
                floor.Dice.Roll(17, floor.Token(floor.Selected).Position + Vector3.right, floor.Token(floor.Selected).Position + new Vector3(2, 0, -1), floor.Rig.transform);
                yield return Pose(floor, 1.2f);
                Capture(floor, "6_low_tilt_and_d20");
            }
            finally { ShaderUtil.allowAsyncCompilation = async; }
        }
    }
}
#endif
