// The co-op table over a bad network: four seats with latency, jitter that reorders events and a lossy guest, a drop and
// a rejoin, a repeated request, and the host walking out.
using System;
using System.Collections.Generic;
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
    public class NetTests
    {
        const string FakeKey = "AIzaFAKE-not-a-real-key-0000000000";
        static readonly string[] Heroes = { "hero_1", "hero_2", "hero_3", "hero_4" };

        SynchronizationContext context;
        Func<AiRequest, Task<AiResponse>> transport;
        InMemoryHub hub;
        readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();
        readonly Random random = new Random(5);

        sealed class Peer
        {
            public ClientSession session;
            public InMemoryHubTransport db;
            public readonly List<string> notices = new List<string>();
            public int promoted;
        }

        [SetUp]
        public void Begin()
        {
            // with no context, continuations run as the virtual clock completes them: the run is deterministic
            context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            transport = AiProvider.Transport;
            AiProvider.Transport = r => Task.FromResult(new AiResponse { status = 500, body = "" });
            peers.Clear();
            hub = new InMemoryHub(7, "events");
            hub.Advance(1000);
        }

        [TearDown]
        public void End()
        {
            foreach (var p in peers.Values) p.session.Leave();
            AiProvider.Clear();
            AiProvider.Transport = transport;
            SynchronizationContext.SetSynchronizationContext(context);
        }

        static NetProfile Line(string uid) => new NetProfile { latency = 35, jitter = 60, drop = uid == "p4" ? 0.03 : 0 };

        void Run(Task task)
        {
            for (var i = 0; i < 2000 && !task.IsCompleted; i++) hub.Advance(25);
            Assert.That(task.IsCompleted, Is.True, "the table never answered");
            task.GetAwaiter().GetResult();
        }

        Peer Seat(string uid)
        {
            var p = new Peer { db = hub.Connect(uid, Line(uid)) };
            var hooks = new ClientHooks
            {
                onNotice = n => p.notices.Add(n.reason),
                onBecameHost = _ => p.promoted++,
                onError = e => Assert.Fail(uid + ": " + e),
            };
            p.session = new ClientSession(p.db, uid, null, hooks);
            return peers[uid] = p;
        }

        void Table(List<HeroSlot> party = null)
        {
            var state = Encounters.BuildTavernState(731, new EncounterOpts { party = party });
            var meta = new RoomMeta { code = "TEST", hostUid = "p1", status = "playing" };
            for (var i = 0; i < Heroes.Length; i++) meta.seats[Heroes[i]] = "p" + (i + 1);
            Run(Seat("p1").session.HostNew(new Store(state), meta));
            foreach (var uid in new[] { "p2", "p3", "p4" })
            {
                Run(Seat(uid).session.Join());
                hub.Advance(200);
            }
        }

        Store HostStore => peers.Values.Single(p => p.session.IsHost).session.Host.Store;

        /// <summary>Every seated player turns or steps their own hero a few times.</summary>
        void Play(int rounds, params string[] uids)
        {
            for (var r = 0; r < rounds; r++)
            {
                foreach (var uid in uids)
                {
                    var p = peers[uid];
                    var hero = Heroes[int.Parse(uid.Substring(1)) - 1];
                    var at = p.session.Mirror.E(hero).pos;
                    p.session.Submit(r % 3 == 0
                        ? (Intent)new In.Move { entity = hero, to = new Tile(at.x + random.Next(-1, 2), at.y + random.Next(-1, 2)) }
                        : new In.Face { entity = hero, facing = random.Next(0, 8) * 45 });
                }
                hub.Advance(300);
            }
        }

        void Converged(params string[] uids)
        {
            hub.Advance(20000);     // long enough for a resync after anything lost on the wire
            var host = HostStore;
            foreach (var uid in uids)
            {
                Assert.That(peers[uid].session.Mirror.seq, Is.EqualTo(host.state.seq), uid + " is behind");
                Assert.That(Canon.Hash(peers[uid].session.Mirror), Is.EqualTo(host.Hash()), uid + " disagrees with the host");
            }
        }

        [Test]
        public void FourSeatsStayInStepThroughJitterADropARejoinAndAHostFailover()
        {
            AiProvider.SetHostKey("gemini", FakeKey);
            Table();

            peers["p2"].session.Submit(new In.Face { entity = "hero_1", facing = 90 });
            hub.Advance(1000);
            Assert.That(peers["p2"].notices.Any(n => n.Contains("controlled by another player")), Is.True);

            for (var i = 0; i < 40 && HostStore.state.seq < 40; i++) Play(2, "p1", "p2", "p3", "p4");
            Assert.That(HostStore.state.seq, Is.GreaterThanOrEqualTo(40));

            // the same request sent twice is applied once
            var envelope = new IntentEnvelope { intentId = "p2-again-1", uid = "p2", intent = new In.Face { entity = "hero_2", facing = 180 } };
            hub.Advance(20000);     // let the host work through its queue
            var before = HostStore.state.seq;
            Run(peers["p2"].db.Push("intents", TableTransport.Token(envelope)));
            Run(peers["p2"].db.Push("intents", TableTransport.Token(envelope)));
            hub.Advance(5000);
            var stored = ((JObject)hub.tree.Get("events")).Properties().Select(p => p.Value.As<StoredEvent>()).Count(e => e.i == envelope.intentId);
            Assert.That(stored, Is.GreaterThan(0));
            Assert.That(HostStore.state.seq - before, Is.EqualTo(stored), "a repeat fired twice");

            var p3 = peers["p3"];
            p3.db.Close();
            for (var i = 0; i < 80 && HostStore.state.seq < 160; i++) Play(2, "p1", "p2", "p4");
            Assert.That(HostStore.state.seq, Is.GreaterThanOrEqualTo(160));
            var room = (JObject)hub.tree.Get("events");
            Assert.That(room.Properties().Count(), Is.LessThan(120), "old events are pruned");
            p3.db = hub.Connect("p3", Line("p3"));
            Run(p3.session.Reconnect(p3.db));
            Play(3, "p1", "p2", "p3", "p4");
            Converged("p1", "p2", "p3", "p4");

            Assert.That(hub.tree.Get("").ToString(), Does.Not.Contain(FakeKey), "a key reached the room");

            var seq = HostStore.state.seq;
            var hash = HostStore.Hash();
            peers["p1"].session.Leave();
            peers.Remove("p1");
            Assert.That(AiProvider.Connected, Is.True, "leaving the table keeps the host's key, in memory, for solo play");
            AiProvider.Clear();     // the next host is another machine, with no key of its own
            hub.Advance(Protocol.GraceMs + 8000);
            Assert.That(peers["p2"].session.IsHost, Is.True, "the longest-seated player takes over");
            Assert.That(peers.Values.Count(p => p.session.IsHost), Is.EqualTo(1));
            Assert.That(peers["p2"].session.Host.Meta.hostEpoch, Is.EqualTo(1));
            Assert.That(HostStore.state.seq, Is.EqualTo(seq));
            Assert.That(HostStore.Hash(), Is.EqualTo(hash));
            Play(4, "p2", "p3", "p4");
            Assert.That(HostStore.state.seq, Is.GreaterThan(seq), "play goes on under the new host");
            Converged("p2", "p3", "p4");
        }

        [Test]
        public void FourWizardsEachHoldTheirOwnSeat()
        {
            Table(Party.Of("wizard", "wizard", "wizard", "wizard"));
            for (var i = 0; i < 4; i++) Assert.That(peers["p1"].session.Host.Store.state.E(Heroes[i]).classKit.classId, Is.EqualTo("wizard"));
            var seq = HostStore.state.seq;
            Play(3, "p1", "p2", "p3", "p4");
            Assert.That(HostStore.state.seq, Is.GreaterThan(seq));
            Converged("p1", "p2", "p3", "p4");

            peers["p3"].session.Submit(new In.Face { entity = "hero_4", facing = 90 });
            hub.Advance(1000);
            Assert.That(peers["p3"].notices.Any(n => n.Contains("controlled by another player")), Is.True, "the same class is not the same hero");
        }

        [Test]
        public void AnAllyIsAskedBeforeAStuntMovesThem()
        {
            Table();
            var host = peers["p1"].session.Host;
            var ask = new In.ResolveStunt { actor = "hero_1", allyId = "hero_2", prompt = "throw the rogue" };
            ConsentPrompt prompt = null;
            var guest = peers["p2"].db;
            guest.OnValue("consent/p2", v => prompt = v.As<ConsentPrompt>() ?? prompt);

            var yes = AllyConsent.Ask(peers["p1"].db, host.Context(), "p1", "c1", ask);
            hub.Advance(500);
            Assert.That(prompt?.id, Is.EqualTo("c1"));
            _ = AllyConsent.Respond(guest, prompt, true);
            Run(yes);
            Assert.That(yes.Result, Is.Null);

            var silence = AllyConsent.Ask(peers["p1"].db, host.Context(), "p1", "c2", ask);
            hub.Advance(AllyConsent.AnswerMs + 500);
            Run(silence);
            Assert.That(silence.Result, Is.EqualTo("Ally consent timed out"));
        }

        [Test]
        public void PlansAreThrottledAndClearedAtOnce()
        {
            var a = hub.Connect("a");
            var sync = new EphemeralSync(a);
            for (var i = 0; i < 20; i++)
            {
                sync.SetPlan("hero_2", new[] { new Tile(1, 1), new Tile(2 + i, 1) });
                hub.Advance(10);
            }
            Assert.That(sync.Writes, Is.LessThanOrEqualTo(2), "at most one write in each 220 ms");
            hub.Advance(500);
            var writes = sync.Writes;
            sync.Clear();
            Assert.That(sync.Writes, Is.EqualTo(writes + 1));
        }
    }
}
