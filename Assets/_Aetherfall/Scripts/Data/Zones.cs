// The campaign's map: which zones there are, which board each one is, and what was left behind in them. Walking from one to
// another keeps the company exactly as it is; only the tavern's long rest mends anyone.
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;

namespace Aetherfall.Data
{
    public static class Zones
    {
        public const string Overworld = "overworld", SmallTown = "small_town", LargeTown = "large_town", Dungeon = "dungeon", Tavern = "tavern";

        // the order is part of each board's seed: new zones go on the end
        public static readonly IReadOnlyList<string> All = new[] { Overworld, SmallTown, LargeTown, Dungeon, Tavern };

        public static bool Outdoor(string zone) => zone == Overworld || zone == SmallTown || zone == LargeTown;

        public static string BoardOf(string zone) =>
            zone == Overworld ? Wildlands.Road : zone == SmallTown ? Wildlands.Hamlet : zone == LargeTown ? Wildlands.Town
            : zone == Dungeon ? FloorBuilder.FloorId : "t00_boar_and_bone";

        /// <summary>The zone a board belongs to, or null for a practice room.</summary>
        public static string ZoneOf(string roomId) => All.FirstOrDefault(z => BoardOf(z) == roomId);

        public static bool IsOutdoor(EngineState s) => s != null && Outdoor(ZoneOf(s.grid.roomId));
    }

    public sealed class WorldCampaignState
    {
        public string zone = Zones.Tavern;
        /// <summary>the outdoor boards as the company last left them</summary>
        public SMap<EngineState> zones = new SMap<EngineState>();

        /// <summary>Remember an outdoor board: what was killed, opened and looted there stays that way.</summary>
        public void Keep(EngineState s)
        {
            if (!Zones.IsOutdoor(s)) return;
            var copy = s.Copy();
            foreach (var e in copy.entities.Values)
                if (e.kind == "prop" && e.state == Exits.Taken && e.tags.Contains(Exits.Tag)) e.state = null;
            zones[Zones.ZoneOf(s.grid.roomId)] = copy;
        }

        /// <summary>The board as it was left, unless the map has been redrawn since.</summary>
        public EngineState Left(string to)
        {
            if (!zones.TryGetValue(to, out var kept)) return null;
            var plan = Wildlands.Get(Zones.BoardOf(to)).plan;
            return kept.grid.h == plan.Count && kept.grid.w == plan[0].Length ? kept : null;
        }

        /// <summary>
        /// Walk from the board on the table into an outdoor zone. The company comes in from the side it left by, carrying its
        /// wounds, wards and packs with it.
        /// </summary>
        public EngineState Arrive(string to, EngineState from)
        {
            var origin = Zones.ZoneOf(from.grid.roomId);
            Keep(from);
            zone = to;
            var company = from.entities.Values.Where(e => e.faction == "party" && e.kind == "pc").OrderBy(e => e.id, System.StringComparer.Ordinal).ToList();
            var template = Wildlands.Get(Zones.BoardOf(to));
            EngineState s;
            if (Left(to) is EngineState kept) s = Encounters.StandDown(kept);
            else
            {
                var level = Campaign.PartyLevel(from);
                s = Encounters.BuildEncounter(template, from.seed * 31 + Zones.All.ToList().IndexOf(to), new EncounterOpts { party = Party.Muster(Party.On(from), null).party, level = level });
                foreach (var id in s.entities.KeyList())
                    if (s.entities[id].faction == "party" && s.entities[id].kind != "prop") s.entities.Remove(id);
                s.seed = from.seed;
            }
            var spawns = (origin == null ? null : template.anchors?.Get(origin)) ?? template.spawns.party;
            for (var i = 0; i < company.Count; i++)
            {
                var pc = company[i].Copy();
                pc.pos = spawns[i % spawns.Count]; pc.hidden = false;
                s.entities[pc.id] = pc;
                if (!Pathfinding.CanStand(s, pc.id, pc.pos)) pc.pos = Pathfinding.NearestStand(s, pc.id, pc.pos, 3) ?? pc.pos;
            }
            s.inventory = from.inventory.Copy();
            s.stash = from.stash.Copy();
            s.shortRestsUsed = from.shortRestsUsed;
            if (from.reserveBuilds != null) s.reserveBuilds = from.reserveBuilds.Copy(b => b.Copy());
            return s;
        }
    }
}
