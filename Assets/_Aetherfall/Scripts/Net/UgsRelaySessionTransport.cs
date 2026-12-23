// Play over the internet: anonymous sign-in, a Unity session with a shareable join code, and Unity Relay (UDP on
// Windows, WebSockets on the web). The sessions only carry messages; the room itself is replicated at every seat, so
// losing the relay host costs a reconnect, not the game.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;
using Unity.Networking.Transport.Utilities;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;

namespace Aetherfall.Net
{
    public sealed class UgsRelaySessionTransport : ReplicaTransport
    {
        public const int MaxPlayers = 4;
        readonly ISession session;

        /// <summary>The code friends type to join.</summary>
        public string Code => session.Code;

        UgsRelaySessionTransport(IPeerLink link, ISession session, bool creator) : base(link, AuthenticationService.Instance.PlayerId, creator) => this.session = session;

        static async Task SignIn(string profile)
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                var options = new InitializationOptions();
                if (!string.IsNullOrEmpty(profile)) options.SetProfile(profile);
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        static NetworkOptions Protocol() => new NetworkOptions
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            RelayProtocol = RelayProtocol.WSS,
#else
            RelayProtocol = RelayProtocol.DTLS,
#endif
        };

        public static async Task<UgsRelaySessionTransport> Host(string profile = null)
        {
            await SignIn(profile);
            var link = new RelayLink();
            var options = new SessionOptions { MaxPlayers = MaxPlayers, IsPrivate = true }
                .WithRelayNetwork().WithNetworkHandler(link).WithNetworkOptions(Protocol()).WithHostMigration(new NothingToMigrate());
            var session = await MultiplayerService.Instance.CreateSessionAsync(options);
            return new UgsRelaySessionTransport(link, session, true);
        }

        public static async Task<UgsRelaySessionTransport> Join(string code, string profile = null)
        {
            await SignIn(profile);
            var link = new RelayLink();
            var options = new JoinSessionOptions().WithNetworkHandler(link).WithNetworkOptions(Protocol()).WithHostMigration(new NothingToMigrate());
            var session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code.Trim().ToUpperInvariant(), options);
            return new UgsRelaySessionTransport(link, session, false);
        }

        public override void Close()
        {
            if (!Open) return;
            base.Close();
            _ = Leave();
        }

        async Task Leave()
        {
            try { await session.LeaveAsync(); }
            catch (SessionException) { /* the session is already gone */ }
        }

        /// <summary>Session migration moves the relay to a new host. The room is already on every seat, so nothing rides along.</summary>
        sealed class NothingToMigrate : IMigrationDataHandler
        {
            public byte[] Generate() => new byte[] { 0 };
            public void Apply(byte[] migrationData) { }
        }
    }

    /// <summary>Messages over Unity Transport: cut into pieces on a reliable ordered pipeline; the relay host forwards.</summary>
    internal sealed class RelayLink : IPeerLink, INetworkHandler
    {
        const int Piece = 900, MaxMessage = 4 * 1024 * 1024;
        const long ConnectMs = 15000;

        sealed class Seat
        {
            public NetworkConnection connection;
            public readonly Queue<byte[]> outgoing = new Queue<byte[]>();
            public readonly List<byte> incoming = new List<byte>();
        }

        readonly List<Seat> seats = new List<Seat>();
        readonly Queue<string> inbox = new Queue<string>();
        NetworkDriver driver;
        NetworkPipeline pipeline;
        bool hosting, connected, disposed;

        public bool Open => !disposed;
        public string Fault { get; private set; }

        public Task StartAsync(NetworkConfiguration configuration) => StartAsync(configuration, CancellationToken.None);

        public async Task StartAsync(NetworkConfiguration configuration, CancellationToken cancellationToken)
        {
            Shut();
            Fault = null;
            hosting = configuration.Role != NetworkRole.Client;
            var settings = new NetworkSettings();
            settings.WithReliableStageParameters(windowSize: 64);
            var relay = hosting ? configuration.RelayServerData : configuration.RelayClientData;
            settings.WithRelayParameters(ref relay);
#if UNITY_WEBGL && !UNITY_EDITOR
            driver = NetworkDriver.Create(new WebSocketNetworkInterface(), settings);
#else
            driver = NetworkDriver.Create(new UDPNetworkInterface(), settings);
#endif
            pipeline = driver.CreatePipeline(typeof(ReliableSequencedPipelineStage));
            if (driver.Bind(NetworkEndpoint.AnyIpv4) != 0) throw new InvalidOperationException("The relay connection could not be opened");
            var deadline = DateTime.UtcNow.AddMilliseconds(ConnectMs);
            if (hosting)
            {
                while (!driver.Bound) await Wait(deadline, cancellationToken);
                if (driver.Listen() != 0) throw new InvalidOperationException("The relay would not listen");
                connected = true;
                return;
            }
            seats.Add(new Seat { connection = driver.Connect() });
            while (!connected)
            {
                await Wait(deadline, cancellationToken);
                if (seats.Count == 0) throw new InvalidOperationException("The relay refused the connection");
            }
        }

        async Task Wait(DateTime deadline, CancellationToken cancellationToken)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The relay did not answer");
            await Task.Delay(15, cancellationToken);
            Pump();
        }

        public Task StopAsync()
        {
            Shut();
            return Task.CompletedTask;
        }

        void Shut()
        {
            connected = false;
            if (driver.IsCreated)
            {
                foreach (var s in seats) driver.Disconnect(s.connection);
                driver.ScheduleUpdate().Complete();
                driver.Dispose();
            }
            seats.Clear();
        }

        void Pump()
        {
            if (!driver.IsCreated) return;
            driver.ScheduleUpdate().Complete();
            if (hosting)
                for (var c = driver.Accept(); c != default; c = driver.Accept()) seats.Add(new Seat { connection = c });
            foreach (var seat in seats.ToList())
            {
                NetworkEvent.Type type;
                while ((type = driver.PopEventForConnection(seat.connection, out var reader)) != NetworkEvent.Type.Empty)
                {
                    if (type == NetworkEvent.Type.Connect) connected = true;
                    else if (type == NetworkEvent.Type.Data) Take(seat, ref reader);
                    else if (type == NetworkEvent.Type.Disconnect)
                    {
                        seats.Remove(seat);
                        if (!hosting) Fault = "Lost the relay connection";
                        break;
                    }
                }
            }
            foreach (var seat in seats) Flush(seat);
            driver.ScheduleFlushSend(default).Complete();
        }

        void Take(Seat from, ref DataStreamReader reader)
        {
            if (reader.Length < 1) return;
            var last = reader.ReadByte() == 1;
            var piece = new NativeArray<byte>(reader.Length - 1, Allocator.Temp);
            reader.ReadBytes(piece);
            from.incoming.AddRange(piece.ToArray());
            piece.Dispose();
            if (from.incoming.Count > MaxMessage) { from.incoming.Clear(); driver.Disconnect(from.connection); return; }
            if (!last) return;
            var bytes = from.incoming.ToArray();
            from.incoming.Clear();
            inbox.Enqueue(Encoding.UTF8.GetString(bytes));
            if (!hosting) return;
            foreach (var other in seats)
                if (other != from) Queue(other, bytes);
        }

        static void Queue(Seat seat, byte[] message)
        {
            for (var at = 0; at < message.Length; at += Piece)
            {
                var count = Math.Min(Piece, message.Length - at);
                var frame = new byte[count + 1];
                frame[0] = (byte)(at + count >= message.Length ? 1 : 0);
                Array.Copy(message, at, frame, 1, count);
                seat.outgoing.Enqueue(frame);
            }
        }

        void Flush(Seat seat)
        {
            while (seat.outgoing.Count > 0)
            {
                if (driver.BeginSend(pipeline, seat.connection, out var writer) != 0) return;
                var frame = new NativeArray<byte>(seat.outgoing.Peek(), Allocator.Temp);
                writer.WriteBytes(frame);
                frame.Dispose();
                if (driver.EndSend(writer) < 0) return;     // the reliable window is full: try again next frame
                seat.outgoing.Dequeue();
            }
        }

        public void Send(string message)
        {
            if (disposed) return;
            var bytes = Encoding.UTF8.GetBytes(message);
            if (bytes.Length == 0 || bytes.Length > MaxMessage) return;
            foreach (var seat in seats) Queue(seat, bytes);
        }

        public void Poll(Action<string> receive)
        {
            Pump();
            while (inbox.Count > 0) receive(inbox.Dequeue());
        }

        public void Dispose()
        {
            if (disposed) return;
            Pump();        // let the goodbye leave
            disposed = true;
            Shut();
        }
    }
}
