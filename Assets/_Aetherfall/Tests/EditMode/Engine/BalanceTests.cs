// The 300-fight fuzz gate: bot-played fights across every bracket with no stalls, no refused commands, sane win rates
// and pacing. The same loop as the reference's tools/simCore.ts.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using NUnit.Framework;

namespace Aetherfall.Tests.EditMode
{
    public sealed class BalanceTests
    {
        static readonly string[] Full = { "fighter", "rogue", "cleric", "wizard" };

        static IEnumerable<TestCaseData> Brackets()
        {
            TestCaseData Case(string name, int level, string difficulty, params string[] party) => new TestCaseData(level, difficulty, party).SetName("Fights " + name);
            yield return Case("L1 four heroes", 1, "standard", Full);
            yield return Case("L3 four heroes", 3, "standard", Full);
            yield return Case("L5 four heroes", 5, "standard", Full);
            yield return Case("L1 lone fighter", 1, "standard", "fighter");
            yield return Case("L1 lone rogue", 1, "standard", "rogue");
            yield return Case("L3 lone wizard", 3, "standard", "wizard");
            yield return Case("L5 lone cleric", 5, "standard", "cleric");
            yield return Case("L1 pair", 1, "standard", "fighter", "cleric");
            yield return Case("L3 pair", 3, "standard", "wizard", "rogue");
            yield return Case("L3 three heroes", 3, "standard", "fighter", "rogue", "cleric");
            yield return Case("L3 four wizards", 3, "standard", "wizard", "wizard", "wizard", "wizard");
            yield return Case("L3 two fighters two rogues", 3, "standard", "fighter", "fighter", "rogue", "rogue");
            yield return Case("L5 boss Vaelen", 5, "boss", Full);
        }

        sealed class Result
        {
            public bool win, stall;
            public int rounds = 1, rejected;
            public Store store;
            public readonly SortedDictionary<string, int> damage = new SortedDictionary<string, int>(StringComparer.Ordinal);
        }

        static Result Fight(EngineState state, int maxRounds = 25)
        {
            var st = new Store(state);
            var r = new Result { store = st };
            string ClassOf(string id)
            {
                var e = id == null ? null : st.state.E(id);
                if (e == null) return null;
                if (e.summon != null) return ClassOf(e.summon.owner);
                if (e.faction != "party") return null;
                return e.classKit?.classId;
            }
            void Track(List<EngineEvent> events)
            {
                foreach (var e in events)
                {
                    if (e is Ev.Rejected || e is Ev.MoveRejected) r.rejected++;
                    if (e is Ev.RoundStarted round) r.rounds = round.round;
                    if (e is Ev.Damaged hurt && st.state.E(hurt.entity)?.faction == "hostile" && ClassOf(hurt.source) is string cls)
                        r.damage[cls] = (r.damage.TryGetValue(cls, out var so) ? so : 0) + hurt.amount + hurt.temp;
                }
            }
            IEnumerable<Entity> Side(string faction) => st.state.entities.Values.Where(e => e.faction == faction && Entities.IsCreature(e));
            bool PartyOut() => Side("party").All(Conditions.IsOut);
            bool HostilesLeft() => Side("hostile").Any(e => !e.dead);

            Track(st.Dispatch(new In.EnterTactical()));
            for (int step = 0; step < 6000; step++)
            {
                if (st.state.mode != "tactical" || PartyOut() || !HostilesLeft()) break;
                if (st.state.round > maxRounds) { r.stall = true; break; }
                var a = st.state.turn.active;
                if (a == null) { Track(st.Dispatch(new In.EndTurn())); continue; }
                bool party = st.state.E(a).faction == "party", ended = false;
                for (int k = 0; k < 16; k++)
                {
                    var intent = party ? HeroBot.Next(st.state, a) : MonsterAi.Next(st.state, a);
                    var events = st.Dispatch(intent);
                    Track(events);
                    if (events.Any(x => x is Ev.Rejected || x is Ev.MoveRejected))
                    {
                        if (!(intent is In.EndTurn)) Track(st.Dispatch(new In.EndTurn()));
                        ended = true;
                        break;
                    }
                    if (intent is In.EndTurn || st.state.turn.active != a || st.state.mode != "tactical") { ended = true; break; }
                }
                if (!ended && st.state.turn.active == a) Track(st.Dispatch(new In.EndTurn()));
            }
            if (st.state.mode == "tactical" && st.state.round > maxRounds) r.stall = true;
            r.win = !HostilesLeft() && !PartyOut();
            return r;
        }

        /// <summary>
        /// The rooms as the game builds them, garrison thinned to the party, foes alerted: every party size has a
        /// fighting chance. Lone heroes and pairs take each class in turn.
        /// </summary>
        [TestCase(1, "fighter", "rogue", "cleric", "wizard"), TestCase(2, "fighter,rogue", "wizard,cleric"), TestCase(3, "fighter,rogue,cleric"),
         TestCase(4, "fighter,rogue,wizard,cleric", "wizard,wizard,wizard,wizard", "fighter,fighter,rogue,rogue"), Timeout(600000)]
        public void TheShippedRoomsScaleToThePartySize(int heroes, params string[] parties)
        {
            var rooms = new[] { "t04_guardhouse_barracks", "t05_flooded_cistern", "t07_ashen_shrine" };
            foreach (var classes in parties)
            {
                int wins = 0, total = 0, rejected = 0;
                foreach (var room in rooms)
                    foreach (var level in new[] { 1, 3 })
                        for (int i = 0; i < 6; i++)
                        {
                            var s = Encounters.BuildEncounter(RoomCatalog.Get(room), 3 + i * 101, new EncounterOpts { party = Party.Of(classes.Split(',')), level = level });
                            foreach (var e in s.entities.Values) if (e.faction == "hostile") e.awareness = "ALERT";
                            var r = Fight(s);
                            total++; rejected += r.rejected;
                            if (r.win) wins++;
                        }
                TestContext.WriteLine($"{classes}: win {100.0 * wins / total:F0}%");
                Assert.That(Party.Of(classes.Split(',')).Count, Is.EqualTo(heroes));
                Assert.That(rejected, Is.Zero, classes + " refused intents");
                Assert.That(wins / (double)total, Is.GreaterThan(0.3), classes + " win rate");
            }
        }

        /// <summary>43 fights per bracket.</summary>
        [TestCaseSource(nameof(Brackets)), Timeout(600000)]
        public void NoStallsNoRefusalsAndSaneOdds(int level, string difficulty, string[] party)
        {
            var rooms = new[] { "t04_guardhouse_barracks", "t06_pillared_crypt", "t05_flooded_cistern" };
            const int n = 43;
            int wins = 0, stalls = 0, rejected = 0, rounds = 0;
            var damage = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
            {
                var s = Encounters.BuildTunedEncounter(RoomCatalog.Get(rooms[i % rooms.Length]), new TunedOpts
                {
                    level = level, partyClasses = party.ToList(), difficulty = difficulty, seed = 3 + i * 101, alert = true,
                });
                var r = Fight(s);
                if (r.win) wins++;
                if (r.stall) stalls++;
                rejected += r.rejected;
                rounds += r.rounds;
                foreach (var share in r.damage) damage[share.Key] = (damage.TryGetValue(share.Key, out var so) ? so : 0) + share.Value;
                if (i % 10 == 0) TestKit.AssertReplays(r.store);
            }
            TestContext.WriteLine($"win {100.0 * wins / n:F0}%, average rounds {rounds / (double)n:F2}, stalls {stalls}, refused {rejected}");
            Assert.That(stalls, Is.Zero, "stalls");
            Assert.That(rejected, Is.Zero, "refused intents");
            Assert.That(wins / (double)n, Is.GreaterThan(0.3).And.LessThanOrEqualTo(party.Distinct().Count() == party.Length ? 0.99 : 1), "win rate");
            Assert.That(rounds / (double)n, Is.GreaterThan(2).And.LessThan(10), "rounds");
            // with a full party against ordinary foes nobody carries the fight and nobody is dead weight
            if (party.Distinct().Count() == 4 && difficulty != "boss")
            {
                double total = Math.Max(1, damage.Values.Sum());
                TestContext.WriteLine(string.Join(", ", damage.Select(d => $"{d.Key} {100 * d.Value / total:F0}%")));
                Assert.That(damage.Keys, Is.EquivalentTo(Full));
                foreach (var d in damage) Assert.That(d.Value / total, Is.GreaterThan(0.08).And.LessThan(0.5), d.Key + " damage share");
            }
        }
    }
}
