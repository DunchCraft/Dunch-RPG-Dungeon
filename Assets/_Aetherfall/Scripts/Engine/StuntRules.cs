// Stunts: dropping and toppling props, vaults and tosses, contests of wits, and the one search per chamber.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class StuntRules
    {
        /// <summary>How far the crash of each stunt prop carries (same scale as noise levels).</summary>
        public static int Noise(string kind)
        {
            switch (kind)
            {
                case "chandelier": case "powder_keg": return 10;
                case "shelf": case "brazier": case "barrel_oil": case "barrel_water": return 6;
                case "flip_table": return 4;
                case "rug": return 3;
                default: return 6;
            }
        }

        private static readonly string[] Spent = { "broken", "pulled", "exploded", "extinguished", "flipped" };

        /// <summary>What kind of stunt fixture this prop is, or null.</summary>
        public static string PropKind(Entity p)
        {
            if (p.kind != "prop" || p.dead || Array.IndexOf(Spent, p.state ?? "") >= 0) return null;
            var tags = new HashSet<string>(p.tags, StringComparer.Ordinal) { p.asset ?? "" };
            if (tags.Contains("lever")) return null;
            foreach (var k in new[] { "powder_keg", "barrel_oil", "barrel_water" })
                if (tags.Contains(k)) return k;
            if (tags.Contains("chandelier") || tags.Contains("hanging") || tags.Contains("droppable")) return "chandelier";
            if (tags.Contains("rug_dng") || tags.Contains("rug") || tags.Contains("pullable")) return "rug";
            if (tags.Contains("bookshelf_dng") || tags.Contains("tippable")) return "shelf";
            if (tags.Contains("brazier") || tags.Contains("fire_source")) return "brazier";
            return null;
        }

        /// <summary>A free floor tile within 3 that `e` could be thrown or vault to.</summary>
        public static bool Landing(EngineState s, Entity e, Tile t) =>
            t.x == Math.Floor(t.x) && t.y == Math.Floor(t.y) && Grid.Span(e.pos, t) > 0 && Grid.Span(e.pos, t) <= 3 &&
            Grid.Standable(Grid.CellAt(s.grid, t)) && !Entities.Occupancy(s, e.id).ContainsKey(Str.Key(t)) && Los.HasLineOfSight(s, e.pos, t);

        private static readonly string[] Unfit = { "cover_full", "cover_half", "blocks_los", "fire_source", "light" };

        public static void Resolve(Sim sim, In.ResolveStunt q)
        {
            var s = sim.s;
            var a = s.E(q.actor);
            var k = q.stuntKey;
            void Reject(string r) => sim.Reject("RESOLVE_STUNT", r);
            if (!string.IsNullOrEmpty(q.refuse)) { Reject(q.refuse.Length > 90 ? q.refuse.Substring(0, 90) : q.refuse); return; }
            if (a == null || a.kind != "pc" || a.faction != "party" || !Conditions.CanAct(a) || Array.IndexOf(Stunts.Keys, k) < 0) { Reject("Invalid stunt or hero"); return; }
            bool prop = k == "drop_prop" || k == "trip_rug", toss = k == "ally_toss", leap = k == "vault_leap";
            bool contest = k == "social" || k == "distract";
            // One search per chamber, and one look per object: the roll has to count.
            bool search = k == "sensory_check";
            var room = search ? Grid.RoomKeyAt(s.grid, a.pos) : "";
            var searchKey = search ? (q.focus != null ? room + ":" + (q.target ?? q.focus) : room) : null;
            if (!string.IsNullOrEmpty(searchKey) && (s.searchedRooms?.Get(searchKey) ?? false)) { Reject(q.focus != null ? "The " + q.focus + " has already been checked." : "This chamber has already been searched."); return; }
            bool major = toss || leap || k == "strike";
            var cost = k == "flavor" ? "free" : k == "blind_trick" || k == "distract" ? "bonus" : "action";
            if (s.mode == "tactical")
            {
                if (s.turn.active != a.id) { Reject("Not your turn"); return; }
                var r = s.turn.res.Get(a.id);
                if (cost != "free" && (r == null || (cost == "bonus" ? r.bonus : r.action) == 0)) { Reject("No " + cost + " left"); return; }
            }
            var p = s.E(q.consumesPropId);
            var kind = p != null ? PropKind(p) : null;
            var t = s.E(toss ? q.allyId : q.target);
            var dest = q.destTile;
            if (k == "flip_table" && (p == null || p.kind != "prop" || !p.tags.Contains("flippable") || p.state == "flipped" || p.state == "broken" || Combat.DistTo(a, p) > 1 || !Los.HasLineOfSight(s, a.pos, p.pos))) { Reject("Move next to an upright table first"); return; }
            if (prop && (p == null || kind == null || (kind == "rug") != (k == "trip_rug") || !Los.HasLineOfSight(s, a.pos, p.pos) || Combat.DistTo(a, p) > (kind == "shelf" || kind == "rug" ? 1 : 12))) { Reject("No usable prop in reach"); return; }
            if (toss && (t == null || t.id == a.id || t.kind != "pc" || t.faction != "party" || Conditions.IsOut(t) || Combat.DistTo(a, t) > 1 || !Los.HasLineOfSight(s, a.pos, t.pos))) { Reject("Need an adjacent ally"); return; }
            if ((toss || leap) && (dest == null || !Landing(s, toss ? t : a, dest.Value))) { Reject("No safe landing"); return; }
            if ((contest || k == "blind_trick" || k == "strike") && (t == null || t.faction != "hostile" || t.kind == "prop" || Conditions.IsOut(t) || Combat.DistTo(a, t) > (contest ? 6 : 1) || !Los.HasLineOfSight(s, a.pos, t.pos))) { Reject("No enemy in reach"); return; }
            if (s.mode == "tactical" && cost != "free" && k != "flip_table") sim.Emit(new Ev.ResourceSpent { entity = a.id, kind = cost, amount = 1 });
            int penalty = 2 * (s.stuntUses?.Get(k) ?? 0);

            // Exploration: an aggressive stunt springs an ambush (UNAWARE watchers are surprised), and a loud one that
            // alerts a watcher starts the fight without surprise. Called before damage, because taking damage sets ALERT.
            void Ambush() { if (s.mode == "free_roam") Turns.StartCombat(sim, "ambush stunt", true); }
            void Rouse()
            {
                if (s.mode != "free_roam") return;
                foreach (var e in s.entities.Values)
                    if (e.faction == "hostile" && !e.dead && Awareness.IsWatcher(e) && e.awareness == "ALERT") { Turns.StartCombat(sim, "ambush stunt", false); return; }
            }
            void Loud(Tile at, int level, string label) { Awareness.ProcessNoise(sim, at, level, label, false, a.faction); Rouse(); }
            void Finish(bool success, string reason = null)
            {
                var words = q.prompt ?? "";
                sim.Emit(new Ev.StuntResolved
                {
                    actor = q.actor, stuntKey = k, prompt = words.Length > 160 ? words.Substring(0, 160) : words, target = q.target, focus = q.focus, searched = searchKey,
                    allyId = q.allyId, destTile = dest, consumesPropId = q.consumesPropId,
                    tier = prop ? "prop_stunt" : major ? "major_stunt" : k == "flavor" ? "trivial" : "minor_stunt", cost = cost, success = success, reason = reason,
                    resolution = prop ? "area_save" : contest ? "contested_check" : k == "flavor" ? "narrative_only" : "skill_check",
                });
            }
            CheckResult Check(string who, string skill, int? dc = null)
            {
                var e = s.entities[who];
                bool social = k == "social" && who == q.actor;
                var c = Stats.D20Check(sim.rng, new CheckSpec
                {
                    actor = who, kind = "skill", what = social ? "persuasion" : skill,
                    mods = social ? new List<Mod> { new Mod("CHA", Stats.Mod(e, "CHA")) } : Stats.SkillMods(e, skill), dc = dc,
                    ruleTag = k + " • repeat resistance +" + Str.Num(penalty),
                });
                if (who == q.actor) c = Conditions.OfferGuidance(sim, who, c);
                sim.Emit(new Ev.CheckRolled { check = c });
                return c;
            }

            var actor = a.id;
            if (k == "flip_table" && p != null)
            {
                bool flipped = Check(actor, "athletics", 10 + penalty).Passed;
                if (flipped) { Props.Interact(sim, actor, p.id, "flip"); Rouse(); } // Interact already makes the level-4 crash
                else if (s.mode == "tactical") sim.Emit(new Ev.ResourceSpent { entity = actor, kind = "action", amount = 1 });
                Finish(flipped);
                return;
            }
            if (k == "flavor") { Finish(true); return; }
            if (search)
            {
                // One roll, compared with everything still hidden in reach. The DCs stay off the ledger so a miss gives nothing away.
                var skill = q.focus != null && Stats.SkillBonus(a, "investigation") > Stats.SkillBonus(a, "perception") ? "investigation" : "perception";
                int total = Check(actor, skill).total;
                var focus = q.target != null ? s.E(q.target) : null;
                var me = s.entities[actor].pos;
                bool Near(Tile at) => Grid.Span(me, at) <= 6 && Grid.RoomKeyAt(s.grid, at) == room && Los.HasLineOfSight(s, me, at) && (q.focus == null || (focus != null && Grid.Span(focus.pos, at) <= 1));
                int found = 0;
                bool mimic = false;
                foreach (var id in s.entities.KeyList())
                {
                    var e = s.entities[id];
                    if (e.trap != null && e.trap.armed && !e.trap.revealed && total >= e.trap.detectDC && (Near(e.pos) || (focus?.links?.Contains(id) ?? false))) { sim.Emit(new Ev.TrapRevealed { trap = id, by = actor }); found++; }
                    if (e.disguised && !e.dead && total >= 14 && (q.focus != null ? q.target == id : Near(e.pos))) { Combat.RevealDisguised(sim, id, actor); found++; mimic = true; }
                }
                foreach (var key in s.grid.edges.KeyList())
                {
                    var e = s.grid.edges[key];
                    if (e.secret == null || e.secret.found || total < e.secret.dc) continue;
                    var parts = key.Split(',');
                    var dir = parts[2];
                    int x = int.Parse(parts[0]), y = int.Parse(parts[1]);
                    var t0 = new Tile(x, y);
                    var t1 = new Tile(x + (dir == "E" ? 1 : 0), y + (dir == "S" ? 1 : 0));
                    if (Near(t0) || Near(t1)) { sim.Emit(new Ev.EdgeRevealed { x = x, y = y, dir = dir }); found++; }
                }
                Finish(found > 0);
                if (mimic && s.mode == "free_roam") Turns.StartCombat(sim, "a mimic is exposed", false);
                return;
            }
            if (contest && (t?.mindless ?? false)) { Finish(false, "Mindless creatures cannot be persuaded or distracted"); return; }
            if (prop && p != null && kind != null)
            {
                // When nobody can save, the hero still has to hit the fixture.
                var area = Combat.RadiusTiles(s, p.pos, 1);
                bool threatened = false;
                foreach (var e in s.entities.Values)
                    if (e.faction == "hostile" && !Conditions.IsOut(e) && e.kind != "prop" && Entities.Footprint(e).Exists(f => area.Exists(x => x == f))) { threatened = true; break; }
                if (!threatened && !Check(actor, kind == "rug" || kind == "shelf" ? "athletics" : "sleight_of_hand", 10 + penalty).Passed) { Finish(false, "The prop remains in place"); return; }
                bool heavy = kind == "powder_keg" || kind == "chandelier", fire = kind == "powder_keg" || kind == "brazier";
                var element = fire ? "fire" : kind == "barrel_oil" ? "oil" : kind == "barrel_water" ? "water" : null;
                if (threatened) Ambush();
                var propId = p.id;
                p = s.entities[propId];
                sim.Emit(new Ev.PropState { prop = propId, state = kind == "rug" ? "pulled" : "broken", blocks = false, tags = p.tags.FindAll(tag => Array.IndexOf(Unfit, tag) < 0) });
                p = s.entities[propId];
                if (p.light != null && !p.lightOff) sim.Emit(new Ev.LightToggled { entity = propId, on = false });
                p = s.entities[propId];
                var at = p.pos;
                var name = p.name;
                Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect
                {
                    tiles = area, origin = at, sourceId = actor, label = name, onlyEnemies = true,
                    saveStat = kind == "brazier" ? "CON" : "DEX", dc = (heavy ? 15 : kind == "rug" ? 10 : 13) + penalty,
                    damage = kind == "rug" || element == "oil" || element == "water" ? null : heavy ? new Dice(3, 6) : new Dice(2, 8),
                    damageType = fire ? "fire" : "bludgeoning", halfOnSave = heavy, element = element, ignite = fire,
                    onFailCondition = fire ? null : "prone", onFailTurns = fire ? (int?)null : 1,
                });
                Loud(at, Noise(kind), kind == "rug" ? "a rug whipping out" : name + " crashing down");
                Finish(true);
                return;
            }
            var victim = t?.id;
            int goal = contest ? Check(victim, k == "social" ? "insight" : "perception").total + 1 : toss ? 12 : k == "strike" ? (t?.rank == "boss" ? 19 : 16) : 13;
            bool ok = Check(actor, toss || k == "strike" ? "athletics" : leap ? "acrobatics" : "sleight_of_hand", goal + penalty).Passed;
            if (victim != null && (k == "strike" || k == "blind_trick" || k == "distract")) Ambush();
            if ((toss || leap) && dest != null)
            {
                var moverId = toss ? victim : actor;
                var mover = s.entities[moverId];
                var to = ok ? dest.Value : Entities.NextCell(dest.Value, Entities.StepDir(dest.Value, mover.pos));
                if ((ok || toss) && Landing(s, mover, to))
                {
                    sim.Emit(new Ev.Moved { entity = moverId, path = new List<Tile> { to }, cost = 0 });
                    Surfaces.EnterTile(sim, moverId, to);
                }
                if (!ok) Conditions.Add(sim, moverId, "prone", 1, actor);
            }
            else if (ok && victim != null)
            {
                if (k == "strike") Combat.DealDamage(sim, victim, 0, "bludgeoning", actor, new DamageOpts { dice = (s.entities[actor].classKit?.level ?? 1) >= 5 ? new Dice(2, 6) : new Dice(1, 8) });
                if (!s.entities[victim].dead) Conditions.Add(sim, victim, k == "strike" ? "prone" : "guiding_light", 1, actor);
            }
            Finish(ok);
        }
    }
}
