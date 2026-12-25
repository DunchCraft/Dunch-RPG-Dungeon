// Using an ability, arming a reaction and taking a short rest. Costs, range and targeting come from AbilityDefs; each
// ability's effect is a case below. Everything resolves synchronously inside Decide.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Abils
    {
        /// <summary>Fireball dice (tuned from 8d6: the level 5 Wizard dealt over half the party's damage)</summary>
        public const int FireballDice = 5;

        /// <summary>weapon abilities that an Extra Attack strike can pay for</summary>
        private static readonly string[] WeaponAbilities = { "maneuver_trip", "maneuver_push", "ruthless_gouge", "feinting_strike" };

        /// <summary>spellcasting: Cleric WIS, Wizard INT, monsters their best mental score</summary>
        public static int CastMod(Entity e)
        {
            var st = Stats.Of(e);
            var c = e.classKit?.classId;
            return Stats.AbilityMod(c == "cleric" ? st.WIS : c == "wizard" ? st.INT : Math.Max(st.INT, Math.Max(st.WIS, st.CHA)));
        }
        public static int SpellAttackBonus(Entity e) => Stats.Prof(e) + CastMod(e) + Stats.Focus(e) + Equipment.Bonus(e, i => i.spellBonus);
        public static int SpellDC(Entity e) => 8 + Stats.Prof(e) + CastMod(e) + Stats.Focus(e) + Equipment.Bonus(e, i => i.spellDcBonus);
        /// <summary>cantrips double their dice at character level 5</summary>
        public static int Cantrip(Entity e) => (e.classKit?.level ?? 1) >= 5 ? 2 : 1;

        public static int Range(Entity e, string id)
        {
            if (id == "feinting_strike" && e != null)
            {
                var w = Combat.WeaponOf(e);
                return Combat.IsRanged(w) ? (int)Math.Floor(w.range.Value) : (int)Math.Ceiling(w.reach ?? 1);
            }
            bool extended = (TalentRules.Has(e, "rog_am_1") && (id == "caltrops" || id == "smoke_bomb_rogue")) || (TalentRules.Has(e, "wiz_am_3") && id == "misty_step");
            return AbilityDefs.Get(id).range + (extended ? 2 : 0);
        }

        public static List<AbilityDef> Of(Entity e)
        {
            var list = new List<AbilityDef>();
            if (e.classKit == null) return list;
            foreach (var id in e.classKit.abilities)
            {
                var d = AbilityDefs.Get(id);
                if (d != null) list.Add(d);
            }
            return list;
        }

        private static bool FreeFloor(EngineState s, Tile t, string self)
        {
            if (!Grid.InBounds(s.grid, t.x, t.y)) return false;
            var k = Grid.CellAt(s.grid, t);
            if (k != CellKind.Floor && k != CellKind.Difficult) return false;
            foreach (var o in s.entities.Values)
                if (o.id != self && (o.blocks || Entities.IsCreature(o)) && !o.dead && Entities.Footprint(o).Exists(f => f == t)) return false;
            return true;
        }

        /// <summary>Why `id` can't use this ability right now (costs, turn, pools), or null. Targets are checked in Use.</summary>
        public static string Blocked(EngineState s, string id, AbilityDef def)
        {
            var e = s.E(id);
            if (e == null) return "no such creature";
            if (e.classKit == null || !e.classKit.abilities.Contains(def.id)) return $"{e.name} doesn't know {def.name}";
            if (def.target == "passive" || def.target == "reaction") return $"{def.name} is {(def.target == "passive" ? "always on" : "an armed reaction")}";
            if (e.dead || Conditions.IsOut(e) || Conditions.Has(e, "stunned")) return $"{e.name} can't act";
            if (s.mode == "tactical")
            {
                if (s.turn.active != id) return "not your turn";
                var r = s.turn.res.Get(id);
                if (def.action && (r?.action ?? 0) < 1 && !(Array.IndexOf(WeaponAbilities, def.id) >= 0 && (r?.extraStrikes ?? 0) > 0)) return "no action left";
                if (def.bonus && (r?.bonus ?? 0) < 1) return "no bonus action left";
            }
            if (def.id == "action_surge" && s.mode != "tactical") return "only during your combat turn";
            if ((def.id == "maneuver_trip" || def.id == "maneuver_push" || def.id == "ruthless_gouge") && Combat.IsRanged(Combat.WeaponOf(e)))
                return "requires a melee weapon";
            if (def.pools != null)
                foreach (var kv in def.pools)
                    if ((e.classKit.pools.Get(kv.Key)?.cur ?? 0) < kv.Value) return $"not enough {kv.Key.Replace("_", " ")}";
            if (s.mode == "tactical" && CooldownLeft(e, def.id) > 0) return $"{def.name} is cooling down ({Str.Num(CooldownLeft(e, def.id))}T)";
            if (def.id == "arcane_recovery" && (e.classKit.cooldowns?.Count ?? 0) == 0) return "nothing is cooling down";
            return null;
        }

        /// <summary>How long this creature waits after using an ability, its talents counted.</summary>
        public static int CooldownFor(Entity e, string id)
        {
            int turns = AbilityDefs.Get(id)?.cooldown ?? 0;
            if (turns > 0 && TalentRules.Has(e, "ftr_ay_3") && (id == "maneuver_trip" || id == "maneuver_push" || id == "riposte" || id == "intercept")) turns--;
            if (turns > 0 && TalentRules.Has(e, "clr_ay_3") && (id == "cd_radiance" || id == "cd_rebuke")) turns--;
            return turns;
        }

        public static int CooldownLeft(Entity e, string id) => e?.classKit?.cooldowns?.Get(id) ?? 0;

        /// <summary>Only a fight counts turns, so call this after the effect: what starts a fight cools, what was cast while exploring does not.</summary>
        public static void StartCooldown(Sim sim, string id, string ability)
        {
            if (sim.s.mode != "tactical") return;
            int turns = CooldownFor(sim.s.E(id), ability);
            if (turns > 0) sim.Emit(new Ev.CooldownSet { entity = id, ability = ability, turns = turns });
        }

        private static void Pay(Sim sim, string id, AbilityDef def)
        {
            if (sim.s.mode == "tactical")
            {
                if (def.action) sim.Emit(new Ev.ResourceSpent { entity = id, kind = "action", amount = 1 });
                if (def.bonus) sim.Emit(new Ev.ResourceSpent { entity = id, kind = "bonus", amount = 1 });
            }
            PayPools(sim, id, def);
            if (def.leveled && sim.s.mode == "tactical") Combat.WardRecharge(sim, id);
        }

        private static void PayPools(Sim sim, string id, AbilityDef def)
        {
            if (def.pools == null) return;
            foreach (var kv in def.pools) Combat.PoolAdd(sim, id, kv.Key, -kv.Value);
        }

        private static readonly string[] Aimed = { "enemy", "multi_enemy", "enemy_or_tile", "tile" };

        public static void Use(Sim sim, string id, string abilityId, string target = null, Tile? tile = null, List<string> targets = null)
        {
            var s = sim.s;
            var table = AbilityDefs.Get(abilityId);
            var e = s.E(id);
            void Reject(string r) => sim.Reject("USE_ABILITY", r);
            if (table == null || e == null) { Reject("unknown ability"); return; }
            var def = table.WithRange(Range(e, abilityId));
            void Temp(string entity, int amount) => sim.Emit(new Ev.TempHp { entity = entity, amount = amount, source = abilityId });
            int grace = TalentRules.Has(e, "clr_em_1") ? 2 : 0;
            var why = Blocked(s, id, def);
            if (why != null) { Reject(why); return; }
            int k = Cantrip(e);
            Weapon SpellWeapon(string label, int sides, int count, string type, int range)
            {
                var caster = s.entities[id];
                bool boosted = (abilityId == "guiding_bolt" && TalentRules.Has(caster, "clr_am_1"))
                               || ((abilityId == "fire_bolt" || abilityId == "ray_of_frost" || abilityId == "shocking_grasp") && TalentRules.Has(caster, "wiz_em_1"));
                var w = new Weapon { label = label, bonus = SpellAttackBonus(caster), damage = new Dice(count, sides, boosted ? 2 : 0), type = type };
                if (range > 1) { w.range = range; w.longRange = range; }
                else w.reach = 1;
                return w;
            }
            var t = target != null ? s.E(target) : null;
            List<string> multiPicks = null;
            // ---- targeting ----
            if (def.target == "multi_enemy")
            {
                multiPicks = targets != null && targets.Count > 0 ? new List<string>(targets) : target != null ? new List<string> { target } : new List<string>();
                if (multiPicks.Count == 0) { Reject("pick a target"); return; }
                foreach (var tid in multiPicks)
                {
                    var mt = tid != null ? s.E(tid) : null;
                    if (mt == null || mt.dead || Conditions.Has(mt, "shade")) { Reject("pick a target"); return; }
                    if (!Combat.IsProp(mt) && mt.faction == e.faction) { Reject("that is an ally"); return; }
                    if (Combat.IsProp(mt) && mt.hp == null && !mt.tags.Contains("breakable") && !mt.tags.Contains("flammable")) { Reject($"{mt.name} can't be damaged"); return; }
                    int md = Combat.DistTo(e, mt);
                    if (md > def.range) { Reject($"out of range ({Str.Num(md)} > {Str.Num(def.range)} tiles)"); return; }
                    if (def.range > 1 && !Entities.Footprint(mt).Exists(p => Los.HasLineOfSight(s, e.pos, p))) { Reject("no line of sight"); return; }
                }
                t = s.E(multiPicks[0]);
            }
            else if (def.target == "enemy" || (def.target == "enemy_or_tile" && target != null))
            {
                if (t == null || t.dead || Conditions.Has(t, "shade")) { Reject("pick a target"); return; }
                if (!Combat.IsProp(t) && t.faction == e.faction) { Reject("that is an ally"); return; }
                int d = Combat.DistTo(e, t);
                if (d > def.range) { Reject($"out of range ({Str.Num(d)} > {Str.Num(def.range)} tiles)"); return; }
                if (def.range > 1 && !Entities.Footprint(t).Exists(p => Los.HasLineOfSight(s, e.pos, p))) { Reject("no line of sight"); return; }
                if (def.range <= 1 && !Combat.InReach(s, e, t)) { Reject("a wall is in the way"); return; } // checked before anything is paid
                if (abilityId == "maneuver_trip" || abilityId == "maneuver_push" || abilityId == "ruthless_gouge" || abilityId == "feinting_strike" || abilityId == "pinning_arrow" || abilityId == "sweeping_club")
                {
                    var pa = Combat.PreviewAttack(s, id, target);
                    if (!pa.ok) { Reject(pa.reason); return; }
                }
                else if (abilityId == "guiding_bolt" || abilityId == "fire_bolt" || abilityId == "ray_of_frost" || abilityId == "shocking_grasp" || abilityId == "cinder_bolt")
                {
                    var sw = abilityId == "guiding_bolt" ? SpellWeapon("Guiding Bolt", 6, 4, "radiant", 10)
                        : abilityId == "shocking_grasp" ? SpellWeapon("Shocking Grasp", 8, k, "lightning", 1)
                        : abilityId == "cinder_bolt" ? SpellWeapon("Cinder Bolt", 6, 2, "fire", def.range)
                        : SpellWeapon(abilityId == "ray_of_frost" ? "Ray of Frost" : "Fire Bolt", abilityId == "ray_of_frost" ? 8 : 10, k, abilityId == "ray_of_frost" ? "cold" : "fire", def.range);
                    var pa = Combat.PreviewAttack(s, id, target, sw);
                    if (!pa.ok) { Reject(pa.reason); return; }
                }
                else if (Combat.IsProp(t)) { Reject("pick a creature"); return; }
            }
            if (def.target == "ally")
            {
                if (t == null || t.faction != e.faction || t.dead || Conditions.Has(t, "shade")) { Reject("pick an ally"); return; }
                if (Grid.Span(e.pos, t.pos) > def.range) { Reject($"out of range ({Str.Num(def.range)} tiles)"); return; }
                if (t.id != id && !Los.HasLineOfSight(s, e.pos, t.pos)) { Reject("no line of sight"); return; }
            }
            Tile? spot = tile ?? (t != null ? t.pos : (Tile?)null);
            // a round blast goes off exactly where it is aimed; everything else lands on a cell
            Tile? aim = spot == null ? (Tile?)null : def.shape == "radius" ? new Tile(Quantize.Round2(spot.Value.x), Quantize.Round2(spot.Value.y)) : spot.Value.Cell;
            if (def.target == "tile" || (def.target == "enemy_or_tile" && target == null))
            {
                if (aim == null || !Grid.InBounds(s.grid, aim.Value.x, aim.Value.y) || Grid.CellAt(s.grid, aim.Value) == CellKind.Void) { Reject("pick a floor tile"); return; }
                if (Grid.Span(e.pos, aim.Value) > def.range) { Reject($"out of range ({Str.Num(def.range)} tiles)"); return; }
                if (!Los.HasLineOfSight(s, e.pos, aim.Value)) { Reject("no line of sight"); return; }
            }
            var at = aim ?? e.pos;
            if (abilityId == "shadowstep" || abilityId == "misty_step" || abilityId == "spiritual_weapon")
            {
                if (!FreeFloor(s, at, id)) { Reject("that tile is not empty floor"); return; }
                if (abilityId == "shadowstep")
                {
                    var lvl = Lighting.Map(s).At(at.CellX, at.CellY);
                    bool smoky = s.clouds.Get(Str.Key(at)) != 0;
                    bool thicket = Awareness.Context(s).Foliage(at);
                    if (lvl == "bright" && !smoky && !thicket) { Reject("Shadowstep needs dim light, darkness, smoke or thicket cover at the destination"); return; }
                }
            }
            // ---- pay, announce, resolve ----
            if (abilityId.StartsWith("cunning_", StringComparison.Ordinal) || abilityId == "nimble_escape") sim.Emit(new Ev.AbilityUsed { entity = id, ability = abilityId }); // BasicAction pays the bonus action
            else if (def.target == "enemy" && !def.spell && (abilityId == "maneuver_trip" || abilityId == "maneuver_push" || abilityId == "ruthless_gouge" || abilityId == "feinting_strike" || abilityId == "pinning_arrow" || abilityId == "sweeping_club"))
            {
                // weapon-attack abilities: the attack pays the action itself
                PayPools(sim, id, def);
                sim.Emit(new Ev.AbilityUsed { entity = id, ability = abilityId, target = target });
            }
            else
            {
                Pay(sim, id, def);
                sim.Emit(new Ev.AbilityUsed { entity = id, ability = abilityId, target = target, tile = aim, targets = targets });
            }
            bool hostileAct = (Array.IndexOf(Aimed, def.target) >= 0 && abilityId != "shadowstep" && abilityId != "misty_step" && abilityId != "spiritual_weapon")
                              || abilityId == "cd_rebuke" || abilityId == "spirit_guardians";
            // Counterspell (Wizard L5): a foe who sees the casting may cancel it; the caster's costs are already spent
            if (def.spell && Counterspell(sim, id, abilityId)) { StartCooldown(sim, id, abilityId); Combat.CheckCombatOver(sim); return; }
            bool Living(string x) => x != null && s.E(x) != null && !s.entities[x].dead;
            switch (abilityId)
            {
                case "maneuver_trip":
                case "maneuver_push":
                {
                    bool trip = abilityId == "maneuver_trip";
                    var r = Combat.WeaponAttack(sim, id, target, new AttackOpts
                    {
                        bonusDice = new Dice(1, 8), extraDice = TalentRules.Has(e, "ftr_am_2") ? new Dice(1, 4) : null,
                        label = trip ? "Precision Trip" : "Driving Push",
                        ruleTag = trip ? "Precision Trip: weapon attack + 1d8; hit = STR save or prone" : "Driving Push: weapon attack + 1d8; hit = shove up to 2 tiles",
                    });
                    if (r.hit && TalentRules.Has(e, "ftr_am_3") && s.entities[target].faction == "hostile" && !s.entities[target].dead) Conditions.Add(sim, target, "guiding_light", 2, id);
                    if (r.hit && !s.entities[target].dead)
                    {
                        if (!trip) DrivingPush(sim, id, target);
                        else if (!StrSave(sim, id, target, "Precision Trip")) Conditions.Add(sim, target, "prone", null, id);
                    }
                    break;
                }
                case "second_wind":
                {
                    int amount = Stats.RollDice(sim.rng, new Dice(1, 10, e.classKit.level));
                    if (TalentRules.Has(e, "ftr_ay_2")) amount += Stats.RollDice(sim.rng, new Dice(1, 6));
                    Combat.Heal(sim, id, amount, "Second Wind");
                    if (TalentRules.Has(e, "ftr_ay_2")) Temp(id, 4);
                    foreach (var c in new[] { "bleeding", "burning", "poisoned" }) Conditions.Remove(sim, id, c);
                    break;
                }
                case "feinting_strike":
                    Combat.WeaponAttack(sim, id, target, new AttackOpts { adv = "Feinting Strike", label = "Feinting Strike", ruleTag = "Feinting Strike: weapon attack made with advantage" });
                    break;
                case "ruthless_gouge":
                {
                    var r = Combat.WeaponAttack(sim, id, target, new AttackOpts { forceSneak = true, label = "Ruthless Gouge", ruleTag = "Ruthless Gouge: always counts for Sneak Attack; the wound bleeds" });
                    if (r.hit && !s.entities[target].dead) Conditions.Add(sim, target, "bleeding", 2, id);
                    break;
                }
                case "cunning_dash": Turns.BasicAction(sim, id, "dash", true); break;
                case "cunning_disengage": Turns.BasicAction(sim, id, "disengage", true); break;
                case "cunning_hide":
                    Turns.BasicAction(sim, id, "hide", true);
                    if (TalentRules.Has(e, "rog_ay_2") && !sim.events.Exists(ev => ev is Ev.Rejected)) Temp(id, 4);
                    break;
                case "smoke_bomb_rogue":
                    Surfaces.ApplyElement(sim, AbilityDefs.AreaTiles(def, at).FindAll(p => Grid.InBounds(s.grid, p.x, p.y) && Grid.CellAt(s.grid, p) != CellKind.Void && Los.CanReach(s, at, p)), "smoke", new ElementOpts { source = id, turns = 2 });
                    break;
                case "caltrops":
                {
                    var changes = new List<SurfaceChange>();
                    foreach (var p in AbilityDefs.AreaTiles(def, at))
                        if (Grid.InBounds(s.grid, p.x, p.y) && Grid.CellAt(s.grid, p) != CellKind.Void && Los.CanReach(s, at, p) && s.surfaces.Get(Str.Key(p)) == null)
                            changes.Add(new SurfaceChange { key = Str.Key(p), surface = new Surface("caltrops", 3, id) });
                    if (changes.Count > 0) sim.Emit(new Ev.SurfaceChanged { changes = changes, cause = $"caltrops ({id})" });
                    break;
                }
                case "sacred_flame":
                {
                    var tt = s.entities[target];
                    var adv = Conditions.SelfAdv(tt, "save", "DEX");
                    var mods = Stats.SaveMods(tt, "DEX", s);
                    mods.AddRange(adv.Lines());
                    var c = Stats.D20Check(sim.rng, new CheckSpec { actor = target, kind = "save", what = "DEX save", mods = mods, dc = SpellDC(e), adv = adv.Resolve(), targetId = id, ruleTag = $"Sacred Flame: DEX save, cover does not help; fail = {Str.Num(k)}d8 radiant and you glow" });
                    sim.Emit(new Ev.CheckRolled { check = c });
                    if (!c.Passed)
                    {
                        Combat.DealDamage(sim, target, 0, "radiant", id, new DamageOpts { dice = new Dice(k, 8, TalentRules.Has(e, "clr_am_1") ? 2 : 0), note = "Sacred Flame" });
                        if (!s.entities[target].dead)
                        {
                            Conditions.Add(sim, target, "glowing", 1, id);
                            if (s.entities[target].hidden) sim.Emit(new Ev.HiddenChanged { entity = target, hidden = false });
                        }
                    }
                    break;
                }
                case "healing_word":
                    Combat.Heal(sim, target, Stats.RollDice(sim.rng, new Dice(1, 4, Stats.Mod(e, "WIS"))) + grace, "Healing Word");
                    if (TalentRules.Has(e, "clr_em_2")) Temp(target, 3);
                    break;
                case "guiding_bolt":
                {
                    var r = Combat.WeaponAttack(sim, id, target, new AttackOpts { weapon = SpellWeapon("Guiding Bolt", 6, 4, "radiant", 10), spell = true, costAction = false, ruleTag = $"Guiding Bolt: spell attack +{Str.Num(SpellAttackBonus(e))}, 4d6 radiant; next attack on the target has advantage" });
                    if (r.hit && !s.entities[target].dead) Conditions.Add(sim, target, "guiding_light", 2, id);
                    break;
                }
                case "cd_radiance":
                {
                    int amt = 2 + 2 * e.classKit.level + grace;
                    foreach (var aid in s.entities.KeyList())
                    {
                        var a = s.E(aid);
                        if (a != null && a.faction == e.faction && Entities.IsCreature(a) && !a.dead && !Conditions.Has(a, "shade") && Grid.Span(a.pos, e.pos) <= 3) Combat.Heal(sim, aid, amt, "Channel Divinity: Radiance");
                    }
                    break;
                }
                case "cd_rebuke":
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect
                    {
                        tiles = AbilityDefs.AreaTiles(def, e.pos), round = (e.pos, 3), origin = e.pos, saveStat = "WIS", dc = SpellDC(e),
                        damage = new Dice(TalentRules.Has(e, "clr_am_3") ? 3 : 2, 6), damageType = "radiant", halfOnSave = true,
                        onFailCondition = "turned", onFailTurns = 2, sourceId = id, label = "Channel Divinity: Rebuke", onlyEnemies = true, undeadDis = true,
                    });
                    break;
                case "fire_bolt":
                case "ray_of_frost":
                {
                    bool frost = abilityId == "ray_of_frost";
                    if (target != null)
                    {
                        var r = Combat.WeaponAttack(sim, id, target, new AttackOpts { weapon = SpellWeapon(frost ? "Ray of Frost" : "Fire Bolt", frost ? 8 : 10, k, frost ? "cold" : "fire", def.range), spell = true, costAction = false });
                        if (frost && r.hit && !s.entities[target].dead && !Combat.IsProp(s.entities[target])) Conditions.Add(sim, target, "chilled", 2, id);
                    }
                    Surfaces.ApplyElement(sim, new List<Tile> { at }, frost ? "cold" : "fire", new ElementOpts { source = id });
                    break;
                }
                case "shocking_grasp":
                {
                    var tt = s.entities[target];
                    bool armored = !Combat.IsProp(tt) && Stats.Ac(tt) >= 15;
                    var r = Combat.WeaponAttack(sim, id, target, new AttackOpts { weapon = SpellWeapon("Shocking Grasp", 8, k, "lightning", 1), spell = true, costAction = false, adv = armored ? "armored target (metal conducts)" : null });
                    tt = s.entities[target];
                    if (r.hit && !tt.dead && !Combat.IsProp(tt))
                    {
                        Conditions.Add(sim, target, "shocked", 1, id);
                        if ((s.turn.res.Get(target)?.reaction ?? 1) > 0) sim.Emit(new Ev.ResourceSpent { entity = target, kind = "reaction", amount = 1 });
                    }
                    Surfaces.ApplyElement(sim, new List<Tile> { s.entities[target].pos }, "lightning", new ElementOpts { source = id });
                    break;
                }
                case "magic_missile":
                {
                    var list = multiPicks != null && multiPicks.Count > 0 ? new List<string>(multiPicks) : new List<string> { target, target, target };
                    if (list.Count > 3) list.RemoveRange(3, list.Count - 3);
                    while (list.Count < 3) list.Add(list[list.Count - 1]);
                    foreach (var tid in list)
                    {
                        if (!Living(tid)) continue;
                        var mt = s.entities[tid];
                        if (!Combat.IsProp(mt) && !Conditions.Has(mt, "shielded") && Combat.ReactionReady(s, mt, "shield_spell"))
                        {
                            sim.Emit(new Ev.ReactionUsed { entity = tid, reaction = "shield_spell", trigger = id });
                            sim.Emit(new Ev.ResourceSpent { entity = tid, kind = "reaction", amount = 1 });
                            StartCooldown(sim, tid, "shield_spell");
                            Combat.WardRecharge(sim, tid, true);
                            Conditions.Add(sim, tid, "shielded", null, tid);
                        }
                        if (Conditions.Has(s.entities[tid], "shielded")) { sim.Emit(new Ev.Damaged { entity = tid, amount = 0, temp = 0, source = id, damageType = "force", note = "Shield blocks the dart" }); continue; }
                        Combat.DealDamage(sim, tid, 0, "force", id, new DamageOpts { dice = new Dice(1, 4, TalentRules.Has(e, "wiz_am_2") ? 2 : 1), note = "Magic Missile dart" });
                    }
                    break;
                }
                case "grease":
                {
                    var tiles = AbilityDefs.AreaTiles(def, at).FindAll(p => Grid.InBounds(s.grid, p.x, p.y) && Grid.CellAt(s.grid, p) != CellKind.Void && Los.CanReach(s, at, p));
                    Surfaces.ApplyElement(sim, tiles, "oil", new ElementOpts { source = id });
                    bool slick = TalentRules.Has(e, "wiz_am_1");
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect { tiles = tiles, origin = at, saveStat = "DEX", dc = SpellDC(e) + (slick ? 2 : 0), slowOnFail = slick, halfOnSave = false, onFailCondition = "prone", sourceId = id, label = "Grease" });
                    break;
                }
                case "arcane_recovery":
                {
                    var cooling = s.entities[id].classKit.cooldowns;
                    foreach (var key in cooling.KeyList()) sim.Emit(new Ev.CooldownSet { entity = id, ability = key, turns = Math.Max(0, cooling[key] - 1) });
                    break;
                }
                case "action_surge":
                    if (TalentRules.Has(e, "ftr_em_3")) { Temp(id, 5); sim.Emit(new Ev.ResourceSpent { entity = id, kind = "move", amount = -2 }); }
                    sim.Emit(new Ev.ResourceSpent { entity = id, kind = "action", amount = -1 }); // a negative spend grants the action
                    break;
                case "shadowstep":
                case "misty_step":
                    sim.Emit(new Ev.Teleported { entity = id, to = at, ability = abilityId });
                    if (abilityId == "shadowstep") Conditions.Add(sim, id, "shadow_poise", 1, id);
                    if (TalentRules.Has(e, abilityId == "shadowstep" ? "rog_ay_2" : "wiz_am_3")) Temp(id, 4);
                    Surfaces.EnterTile(sim, id, at);
                    break;
                case "aid":
                {
                    var allies = new List<Entity>();
                    foreach (var a in s.entities.Values)
                        if (a.faction == e.faction && Entities.IsCreature(a) && !a.dead && !Conditions.Has(a, "shade") && Grid.Span(a.pos, e.pos) <= 3) allies.Add(a);
                    var ranked = Sorting.Stable(allies, (a, b) =>
                    {
                        int c = ((double)(a.hp ?? 0) / (a.maxHp ?? 1)).CompareTo((double)(b.hp ?? 0) / (b.maxHp ?? 1));
                        return c != 0 ? c : string.CompareOrdinal(a.id, b.id);
                    });
                    var ids = new List<string>();
                    for (int i = 0; i < ranked.Count && i < 3; i++) ids.Add(ranked[i].id);
                    foreach (var a in ids)
                    {
                        Combat.Heal(sim, a, 5 + grace, "Aid");
                        sim.Emit(new Ev.TempHp { entity = a, amount = TalentRules.Has(e, "clr_em_2") ? 8 : 5, source = "Aid" });
                    }
                    break;
                }
                case "spiritual_weapon":
                {
                    var sid = $"spiritual_weapon_{id}";
                    if (s.E(sid) != null) sim.Emit(new Ev.Despawned { entity = sid });
                    sim.Emit(new Ev.Spawned
                    {
                        entity = new Entity
                        {
                            id = sid, kind = "summon", name = "Spiritual Weapon", asset = "w_mace", faction = e.faction, pos = at, size = new Size(1, 1), facing = e.facing,
                            tags = new List<string>(), blocks = false, opaque = false, move = 3, summon = new Summon { owner = id, turnsLeft = 4 },
                        },
                    });
                    break;
                }
                case "spirit_guardians":
                    if (s.entities[id].concentratingOn != null) Combat.EndConcentration(sim, id, "cast another concentration spell");
                    Conditions.Add(sim, id, "spirit_guardians", 4, id);
                    sim.Emit(new Ev.Concentration { entity = id, ability = "spirit_guardians" });
                    break;
                case "shatter":
                {
                    var tiles = AbilityDefs.AreaTiles(def, at).FindAll(p => Grid.InBounds(s.grid, p.x, p.y));
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect
                    {
                        tiles = tiles, round = (at, 2), origin = at, saveStat = "CON", dc = SpellDC(e), damage = new Dice(3, 8),
                        extraDice = TalentRules.Has(e, "wiz_em_3") ? new Dice(1, 6) : null, damageType = "thunder", halfOnSave = true, sourceId = id, label = "Shatter", propMul = 2, ignoreCover = true,
                    });
                    var keys = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var p in tiles) keys.Add(Str.Key(p));
                    foreach (var ek in s.grid.edges.KeyList())
                    {
                        if (s.grid.edges.Get(ek)?.breakable == null) continue;
                        var parts = ek.Split(',');
                        int ex = int.Parse(parts[0]), ey = int.Parse(parts[1]);
                        string sideA = parts[0] + "," + parts[1];
                        string sideB = Str.Key(ex + (parts[2] == "E" ? 1 : 0), ey + (parts[2] == "S" ? 1 : 0));
                        if (!keys.Contains(sideA) && !keys.Contains(sideB)) continue;
                        sim.Emit(new Ev.EdgeBroken { x = ex, y = ey, dir = parts[2] });
                    }
                    Awareness.ProcessNoise(sim, at, 10, "a thunderous Shatter", false, e.faction);
                    break;
                }
                case "fireball":
                {
                    var tiles = AbilityDefs.AreaTiles(def, at).FindAll(p => Grid.InBounds(s.grid, p.x, p.y));
                    var keys = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var p in tiles) keys.Add(Str.Key(p));
                    string zero = null;
                    int best = int.MaxValue;
                    foreach (var a in s.entities.Values)
                        if (a.faction == e.faction && Entities.IsCreature(a) && !a.dead && Entities.Footprint(a).Exists(f => keys.Contains(Str.Key(f)) && Los.CanReach(s, at, f)) && Grid.Span(a.pos, at) < best)
                        {
                            best = Grid.Span(a.pos, at);
                            zero = a.id;
                        }
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect
                    {
                        tiles = tiles, round = (at, 2), origin = at, saveStat = "DEX", dc = SpellDC(e), damage = new Dice(FireballDice + (TalentRules.Has(e, "wiz_em_3") ? 1 : 0), 6),
                        damageType = "fire", halfOnSave = true, element = "fire", sourceId = id, label = "Fireball", noise = 8,
                        sculptFaction = e.classKit?.classId == "wizard" ? e.faction : null, sculptZeroId = zero,
                    });
                    break;
                }
                case "pinning_arrow":
                {
                    var r = Combat.WeaponAttack(sim, id, target, new AttackOpts { label = "Pinning Arrow", ruleTag = "Pinning Arrow: on a hit the target is crippled (−2 move)" });
                    if (r.hit && !s.entities[target].dead) Conditions.Add(sim, target, "crippled", 2, id);
                    break;
                }
                // ---- monsters ----
                case "cinder_bolt":
                    if (target != null) Combat.WeaponAttack(sim, id, target, new AttackOpts { weapon = SpellWeapon("Cinder Bolt", 6, 2, "fire", def.range), spell = true, costAction = false, ruleTag = $"Cinder Bolt: spell attack +{Str.Num(SpellAttackBonus(e))}, 2d6 fire" });
                    Surfaces.ApplyElement(sim, new List<Tile> { at }, "fire", new ElementOpts { source = id });
                    break;
                case "ignite_shroud":
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect { tiles = AbilityDefs.AreaTiles(def, at), origin = at, saveStat = "DEX", dc = SpellDC(e), damage = new Dice(2, 6), damageType = "fire", halfOnSave = true, element = "fire", ignite = true, sourceId = id, label = "Ignite Shroud", noise = 5 });
                    break;
                case "dark_blessing":
                {
                    var allies = new List<Entity>();
                    foreach (var a in s.entities.Values)
                        if (a.id != id && a.faction == e.faction && Entities.IsCreature(a) && !a.dead && Grid.Span(a.pos, e.pos) <= def.range) allies.Add(a);
                    var ranked = Sorting.Stable(allies, (a, b) =>
                    {
                        int c = Grid.Span(a.pos, e.pos) - Grid.Span(b.pos, e.pos);
                        return c != 0 ? c : string.CompareOrdinal(a.id, b.id);
                    });
                    var ids = new List<string>();
                    for (int i = 0; i < ranked.Count && i < 2; i++) ids.Add(ranked[i].id);
                    foreach (var a in ids)
                    {
                        sim.Emit(new Ev.TempHp { entity = a, amount = 5, source = "Dark Blessing" });
                        Conditions.Add(sim, a, "blessed", 2, id);
                    }
                    break;
                }
                case "oath_chain":
                    if (!StrSave(sim, id, target, "Oath-Chain Pull (DC 14)", 14))
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            var cur = s.entities[target];
                            var hook = s.entities[id].pos;
                            if (cur.dead || Conditions.IsOut(cur) || Grid.Span(cur.pos, hook) <= 1) break;
                            var to = Entities.NextCell(cur.pos, Entities.StepDir(cur.pos, hook));
                            if (!FreeFloor(s, to, target) || !Grid.CanStep(s.grid, cur.pos, to)) break;
                            sim.Emit(new Ev.Shoved { entity = id, target = target, to = to });
                            if (Surfaces.EnterTile(sim, target, to) != null) break;
                        }
                        if (!s.entities[target].dead && !Conditions.IsOut(s.entities[target])) Conditions.Add(sim, target, "restrained", 1, id);
                    }
                    break;
                case "cult_fire_flask":
                    Combat.ResolveAreaSaveEffect(sim, new AreaSaveEffect { tiles = AbilityDefs.AreaTiles(def, at), origin = at, saveStat = "DEX", dc = 12, damage = new Dice(1, 6), damageType = "fire", halfOnSave = true, element = "fire", ignite = false, sourceId = id, label = "Fire Flask", noise = 4 });
                    Surfaces.ApplyElement(sim, new List<Tile> { at }, "fire", new ElementOpts { source = id, ignitePlain = true, turns = 2 });
                    break;
                case "nimble_escape":
                    Turns.BasicAction(sim, id, "disengage", true);
                    break;
                case "pocket_grit":
                {
                    var tt = s.entities[target];
                    var adv = Conditions.SelfAdv(tt, "save", "CON");
                    var mods = Stats.SaveMods(tt, "CON", s, true);
                    mods.AddRange(adv.Lines());
                    var c = Stats.D20Check(sim.rng, new CheckSpec { actor = target, kind = "save", what = "CON save", mods = mods, dc = 11, adv = adv.Resolve(), targetId = id, ruleTag = "Pocket Grit: CON save DC 11 or blinded for 1 turn" });
                    sim.Emit(new Ev.CheckRolled { check = c });
                    if (!c.Passed && !s.entities[target].dead && !Conditions.IsOut(s.entities[target]))
                        Conditions.Add(sim, target, "blinded", 1, id);
                    break;
                }
                case "blood_rush":
                    sim.Emit(new Ev.ResourceSpent { entity = id, kind = "move", amount = -3 });
                    break;
                case "sweeping_club":
                {
                    var r = Combat.WeaponAttack(sim, id, target, new AttackOpts { label = "Sweeping Club", ruleTag = "Sweeping Club: heavy club blow + 2-tile knockback and STR save DC 14 or prone" });
                    if (r.hit && !s.entities[target].dead && !Conditions.IsOut(s.entities[target]))
                    {
                        DrivingPush(sim, id, target);
                        if (!s.entities[target].dead && !Conditions.IsOut(s.entities[target]) && !Conditions.Has(s.entities[target], "prone") && !StrSave(sim, id, target, "Sweeping Club (DC 14)", 14))
                            Conditions.Add(sim, target, "prone", null, id);
                    }
                    break;
                }
            }
            if (hostileAct && s.mode == "free_roam" && s.entities[id].faction == "party" && AnyRoused(s)) Turns.StartCombat(sim, $"{s.entities[id].name}: {def.name}", true);
            StartCooldown(sim, id, abilityId);
            Combat.CheckCombatOver(sim);
        }

        private static bool AnyRoused(EngineState s)
        {
            foreach (var x in s.entities.Values)
                if (x.faction == "hostile" && !x.dead && (x.awareness == "ALERT" || (x.hp ?? 1) < (x.maxHp ?? 0))) return true;
            return false;
        }

        /// <summary>The first foe able to Counterspell this casting does so; true if the spell was cancelled.</summary>
        private static bool Counterspell(Sim sim, string casterId, string abilityId)
        {
            var s = sim.s;
            var c = s.entities[casterId];
            foreach (var id in s.entities.KeyList())
            {
                var w = s.entities[id];
                if (w.faction == c.faction || w.faction == "neutral" || !Entities.IsCreature(w)) continue;
                if (!Combat.ReactionReady(s, w, "counterspell") || Grid.Span(w.pos, c.pos) > 10 || !Los.HasLineOfSight(s, w.pos, c.pos)) continue;
                sim.Emit(new Ev.ReactionUsed { entity = id, reaction = "counterspell", trigger = casterId, target = casterId });
                sim.Emit(new Ev.ResourceSpent { entity = id, kind = "reaction", amount = 1 });
                StartCooldown(sim, id, "counterspell");
                Combat.WardRecharge(sim, id, true);
                sim.Emit(new Ev.SpellCountered { caster = casterId, by = id, ability = abilityId });
                return true;
            }
            return false;
        }

        private static bool StrSave(Sim sim, string by, string id, string label, int? fixedDc = null)
        {
            var s = sim.s;
            Entity t = s.entities[id], e = s.entities[by];
            var adv = Conditions.SelfAdv(t, "save", "STR");
            int dc = fixedDc ?? 8 + Stats.Prof(e) + Stats.Mod(e, "STR") + (TalentRules.Has(e, "ftr_am_2") ? 2 : 0);
            var mods = Stats.SaveMods(t, "STR", s, true);
            mods.AddRange(adv.Lines());
            var c = Stats.D20Check(sim.rng, new CheckSpec { actor = id, kind = "save", what = "STR save", mods = mods, dc = dc, adv = adv.Resolve(), targetId = by, ruleTag = $"{label}: STR save DC {Str.Num(dc)}" });
            sim.Emit(new Ev.CheckRolled { check = c });
            return c.Passed;
        }

        /// <summary>Driving Push: up to 2 tiles straight back; elites may resist (STR save), anchored bosses don't move.</summary>
        private static void DrivingPush(Sim sim, string by, string id)
        {
            var s = sim.s;
            Entity t = s.entities[id], e = s.entities[by];
            if (t.tags.Contains("anchored") || t.rank == "boss") return;
            if (t.rank == "elite" && StrSave(sim, by, id, "Driving Push (elite resists)")) return;
            var dir = Entities.StepDir(e.pos, t.pos);
            for (int i = 0; i < 2; i++)
            {
                var cur = s.entities[id];
                if (cur.dead || Conditions.Has(cur, "downed")) return;
                var to = Entities.NextCell(cur.pos, dir);
                var cell = Grid.InBounds(s.grid, to.x, to.y) ? Grid.CellAt(s.grid, to) : CellKind.Void;
                if (cell == CellKind.Chasm)
                {
                    if (!cur.flying) Props.ChasmFallPush(sim, by, id, to); // fliers just hover at the edge
                    return;
                }
                bool propBlocked = cell == CellKind.Void;
                if (!propBlocked)
                    foreach (var o in s.entities.Values)
                        if (o.id != id && o.blocks && !o.dead && Entities.Footprint(o).Exists(f => f == to)) { propBlocked = true; break; }
                if (!propBlocked && !Props.CreatureAtCell(s, to, id) && Grid.IsLedgeDrop(s.grid, cur.pos, to, out int dropCm))
                {
                    Props.LedgeFallPush(sim, by, id, to, dropCm);
                    return;
                }
                bool blocked = propBlocked || !Grid.CanStep(s.grid, cur.pos, to);
                if (blocked) { Combat.DealDamage(sim, id, 0, "bludgeoning", by, new DamageOpts { dice = new Dice(1, 4), note = "slammed into an obstacle" }); return; }
                sim.Emit(new Ev.Shoved { entity = by, target = id, to = to });
                if (Surfaces.EnterTile(sim, id, to) != null) return;
            }
        }

        public static void ToggleReaction(Sim sim, string id, string reaction, bool armed)
        {
            var e = sim.s.E(id);
            if (e?.classKit == null || !e.classKit.abilities.Contains(reaction) || AbilityDefs.Get(reaction)?.target != "reaction") { sim.Reject("TOGGLE_REACTION", "no such reaction"); return; }
            sim.Emit(new Ev.ReactionArmed { entity = id, reaction = reaction, armed = armed });
        }

        public const int MaxShortRests = 2;

        public static int ShortRestsLeft(EngineState s) => Math.Max(0, MaxShortRests - (s?.shortRestsUsed ?? 0));

        public static string ShortRestBlocked(EngineState s)
        {
            if (s == null) return "unavailable";
            if (s.mode != "free_roam") return "not during combat";
            foreach (var x in s.entities.Values)
                if (x.faction == "hostile" && !x.dead && x.awareness == "ALERT") return "enemies are still hunting you";
            if (s.shortRestsUsed >= MaxShortRests) return "no short rests left — leave to take a long rest";
            foreach (var e in s.entities.Values)
                if (e.classKit != null && e.faction == "party" && !e.dead && !Conditions.Has(e, "shade") && !e.classKit.hdSpent)
                    return null;
            return "no short rests left until a long rest";
        }

        /// <summary>Exploration only, nobody hunting you, at most twice between long rests: Trauma clears and each hero heals a hit die.</summary>
        public static void ShortRest(Sim sim)
        {
            var s = sim.s;
            var why = ShortRestBlocked(s);
            if (why != null) { sim.Reject("SHORT_REST", why); return; }
            var spent = new List<string>();
            var heals = new List<(string id, int amount)>();
            foreach (var id in s.entities.KeyList())
            {
                var e = s.entities[id];
                var k = e.classKit;
                if (k == null || e.faction != "party" || e.dead || Conditions.Has(e, "shade") || k.hdSpent) continue;
                int amt = Math.Max(1, Stats.RollDice(sim.rng, new Dice(1, k.hitDie)) + Stats.Mod(e, "CON"));
                if ((e.hp ?? 0) < (e.maxHp ?? 0)) heals.Add((id, amt));
                spent.Add(id);
            }
            if (spent.Count == 0) { sim.Reject("SHORT_REST", "no short rests left until a long rest"); return; }
            sim.Emit(new Ev.Rested { kind = "short_rest", hdSpent = spent }); // first: it clears the Trauma that would cap the healing
            foreach (var (id, amount) in heals) Combat.Heal(sim, id, amount, "short rest (hit die)");
        }

        public static void Face(Sim sim, string id, int facing)
        {
            var e = sim.s.E(id);
            if (e == null || e.dead) { sim.Reject("FACE", "no such creature"); return; }
            if (e.facing != facing) sim.Emit(new Ev.Faced { entity = id, facing = facing });
        }
    }
}
