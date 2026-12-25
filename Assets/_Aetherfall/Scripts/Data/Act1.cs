// What the camps of Act I are worth: whose strongbox has been emptied, and how the cellar below answers to it.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;

namespace Aetherfall.Data
{
    public static class Act1
    {
        /// <summary>What a band says as it marks the way, or null for anything that is not the first of its stones.</summary>
        public static string Told(Entity stone)
        {
            if (stone == null || !stone.tags.Contains(Trails.Tag) || !stone.id.EndsWith("_0", System.StringComparison.Ordinal)) return null;
            foreach (var camp in Act1StoryConfig.Camps)
                if (stone.tags.Contains(Trails.CampTag + camp.chamber))
                    return $"They mark you a quiet way toward {camp.name}. Follow the stones one at a time.";
            return null;
        }

        public static Act1StoryConfig.Camp CampOf(string strongbox) => Array.Find(Act1StoryConfig.Camps, c => c.strongbox == strongbox);

        /// <summary>The camps whose seals the company holds, by what it has emptied out in the country.</summary>
        public static List<Act1StoryConfig.Camp> Seals(EngineState country) =>
            country == null ? new List<Act1StoryConfig.Camp>() : Act1StoryConfig.Camps.Where(c => country.looted.Get(c.strongbox)).ToList();

        /// <summary>A freshly built floor, before anyone has set foot on it.</summary>
        public static void Boons(EngineState floor, EngineState country)
        {
            foreach (var camp in Seals(country))
            {
                if (camp.strongbox == "cache_goblin")
                {
                    foreach (var edge in floor.grid.edges.Values)
                        if (edge.secret != null) edge.secret.found = true;
                }
                else if (camp.strongbox == "cache_quarry")
                {
                    foreach (var e in floor.entities.Values)
                        if (e.trap != null) e.trap.revealed = true;
                }
                else if (camp.strongbox == "cache_ash")
                {
                    var warded = floor.entities.Values.Where(e => e.wardLinks != null).SelectMany(e => e.wardLinks).Distinct().ToList();
                    foreach (var id in warded)
                        if (floor.E(id) is Entity brazier && brazier.maxHp != null) brazier.maxHp = brazier.hp = Math.Max(1, brazier.maxHp.Value / 2);
                }
            }
        }

        /// <summary>Target party level (1..3) earned from resolved camps, road encounters and Highcairn gate passage on the frontier road.</summary>
        public static int OverlandTargetLevel(EngineState road)
        {
            if (road == null || road.grid?.roomId != Wildlands.Road) return 1;
            int deeds = 0;
            foreach (var camp in Act1StoryConfig.Camps)
            {
                bool boxTaken = road.looted.Get(camp.strongbox);
                bool anyPresent = false, anyStandingHostile = false;
                foreach (var e in road.entities.Values)
                {
                    if (Bands.Of(e) != camp.chamber || !Entities.IsCreature(e)) continue;
                    anyPresent = true;
                    if (e.faction == "hostile" && !e.dead) { anyStandingHostile = true; break; }
                }
                if (boxTaken || (anyPresent && !anyStandingHostile)) deeds += 2;
            }
            var minorBands = new SortedSet<string>(StringComparer.Ordinal);
            var activeMinor = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in road.entities.Values)
            {
                if (!Entities.IsCreature(e)) continue;
                var b = Bands.Of(e);
                if (b == null || !(b == Wildlands.Hook || b.StartsWith(Bands.WanderPrefix, StringComparison.Ordinal))) continue;
                minorBands.Add(b);
                if (e.faction == "hostile" && !e.dead) activeMinor.Add(b);
            }
            foreach (var b in minorBands)
                if (!activeMinor.Contains(b)) deeds += 1;

            bool gateOpen = false;
            foreach (var e in road.entities.Values)
                if (e.kind == "prop" && e.tags.Contains(Exits.Gate) && Exits.Passable(road, e)) { gateOpen = true; break; }

            if (gateOpen || deeds >= 6) return 3;
            if (deeds >= 3) return 2;
            return 1;
        }

        /// <summary>Awards overland milestone level-ups (Level 1 -> 2 -> 3) once out of combat on the frontier road.</summary>
        public static void CollectOverlandMilestones(Store store, List<EngineEvent> events)
        {
            var s = store?.state;
            if (s == null || s.mode != "free_roam" || s.parley != null || s.grid?.roomId != Wildlands.Road) return;
            int target = OverlandTargetLevel(s);
            while (Campaign.PartyLevel(store.state) < target)
                events.AddRange(store.Dispatch(new In.LevelUpParty()));
        }
    }
}
