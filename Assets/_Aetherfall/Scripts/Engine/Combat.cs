// Combat resolution: weapon attacks with range, line of sight, cover and the advantage stack; damage with types,
// resistances, vulnerabilities, immunities and temp HP; 0 HP -> monsters die, heroes go Downed; an area save effect for
// anything that makes a group of creatures save. Every roll carries its "Why?" record.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class DamageOpts
    {
        public Dice dice;
        public bool crit;
        public string note;
    }

    public sealed class AttackPreview
    {
        public bool ok;
        public string reason;
        public bool ranged, flanked;
        public double dist, chance;
        /// <summary>adv, dis or normal</summary>
        public string adv = "normal";
        public AdvState advState;
        /// <summary>none, half or full</summary>
        public string cover = "none";
        public int ac = 10, bonus, elevation;
        public Weapon weapon;
        public List<Mod> acMods = new List<Mod>();
        public List<Mod> hitMods = new List<Mod>();
    }

    public sealed class AttackOpts
    {
        public Weapon weapon;
        public Dice bonusDice, extraDice;
        public string label, adv, ruleTag;
        public bool spell, forceSneak, reaction;
        public bool costAction = true;
    }

    public sealed class AttackResult
    {
        public bool ok, hit, crit;
        public int damage;
    }

    public sealed class AreaSaveEffect
    {
        public Dice extraDice;
        public bool slowOnFail;
        public List<Tile> tiles;
        /// <summary>round blasts catch creatures by where they really stand</summary>
        public (Tile at, int r)? round;
        public Tile origin;
        public string saveStat;
        public int dc;
        public Dice damage;
        public string damageType;
        public bool halfOnSave;
        public string onFailCondition;
        public int? onFailTurns;
        public string element;
        public bool ignite;
        public string sourceId, label;
        public int noise;
        public bool onlyEnemies, undeadDis, ignoreCover;
        /// <summary>Sculpt Spell: this faction auto-saves; sculptZeroId takes nothing</summary>
        public string sculptFaction, sculptZeroId;
        /// <summary>damage multiplier for props and constructs (Shatter)</summary>
        public int propMul;
    }

    public static class Combat
    {
        public static int DistTo(Entity a, Entity b)
        {
            if (b.kind != "prop") return Grid.Span(a.pos, b.pos);
            int best = int.MaxValue;
            foreach (var t in Entities.Footprint(b)) best = Math.Min(best, Grid.Span(a.pos, t));
            return best;
        }

        /// <summary>Within so many tiles of each other with no wall or sheer cliff between.</summary>
        public static bool Adjacent(EngineState s, Tile a, Tile b, double reach = 1) =>
            Grid.Span(a, b) <= reach && (reach > 1.5 || !Grid.IsCliff(s.grid, a, b)) && Los.CanReach(s, a, b);

        /// <summary>A creature's blow can land on the target: close enough, and nothing solid in between.</summary>
        public static bool InReach(EngineState s, Entity a, Entity b, double reach = 1) =>
            b.kind != "prop" ? Adjacent(s, a.pos, b.pos, reach) : Entities.Footprint(b).Exists(t => Adjacent(s, a.pos, t, reach));

        public static List<Mod> AttackTalentMods(Entity a, Entity t, bool advantage)
        {
            var mods = new List<Mod>();
            if (TalentRules.Has(a, "rog_em_1") && (advantage || (t.hp ?? 0) < (t.maxHp ?? 0))) mods.Add(new Mod("Opportune Precision", 1));
            if (HobbledBonus(a, t) != 0) mods.Add(new Mod("Prey on the Hobbled", 2));
            return mods;
        }

        private static readonly string[] Hobbles = { "crippled", "chilled", "poisoned", "burning", "bleeding", "prone" };

        public static int HobbledBonus(Entity a, Entity t) =>
            TalentRules.Has(a, "rog_am_3") && t.conditions != null && t.conditions.Exists(c => Array.IndexOf(Hobbles, c.id) >= 0) ? 2 : 0;

        public static Weapon WeaponOf(Entity e)
        {
            int mod = Stats.AbilityMod(Stats.Of(e).STR);
            int dex = Stats.AbilityMod(Stats.Of(e).DEX);
            var baseW = Items.Get(e.equipped?.Get("main_hand"))?.weapon;
            int stat = baseW != null && IsRanged(baseW) ? dex : baseW != null && baseW.light ? Math.Max(mod, dex) : mod;
            Weapon w;
            if (baseW != null)
            {
                w = baseW.Copy();
                w.bonus = baseW.bonus + stat + Stats.Prof(e);
                w.damage = new Dice(baseW.damage.count, baseW.damage.sides, baseW.damage.bonus + stat);
            }
            else if (e.equipped == null && e.attack != null) w = e.attack;
            else w = new Weapon { label = "Unarmed strike", bonus = mod + Stats.Prof(e), damage = new Dice(1, 1, mod), type = "bludgeoning" };
            int hit = Equipment.Bonus(e, i => i.attackBonus) + (TalentRules.Has(e, "ftr_em_1") ? 1 : 0);
            int dmg = Equipment.Bonus(e, i => i.damageBonus) + (TalentRules.Has(e, "ftr_em_2") ? 2 : 0);
            if (hit == 0 && dmg == 0) return w;
            var res = w.Copy();
            res.bonus = w.bonus + hit;
            res.damage = new Dice(w.damage.count, w.damage.sides, w.damage.bonus + dmg);
            return res;
        }

        public static bool IsRanged(Weapon w) => (w.range ?? 0) > 0;
        public static bool IsProp(Entity e) => e.kind == "prop";
        public static bool Alive(Entity e) => !e.dead && (IsProp(e) || (e.hp ?? 1) > 0 || Conditions.Has(e, "downed"));

        /// <summary>Tiles a straight line passes between two spots (excluding both end tiles).</summary>
        public static List<Tile> TilesBetween(Tile a, Tile b)
        {
            var res = new List<Tile>();
            Tile ca = a.Cell, cb = b.Cell;
            double n = Math.Max(Math.Abs(b.x - a.x), Math.Abs(b.y - a.y)) * 3;
            var seen = new HashSet<Tile>();
            for (int i = 1; i < n; i++)
            {
                double t = i / n;
                var c = new Tile(Math.Floor(a.x + 0.5 + (b.x - a.x) * t), Math.Floor(a.y + 0.5 + (b.y - a.y) * t));
                if (c == ca || c == cb || !seen.Add(c)) continue;
                res.Add(c);
            }
            return res;
        }

        /// <summary>Half cover: a cover prop (tombs, crates, flipped tables) or another creature in the way; full cover: a cover_full prop.</summary>
        public static string CoverBetween(EngineState s, Tile from, Tile to, params string[] ignore)
        {
            var between = TilesBetween(from, to);
            if (between.Count == 0) return "none";
            int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
            for (int i = 0; i < between.Count; i++)
            {
                int bx = (int)between[i].x, by = (int)between[i].y;
                if (bx < minX) minX = bx;
                if (bx > maxX) maxX = bx;
                if (by < minY) minY = by;
                if (by > maxY) maxY = by;
            }
            var best = "none";
            foreach (var kv in s.entities)
            {
                var e = kv.Value;
                if (e.dead || e.state == "broken") continue;
                bool full = e.tags.Contains("cover_full");
                bool half = !full && (e.tags.Contains("cover_half") || (Entities.IsCreature(e) && !Conditions.Has(e, "shade") && !Conditions.Has(e, "downed")));
                if (!full && (!half || best == "half")) continue;
                int ex0 = e.pos.CellX, ey0 = e.pos.CellY;
                int ex1 = ex0 + (e.size?.w ?? 1) - 1, ey1 = ey0 + (e.size?.h ?? 1) - 1;
                if (ex1 < minX || ex0 > maxX || ey1 < minY || ey0 > maxY) continue;
                if (ignore != null && Array.IndexOf(ignore, kv.Key) >= 0) continue;
                for (int i = 0; i < between.Count; i++)
                {
                    int bx = (int)between[i].x, by = (int)between[i].y;
                    if (bx >= ex0 && bx <= ex1 && by >= ey0 && by <= ey1)
                    {
                        if (full) return "full";
                        best = "half";
                        break;
                    }
                }
            }
            return best;
        }

        internal static bool InFrontCone(Entity obs, Tile t, double deg)
        {
            double dx = t.x - obs.pos.x, dy = t.y - obs.pos.y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d == 0) return true;
            double a = Entities.Heading(obs) * Math.PI / 4, fx = Math.Sin(a), fy = -Math.Cos(a);
            return (dx * fx + dy * fy) / d >= Math.Cos(deg / 2 * Math.PI / 180) - 1e-9;
        }

        internal static readonly string[] Exposed = { "restrained", "blinded", "stunned", "downed" };

        public static AttackPreview PreviewAttack(EngineState s, string aId, string tId, Weapon weapon = null, Blockers opaque = null, IReadOnlyList<Entity> creatures = null)
        {
            Entity a = s.entities[aId], t = s.entities[tId];
            var w = weapon ?? WeaponOf(a);
            bool ranged = IsRanged(w);
            double dist = DistTo(a, t);
            var advState = Conditions.SelfAdv(a, "attack");
            var p = new AttackPreview { ranged = ranged, dist = dist, advState = advState, bonus = w.bonus, weapon = w };
            AttackPreview Fail(string reason) { p.reason = reason; return p; }
            if (!Alive(a) || Conditions.IsOut(a)) return Fail($"{a.name} can't attack");
            if (Conditions.Has(a, "stunned")) return Fail("stunned");
            if (!Alive(t) || Conditions.Has(t, "shade")) return Fail("no valid target");
            if (IsProp(t) && t.hp == null && !t.tags.Contains("breakable") && !t.tags.Contains("flammable")) return Fail($"{t.name} can't be damaged");
            IEnumerable<Entity> CreaturePool() => (IEnumerable<Entity>)creatures ?? s.entities.Values;
            if (ranged)
            {
                if (dist > (w.longRange ?? w.range.Value)) return Fail($"out of range ({Str.Num(dist)} > {Str.Num(w.longRange ?? w.range.Value)} tiles)");
                opaque = opaque ?? Los.OpaqueTiles(s);
                if (!Entities.Footprint(t).Exists(q => Los.HasLineOfSight(s, a.pos, q, opaque))) return Fail("no line of sight");
                if (dist > w.range.Value) advState.dis.Add("long range");
                foreach (var o in CreaturePool())
                {
                    if (!Entities.IsCreature(o) || o.id == aId || o.faction == a.faction || o.faction == "neutral" || !Alive(o) || Conditions.IsOut(o) || !Adjacent(s, o.pos, a.pos) || (Awareness.IsWatcher(o) && o.awareness != "ALERT")) continue;
                    advState.dis.Add($"{o.name} is in your face");
                    break;
                }
            }
            else if (dist > (w.reach ?? 1)) return Fail($"out of reach ({Str.Num(dist)} tiles)");
            else if (!InReach(s, a, t, w.reach ?? 1)) return Fail("a wall is in the way");
            var cover = IsProp(t) ? "none" : CoverBetween(s, a.pos, t.pos, aId, tId);
            if (cover == "full") { p.cover = cover; return Fail("target is behind full cover"); }
            if (!IsProp(t))
            {
                if (a.hidden) advState.adv.Add("you are hidden");
                if (Conditions.Has(t, "prone")) (dist <= 1 ? advState.adv : advState.dis).Add(dist <= 1 ? "target is prone" : "prone target at range");
                foreach (var c in Exposed)
                    if (Conditions.Has(t, c)) advState.adv.Add($"target is {c}");
                if ((s.turn.res.Get(tId)?.dodging ?? false) && !Conditions.IsOut(t) && !Conditions.Has(t, "stunned") && !Conditions.Has(t, "restrained")) advState.dis.Add("target is dodging");
                if (Conditions.Has(t, "guiding_light")) advState.adv.Add("Guiding Bolt's light");
                if (Conditions.Has(a, "shadow_poise")) advState.adv.Add("Shadowstep: striking from the shadows");
                if (Conditions.Has(a, "blessed")) advState.adv.Add("Dark Blessing");
            }
            int ac = IsProp(t) ? 11 : Stats.Ac(t);
            var acMods = p.acMods;
            var hitMods = p.hitMods;
            if (cover == "half") acMods.Add(new Mod("Target in half cover (+2 AC)", -2));
            if (!IsProp(t))
            {
                if (ranged)
                {
                    int elev = Grid.ElevationBonus(s.grid, a.pos, t.pos);
                    p.elevation = elev;
                    if (elev > 0) hitMods.Add(new Mod($"High ground (+{Str.Num(elev)})", elev));
                    else if (elev < 0) hitMods.Add(new Mod($"Low ground (-{Str.Num(-elev)})", elev));
                }
                if (Conditions.Has(t, "shielded")) acMods.Add(new Mod("Shield spell (+5 AC)", -5));
                if (t.classKit != null && t.classKit.abilities.Contains("shield_wall") && !Conditions.IsOut(t) && InFrontCone(t, a.pos, 90)) acMods.Add(new Mod("Shield Wall, attacked from the front (+2 AC — flank to bypass)", -2));
                if (a.classKit != null && (a.classKit.abilities.Contains("pack_swarm") || a.classKit.abilities.Contains("pack_tactics")))
                {
                    bool undeadOnly = a.classKit.abilities.Contains("pack_swarm") && !a.classKit.abilities.Contains("pack_tactics");
                    int pack = 0;
                    foreach (var o in CreaturePool())
                        if (o.id != aId && Entities.IsCreature(o) && (!undeadOnly || o.undead) && !o.dead && !Conditions.IsOut(o) && o.faction == a.faction && Adjacent(s, o.pos, t.pos)) pack++;
                    if (pack > 0) hitMods.Add(new Mod(undeadOnly ? $"Pack Swarm (+{Str.Num(pack)}: undead allies around the target)" : $"Pack Tactics (+{Str.Num(pack)}: allies around the target)", pack));
                }
            }
            bool flanked = false;
            if (!IsProp(t))
                foreach (var o in CreaturePool())
                    if (o.id != aId && o.id != tId && Entities.IsCreature(o) && o.faction == a.faction && !o.dead && !Conditions.IsOut(o) && !Conditions.Has(o, "stunned") && Adjacent(s, o.pos, t.pos)) { flanked = true; break; }
            var adv = advState.Resolve();
            hitMods.AddRange(AttackTalentMods(a, t, adv == "adv"));
            int bonus = w.bonus + Stats.Sum(hitMods);
            int need = Math.Min(weapon == null && TalentRules.Has(a, "ftr_em_2") ? 19 : 20, Math.Max(2, ac - Stats.Sum(acMods) - bonus));
            double chance = (21 - need) / 20.0;
            p.ok = true;
            p.adv = adv;
            p.cover = cover;
            p.ac = ac;
            p.chance = adv == "adv" ? 1 - (1 - chance) * (1 - chance) : adv == "dis" ? chance * chance : chance;
            p.flanked = flanked;
            return p;
        }

        public static bool ResolveAttack(Sim sim, string aId, string tId) => WeaponAttack(sim, aId, tId, new AttackOpts()).ok;

        private static void AddNote(ref string note, string more) => note = string.IsNullOrEmpty(note) ? more : $"{note}, {more}";

        /// <summary>
        /// One attack roll, start to finish: legality, the full "Why?" record (cover, Shield Wall, Pack Swarm, advantage),
        /// the Wizard's armed Shield, Sneak Attack and Guile, the Fighter's Intercept and Riposte, damage, noise, ambush.
        /// </summary>
        public static AttackResult WeaponAttack(Sim sim, string aId, string tId, AttackOpts o)
        {
            var fail = new AttackResult();
            var s = sim.s;
            Entity a = s.E(aId), t = s.E(tId);
            if (a == null || t == null) { sim.Reject("ATTACK", "no such creature"); return fail; }
            bool tactical = s.mode == "tactical", costAction = o.costAction;
            // Extra Attack (Fighter L5): the Attack action buys a second strike that needs no new action
            int strikes = s.turn.res.Get(aId)?.extraStrikes ?? 0;
            bool useStrike = tactical && costAction && !o.reaction && !o.spell && strikes > 0;
            if (tactical && costAction && !o.reaction)
            {
                if (s.turn.active != aId) { sim.Reject("ATTACK", "not your turn"); return fail; }
                if (!useStrike && (s.turn.res.Get(aId)?.action ?? 0) < 1) { sim.Reject("ATTACK", "no action left this turn"); return fail; }
            }
            if (t.disguised) RevealDisguised(sim, tId, aId); // striking the "chest" springs the mimic
            var p = PreviewAttack(s, aId, tId, o.weapon);
            if (!p.ok) { sim.Reject("ATTACK", p.reason); return fail; }
            if (o.adv != null) { p.advState.adv.Add(o.adv); p.adv = p.advState.Resolve(); }
            bool wasHidden = s.entities[aId].hidden;
            if (tactical && costAction && !o.reaction)
            {
                if (useStrike) sim.Emit(new Ev.StrikesLeft { entity = aId, left = strikes - 1 });
                else
                {
                    sim.Emit(new Ev.ResourceSpent { entity = aId, kind = "action", amount = 1 });
                    if (!o.spell && a.classKit != null && a.classKit.abilities.Contains("extra_attack")) sim.Emit(new Ev.StrikesLeft { entity = aId, left = strikes + 1 });
                }
            }
            if (Conditions.Has(s.entities[aId], "shadow_poise")) Conditions.Remove(sim, aId, "shadow_poise");
            if (Conditions.Has(s.entities[aId], "blessed")) Conditions.Remove(sim, aId, "blessed");
            bool targetUnaware = Awareness.IsWatcher(s.entities[tId]) && s.entities[tId].awareness != "ALERT";
            var label = o.label ?? p.weapon.label;
            var mods = new List<Mod> { new Mod(p.weapon.label, p.bonus) };
            mods.AddRange(p.hitMods);
            mods.AddRange(p.acMods);
            mods.AddRange(p.advState.Lines());
            var c = Stats.D20Check(sim.rng, new CheckSpec
            {
                actor = aId, kind = "attack", what = label, mods = mods, dc = p.ac, targetId = tId, adv = p.adv,
                ruleTag = o.ruleTag ?? $"{(o.spell ? "Spell" : p.ranged ? "Ranged" : "Melee")} attack: d20 + bonus vs AC{(p.acMods.Count > 0 ? " (with AC bonuses shown as minuses)" : "")}",
            });
            if (!o.spell && c.die == 19 && TalentRules.Has(a, "ftr_em_2")) { c.outcome = "crit_success"; c.ruleTag += " · Brutal Follow-Through"; }
            t = s.entities[tId];
            if (t.equipped != null)
            {
                var lines = Stats.AcMods(t).ConvertAll(m => $"{m.label} {Str.Num(m.value)}");
                c.ruleTag += " · AC " + string.Join(" + ", lines);
            }
            // the Wizard's armed Shield: only when +5 AC turns this hit into a miss
            if (c.Passed && c.outcome != "crit_success" && !IsProp(t) && ReactionReady(s, t, "shield_spell") && c.total - 5 < c.dc.Value)
            {
                sim.Emit(new Ev.ReactionUsed { entity = tId, reaction = "shield_spell", trigger = aId });
                sim.Emit(new Ev.ResourceSpent { entity = tId, kind = "reaction", amount = 1 });
                Abils.StartCooldown(sim, tId, "shield_spell");
                WardRecharge(sim, tId, true);
                Conditions.Add(sim, tId, "shielded", null, tId);
                c.modifiers.Add(new Mod("Shield spell (+5 AC, reaction)", -5));
                c.total -= 5;
                c.outcome = "failure";
            }
            sim.Emit(new Ev.CheckRolled { check = c });
            if (Conditions.Has(s.entities[aId], "inspired_help")) Conditions.Remove(sim, aId, "inspired_help");
            if (Conditions.Has(s.entities[tId], "guiding_light")) Conditions.Remove(sim, tId, "guiding_light");
            bool hit = c.Passed, crit = c.outcome == "crit_success";
            sim.Emit(new Ev.Attacked { attacker = aId, target = tId, hit = hit, crit = crit, ranged = p.ranged });
            if (wasHidden) sim.Emit(new Ev.HiddenChanged { entity = aId, hidden = false });
            int dealt = 0;
            bool silentKill = false;
            a = s.entities[aId];
            t = s.entities[tId];
            if (hit)
            {
                int amt = Stats.RollDice(sim.rng, p.weapon.damage, crit);
                var note = "";
                amt += HobbledBonus(a, t);
                if (o.extraDice != null) amt += Stats.RollDice(sim.rng, o.extraDice, crit);
                if (o.bonusDice != null)
                {
                    int b = Stats.RollDice(sim.rng, o.bonusDice, crit);
                    amt += b;
                    note = $"+{Str.Num(b)} {o.label ?? "bonus"}";
                }
                // Sneak Attack: once per turn, with advantage or a threatening ally (or a Gouge)
                if (!o.spell && a.classKit != null && a.classKit.abilities.Contains("sneak_attack") && !(s.turn.res.Get(aId)?.sneakUsed ?? false) && (p.adv == "adv" || p.flanked || o.forceSneak))
                {
                    int lv = a.classKit.level, n = lv >= 5 ? 3 : lv >= 3 ? 2 : 1;
                    int sa = Stats.RollDice(sim.rng, new Dice(n, 6), crit);
                    if (TalentRules.Has(a, "rog_em_2")) sa += Stats.RollDice(sim.rng, new Dice(1, 4), crit);
                    amt += sa;
                    AddNote(ref note, $"+{Str.Num(sa)} Sneak Attack ({Str.Num(n)}d6)");
                    if (lv >= 5 && targetUnaware) { silentKill = true; note += " · Throat-Slit"; }
                    sim.Emit(new Ev.TurnFlag { entity = aId, flag = "sneakUsed" });
                }
                // Guile: +1 (once a turn) for landing a blow with advantage or flanking
                if (a.classKit != null && a.classKit.pools.ContainsKey("guile") && !(s.turn.res.Get(aId)?.guileGained ?? false) && (p.adv == "adv" || p.flanked))
                {
                    PoolAdd(sim, aId, "guile", 1);
                    sim.Emit(new Ev.TurnFlag { entity = aId, flag = "guileGained" });
                }
                // the Fighter's Intercept: an ally next to the fighter is hit
                if (!IsProp(t))
                    foreach (var fid in s.entities.KeyList())
                    {
                        var f = s.entities[fid];
                        if (fid == tId || f.faction != t.faction || !Adjacent(s, f.pos, t.pos) || IsRanged(WeaponOf(f))) continue;
                        if (!ReactionReady(s, f, "intercept")) continue;
                        int cut = Stats.RollDice(sim.rng, new Dice(1, 8, Stats.Prof(f)));
                        if (TalentRules.Has(f, "ftr_ay_3")) cut += Stats.RollDice(sim.rng, new Dice(1, 6));
                        var fname = f.name;
                        sim.Emit(new Ev.ReactionUsed { entity = fid, reaction = "intercept", trigger = aId, target = tId });
                        sim.Emit(new Ev.ResourceSpent { entity = fid, kind = "reaction", amount = 1 });
                        Abils.StartCooldown(sim, fid, "intercept");
                        amt = Math.Max(0, amt - cut);
                        AddNote(ref note, $"−{Str.Num(cut)} Intercepted by {fname}");
                        break;
                    }
                // the Rogue's Uncanny Dodge (L5): halve the damage of a hit from an attacker it can see
                t = s.entities[tId];
                if (!IsProp(t) && amt > 1 && ReactionReady(s, t, "uncanny_dodge") && !s.entities[aId].hidden)
                {
                    sim.Emit(new Ev.ReactionUsed { entity = tId, reaction = "uncanny_dodge", trigger = aId });
                    sim.Emit(new Ev.ResourceSpent { entity = tId, kind = "reaction", amount = 1 });
                    AddNote(ref note, $"Uncanny Dodge halves {Str.Num(amt)} → {Str.Num(amt / 2)}");
                    amt /= 2;
                }
                dealt = DealDamage(sim, tId, amt, p.weapon.type ?? "bludgeoning", aId, new DamageOpts { crit = crit, note = note.Length > 0 ? note : null });
                // weapon riders: extra damage dice, a condition, an element on the target's tile
                var w = p.weapon;
                var tt = s.entities[tId];
                if (w.rider != null && !tt.dead && !IsProp(tt)) DealDamage(sim, tId, 0, w.rider.type, aId, new DamageOpts { dice = w.rider.dice, crit = crit, note = $"{w.label} ({w.rider.type})" });
                if (w.onHit != null && !s.entities[tId].dead && !IsProp(tt) && !Conditions.IsOut(s.entities[tId])) Conditions.Add(sim, tId, w.onHit.condition, w.onHit.turns, aId);
                if (w.element != null) Surfaces.ApplyElement(sim, new List<Tile> { tt.pos }, w.element, new ElementOpts { source = aId });
            }
            else if (!p.ranged && !IsProp(t) && !IsRanged(WeaponOf(t)) && ReactionReady(s, t, "riposte") && Adjacent(s, a.pos, t.pos) && !o.reaction)
            {
                // the Fighter's Riposte: a melee miss invites the counter
                sim.Emit(new Ev.ReactionUsed { entity = tId, reaction = "riposte", trigger = aId, target = aId });
                sim.Emit(new Ev.ResourceSpent { entity = tId, kind = "reaction", amount = 1 });
                Abils.StartCooldown(sim, tId, "riposte");
                WeaponAttack(sim, tId, aId, new AttackOpts
                {
                    reaction = true, costAction = false, bonusDice = new Dice(1, 8), extraDice = TalentRules.Has(s.entities[tId], "ftr_ay_3") ? new Dice(1, 6) : null,
                    label = "Riposte", ruleTag = "Riposte (reaction): weapon attack + 1d8",
                });
            }
            if (s.parley?.npcId == tId) sim.Emit(new Ev.ParleyEnded { npcId = tId, outcome = "interrupted", actor = aId });
            if (!tactical)
            {
                var struck = s.E(tId);
                if (struck != null && IsProp(struck))
                {
                    var alerted = Awareness.ProcessNoise(sim, struck.pos, 5, $"smashing {struck.name}", false, s.entities[aId].faction);
                    if (alerted.Count > 0) Turns.StartCombat(sim, $"{s.entities[aId].name} smashes {struck.name}", false);
                    return new AttackResult { ok = true, hit = hit, crit = crit, damage = dealt };
                }
                if (struck != null && !struck.dead && struck.faction == "neutral" && s.entities[aId].faction == "party" && s.grid.roomId != "t00_boar_and_bone")
                {
                    sim.Emit(new Ev.FactionChanged { entity = tId, faction = "hostile" });
                    sim.Emit(new Ev.AwarenessChanged { entity = tId, awareness = "ALERT", cause = "attacked" });
                }
                Turns.StartCombat(sim, $"{s.entities[aId].name} attacks", true);
                return new AttackResult { ok = true, hit = hit, crit = crit, damage = dealt };
            }
            bool killedQuietly = silentKill || (wasHidden && (p.ranged || p.weapon.light) && (s.E(tId)?.dead ?? false));
            var me = s.entities[aId];
            Awareness.ProcessNoise(sim, me.pos, killedQuietly ? 2 : 6, killedQuietly ? "a muffled strike" : "the clash of combat", true, me.faction);
            return new AttackResult { ok = true, hit = hit, crit = crit, damage = dealt };
        }

        /// <summary>An armed reaction its owner can use right now.</summary>
        public static bool ReactionReady(EngineState s, Entity e, string id)
        {
            var k = e.classKit;
            if (k == null || !k.abilities.Contains(id) || (k.reactionsArmed.TryGetValue(id, out var armed) && !armed)) return false;
            if (e.dead || Conditions.IsOut(e) || Conditions.Has(e, "stunned") || e.surprised || Conditions.Has(e, "shocked")) return false;
            if ((s.turn.res.Get(e.id)?.reaction ?? 1) < 1) return false;
            return Abils.CooldownLeft(e, id) == 0;
        }

        public static void PoolAdd(Sim sim, string id, string pool, int delta)
        {
            var p = sim.s.E(id)?.classKit?.pools.Get(pool);
            if (p == null) return;
            int cur = Math.Max(0, Math.Min(p.max, p.cur + delta));
            if (cur != p.cur) sim.Emit(new Ev.PoolSet { entity = id, pool = pool, cur = cur });
        }

        /// <summary>Arcane Ward regains 2 whenever its wizard casts a slotted spell.</summary>
        public static void WardRecharge(Sim sim, string id, bool reaction = false)
        {
            var e = sim.s.E(id);
            if (e?.classKit?.pools.Get("arcane_ward") != null)
                PoolAdd(sim, id, "arcane_ward", (TalentRules.Has(e, "wiz_ay_1") ? 3 : 2) + (reaction && TalentRules.Has(e, "wiz_ay_2") ? 4 : 0));
        }

        private static bool Burning(EngineState s, List<string> links)
        {
            foreach (var l in links)
            {
                var b = s.E(l);
                if (b != null && !b.dead && b.state != "broken" && b.state != "doused" && !b.lightOff) return true;
            }
            return false;
        }

        /// <summary>
        /// Deal damage of a type (rolled from `dice` if given, otherwise `amount`). Immunity -> 0, resistance -> half,
        /// vulnerability -> double; temp HP soaks first. Props take damage too (breaking, burning, exploding).
        /// </summary>
        public static int DealDamage(Sim sim, string id, int amount, string type, string source, DamageOpts o = null)
        {
            o = o ?? new DamageOpts();
            var s = sim.s;
            var e = s.E(id);
            if (e == null || e.dead) return 0;
            int raw = o.dice != null ? Stats.RollDice(sim.rng, o.dice, o.crit) : amount;
            if (IsProp(e)) return Props.Damage(sim, id, raw, type, source);
            if (Conditions.Has(e, "shade")) return 0;
            var note = o.note ?? "";
            if (e.immune != null && e.immune.Contains(type)) { raw = 0; AddNote(ref note, $"immune to {type}"); }
            else if (e.vulnerable != null && e.vulnerable.Contains(type)) { raw *= 2; AddNote(ref note, $"vulnerable to {type} (×2)"); }
            else if ((e.resist != null && e.resist.Contains(type)) || Equipment.Worn(e).Exists(i => i.resist != null && Array.IndexOf(i.resist, type) >= 0)) { raw /= 2; AddNote(ref note, $"resists {type} (½)"); }
            // Vaelen's Soul-Ward: while any linked brazier still burns, every damage type is halved
            if (raw > 0 && e.wardLinks != null && Burning(s, e.wardLinks)) { raw /= 2; AddNote(ref note, "Soul-Ward (a brazier still burns): ½"); }
            var ward = e.classKit?.pools.Get("arcane_ward");
            if (ward != null && ward.cur > 0 && raw > 0)
            {
                int soaked = Math.Min(ward.cur, raw);
                raw -= soaked;
                sim.Emit(new Ev.PoolSet { entity = id, pool = "arcane_ward", cur = ward.cur - soaked });
                AddNote(ref note, $"Arcane Ward soaks {Str.Num(soaked)}");
            }
            if (raw > 0 && s.parley?.npcId == id) sim.Emit(new Ev.ParleyEnded { npcId = id, outcome = "interrupted", actor = source });
            e = s.entities[id];
            int temp = Math.Min(e.tempHp ?? 0, raw), toHp = raw - temp;
            if (Conditions.Has(e, "downed"))
            {
                // hitting a downed hero: death-save failures instead of HP
                sim.Emit(new Ev.Damaged { entity = id, amount = 0, temp = 0, source = source, damageType = type, crit = o.crit, note = "downed: counts as a failed death save" });
                if (raw > 0)
                {
                    var ds = s.entities[id].deathSaves;
                    int pass = ds?.pass ?? 0, fail = (ds?.fail ?? 0) + (o.crit ? 2 : 1);
                    if (Conditions.Has(s.entities[id], "stabilized")) Conditions.Remove(sim, id, "stabilized");
                    sim.Emit(new Ev.DeathSave { entity = id, pass = pass, fail = fail });
                    if (fail >= 3) sim.Emit(new Ev.BecameShade { entity = id });
                }
                return raw;
            }
            sim.Emit(new Ev.Damaged { entity = id, amount = Math.Min(toHp, e.hp ?? toHp), temp = temp, source = source, damageType = type, crit = o.crit, note = note.Length > 0 ? note : null });
            var me = s.entities[id];
            if (me.concentratingOn != null && raw > 0) ConcentrationCheck(sim, id, raw);
            me = s.entities[id];
            if (me.hp != null && me.hp <= 0)
            {
                if (me.faction == "party")
                {
                    sim.Emit(new Ev.Downed { entity = id });
                    if (s.entities[id].hidden) sim.Emit(new Ev.HiddenChanged { entity = id, hidden = false });
                }
                else
                {
                    sim.Emit(new Ev.Died { entity = id, cause = $"{type} damage" });
                    me = s.entities[id];
                    if (me.faction == "hostile")
                    {
                        if (me.rank == "elite" || me.rank == "boss") Equipment.DropLoot(sim, me);
                        RewardKill(sim, source);
                    }
                    OnDeath(sim, id);
                    CheckCombatOver(sim);
                }
            }
            else
            {
                if (raw > 0 && (type == "fire" || type == "acid") && me.classKit != null && me.classKit.abilities.Contains("troll_regen"))
                    Conditions.Add(sim, id, "regen_suppressed", null, source);
                if (raw > 0 && Awareness.IsWatcher(me) && me.awareness != "ALERT")
                    sim.Emit(new Ev.AwarenessChanged { entity = id, awareness = "ALERT", cause = "took damage" });
            }
            return raw;
        }

        /// <summary>A disguised creature (the mimic) shows itself and wakes up.</summary>
        public static void RevealDisguised(Sim sim, string id, string by = null)
        {
            var e = sim.s.E(id);
            if (e == null || !e.disguised) return;
            sim.Emit(new Ev.Revealed { entity = id, by = by, name = e.archetype == "treasure_mimic" ? "Treasure Mimic" : e.name });
            if (sim.s.entities[id].awareness != "ALERT") sim.Emit(new Ev.AwarenessChanged { entity = id, awareness = "ALERT", cause = "disguise dropped" });
        }

        /// <summary>Talent: a kill feeds the Rogue's Guile and quickens the step.</summary>
        public static void RewardKill(Sim sim, string source)
        {
            if (!TalentRules.Has(sim.s.E(source), "rog_em_3")) return;
            PoolAdd(sim, source, "guile", 1);
            if (sim.s.turn.active == source) sim.Emit(new Ev.ResourceSpent { entity = source, kind = "move", amount = -2 });
        }

        /// <summary>Death throes: the Gloom-Wisp Lantern bursts, zapping its neighbours and electrifying water around it.</summary>
        private static void OnDeath(Sim sim, string id)
        {
            var s = sim.s;
            var e = s.entities[id];
            if (e.archetype != "gloom_wisp_lantern") return;
            var at = e.pos;
            var tiles = RadiusTiles(s, at, 1);
            foreach (var oid in s.entities.KeyList())
            {
                var o = s.E(oid);
                if (o == null || oid == id || !Entities.IsCreature(o) || o.dead || Conditions.Has(o, "shade") || Grid.Span(o.pos, at) > 1) continue;
                DealDamage(sim, oid, 0, "lightning", id, new DamageOpts { dice = new Dice(1, 4), note = "Gloom-Wisp death burst" });
            }
            Surfaces.ApplyElement(sim, tiles, "lightning", new ElementOpts { source = id });
        }

        /// <summary>Concentration: taking damage means a CON save, DC max(10, half the damage), or the spell ends.</summary>
        public static void ConcentrationCheck(Sim sim, string id, int dmg)
        {
            var e = sim.s.entities[id];
            var spell = e.concentratingOn;
            int dc = Math.Max(10, dmg / 2);
            if (e.dead || (e.hp ?? 1) <= 0) { EndConcentration(sim, id, "dropped"); return; }
            var c = Stats.D20Check(sim.rng, new CheckSpec
            {
                actor = id, kind = "save", what = "CON save (concentration)", mods = Stats.SaveMods(e, "CON", sim.s), adv = TalentRules.Has(e, "clr_ay_3") ? "adv" : "normal",
                dc = dc, ruleTag = $"Concentration: CON save DC {Str.Num(dc)} (half the damage, min 10) or {spell} ends",
            });
            sim.Emit(new Ev.CheckRolled { check = c });
            if (!c.Passed) EndConcentration(sim, id, "lost concentration");
        }

        public static void EndConcentration(Sim sim, string id, string cause)
        {
            var e = sim.s.E(id);
            if (e?.concentratingOn == null) return;
            var spell = e.concentratingOn;
            if (Conditions.Has(e, spell)) Conditions.Remove(sim, id, spell);
            sim.Emit(new Ev.Concentration { entity = id, ability = null, cause = cause });
        }

        public static int Heal(Sim sim, string id, int amount, string source)
        {
            var e = sim.s.E(id);
            if (e == null || e.dead || Conditions.Has(e, "shade")) return 0;
            int amt = Math.Max(0, Math.Min(amount, Trauma.Ceiling(e) - (e.hp ?? 0)));
            sim.Emit(new Ev.Healed { entity = id, amount = amt, source = source });
            return amt;
        }

        /// <summary>A healing draught mends Trauma first (its roll, or half the wounds if that is more), then heals into the room it made.</summary>
        public static void Draught(Sim sim, string id, int amount, string source)
        {
            var e = sim.s.E(id);
            if (e == null || e.dead || Conditions.Has(e, "shade")) return;
            int wounds = Trauma.Of(e);
            if (wounds > 0) sim.Emit(new Ev.TraumaSet { entity = id, trauma = Math.Max(0, wounds - Math.Max(amount, (wounds + 1) / 2)) });
            Heal(sim, id, amount, source);
        }

        /// <summary>The last hostile fell: combat ends on its own.</summary>
        public static void CheckCombatOver(Sim sim)
        {
            var s = sim.s;
            if (s.mode != "tactical") return;
            var fighting = new HashSet<string>(StringComparer.Ordinal);
            foreach (var i in s.initiative) fighting.Add(i.id);
            foreach (var e in s.entities.Values)
                if (e.faction == "hostile" && Entities.IsCreature(e) && !e.dead && (e.hp ?? 1) > 0 && (fighting.Contains(e.id) || e.awareness == "ALERT")) return;
            if (s.turn.active != null) sim.Emit(new Ev.TurnEnded { entity = s.turn.active });
            sim.Emit(new Ev.ModeChanged { mode = "free_roam" });
        }

        public static void ResolveAreaSaveEffect(Sim sim, AreaSaveEffect fx)
        {
            int RollArea() => Stats.RollDice(sim.rng, fx.damage) + (fx.extraDice != null ? Stats.RollDice(sim.rng, fx.extraDice) : 0);
            var s = sim.s;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in fx.tiles) keys.Add(Str.Key(t));
            bool Under(Entity e) => fx.round != null && !IsProp(e) ? Grid.Span(e.pos, fx.round.Value.at) <= fx.round.Value.r : Entities.Footprint(e).Exists(t => keys.Contains(Str.Key(t)));
            bool InArea(Entity e) => Under(e) && Entities.Footprint(e).Exists(t => Los.CanReach(s, fx.origin, t)); // walls stop a blast
            foreach (var id in s.entities.KeyList())
            {
                var e = s.E(id);
                if (e == null || !Entities.IsCreature(e) || e.dead || Conditions.Has(e, "shade") || !InArea(e)) continue;
                var src = s.E(fx.sourceId);
                if (fx.onlyEnemies && (src == null || e.faction == src.faction || e.faction == "neutral")) continue;
                if (fx.sculptFaction != null && e.faction == fx.sculptFaction) // Sculpt Spell: allies are shaped out of the blast
                {
                    if (fx.damage != null && fx.damageType != null && id != fx.sculptZeroId && fx.halfOnSave)
                    {
                        int half = RollArea() / 2;
                        if (half > 0) DealDamage(sim, id, half, fx.damageType, fx.sourceId, new DamageOpts { note = $"{fx.label} (sculpted: auto-save, half)" });
                    }
                    else sim.Emit(new Ev.Damaged { entity = id, amount = 0, temp = 0, source = fx.sourceId, damageType = fx.damageType, note = $"{fx.label}: sculpted out of the blast" });
                    continue;
                }
                var cover = fx.saveStat == "DEX" && !fx.ignoreCover ? CoverBetween(s, fx.origin, e.pos, id, fx.sourceId) : "none";
                var adv = Conditions.SelfAdv(e, "save", fx.saveStat);
                if (fx.undeadDis && e.undead) adv.dis.Add("undead against holy power");
                var mods = Stats.SaveMods(e, fx.saveStat, s, fx.onFailCondition == "prone");
                if (cover == "half") mods.Add(new Mod("Half cover (+2 DEX save)", 2));
                mods.AddRange(adv.Lines());
                var c = Stats.D20Check(sim.rng, new CheckSpec
                {
                    actor = id, kind = "save", what = $"{fx.saveStat} save", mods = mods, dc = fx.dc, adv = adv.Resolve(), targetId = fx.sourceId,
                    ruleTag = $"{fx.label}: {fx.saveStat} save{(fx.halfOnSave ? ", half damage on a success" : "")}",
                });
                sim.Emit(new Ev.CheckRolled { check = c });
                bool ok = c.Passed;
                if (fx.damage != null && fx.damageType != null && (!ok || fx.halfOnSave))
                {
                    int full = RollArea() * (fx.propMul > 0 && s.entities[id].tags.Contains("construct") ? fx.propMul : 1);
                    int amt = ok ? full / 2 : full;
                    if (amt > 0) DealDamage(sim, id, amt, fx.damageType, fx.sourceId, new DamageOpts { note = fx.label });
                }
                if (!ok && fx.slowOnFail && !s.entities[id].dead) Conditions.Add(sim, id, "slowed", 1, fx.sourceId);
                if (!ok && fx.onFailCondition != null && !s.entities[id].dead) Conditions.Add(sim, id, fx.onFailCondition, fx.onFailTurns, fx.sourceId);
            }
            // props caught in the blast (barrels, kegs, coffins, webs)
            if (fx.damage != null && fx.damageType != null)
                foreach (var id in s.entities.KeyList())
                {
                    var e = s.E(id);
                    if (e == null || !IsProp(e) || e.dead || e.state == "broken" || id == fx.sourceId || !InArea(e)) continue;
                    if (e.hp == null && !e.tags.Exists(t => t == "breakable" || t == "flammable" || t == "powder_keg")) continue;
                    DealDamage(sim, id, RollArea() * (fx.propMul > 0 ? fx.propMul : 1), fx.damageType, fx.sourceId);
                }
            if (fx.element != null) Surfaces.ApplyElement(sim, fx.tiles.FindAll(t => Los.CanReach(s, fx.origin, t)), fx.element, new ElementOpts { source = fx.sourceId, ignitePlain = fx.ignite });
            if (fx.noise > 0) Awareness.ProcessNoise(sim, fx.origin, fx.noise, fx.label);
        }

        public static List<Tile> RadiusTiles(EngineState s, Tile at, int r)
        {
            var res = new List<Tile>();
            var c = at.Cell;
            for (int y = (int)c.y - r; y <= c.y + r; y++)
                for (int x = (int)c.x - r; x <= c.x + r; x++)
                    if (Grid.Span(at, new Tile(x, y)) <= r && x >= 0 && y >= 0 && x < s.grid.w && y < s.grid.h && s.grid.cells[y * s.grid.w + x] != CellKind.Void)
                        res.Add(new Tile(x, y));
            return res;
        }
    }
}
