// The world beat (ADVANCE_WORLD_BEAT, free roam only): unaware sentries walk about a pace and a half along their patrol
// loop, suspicious ones walk toward what they heard and give up after 2 beats of finding nothing. Every guard step goes
// through the same stepper as hero movement, so a guard can spot a hero mid-patrol and start combat.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class WorldBeat
    {
        /// <summary>how far a guard walks per beat: short, so patrols glide and their sight sweeps along with them</summary>
        public const double Beat = 1.4;
        private const int Earshot = 16, Linger = 4;

        public static void Run(Sim sim)
        {
            var s = sim.s;
            if (s.mode != "free_roam") { sim.Reject("ADVANCE_WORLD_BEAT", "the world only drifts outside combat"); return; }
            bool timed = false;
            foreach (var v in s.surfaces.Values)
                if (v.turnsLeft > 0) { timed = true; break; }
            if (timed || s.clouds.Count > 0) sim.Emit(new Ev.SurfacesTicked());
            var party = new List<Tile>();
            foreach (var p in s.entities.Values)
                if (p.faction == "party" && p.kind != "prop" && !p.dead) party.Add(p.pos);
            foreach (var id in s.entities.KeyList())
            {
                if (s.mode != "free_roam") return; // someone was spotted: combat started, the beat ends
                var e = s.E(id);
                if (e == null || s.parley?.npcId == id || e.dead) continue;
                if (e.kind == "npc" && e.faction == "neutral" && e.patrol != null)
                {
                    // tavern folk: stand about for a while, then stroll to the next spot
                    var p = e.patrol;
                    int idle = e.searchBeats ?? 0;
                    var to = p.waypoints[(p.index + 1) % p.waypoints.Count];
                    if (idle < Linger) { sim.Emit(new Ev.SearchTick { entity = id, beats = idle + 1 }); continue; }
                    int next = (p.index + 1) % p.waypoints.Count;
                    var path = Pathfinding.FindPath(s, id, to);
                    if (path != null && path.path.Count > 0) Stepper.ExecuteMove(sim, id, Stretch(sim, id, path.path));
                    if (path == null || s.entities[id].pos == to)
                    {
                        sim.Emit(new Ev.PatrolAdvanced { entity = id, index = next });
                        sim.Emit(new Ev.SearchTick { entity = id, beats = 0 });
                    }
                    continue;
                }
                if (!Awareness.IsWatcher(e) || Parley.Holds(s, id)) continue;
                var aw = e.awareness ?? "UNAWARE";
                if (aw == "SUSPICIOUS" && e.investigateTile != null)
                {
                    var goal = e.investigateTile.Value;
                    var r = e.pos == goal ? null : Pathfinding.FindPath(s, id, goal) ?? NearestApproach(sim, id, goal);
                    if (r != null && r.path.Count > 0) Stepper.ExecuteMove(sim, id, Stretch(sim, id, r.path));
                    var me = s.entities[id];
                    if (s.mode != "free_roam" || me.awareness != "SUSPICIOUS") continue;
                    if (r == null || r.path.Count == 0 || r.cost <= Beat)
                    {
                        int beats = (me.searchBeats ?? 0) + 1;
                        if (beats >= 2) sim.Emit(new Ev.AwarenessChanged { entity = id, awareness = "UNAWARE", cause = "found nothing" });
                        else sim.Emit(new Ev.SearchTick { entity = id, beats = beats });
                    }
                    continue;
                }
                if (party.Count > 0 && !party.Exists(p => Grid.Span(p, e.pos) <= Earshot)) continue; // far-off chambers keep still until someone comes near
                if (aw == "UNAWARE" && e.patrol != null && e.patrol.waypoints.Count > 0)
                {
                    var p = e.patrol;
                    int idx = p.index % p.waypoints.Count;
                    if (e.pos == p.waypoints[idx])
                    {
                        idx = (idx + 1) % p.waypoints.Count;
                        sim.Emit(new Ev.PatrolAdvanced { entity = id, index = idx });
                    }
                    var goal = p.waypoints[idx];
                    var r = Pathfinding.FindPath(s, id, goal);
                    if (r == null || r.path.Count == 0) continue;
                    int after = (idx + 1) % p.waypoints.Count;
                    Stepper.ExecuteMove(sim, id, Stretch(sim, id, r.path));
                    var me = s.entities[id];
                    if (s.mode == "free_roam" && me.awareness == "UNAWARE" && me.pos == goal) sim.Emit(new Ev.PatrolAdvanced { entity = id, index = after });
                }
            }
        }

        /// <summary>One beat's worth of a route; if that would end on a friend's toes, walk on until there is room.</summary>
        private static List<Tile> Stretch(Sim sim, string id, List<Tile> path)
        {
            var from = sim.s.entities[id].pos;
            foreach (var d in new[] { Beat, Beat + 0.4, Beat + 0.8 })
            {
                var p = Pathfinding.TrimPath(sim.s, id, from, path, Quantize.Round2(d));
                if (p.Count > 0) return p;
            }
            return new List<Tile>();
        }

        /// <summary>The noise came from somewhere the guard can't stand: walk to the closest free tile.</summary>
        private static PathResult NearestApproach(Sim sim, string id, Tile goal)
        {
            var s = sim.s;
            PathResult best = null;
            goal = goal.Cell;
            for (int r = 1; r <= 2 && best == null; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        var p = Pathfinding.FindPath(s, id, new Tile(goal.x + dx, goal.y + dy));
                        if (p != null && (best == null || p.cost < best.cost)) best = p;
                    }
            return best;
        }
    }
}
