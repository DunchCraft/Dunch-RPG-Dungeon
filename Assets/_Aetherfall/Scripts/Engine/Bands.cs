// Who belongs together out of doors. Underground a closed door keeps one chamber's fight from the next; in open country a
// creature carries its band's name instead, and only the bands a fight has reached take part in it.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Bands
    {
        public const string Prefix = "band:";
        /// <summary>the one a band answers to</summary>
        public const string Leader = "leader";
        /// <summary>how the names of the standing camps and of the wandering bands begin</summary>
        public const string CampPrefix = "camp_", WanderPrefix = "wild_";
        /// <summary>how near a hero must be, in sight, for a band to be drawn into a fight it has not noticed</summary>
        public const int Reach = 8;

        public static string Of(Entity e)
        {
            if (e.tags != null)
                foreach (var t in e.tags)
                    if (t.StartsWith(Prefix, StringComparison.Ordinal)) return t.Substring(Prefix.Length);
            return null;
        }

        /// <summary>Bands with someone roused, someone just struck at, or someone close to a hero and in view.</summary>
        public static HashSet<string> Reached(Sim sim)
        {
            var s = sim.s;
            var reached = new HashSet<string>(StringComparer.Ordinal);
            void Add(string id)
            {
                if (id != null && s.E(id) is Entity e && Of(e) is string band) reached.Add(band);
            }
            foreach (var ev in sim.events)
            {
                if (ev is Ev.Attacked a) Add(a.target);
                else if (ev is Ev.Damaged d) Add(d.entity);
                else if (ev is Ev.ConditionAdded c) Add(c.entity);
            }
            var party = new List<Tile>();
            foreach (var p in s.entities.Values)
                if (p.faction == "party" && Entities.IsCreature(p) && !p.dead) party.Add(p.pos);
            foreach (var e in s.entities.Values)
            {
                var band = Of(e);
                if (band == null || e.dead || e.faction != "hostile" || reached.Contains(band)) continue;
                if (e.awareness == "ALERT" || party.Exists(p => Grid.Span(p, e.pos) <= Reach && Los.HasLineOfSight(s, e.pos, p))) reached.Add(band);
            }
            return reached;
        }
    }
}
