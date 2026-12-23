// The four class kits: stats, pools and ability lists, and what each gains at levels 2 to 5.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Classes
    {
        public static readonly string[] Ids = { "fighter", "rogue", "wizard", "cleric" };

        public static string Name(string cls) => cls == "fighter" ? "Fighter" : cls == "rogue" ? "Rogue" : cls == "cleric" ? "Cleric" : "Wizard";
        public static int HitDie(string cls) => cls == "fighter" ? 10 : cls == "wizard" ? 6 : 8;
        public static string Stunt(string cls) => cls == "fighter" ? "disarm" : cls == "rogue" ? "sneak" : cls == "cleric" ? "sanctify" : "analyze";
        public static string Primary(string cls) => cls == "fighter" ? "STR" : cls == "rogue" ? "DEX" : cls == "cleric" ? "WIS" : "INT";
        public static int ProfFor(int level) => level >= 5 ? 3 : 2;
        public static int SneakDice(int level) => level >= 5 ? 3 : level >= 3 ? 2 : 1;
        /// <summary>cantrips double their dice at level 5</summary>
        public static int CantripDice(int level) => level >= 5 ? 2 : 1;

        /// <summary>full-caster spell slots by level (Cleric and Wizard)</summary>
        public static int[] Slots(int level)
        {
            switch (level)
            {
                case 1: return new[] { 2, 0, 0 };
                case 2: return new[] { 3, 0, 0 };
                case 3: return new[] { 4, 2, 0 };
                case 4: return new[] { 4, 3, 0 };
                default: return new[] { 4, 3, 2 };
            }
        }

        private static SMap<Pool> Pools(string cls)
        {
            var m = new SMap<Pool>();
            switch (cls)
            {
                case "fighter": m["maneuver_dice"] = new Pool(4, 4, "short_rest", 8); m["second_wind"] = new Pool(1, 1, "short_rest"); break;
                case "rogue": m["guile"] = new Pool(1, 3, "encounter"); break;
                case "cleric": m["faith"] = new Pool(2, 2, "short_rest"); m["slots_1"] = new Pool(2, 2, "long_rest"); break;
                case "wizard": m["slots_1"] = new Pool(2, 2, "long_rest"); m["arcane_recovery"] = new Pool(1, 1, "short_rest"); m["arcane_ward"] = new Pool(5, 5, "long_rest"); break;
                default: throw new ArgumentException("unknown class " + cls);
            }
            return m;
        }

        private static List<string> Abilities(string cls)
        {
            switch (cls)
            {
                case "fighter": return new List<string> { "maneuver_trip", "maneuver_push", "second_wind", "riposte", "intercept" };
                case "rogue": return new List<string> { "sneak_attack", "ruthless_gouge", "cunning_dash", "cunning_disengage", "cunning_hide", "smoke_bomb_rogue", "caltrops" };
                case "cleric": return new List<string> { "sacred_flame", "guiding_bolt", "healing_word", "cd_radiance", "cd_rebuke", "guidance" };
                default: return new List<string> { "fire_bolt", "ray_of_frost", "shocking_grasp", "magic_missile", "grease", "arcane_recovery", "shield_spell", "arcane_ward" };
            }
        }

        private static string[] Reactions(string cls) =>
            cls == "fighter" ? new[] { "riposte", "intercept" } : cls == "cleric" ? new[] { "guidance" } : cls == "wizard" ? new[] { "shield_spell" } : Array.Empty<string>();

        private static string[] Unlocks(string cls, int level)
        {
            if (level == 3) return cls == "fighter" ? new[] { "action_surge" } : cls == "rogue" ? new[] { "shadowstep" } : cls == "cleric" ? new[] { "aid", "spiritual_weapon" } : new[] { "misty_step", "shatter" };
            if (level == 5) return cls == "fighter" ? new[] { "extra_attack" } : cls == "rogue" ? new[] { "uncanny_dodge" } : cls == "cleric" ? new[] { "spirit_guardians" } : new[] { "fireball", "counterspell" };
            return Array.Empty<string>();
        }

        public static ClassKit KitFor(string id, int level = 1)
        {
            int L = Math.Max(1, Math.Min(5, level));
            var pools = Pools(id);
            var abilities = Abilities(id);
            var reactions = new List<string>(Reactions(id));
            for (int l = 2; l <= L; l++)
                foreach (var a in Unlocks(id, l))
                {
                    abilities.Add(a);
                    if (a == "uncanny_dodge" || a == "counterspell") reactions.Add(a);
                }
            if (id == "cleric" || id == "wizard")
            {
                var s = Slots(L);
                pools["slots_1"] = new Pool(s[0], s[0], "long_rest");
                if (s[1] != 0) pools["slots_2"] = new Pool(s[1], s[1], "long_rest");
                if (s[2] != 0) pools["slots_3"] = new Pool(s[2], s[2], "long_rest");
            }
            if (id == "fighter" && L >= 3) pools["action_surge"] = new Pool(1, 1, "short_rest");
            // the level 5 Rogue's Guile pool grows to 4 and starts each fight one higher
            if (id == "rogue" && L >= 5) pools["guile"] = new Pool(1, 4, "encounter");
            var kit = new ClassKit { classId = id, level = L, hitDie = HitDie(id), pools = pools, abilities = abilities };
            foreach (var r in reactions) kit.reactionsArmed[r] = true;
            return kit;
        }
    }
}
