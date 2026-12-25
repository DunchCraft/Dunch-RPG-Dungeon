// Interactive props: flip tables for cover, pull levers to disarm traps, push crates (onto plates), break, burn and blow
// up barrels and kegs, shove creatures (with chasm tiers), and the throwable pouch.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Props
    {
        public static int Hp(Entity e) => e.hp ?? Entities.PropHp(e.asset);

        private static bool Spend(Sim sim, string id, string kind, string intent)
        {
            var s = sim.s;
            if (s.mode != "tactical") return true;
            if (s.turn.active != id) { sim.Reject(intent, "not your turn"); return false; }
            var r = s.turn.res.Get(id);
            if ((r == null ? 0 : kind == "action" ? r.action : r.freeInteract) < 1) { sim.Reject(intent, kind == "action" ? "no action left this turn" : "no free interaction left"); return false; }
            sim.Emit(new Ev.ResourceSpent { entity = id, kind = kind, amount = 1 });
            return true;
        }

        private static bool AdjacentTo(Entity a, Entity p) => Entities.Footprint(p).Exists(t => Grid.Span(a.pos, t) <= 1);

        private static bool BlockedAt(EngineState s, Tile t, string ignore)
        {
            if (!Grid.InBounds(s.grid, t.x, t.y) || Grid.CellAt(s.grid, t) == CellKind.Void) return true;
            foreach (var e in s.entities.Values)
                if (e.id != ignore && e.blocks && !e.dead && Entities.Footprint(e).Exists(f => f == t)) return true;
            return false;
        }

        public static void Interact(Sim sim, string actorId, string propId, string action = null)
        {
            var s = sim.s;
            Entity a = s.E(actorId), p = s.E(propId);
            void Reject(string r) => sim.Reject("INTERACT_PROP", r);
            if (a == null || p == null || p.kind != "prop") { Reject("nothing to interact with"); return; }
            if (Conditions.IsOut(a) || Conditions.Has(a, "stunned")) { Reject($"{a.name} can't do that now"); return; }
            if (!AdjacentTo(a, p)) { Reject("get next to it first"); return; }
            if (p.tags.Contains(Waygate.Tag)) { Waygate.Enter(sim, a, p); return; }
            if (p.tags.Contains(Exits.Tag)) { Exits.Take(sim, a, p); return; }
            if (p.tags.Contains(Services.Tag)) { Services.Use(sim, a, p); return; }
            var act = action ?? (p.tags.Contains("lever") ? "toggle_lever" : p.tags.Contains("flippable") ? "flip" : p.tags.Contains("movable") || p.tags.Contains("heavy") ? "push_prop" : null);
            if (act == null) { Reject($"{p.name} can't be used"); return; }
            if (p.state == "broken") { Reject($"{p.name} is broken"); return; }
            if (act == "flip")
            {
                if (!p.tags.Contains("flippable") || p.state == "flipped") { Reject("nothing to flip"); return; }
                if (!Spend(sim, actorId, "action", "INTERACT_PROP")) return;
                var near = Sorting.Stable(Entities.Footprint(p), (u, v) => Grid.Span(a.pos, u) - Grid.Span(a.pos, v))[0];
                int facing = Entities.FacingFromDelta(near.x - a.pos.x, near.y - a.pos.y);
                var tags = new List<string>(p.tags);
                if (!tags.Contains("cover_half")) tags.Add("cover_half");
                sim.Emit(new Ev.PropState { prop = propId, state = "flipped", tags = tags, facing = facing });
                Awareness.ProcessNoise(sim, p.pos, 4, "a table crashing over", true, a.faction);
                return;
            }
            if (act == "toggle_lever")
            {
                if (!p.tags.Contains("lever")) { Reject("not a lever"); return; }
                if (!Spend(sim, actorId, "freeInteract", "INTERACT_PROP")) return;
                bool pulled = p.state != "pulled";
                sim.Emit(new Ev.PropState { prop = propId, state = pulled ? "pulled" : "up" });
                if (pulled && p.links != null)
                    foreach (var link in p.links)
                        if (s.E(link)?.trap?.armed ?? false)
                        {
                            sim.Emit(new Ev.TrapDisarmed { trap = link, by = actorId });
                            Combat.PoolAdd(sim, actorId, "guile", 1);
                        }
                return;
            }
            // push
            if (!p.tags.Contains("movable") && !p.tags.Contains("heavy")) { Reject($"{p.name} won't budge"); return; }
            var to = Entities.NextCell(p.pos, Entities.StepDir(a.pos, p.pos));
            if (BlockedAt(s, to, propId) || !Grid.CanStep(s.grid, p.pos, to)) { Reject("something blocks the way"); return; }
            if (!Spend(sim, actorId, "action", "INTERACT_PROP")) return;
            bool heavy = p.tags.Contains("heavy");
            int dc = heavy ? 14 : 10;
            var adv = Conditions.SelfAdv(a, "skill");
            var mods = Stats.SkillMods(a, "athletics");
            mods.AddRange(adv.Lines());
            var c = Stats.D20Check(sim.rng, new CheckSpec { actor = actorId, kind = "skill", what = "Athletics", mods = mods, dc = dc, targetId = propId, adv = adv.Resolve(), ruleTag = $"Push {(heavy ? "a heavy" : "a movable")} object: Athletics DC {Str.Num(dc)}" });
            c = Conditions.OfferGuidance(sim, actorId, c);
            sim.Emit(new Ev.CheckRolled { check = c });
            if (!c.Passed) return;
            sim.Emit(new Ev.PropState { prop = propId, pos = to });
            Awareness.ProcessNoise(sim, to, 3, "scraping stone", true, a.faction);
            Entity plate = null;
            foreach (var e in s.entities.Values)
                if (e.trap != null && e.trap.armed && e.tags.Contains("pressure_plate") && Entities.Footprint(e).Exists(f => f == to)) { plate = e; break; }
            if (plate != null)
            {
                sim.Emit(new Ev.TrapTriggered { trap = plate.id, entity = propId });
                sim.Emit(new Ev.TrapDisarmed { trap = plate.id, by = propId }); // the crate pins the plate down
                var al = Awareness.ProcessNoise(sim, to, plate.trap.noise, $"{plate.trap.kind} trap", false, a.faction);
                if (al.Count > 0 && s.mode == "free_roam") Turns.StartCombat(sim, "trap noise");
            }
        }

        /// <summary>Damage to a prop: hit points, breaking, burning, the barrel spills and the powder keg.</summary>
        public static int Damage(Sim sim, string id, int amount, string type, string source)
        {
            var s = sim.s;
            var p = s.entities[id];
            if (p.state == "broken") return 0;
            int hp = Hp(p);
            if (type == "fire" && p.tags.Contains("powder_keg")) { Explode(sim, p); return amount; }
            if (type == "fire" && p.tags.Contains("flammable") && p.state != "burning")
            {
                sim.Emit(new Ev.PropState { prop = id, state = "burning" });
                Surfaces.ApplyElement(sim, Entities.Footprint(s.entities[id]), "fire", new ElementOpts { source = id, ignitePlain = true, turns = 3 });
            }
            if (amount <= 0) return 0;
            sim.Emit(new Ev.Damaged { entity = id, amount = Math.Min(amount, hp), temp = 0, source = source, damageType = type });
            p = s.entities[id];
            if (amount < hp)
            {
                if (p.hp == null) sim.Emit(new Ev.PropState { prop = id, state = p.state ?? "damaged" });
                return amount;
            }
            sim.Emit(new Ev.PropState { prop = id, state = "broken", blocks = false, tags = p.tags.FindAll(t => t != "cover_half" && t != "cover_full" && t != "blocks_los") });
            p = s.entities[id];
            var area = Combat.RadiusTiles(s, p.pos, 1);
            if (p.tags.Contains("barrel_oil")) Surfaces.ApplyElement(sim, area, "oil", new ElementOpts { source = id });
            if (p.tags.Contains("barrel_water")) Surfaces.ApplyElement(sim, area, "water", new ElementOpts { source = id });
            if (p.tags.Contains("powder_keg")) Explode(sim, p);
            Awareness.ProcessNoise(sim, p.pos, 5, $"{p.name} smashing", true);
            return amount;
        }

        private static void Explode(Sim sim, Entity p)
        {
            if (p.state == "exploded") return;
            var at = p.pos;
            var id = p.id;
            sim.Emit(new Ev.PropState { prop = id, state = "exploded", blocks = false, tags = new List<string>() });
            Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect
            {
                tiles = Combat.RadiusTiles(sim.s, at, 2), round = (at, 2), origin = at, saveStat = "DEX", dc = 13, damage = new Dice(2, 6), damageType = "fire",
                halfOnSave = true, element = "fire", ignite = true, sourceId = id, label = "Powder keg blast", noise = 10,
            });
        }

        // ---------- shove ----------

        /// <summary>mode: prone or push</summary>
        public static void Shove(Sim sim, string aId, string tId, string mode)
        {
            var s = sim.s;
            Entity a = s.E(aId), t = s.E(tId);
            if (a == null || t == null || !Entities.IsCreature(t) || !Combat.Alive(t) || Conditions.Has(t, "shade")) { sim.Reject("SHOVE", "no valid target"); return; }
            if (Conditions.IsOut(a) || Conditions.Has(a, "stunned")) { sim.Reject("SHOVE", $"{a.name} can't do that now"); return; }
            if (Combat.DistTo(a, t) > 1) { sim.Reject("SHOVE", "too far — get adjacent"); return; }
            if (!Combat.InReach(s, a, t)) { sim.Reject("SHOVE", "a wall is in the way"); return; }
            if (!Spend(sim, aId, "action", "SHOVE")) return;
            var ca = Stats.D20Check(sim.rng, new CheckSpec { actor = aId, kind = "skill", what = "Athletics (shove)", mods = Stats.SkillMods(a, "athletics"), adv = Conditions.SelfAdv(a, "skill").Resolve(), ruleTag = "Shove: your Athletics vs their Athletics or Acrobatics (defender wins ties)" });
            sim.Emit(new Ev.CheckRolled { check = ca });
            int ath = Stats.Sum(Stats.SkillMods(t, "athletics")), acr = Stats.Sum(Stats.SkillMods(t, "acrobatics"));
            var best = ath >= acr ? "athletics" : "acrobatics";
            var mods = Stats.SkillMods(t, best);
            if (TalentRules.Has(t, "ftr_am_1")) mods.Add(new Mod("Iron Marching", 2));
            var cd = Stats.D20Check(sim.rng, new CheckSpec { actor = tId, kind = "skill", what = best == "athletics" ? "Athletics (resist)" : "Acrobatics (resist)", mods = mods, dc = ca.total + 1, targetId = aId, ruleTag = "Resisting a shove: meet the shover's total to stay put" });
            cd.outcome = cd.total >= ca.total ? "success" : "failure";
            cd.dc = ca.total;
            sim.Emit(new Ev.CheckRolled { check = cd });
            if (Entities.Relation(a, t) == "enemy" && s.mode == "free_roam") Turns.StartCombat(sim, $"{a.name} shoves {t.name}", true);
            if (cd.total >= ca.total) return;
            if (mode == "prone") { Conditions.Add(sim, tId, "prone", null, aId); return; }
            a = s.entities[aId];
            t = s.entities[tId];
            var to = Entities.NextCell(t.pos, Entities.StepDir(a.pos, t.pos));
            var cell = Grid.InBounds(s.grid, to.x, to.y) ? Grid.CellAt(s.grid, to) : CellKind.Void;
            if (cell == CellKind.Chasm) { ChasmFallPush(sim, aId, tId, to); return; }
            if (cell != CellKind.Void && !BlockedAt(s, to, tId) && !CreatureAtCell(s, to, tId) && Grid.IsLedgeDrop(s.grid, t.pos, to, out int dropCm))
            {
                LedgeFallPush(sim, aId, tId, to, dropCm);
                return;
            }
            if (cell == CellKind.Void || BlockedAt(s, to, tId) || !Grid.CanStep(s.grid, t.pos, to)) return; // slams into the wall: stays put
            sim.Emit(new Ev.Shoved { entity = aId, target = tId, to = to });
            Surfaces.EnterTile(sim, tId, to);
        }

        internal static bool CreatureAtCell(EngineState s, Tile cell, string ignore)
        {
            var c = cell.Cell;
            foreach (var e in s.entities.Values)
                if (e.id != ignore && Entities.IsCreature(e) && !e.dead && !Conditions.Has(e, "shade") && e.pos.Cell == c) return true;
            return false;
        }

        /// <summary>Shoving someone off a sheer outdoor cliff/ledge: drops them to the cell below with fall damage and prone.</summary>
        public static void LedgeFallPush(Sim sim, string aId, string tId, Tile to, int dropCm)
        {
            var s = sim.s;
            var t = s.entities[tId];
            if (t.tags.Contains("anchored") || t.rank == "boss") return;
            sim.Emit(new Ev.Shoved { entity = aId, target = tId, to = to });
            if (!t.flying)
            {
                Combat.DealDamage(sim, tId, 0, "bludgeoning", aId, new DamageOpts { dice = new Dice(dropCm >= 250 ? 2 : 1, 6), note = "pushed off a ledge" });
                var cur = s.entities[tId];
                if (!cur.dead && !Conditions.IsOut(cur)) Conditions.Add(sim, tId, "prone", null, aId);
            }
            if (!s.entities[tId].dead) Surfaces.EnterTile(sim, tId, to);
            Combat.CheckCombatOver(sim);
        }

        /// <summary>Chasm tiers: a minion falls to its death; an elite saves to catch the ledge; a boss is anchored; a hero survives, downed.</summary>
        public static void ChasmFallPush(Sim sim, string aId, string tId, Tile edge)
        {
            var s = sim.s;
            var t = s.entities[tId];
            var rank = t.faction == "party" ? "pc" : t.tags.Contains("anchored") || t.rank == "boss" ? "boss" : t.rank ?? "minion";
            if (rank == "boss") { sim.Reject("SHOVE", $"{t.name} is anchored and won't go over the edge"); return; }
            if (t.flying) { sim.Reject("SHOVE", $"{t.name} floats over the edge"); return; }
            if (rank == "minion")
            {
                sim.Emit(new Ev.Shoved { entity = aId, target = tId, to = edge });
                sim.Emit(new Ev.Died { entity = tId, cause = "fell into the chasm" });
                if (s.entities[tId].faction == "hostile") Combat.RewardKill(sim, aId);
                Combat.CheckCombatOver(sim);
                return;
            }
            if (rank == "elite")
            {
                var c = Stats.D20Check(sim.rng, new CheckSpec { actor = tId, kind = "save", what = "DEX save", mods = Stats.SaveMods(t, "DEX", s, true), dc = 13, ruleTag = "Chasm edge (elite): DEX save DC 13 to catch the ledge" });
                sim.Emit(new Ev.CheckRolled { check = c });
                if (c.Passed) return;
                Combat.DealDamage(sim, tId, Stats.RollDice(sim.rng, new Dice(3, 6)), "bludgeoning", aId, new DamageOpts { note = "fell into the chasm" });
                if (!s.entities[tId].dead) Conditions.Add(sim, tId, "stunned", 2, "fall");
                return;
            }
            // a hero: falls, climbs out on the nearest safe ledge, downed
            var safe = NearestSafe(s, t.pos, tId);
            if (safe != null) sim.Emit(new Ev.Shoved { entity = aId, target = tId, to = safe.Value });
            Combat.DealDamage(sim, tId, Stats.RollDice(sim.rng, new Dice(2, 6)), "bludgeoning", "fall", new DamageOpts { note = "fell into the chasm" });
            var me = s.entities[tId];
            if (!Conditions.Has(me, "downed") && (me.hp ?? 0) > 0) Combat.DealDamage(sim, tId, me.hp.Value, "force", "fall", new DamageOpts { note = "climbs out on the ledge, spent" });
        }

        private static Tile? NearestSafe(EngineState s, Tile origin, string id)
        {
            var from = origin.Cell;
            for (int r = 0; r <= 4; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        var t = new Tile(from.x + dx, from.y + dy);
                        if (!Grid.InBounds(s.grid, t.x, t.y) || Grid.CellAt(s.grid, t) != CellKind.Floor || BlockedAt(s, t, id)) continue;
                        return t;
                    }
            return null;
        }

        // ---------- the throwable pouch ----------

        private const int ThrowBase = 5;
        public static int ThrowRange(Entity e = null) => ThrowBase + (TalentRules.Has(e, "rog_am_1") ? 2 : 0);

        public static string ItemLabel(string item)
        {
            switch (item)
            {
                case "oil_flask": return "Oil Flask";
                case "alchemist_fire": return "Alchemist's Fire";
                case "bottled_lightning": return "Bottled Lightning";
                case "frost_vial": return "Frost Vial";
                case "smoke_bomb": return "Smoke Bomb";
                default: return item;
            }
        }

        public static SMap<int> StartingPouch() => new SMap<int> { { "oil_flask", 3 }, { "alchemist_fire", 3 }, { "bottled_lightning", 2 }, { "frost_vial", 2 }, { "smoke_bomb", 2 } };

        public static void Throw(Sim sim, string aId, string item, Tile at)
        {
            var s = sim.s;
            var a = s.E(aId);
            void Reject(string r) => sim.Reject("THROW_ITEM", r);
            if (a == null) { Reject("no such creature"); return; }
            if (Conditions.IsOut(a) || Conditions.Has(a, "stunned")) { Reject($"{a.name} can't throw now"); return; }
            if (s.inventory.Get(item) < 1) { Reject($"no {ItemLabel(item)} left"); return; }
            if (!Grid.InBounds(s.grid, at.x, at.y) || Grid.CellAt(s.grid, at) == CellKind.Void) { Reject("nowhere to land"); return; }
            int range = ThrowRange(a);
            int extra = TalentRules.Has(a, "rog_am_2") ? 1 : 0;
            if (Grid.Span(a.pos, at) > range) { Reject($"out of range ({Str.Num(range)} tiles)"); return; }
            if (!Los.HasLineOfSight(s, a.pos, at)) { Reject("no line of sight"); return; }
            if (!Spend(sim, aId, "action", "THROW_ITEM")) return;
            sim.Emit(new Ev.ItemUsed { entity = aId, item = item, at = at });
            if (s.entities[aId].hidden && item != "smoke_bomb") sim.Emit(new Ev.HiddenChanged { entity = aId, hidden = false });
            var r1 = Combat.RadiusTiles(s, at, 1).FindAll(t => Los.CanReach(s, at, t));
            var plus = r1.FindAll(t => t.x == at.x || t.y == at.y);
            var origin = s.entities[aId].pos;
            switch (item)
            {
                case "oil_flask": Surfaces.ApplyElement(sim, plus, "oil", new ElementOpts { source = aId }); break;
                case "smoke_bomb": Surfaces.ApplyElement(sim, r1, "smoke", new ElementOpts { source = aId, turns = 3 }); break;
                case "alchemist_fire":
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect { tiles = new List<Tile> { at }, origin = origin, saveStat = "DEX", dc = 12, damage = new Dice(1 + extra, 4), damageType = "fire", halfOnSave = false, onFailCondition = "burning", onFailTurns = 2, element = "fire", ignite = true, sourceId = aId, label = "Alchemist's Fire", noise = 4 });
                    break;
                case "bottled_lightning":
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect { tiles = r1, origin = at, saveStat = "DEX", dc = 12, damage = new Dice(2 + extra, 4), damageType = "lightning", halfOnSave = true, element = "lightning", sourceId = aId, label = "Bottled Lightning", noise = 6 });
                    break;
                case "frost_vial":
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect { tiles = r1, origin = at, saveStat = "CON", dc = 12, damage = new Dice(2 + extra, 4), damageType = "cold", halfOnSave = true, element = "cold", sourceId = aId, label = "Frost Vial", noise = 3 });
                    break;
            }
            if (s.mode != "free_roam") return;
            foreach (var e in s.entities.Values)
                if (e.faction == "hostile" && e.awareness == "ALERT" && !e.dead)
                {
                    Turns.StartCombat(sim, $"{s.entities[aId].name}'s {ItemLabel(item)}", true);
                    break;
                }
        }
    }
}
