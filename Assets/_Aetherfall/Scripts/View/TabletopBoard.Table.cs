// What the rest of the table sees of a player: pings and planning ghosts. Neither touches the engine.
using System;
using System.Collections.Generic;
using Aetherfall.Engine;
using UnityEngine;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    public sealed class Ghost
    {
        public List<Tile> path, tiles;
        public Color colour;
        public string name;
    }

    public sealed partial class TabletopBoard
    {
        /// <summary>A player here marked a spot: kind, place. Set by a shared table so the others see it too.</summary>
        public Action<string, Tile> Pinged;

        /// <summary>What a quick ping at this spot means.</summary>
        public string QuickPingKind(Tile at)
        {
            var cell = at.Cell;
            foreach (var e in State.entities.Values)
                if (e.faction == "hostile" && !e.dead && Seen(e) && e.pos.Cell == cell) return "attack";
            var surface = State.surfaces.Get(Str.Key((int)cell.x, (int)cell.y))?.kind;
            if (surface == "fire" || surface == "electrified" || surface == "caltrops") return "danger";
            foreach (var trap in Room.RevealedTrapTiles())
                if (trap.Cell == cell) return "danger";
            return "look";
        }

        /// <summary>Mark a spot.</summary>
        public void Ping(Tile at, string kind = null)
        {
            kind = kind ?? QuickPingKind(at);
            if (Pinged != null) Pinged(kind, at);
            else ShowPing(kind, at, Coords.Hex(TabletopOverlays.Gold), null);
        }

        public static string PingWords(string kind) =>
            kind == "attack" ? "Attack this" : kind == "danger" ? "Danger / trap" : kind == "hold" ? "Hold / ambush" : "Look / move here";

        public void ShowPing(string kind, Tile at, Color player, string who)
        {
            var colour = kind == "attack" ? Coords.Hex(0xe0402a) : kind == "danger" ? Coords.Hex(0xffa020) : kind == "hold" ? Coords.Hex(0xa371f7) : player;
            Overlays.Ping(Coords.World(at), colour, who == null ? PingWords(kind) : $"{who}: {PingWords(kind)}");
            Sound.Play(SoundId.ping_look);
        }
    }
}
