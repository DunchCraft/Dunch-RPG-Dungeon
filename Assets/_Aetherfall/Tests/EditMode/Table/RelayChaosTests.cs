// Phase 17: the path the Relay adapter takes. Every seat keeps a full copy of the room (ReplicaTransport) and the link
// only passes messages: here a simulated relay with latency, jitter, loss, stalls and cuts on a virtual clock, and then the
// adapter's own link over real UDP on this computer. Nothing here talks to Unity's services.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aetherfall.AI;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.Net;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.Tests.EditMode
{
    public class RelayChaosTests
    {
        static readonly string[] Heroes = { "hero_1", "hero_2", "hero_3", "hero_4" };

        /// <summary>
        /// A relay in the middle: what one seat sends goes up to it and down to the others, in order per sender and per
        /// receiver. Loss on a reliable pipeline shows as lateness; only a cut line truly loses anything.
        /// </summary>
        sealed class Relay
        {
            public long Now = 1000;
            public double latency = 80, jitter = 150, loss = 0.08;
            readonly Random random = new Random(17);
            public readonly List<Line> lines = new List<Line>();
            readonly SortedDictionary<(long at, long n), Action> due = new SortedDictionary<(long, long), Action>();
            long count;

            public sealed class Line : IPeerLink
            {
                internal Relay relay;
                internal long up, down;
                internal string fault;
                internal bool gone;
                public int epoch;
                /// <summary>characters a millisecond this seat can receive (0: no limit)</summary>
                public double rate;
                /// <summary>messages this seat sends that are simply lost, for trying out resends</summary>
                public Func<string, bool> lose;
                internal readonly Queue<string> inbox = new Queue<string>();

                public bool Open => !gone;
                public string Fault => fault;
                public int Epoch => epoch;
                public void Sever() => fault = "cut";
                public void Send(string message)
                {
                    if (gone || fault != null || lose != null && lose(message)) return;
                    relay.Carry(this, message);
                }
                public void Poll(Action<string> receive)
                {
                    while (inbox.Count > 0) receive(inbox.Dequeue());
                }
                public void Dispose() { gone = true; relay.lines.Remove(this); }
            }

            public Line Connect()
            {
                var line = new Line { relay = this };
                lines.Add(line);
                return line;
            }

            double Delay()
            {
                var delay = latency + random.NextDouble() * jitter;
                while (random.NextDouble() < loss) delay += 2 * latency + 200;      // sent again after a round trip
                return delay;
            }

            void At(long at, Action run) => due.Add((at, count++), run);

            void Carry(Line from, string message)
            {
                from.up = Math.Max(from.up, Now + (long)Delay());
                At(from.up, () =>
                {
                    foreach (var to in lines.Where(l => l != from).ToList())
                    {
                        var line = to;
                        var arrive = Math.Max(line.down, Now + (long)Delay());
                        if (line.rate > 0) arrive = Math.Max(line.down, Now) + (long)(message.Length / line.rate) + (long)latency;
                        line.down = arrive;
                        At(arrive, () => { if (!line.gone && line.fault == null) line.inbox.Enqueue(message); });
                    }
                });
            }

            /// <summary>Nothing moves to or from this seat for a while; nothing is lost either.</summary>
            public void Stall(Line line, long ms)
            {
                line.up = Math.Max(line.up, Now + ms);
                line.down = Math.Max(line.down, Now + ms);
            }

            public void Step(long ms)
            {
                Now += ms;
                while (due.Count > 0)
                {
                    var first = due.First();
                    if (first.Key.at > Now) break;
                    due.Remove(first.Key);
                    first.Value();
                }
            }
        }

        sealed class Seat
        {
            public string uid;
            public Relay.Line line;
            public ReplicaTransport db;
            public ClientSession session;
            public readonly List<string> notices = new List<string>();
        }

        SynchronizationContext context;
        Func<AiRequest, Task<AiResponse>> ai;
        Relay relay;
        readonly List<Seat> seats = new List<Seat>();
        readonly Random random = new Random(5);

        [SetUp]
        public void Begin()
        {
            // with no context, continuations run as they complete: the virtual-clock runs are deterministic
            context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            ai = AiProvider.Transport;
            AiProvider.Transport = r => Task.FromResult(new AiResponse { status = 500, body = "" });
            relay = new Relay();
            seats.Clear();
        }

        [TearDown]
        public void End()
        {
            foreach (var s in seats) s.session.Leave();
            AiProvider.Clear();
            AiProvider.Transport = ai;
            SynchronizationContext.SetSynchronizationContext(context);
        }

        Seat Of(string uid) => seats.Single(s => s.uid == uid);

        void Advance(long ms)
        {
            for (var t = 0L; t < ms; t += 25)
            {
                relay.Step(25);
                foreach (var s in seats.ToList()) s.db.Tick();
            }
        }

        void Run(Task task, long most = 60000)
        {
            for (var t = 0L; t < most && !task.IsCompleted; t += 100) Advance(100);
            Assert.That(task.IsCompleted, Is.True, "the table never answered");
            task.GetAwaiter().GetResult();
        }

        Seat Sit(string uid, bool creator = false, double rate = 0)
        {
            var seat = new Seat { uid = uid, line = relay.Connect() };
            seat.line.rate = rate;
            seat.db = new ReplicaTransport(seat.line, uid, creator, () => relay.Now);
            seat.session = new ClientSession(seat.db, uid, null, new ClientHooks
            {
                onNotice = n => seat.notices.Add(n.reason),
                onError = e => Assert.Fail(uid + ": " + e),
            });
            seats.Add(seat);
            return seat;
        }

        void Join(Seat seat)
        {
            for (var t = 0; t < 600 && !seat.db.Ready; t++) Advance(100);
            Assert.That(seat.db.Ready && !seat.db.Alone, Is.True, seat.uid + " never got the room");
            Run(seat.session.Join());
            Advance(1000);
        }

        /// <summary>p1 hosts; p2 upward join in order, each given the hero of the same number.</summary>
        void Table(List<HeroSlot> party = null, int players = 4)
        {
            var state = Encounters.BuildTavernState(731, new EncounterOpts { party = party });
            var meta = new RoomMeta { code = "TEST", hostUid = "p1", status = "playing" };
            for (var i = 0; i < Heroes.Length; i++)
                if (state.E(Heroes[i]) != null) meta.seats[Heroes[i]] = i < players ? "p" + (i + 1) : "p1";
            Run(Sit("p1", true).session.HostNew(new Store(state), meta));
            for (var i = 2; i <= players; i++) Join(Sit("p" + i));
        }

        ClientSession Hosting => seats.Single(s => s.session.IsHost).session;
        Store HostStore => Hosting.Host.Store;

        static string HeroOf(string uid) => "hero_" + uid.Substring(1);

        void Play(int rounds, params string[] uids)
        {
            for (var r = 0; r < rounds; r++)
            {
                foreach (var uid in uids)
                {
                    var s = Of(uid).session;
                    var hero = HeroOf(uid);
                    var at = s.Mirror.E(hero).pos;
                    s.Submit(r % 3 == 0
                        ? (Intent)new In.Move { entity = hero, to = new Tile(at.x + random.Next(-1, 2), at.y + random.Next(-1, 2)) }
                        : new In.Face { entity = hero, facing = random.Next(0, 8) * 45 });
                }
                Advance(500);
            }
        }

        void PlayUntil(int seq, params string[] uids)
        {
            for (var i = 0; i < 80 && HostStore.state.seq < seq; i++) Play(2, uids);
            Assert.That(HostStore.state.seq, Is.GreaterThanOrEqualTo(seq));
        }

        /// <summary>Every mirror matches the host's state, and every copy of the room says the same about the table.</summary>
        void Converged(params string[] uids)
        {
            Advance(30000);
            var host = HostStore;
            var meta = Get(Hosting.Db, "meta");
            foreach (var uid in uids)
            {
                var s = Of(uid).session;
                Assert.That(s.Mirror.seq, Is.EqualTo(host.state.seq), uid + " is behind");
                Assert.That(Canon.Hash(s.Mirror), Is.EqualTo(host.Hash()), uid + " disagrees with the host");
                Assert.That(JToken.DeepEquals(Get(s.Db, "meta"), meta), Is.True, uid + " has a different table: " + Get(s.Db, "meta"));
            }
        }

        JToken Get(ITableTransport db, string path)
        {
            var got = db.Get(path);
            Run(got);
            return got.Result;
        }

        int Online(string uid) => Of(uid).session.Presence.Count(p => p.online);

        // ---------------------------------------------------------------- the relay path under chaos

        [Test]
        public void FourSeatsStayInStepOverALineWithLatencyJitterAndLoss()
        {
            Table();
            PlayUntil(160, "p1", "p2", "p3", "p4");
            Converged("p1", "p2", "p3", "p4");
            foreach (var s in seats) Assert.That(Online(s.uid), Is.EqualTo(4), s.uid + " lost sight of someone");
        }

        [Test]
        public void ACutLineIsRejoinedAndTheStateRecoveredByHash()
        {
            Table();
            PlayUntil(30, "p1", "p2", "p3", "p4");
            var p3 = Of("p3");
            p3.line.Sever();
            PlayUntil(150, "p1", "p2", "p4");      // well past a snapshot: the events p3 missed are gone
            Assert.That(Of("p1").session.Presence.Any(p => p.uid == "p3"), Is.False, "a dead line is noticed");

            p3.db.Close();
            p3.line = relay.Connect();
            p3.db = new ReplicaTransport(p3.line, "p3", false, () => relay.Now);
            for (var t = 0; t < 600 && !p3.db.Ready; t++) Advance(100);
            Run(p3.session.Reconnect(p3.db));
            Play(3, "p1", "p2", "p3", "p4");
            Converged("p1", "p2", "p3", "p4");
            Assert.That(HostStore.state.seq, Is.GreaterThan(150));
            Assert.That(Hosting.Meta.seats["hero_3"], Is.EqualTo("p3"), "the seat was held");

            // a mirror that has drifted is found out by the host's hash and read again
            var p4 = Of("p4").session;
            var resyncs = p4.Resyncs;
            p4.Mirror.E("hero_1").hp -= 1;
            PlayUntil(HostStore.state.seq + 30, "p1", "p2", "p3");
            Converged("p1", "p2", "p3", "p4");
            Assert.That(p4.Resyncs, Is.GreaterThan(resyncs));
        }

        [Test]
        public void ALinkRestartedUnderTheSeatAsksForTheRoomAgain()
        {
            // what a relay moving to another player looks like: the same link, but what was sent meanwhile is gone
            Table();
            var p3 = Of("p3");
            p3.line.lose = _ => true;
            p3.line.down = relay.Now + 100000;      // nothing arrives while the link is down
            PlayUntil(40, "p1", "p2", "p4");
            Assert.That(p3.session.Mirror.seq, Is.LessThan(HostStore.state.seq));
            p3.line.lose = null;
            p3.line.down = relay.Now;
            p3.line.epoch++;
            Play(3, "p1", "p2", "p3", "p4");
            Converged("p1", "p2", "p3", "p4");
            Assert.That(Online("p1"), Is.EqualTo(4), "p3 is listed again");
        }

        [Test]
        public void ARequestLostOnTheWayIsSentAgainAndActsOnce()
        {
            Table();
            Advance(5000);
            var p2 = Of("p2");
            var lost = 0;
            p2.line.lose = m => m.Contains("\"intents/") && lost++ == 0;
            var seq = HostStore.state.seq;
            p2.session.Submit(new In.Face { entity = "hero_2", facing = 6 });
            Advance(3000);
            Assert.That(HostStore.state.seq, Is.EqualTo(seq), "it never arrived");
            Advance(20000);
            Assert.That(HostStore.state.E("hero_2").facing, Is.EqualTo(6));
            var once = HostStore.state.seq;
            Advance(30000);
            Assert.That(HostStore.state.seq, Is.EqualTo(once), "a resend acted again");
            Assert.That(p2.session.Unacked, Is.EqualTo(0));
        }

        [Test]
        public void ASeatThatOnlyStalledIsListedAgain()
        {
            Table();
            relay.Stall(Of("p2").line, 12000);
            Advance(9000);
            Assert.That(Online("p1"), Is.EqualTo(3), "given up on for now");
            Advance(20000);
            foreach (var s in seats) Assert.That(Online(s.uid), Is.EqualTo(4), s.uid);
            Converged("p1", "p2", "p3", "p4");
        }

        [Test]
        public void TwoGuestsClaimingOneHeroAtOnceAgreeEverywhere()
        {
            Table(null, 3);      // p1 also holds hero_4
            foreach (var uid in new[] { "p2", "p3" })
                _ = Of(uid).db.Push("claims", TableTransport.Token(new SeatClaim { uid = uid, hero = "hero_4" }));
            Advance(5000);
            var winner = Hosting.Meta.seats["hero_4"];
            Assert.That(winner, Is.EqualTo("p2").Or.EqualTo("p3"));
            Converged("p1", "p2", "p3");

            var loser = winner == "p2" ? "p3" : "p2";
            _ = Of(loser).db.Push("claims", TableTransport.Token(new SeatClaim { uid = loser, hero = "hero_4", release = true }));
            _ = Of(loser).db.Push("claims", TableTransport.Token(new SeatClaim { uid = loser, hero = "hero_4" }));
            Advance(5000);
            Assert.That(Hosting.Meta.seats["hero_4"], Is.EqualTo(winner), "nobody takes or gives back another's hero");
        }

        [Test]
        public void TheLongestSeatedPeerTakesOverAndThenTheNext()
        {
            Table();
            PlayUntil(40, "p1", "p2", "p3", "p4");
            Advance(20000);
            var seq = HostStore.state.seq;
            var hash = HostStore.Hash();

            var p1 = Of("p1");
            p1.line.Sever();      // the host's machine drops with no goodbye
            seats.Remove(p1);
            Advance(Protocol.GraceMs + 12000);
            Assert.That(Of("p2").session.IsHost, Is.True, "the longest seated takes over");
            Assert.That(seats.Count(s => s.session.IsHost), Is.EqualTo(1));
            Assert.That(HostStore.state.seq, Is.EqualTo(seq));
            Assert.That(HostStore.Hash(), Is.EqualTo(hash));
            PlayUntil(seq + 30, "p2", "p3", "p4");
            Converged("p2", "p3", "p4");

            // the old host comes back as a guest and does not take the table back
            p1.db.Close();
            p1.line = relay.Connect();
            p1.db = new ReplicaTransport(p1.line, "p1", false, () => relay.Now);
            seats.Add(p1);
            for (var t = 0; t < 600 && !p1.db.Ready; t++) Advance(100);
            Run(p1.session.Reconnect(p1.db));
            Advance(5000);
            Assert.That(p1.session.IsHost, Is.False);
            Assert.That(Of("p2").session.IsHost, Is.True);
            Converged("p1", "p2", "p3", "p4");

            var p2 = Of("p2");
            p2.session.Leave();
            seats.Remove(p2);
            Advance(Protocol.GraceMs + 12000);
            Assert.That(seats.Count(s => s.session.IsHost), Is.EqualTo(1));
            Assert.That(Of("p1").session.IsHost, Is.True, "seniority counts from first sitting down");
            Assert.That(Hosting.Meta.hostEpoch, Is.EqualTo(2));
            PlayUntil(HostStore.state.seq + 20, "p1", "p3", "p4");
            Converged("p1", "p3", "p4");
        }

        [Test]
        public void ALateJoinerOnASlowLineWaitsForTheWholeRoom()
        {
            Table(null, 3);
            _ = Of("p1").db.Set("world/overworld", new string('x', 200000));
            PlayUntil(20, "p1", "p2", "p3");
            var began = relay.Now;
            var late = Sit("p4", false, 30);      // about 30 kB a second
            Play(4, "p1", "p2", "p3");            // the table goes on while the copy is on its way
            Join(late);
            Assert.That(relay.Now - began, Is.GreaterThan(ReplicaTransport.HelloWaitMs), "slower than the empty-table wait");
            Assert.That(((string)Get(late.db, "world/overworld")).Length, Is.EqualTo(200000));
            late.line.rate = 0;
            Play(2, "p1", "p2", "p3");
            Converged("p1", "p2", "p3", "p4");
        }

        [Test]
        public void RostersOfOneToFourCustomHeroesReachEveryGuest()
        {
            var classes = new[] { "wizard", "wizard", "cleric", "rogue" };
            for (var count = 1; count <= 4; count++)
            {
                foreach (var s in seats) s.session.Leave();
                seats.Clear();
                relay = new Relay();
                var party = Party.Of(classes.Take(count).ToArray());
                for (var i = 0; i < count; i++) party[i].name = "Custom " + (i + 1);
                Table(party, 2);
                var guest = Of("p2").session;
                for (var i = 0; i < 4; i++)
                {
                    var hero = guest.Mirror.E(Heroes[i]);
                    if (i >= count) { Assert.That(hero, Is.Null); continue; }
                    Assert.That(hero.name, Is.EqualTo("Custom " + (i + 1)));
                    Assert.That(hero.classKit.classId, Is.EqualTo(classes[i]));
                }
                Converged("p1", "p2");
                if (count >= 2) continue;
                _ = guest.Submit(new In.Face { entity = "hero_1", facing = 90 });
                Advance(3000);
                Assert.That(Of("p2").notices.Any(n => n.Contains("no seat")), Is.True, "with one hero a second player watches");
            }
        }

        // ---------------------------------------------------------------- the adapter's own link, over UDP on this computer

        static void Pump(Func<bool> done, List<Seat> table, string what, double seconds = 30)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                Assert.That(clock.Elapsed.TotalSeconds, Is.LessThan(seconds), what);
                foreach (var s in table.ToList()) s.db.Tick();
                Thread.Sleep(5);
            }
        }

        Seat SitUdp(string uid, ReplicaTransport db)
        {
            Assert.That(db, Is.Not.Null, "the port for this test is taken");
            var seat = new Seat { uid = uid, db = db };
            seat.session = new ClientSession(db, uid, null, new ClientHooks { onError = e => Assert.Fail(uid + ": " + e) });
            seats.Add(seat);
            return seat;
        }

        [Test]
        public void TheRelayLinkCarriesFourSeatsOverUdpWithLossAndARejoin()
        {
            const string code = "UDPT";
            var state = Encounters.BuildTavernState(731, new EncounterOpts());
            var host = SitUdp("p1", DirectUdpTransport.Host(code, 5, 10));
            var meta = new RoomMeta { code = code, hostUid = host.db.Uid, status = "playing" };
            meta.seats["hero_1"] = host.db.Uid;
            var hosting = host.session.HostNew(new Store(state), meta);
            Pump(() => hosting.IsCompleted, seats, "hosting");
            for (var i = 2; i <= 4; i++)
            {
                var guest = SitUdp("p" + i, DirectUdpTransport.Join(code, null, 5, 10));
                Pump(() => guest.db.Ready, seats, "the room over UDP");
                Assert.That(guest.db.Alone, Is.False);
                var joining = guest.session.Join();
                Pump(() => joining.IsCompleted, seats, "joining");
                var seating = host.session.Host.Change(m => m.seats["hero_" + i] = guest.db.Uid);
                Pump(() => seating.IsCompleted, seats, "seating");
            }
            var store = host.session.Host.Store;

            // a message far bigger than a datagram arrives whole everywhere, in pieces over a lossy line
            var big = new string('y', 300000);
            _ = host.db.Set("world/overworld", big);
            Pump(() => seats.All(s => { var got = s.db.Get("world/overworld"); return (string)got.Result == big; }), seats, "a large record");

            void Turn(int facing)
            {
                for (var i = 0; i < seats.Count; i++) seats[i].session.Submit(new In.Face { entity = "hero_" + (i + 1), facing = facing });
            }
            bool Level() => seats.All(s => s.session.Unacked == 0 && s.session.Mirror.seq == store.state.seq && Canon.Hash(s.session.Mirror) == store.Hash());

            for (var round = 1; round <= 12; round++)
            {
                Turn(round * 45 % 360);
                Pump(Level, seats, "round " + round);
            }

            var third = Of("p3");
            var uid = third.db.Uid;
            third.db.Sever();
            Assert.That(third.db.Fault, Is.Not.Null);
            var again = ((IRejoinable)third.db).Rejoin();
            third.db.Close();
            third.db = (ReplicaTransport)again.Result;
            Assert.That(third.db.Uid, Is.EqualTo(uid), "the same player");
            Pump(() => third.db.Ready, seats, "the room again");
            var back = third.session.Reconnect(third.db);
            Pump(() => back.IsCompleted, seats, "rejoining");
            Turn(90);
            Pump(Level, seats, "after the rejoin");
            Assert.That(host.session.Host.Meta.seats["hero_3"], Is.EqualTo(uid));
        }
    }
}
