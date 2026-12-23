// Planning ghosts and pings. They never touch the engine: they live at ephemeral/<uid> (removed on disconnect), a
// plan is written at most once per 220 ms and only when it changed, and clearing and pings go at once.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using Newtonsoft.Json.Linq;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.Net
{
    public sealed class EphemeralSync : IDisposable
    {
        public const long ThrottleMs = 220, PingMs = 4000;

        readonly ITableTransport db;
        readonly Ephemeral current = new Ephemeral();
        string sent = "{}";
        long lastSent = long.MinValue / 2;
        IDisposable timer;
        int pings;
        public int Writes { get; private set; }

        public EphemeralSync(ITableTransport db)
        {
            this.db = db;
            db.OnDisconnectRemove("ephemeral/" + db.Uid);
        }

        /// <summary>A walk being planned, or an area about to be cast, changed.</summary>
        public void SetPlan(string hero, IEnumerable<Tile> plan, HoverArea hover = null)
        {
            var list = plan?.ToList();
            current.hero = hero;
            current.plan = list != null && list.Count > 0 ? list : null;
            current.hoverArea = hover;
            if (current.plan == null && current.hoverArea == null) Flush();     // clearing is immediate
            else Schedule();
        }

        public void Clear() => SetPlan(null, null);

        public void Ping(string kind, Tile tile)
        {
            if (Array.IndexOf(Protocol.PingKinds, kind) < 0) return;
            current.ping = new Ping { kind = kind, tile = tile, id = db.Uid + "-" + pings++, ts = db.Now };
            Flush();
        }

        void Schedule()
        {
            if (timer != null) return;
            var wait = Math.Max(0, lastSent + ThrottleMs - db.Now);
            if (wait == 0) { Flush(); return; }
            timer = db.Schedule(wait, () => { timer = null; Flush(); });
        }

        void Flush()
        {
            timer?.Dispose();
            timer = null;
            var json = Codec.Write(current);
            if (json == sent) return;
            sent = json;
            lastSent = db.Now;
            Writes++;
            _ = db.Set("ephemeral/" + db.Uid, json == "{}" ? null : Codec.Parse(json));
        }

        /// <summary>Everyone else's ghosts and pings, by uid.</summary>
        public IDisposable Watch(Action<SortedDictionary<string, Ephemeral>> callback) => db.OnValue("ephemeral", v =>
        {
            var all = new SortedDictionary<string, Ephemeral>(StringComparer.Ordinal);
            if (v is JObject o)
                foreach (var p in o.Properties())
                {
                    if (p.Name == db.Uid) continue;
                    var e = p.Value.As<Ephemeral>();
                    if (e != null) all[p.Name] = e;
                }
            callback(all);
        });

        public void Dispose()
        {
            timer?.Dispose();
            timer = null;
        }
    }
}
