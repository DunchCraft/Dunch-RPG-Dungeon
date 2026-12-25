// A trial seat for checking co-op between two copies of the game on one computer, with no clicking:
//   -aetherfall-table host|join CODE        open or join a table over 127.0.0.1
//   -aetherfall-table-link udp              use the Relay adapter's own link (without the relay) instead of loopback
//   -aetherfall-table-sever SECONDS         break this seat's connection once, to watch it rejoin
// It takes a small turn every few seconds and writes what it sees to the log as "[table]" lines.
using System;
using System.Collections;
using System.Linq;
using Aetherfall.Engine;
using Aetherfall.Net;
using UnityEngine;

namespace Aetherfall.UI
{
    public sealed class TableProbe : MonoBehaviour
    {
        public TabletopBootstrap game;

        static string After(string flag, int offset = 1)
        {
            var args = Environment.GetCommandLineArgs();
            var at = Array.IndexOf(args, flag);
            return at >= 0 && at + offset < args.Length ? args[at + offset] : null;
        }

        public static bool Asked => After("-aetherfall-table") != null;

        IEnumerator Start()
        {
            var hosting = After("-aetherfall-table") == "host";
            var code = After("-aetherfall-table", 2);
            var udp = After("-aetherfall-table-link") == "udp";
            var sever = float.TryParse(After("-aetherfall-table-sever"), out var s) ? s : -1f;
            for (var i = 0; i < 30; i++) yield return null;

            ITableTransport link = udp
                ? hosting ? DirectUdpTransport.Host(code) : (ITableTransport)DirectUdpTransport.Join(code)
                : hosting ? LocalLoopbackTransport.Host(code) : (ITableTransport)LocalLoopbackTransport.Join(code);
            if (link == null) { Report("no connection for code " + code); yield break; }
            var opening = hosting ? game.Table.HostOn(link, "Host", code) : game.Table.JoinOn(link, "Guest");
            while (!opening.IsCompleted) yield return null;
            if (opening.IsFaulted) { Report("could not sit down: " + opening.Exception.GetBaseException().Message); yield break; }

            var sat = Time.realtimeSinceStartup;
            float nextLook = 0, nextTurn = 3;
            var facing = 0;
            while (game.Table.Session != null)
            {
                var t = Time.realtimeSinceStartup - sat;
                var table = game.Table;
                var state = game.Board.State;
                var hero = table.Meta == null ? null : table.Heroes().FirstOrDefault(h => table.Meta.seats.Get(h) == table.Uid);
                if (t >= nextLook)
                {
                    nextLook += 1;
                    Report($"t={t:0} {(table.IsHost ? "host" : "guest")} players={table.Players.Count} hero={hero ?? "-"} seq={state.seq} hash={Canon.Hash(state)} " +
                           $"epoch={table.Meta?.hostEpoch} reconnecting={table.Reconnecting} status={table.Status}");
                }
                if (t >= nextTurn)
                {
                    nextTurn += 3;
                    facing = (facing + 1) % 8;
                    if (hero != null && !table.Reconnecting) table.Submit(new In.Face { entity = hero, facing = facing });
                }
                if (sever >= 0 && t >= sever && table.Transport is ReplicaTransport replica)
                {
                    sever = -1;
                    Report("breaking the connection now");
                    replica.Sever();
                }
                yield return null;
            }
            Report("left the table: " + game.Table.Status);
        }

        static void Report(string line) => Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", "[table] " + line);
    }
}
