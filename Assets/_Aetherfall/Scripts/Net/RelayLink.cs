// Messages over Unity Transport: cut into pieces on a reliable ordered pipeline; whoever hosts the link forwards them
// to the other seats. With a relay (the session starts it) or directly over 127.0.0.1 (tests and trials on one computer).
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
using Unity.Services.Multiplayer;

namespace Aetherfall.Net
{
    /// <summary>A table over the Relay adapter's own link without the relay, between copies of the game on one computer.</summary>
    public sealed class DirectUdpTransport : ReplicaTransport, IRejoinable
    {
        public string Code { get; }
        public float Patience => 1;

        DirectUdpTransport(IPeerLink link, string code, string uid, bool creator) : base(link, uid, creator) => Code = code;

        static string NewUid() => "u" + Guid.NewGuid().ToString("N").Substring(0, 10);
        static ushort PortFor(string code) => (ushort)LocalLoopbackTransport.PortFor(code);

        /// <summary>Null when the port is taken.</summary>
        public static DirectUdpTransport Host(string code, int dropPercent = 0, int delayMs = 0)
        {
            var link = RelayLink.Direct(true, PortFor(code), dropPercent, delayMs);
            return link == null ? null : new DirectUdpTransport(link, code, NewUid(), true);
        }

        public static DirectUdpTransport Join(string code, string uid = null, int dropPercent = 0, int delayMs = 0)
        {
            var link = RelayLink.Direct(false, PortFor(code), dropPercent, delayMs);
            return link == null ? null : new DirectUdpTransport(link, code, uid ?? NewUid(), false);
        }

        public Task<ITableTransport> Rejoin() => Task.FromResult<ITableTransport>(Join(Code, Uid));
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
        bool hosting, connected, disposed, started;
        int epoch;

        public bool Open => !disposed;
        public string Fault { get; private set; }
        /// <summary>goes up when the session restarts the network (the relay moved to another player)</summary>
        public int Epoch => epoch;

        /// <summary>
        /// The same pieces, pipeline and forwarding without the relay: plain UDP on 127.0.0.1, for trying the adapter's own
        /// link on one computer. Loss and delay can be added to every packet. Null when the port is taken.
        /// </summary>
        public static RelayLink Direct(bool host, ushort port, int dropPercent = 0, int delayMs = 0)
        {
            var link = new RelayLink { hosting = host, started = true };
            var settings = new NetworkSettings();
            settings.WithReliableStageParameters(windowSize: 64);
            var rough = dropPercent > 0 || delayMs > 0;
            if (rough)
                settings.WithSimulatorStageParameters(maxPacketCount: 1024, mode: ApplyMode.AllPackets, packetDelayMs: delayMs,
                    packetDropPercentage: dropPercent, randomSeed: (uint)(host ? 11 : 29) + port);
            link.driver = NetworkDriver.Create(new UDPNetworkInterface(), settings);
            link.pipeline = rough
                ? link.driver.CreatePipeline(typeof(ReliableSequencedPipelineStage), typeof(SimulatorPipelineStage))
                : link.driver.CreatePipeline(typeof(ReliableSequencedPipelineStage));
            var here = NetworkEndpoint.LoopbackIpv4;      // never a port other machines can reach
            if (link.driver.Bind(host ? here.WithPort(port) : here) != 0 || host && link.driver.Listen() != 0)
            {
                link.driver.Dispose();
                return null;
            }
            if (host) link.connected = true;
            else link.seats.Add(new Seat { connection = link.driver.Connect(here.WithPort(port)) });
            return link;
        }

        public void Sever()
        {
            Shut();
            Fault = "Lost the relay connection";
        }

        public Task StartAsync(NetworkConfiguration configuration) => StartAsync(configuration, CancellationToken.None);

        public async Task StartAsync(NetworkConfiguration configuration, CancellationToken cancellationToken)
        {
            Shut();
            Fault = null;
            if (started) epoch++;
            started = true;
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
