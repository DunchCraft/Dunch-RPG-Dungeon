// Ability scores, skills, passives and the structured "Why?" check record. Pure and deterministic.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class CheckSpec
    {
        public string actor, kind, what, targetId, adv, ruleTag;
        public List<Mod> mods;
        public int? dc;
        public bool partial;
    }

    public static class Stats
    {
        public static string SkillAbility(string skill)
        {
            switch (skill)
            {
                case "perception": return "WIS";
                case "stealth": return "DEX";
                case "athletics": return "STR";
                case "acrobatics": return "DEX";
                case "investigation": return "INT";
                case "insight": return "WIS";
                case "sleight_of_hand": return "DEX";
                case "medicine": return "WIS";
                case "persuasion": return "CHA";
                case "deception": return "CHA";
                case "intimidation": return "CHA";
                default: throw new ArgumentException("unknown skill " + skill);
            }
        }

        private static readonly Abilities Default = new Abilities();
        public static int AbilityMod(int score) => (int)Math.Floor((score - 10) / 2.0);
        public static Abilities Of(Entity e) => e.stats ?? Default;
        public static int Mod(Entity e, string ability) => AbilityMod(Of(e)[ability]);
        public static int Prof(Entity e) => e.profBonus ?? 2;
        private static bool Aegis(Entity e) => TalentRules.Has(e, "wiz_ay_3") && (e.classKit?.pools.Get("arcane_ward")?.cur ?? 0) > 0;

        public static List<Mod> AcMods(Entity e)
        {
            int dex = Mod(e, "DEX");
            var armor = Items.Get(e.equipped?.Get("armor"));
            var list = new List<Mod>();
            if (e.equipped != null)
            {
                list.Add(new Mod(armor?.name ?? "Unarmored", armor?.acBase ?? 10));
                list.Add(new Mod("DEX", Math.Min(dex, armor?.maxDexBonus ?? dex)));
                foreach (var item in Equipment.Worn(e))
                    if (item.acBonus != 0) list.Add(new Mod(item.name, item.acBonus));
            }
            else list.Add(new Mod("Base AC", e.ac ?? 10 + dex));
            if (TalentRules.Has(e, "ftr_ay_1")) list.Add(new Mod("Shield Discipline", 1));
            if (Aegis(e)) list.Add(new Mod("Spellbreaker Aegis", 1));
            return list;
        }
        public static int Ac(Entity e) => Sum(AcMods(e));
        public static int Sum(List<Mod> mods)
        {
            int n = 0;
            foreach (var m in mods) n += m.value;
            return n;
        }
        public static int EffectiveMove(Entity e) => (e.move ?? 6) + Equipment.Bonus(e, i => i.moveBonus) + (TalentRules.Has(e, "ftr_am_1") ? 1 : 0);
        public static int Focus(Entity e) => TalentRules.Has(e, "wiz_em_2") || TalentRules.Has(e, "clr_am_2") ? 1 : 0;

        /// <summary>Signed modifier lines for a skill check, e.g. DEX +3, Proficiency +2.</summary>
        public static List<Mod> SkillMods(Entity e, string skill)
        {
            var ab = SkillAbility(skill);
            var list = new List<Mod> { new Mod(ab, Mod(e, ab)) };
            if (TalentRules.Has(e, "rog_ay_1") && (skill == "stealth" || skill == "sleight_of_hand")) list.Add(new Mod("Velvet Tread", 2));
            if (TalentRules.Has(e, "clr_ay_1") && (skill == "insight" || skill == "perception")) list.Add(new Mod("Vigilant Shepherd", 2));
            foreach (var i in Equipment.Worn(e))
            {
                int b = i.skillBonuses?.Get(skill) ?? 0;
                if (b != 0) list.Add(new Mod(i.name, b));
            }
            var p = e.skills?.Get(skill);
            if (p != null) list.Add(new Mod(p == "expert" ? "Expertise" : "Proficiency", Prof(e) * (p == "expert" ? 2 : 1)));
            return list;
        }
        public static int SkillBonus(Entity e, string skill) => Sum(SkillMods(e, skill));
        public static int Passive(Entity e, string skill) => 10 + SkillBonus(e, skill);

        public static List<Mod> SaveMods(Entity e, string ab, EngineState s = null, bool forced = false)
        {
            var list = new List<Mod> { new Mod(ab, Mod(e, ab)) };
            if (ab == "DEX" && TalentRules.Has(e, "rog_ay_3")) list.Add(new Mod("Ghostly Evasion", 2));
            if (forced && (ab == "STR" || ab == "DEX") && TalentRules.Has(e, "ftr_am_1")) list.Add(new Mod("Iron Marching", 2));
            if (Aegis(e)) list.Add(new Mod("Spellbreaker Aegis", 2));
            foreach (var i in Equipment.Worn(e))
                if (i.saveBonus != 0) list.Add(new Mod(i.name, i.saveBonus));
            if (e.faction == "party" && s != null)
                foreach (var c in s.entities.Values)
                    if (c.faction == "party" && !c.dead && (c.hp ?? 0) > 0 && TalentRules.Has(c, "clr_em_3") && Grid.Span(c.pos, e.pos) <= 3)
                    {
                        list.Add(new Mod("Sanctuary Aura", 1));
                        break;
                    }
            if (e.saves != null && e.saves.Contains(ab)) list.Add(new Mod("Proficiency", Prof(e)));
            return list;
        }

        /// <summary>Roll a d20 test with advantage or disadvantage, returning the full breakdown.</summary>
        public static CheckResult D20Check(RngState rng, CheckSpec o)
        {
            var adv = o.adv ?? "normal";
            int a = Rng.RollDie(rng, 20);
            int b = adv == "normal" ? a : Rng.RollDie(rng, 20);
            int die = adv == "adv" ? Math.Max(a, b) : adv == "dis" ? Math.Min(a, b) : a;
            int total = die + Sum(o.mods);
            var outcome = "info";
            if (o.dc != null)
            {
                if (o.kind == "attack" && die == 20) outcome = "crit_success";
                else if (o.kind == "attack" && die == 1) outcome = "crit_failure";
                else if (total >= o.dc) outcome = "success";
                else if (o.partial && total >= o.dc - 2) outcome = "partial_cost";
                else outcome = "failure";
            }
            return new CheckResult
            {
                actor = o.actor, kind = o.kind, skillOrSave = o.what, die = die, dice = adv == "normal" ? null : new[] { a, b }, modifiers = o.mods, total = total,
                dc = o.dc, targetId = o.targetId, advantage = adv, outcome = outcome, ruleTag = o.ruleTag,
            };
        }

        public static int RollDice(RngState rng, Dice d, bool crit = false)
        {
            int t = d.bonus, n = d.count * (crit ? 2 : 1);
            for (int i = 0; i < n; i++) t += Rng.RollDie(rng, d.sides);
            return Math.Max(0, t);
        }

        /// <summary>One line for logs: "d20 13 + DEX +3 + Proficiency +2 = 18 vs DC 14".</summary>
        public static string Describe(CheckResult c)
        {
            var parts = new List<string>();
            foreach (var m in c.modifiers)
                if (m.value != 0) parts.Add($"{m.label} {(m.value >= 0 ? "+" : "−")}{Str.Num(Math.Abs(m.value))}");
            var mods = string.Join(" + ", parts);
            var die = c.kind == "passive" ? "base 10" : $"d20 {Str.Num(c.die)}{(c.dice != null ? $" ({(c.advantage == "adv" ? "adv" : "dis")} {Str.Num(c.dice[0])}/{Str.Num(c.dice[1])})" : "")}";
            var vs = c.dc != null ? $" vs {(c.kind == "attack" ? "AC" : "DC")} {Str.Num(c.dc.Value)}" : "";
            return $"{die}{(mods.Length > 0 ? " + " + mods : "")} = {Str.Num(c.total)}{vs}";
        }
    }
}
