// Several instances of the game on one computer (Multiplayer Play Mode, or two builds side by side), over 127.0.0.1
// only. One instance holds the port and passes messages on; if it closes, another takes the port over.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Aetherfall.Engine;

namespace Aetherfall.Net
{
    public sealed class LocalLoopbackTransport : ReplicaTransport, IRejoinable
    {
        public string Code { get; }
        public float Patience => 1;

        LocalLoopbackTransport(IPeerLink link, string code, string uid, bool creator) : base(link, uid, creator) => Code = code;

        public Task<ITableTransport> Rejoin() => Task.FromResult<ITableTransport>(Join(Code, Uid));

        /// <summary>The port a room code listens on.</summary>
        public static int PortFor(string code) => 42000 + (int)(Convert.ToUInt32(Canon.Fnv1a(code.ToUpperInvariant()), 16) % 4000);

        static string NewUid() => "p" + Guid.NewGuid().ToString("N").Substring(0, 10);

        /// <summary>Null when the port is taken: another table already uses this code.</summary>
        public static LocalLoopbackTransport Host(string code)
        {
            var link = LoopbackLink.Listen(PortFor(code));
            return link == null ? null : new LocalLoopbackTransport(link, code, NewUid(), true);
        }

        /// <summary>Null when nobody is listening on this code.</summary>
        public static LocalLoopbackTransport Join(string code, string uid = null)
        {
            var link = LoopbackLink.Connect(PortFor(code));
            return link == null ? null : new LocalLoopbackTransport(link, code, uid ?? NewUid(), false);
        }
    }

    internal sealed class LoopbackLink : IPeerLink
    {
        const int MaxMessage = 4 * 1024 * 1024, MaxPeers = 8;

        sealed class Peer
        {
            public TcpClient client;
            public NetworkStream stream;
            public volatile bool dead;
            public readonly object write = new object();
        }

        readonly int port;
        readonly ConcurrentQueue<string> inbox = new ConcurrentQueue<string>();
        readonly List<Peer> peers = new List<Peer>();
        TcpListener listener;
        volatile bool open = true;
        long retryAt;
        int epoch;
        volatile string fault;

        public bool Open => open;
        public string Fault => fault;
        public int Epoch => epoch;
        public bool IsHub => listener != null;

        LoopbackLink(int port) => this.port = port;

        public static LoopbackLink Listen(int port)
        {
            var link = new LoopbackLink(port);
            return link.TryListen() ? link : null;
        }

        public static LoopbackLink Connect(int port)
        {
            var link = new LoopbackLink(port);
            return link.TryConnect() ? link : null;
        }

        bool TryListen()
        {
            try
            {
                var l = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
                l.Start();
                listener = l;
                new Thread(Accept) { IsBackground = true, Name = "loopback accept" }.Start(l);
                return true;
            }
            catch (SocketException) { return false; }
        }

        bool TryConnect()
        {
            try
            {
                var client = new TcpClient(AddressFamily.InterNetwork);
                client.Connect(IPAddress.Loopback, port);
                Add(client);
                return true;
            }
            catch (SocketException) { return false; }
        }

        void Accept(object state)
        {
            var l = (TcpListener)state;
            while (open)
            {
                try
                {
                    var client = l.AcceptTcpClient();
                    lock (peers)
                        if (peers.Count(p => !p.dead) >= MaxPeers) { client.Close(); continue; }
                    Add(client);
                }
                catch (Exception) { return; }
            }
        }

        void Add(TcpClient client)
        {
            client.NoDelay = true;
            client.SendTimeout = 2000;
            var peer = new Peer { client = client, stream = client.GetStream() };
            lock (peers) peers.Add(peer);
            new Thread(Read) { IsBackground = true, Name = "loopback read" }.Start(peer);
        }

        void Read(object state)
        {
            var peer = (Peer)state;
            try
            {
                var head = new byte[4];
                while (open)
                {
                    Fill(peer.stream, head);
                    var length = BitConverter.ToInt32(head, 0);
                    if (length <= 0 || length > MaxMessage) break;
                    var body = new byte[length];
                    Fill(peer.stream, body);
                    var text = Encoding.UTF8.GetString(body);
                    inbox.Enqueue(text);
                    if (listener != null) Forward(text, peer);
                }
            }
            catch (Exception) { /* the other end went away */ }
            peer.dead = true;
            peer.client.Close();
        }

        static void Fill(Stream stream, byte[] buffer)
        {
            for (var at = 0; at < buffer.Length;)
            {
                var read = stream.Read(buffer, at, buffer.Length - at);
                if (read <= 0) throw new EndOfStreamException();
                at += read;
            }
        }

        void Forward(string text, Peer from)
        {
            var body = Encoding.UTF8.GetBytes(text);
            if (body.Length > MaxMessage) return;
            var frame = new byte[body.Length + 4];
            BitConverter.GetBytes(body.Length).CopyTo(frame, 0);
            body.CopyTo(frame, 4);
            List<Peer> targets;
            lock (peers) targets = peers.Where(p => p != from && !p.dead).ToList();
            foreach (var p in targets)
            {
                try { lock (p.write) p.stream.Write(frame, 0, frame.Length); }
                catch (Exception) { p.dead = true; p.client.Close(); }
            }
        }

        public void Send(string message)
        {
            if (open) Forward(message, null);
        }

        public void Poll(Action<string> receive)
        {
            // the instance that held the port is gone: take it over, or find whoever did
            bool orphaned;
            lock (peers)
            {
                peers.RemoveAll(p => p.dead);
                orphaned = listener == null && peers.Count == 0;
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (open && fault == null && orphaned && now >= retryAt)
            {
                retryAt = now + 500;
                if (TryListen() || TryConnect()) epoch++;
            }
            while (inbox.TryDequeue(out var text)) receive(text);
        }

        public void Sever()
        {
            fault = "Lost the connection";
            Unplug();
        }

        public void Dispose()
        {
            if (!open) return;
            open = false;
            Unplug();
        }

        void Unplug()
        {
            listener?.Stop();
            listener = null;
            lock (peers)
            {
                foreach (var p in peers) p.client.Close();
                peers.Clear();
            }
        }
    }
}
