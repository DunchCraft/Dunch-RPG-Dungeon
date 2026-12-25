// The talent trees: three branches of three tiers for each class. Generated from the reference table.
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class Talent
    {
        public string id, classId, branch, tree, name, description;
        public int tier;
        public Talent(string id, string classId, string branch, string tree, int tier, string name, string description)
        {
            this.id = id; this.classId = classId; this.branch = branch; this.tree = tree; this.tier = tier; this.name = name; this.description = description;
        }
    }

    public static class Talents
    {
        public static readonly IReadOnlyList<Talent> All = new List<Talent>
        {
            new Talent("ftr_em_1", "fighter", "emerald", "Weaponmaster", 1, "Keen Edge", "+1 to weapon attack rolls."),
            new Talent("ftr_em_2", "fighter", "emerald", "Weaponmaster", 2, "Brutal Follow-Through", "+2 weapon damage and weapon attacks critically hit on natural 19–20."),
            new Talent("ftr_em_3", "fighter", "emerald", "Weaponmaster", 3, "Relentless Surge", "Using Action Surge also grants +2 movement this turn and 5 temporary HP."),
            new Talent("ftr_am_1", "fighter", "amber", "Tactician", 1, "Iron Marching", "+1 base movement speed (move + 1) and +2 to STR/DEX saves against shove or prone effects."),
            new Talent("ftr_am_2", "fighter", "amber", "Tactician", 2, "Crushing Maneuvers", "Precision Trip and Driving Push save DCs increase by +2 and deal +1d4 bonus weapon damage."),
            new Talent("ftr_am_3", "fighter", "amber", "Tactician", 3, "Commander's Opening", "Hitting a hostile with a maneuver applies guiding_light (the next attack against that target has Advantage.)."),
            new Talent("ftr_ay_1", "fighter", "amethyst", "Bulwark", 1, "Shield Discipline", "+1 AC."),
            new Talent("ftr_ay_2", "fighter", "amethyst", "Bulwark", 2, "Stalwart Wind", "Second Wind heals +1d6 extra HP and grants 4 temporary HP."),
            new Talent("ftr_ay_3", "fighter", "amethyst", "Bulwark", 3, "Vanguard Reflex", "Precision Trip, Driving Push, Riposte and Intercept cool down 1 turn sooner, and Riposte / Intercept add +1d6 extra damage / damage reduction."),
            new Talent("rog_em_1", "rogue", "emerald", "Cutthroat", 1, "Opportune Precision", "+1 to attack rolls against any wounded foe (hp < maxHp) or when attacking with Advantage."),
            new Talent("rog_em_2", "rogue", "emerald", "Cutthroat", 2, "Vicious Artery", "Sneak Attack deals +1d4 extra damage (and Ruthless Gouge bleed deals +1 damage per tick)."),
            new Talent("rog_em_3", "rogue", "emerald", "Cutthroat", 3, "Executioner's Tempo", "Reducing a hostile to 0 HP refunds 1 Guile (up to max) and grants +2 movement on the current turn."),
            new Talent("rog_am_1", "rogue", "amber", "Saboteur", 1, "Long-Fuse Rigging", "+2 tile throw/cast range on flasks, Scatter Caltrops, and Shadow Smoke."),
            new Talent("rog_am_2", "rogue", "amber", "Saboteur", 2, "Barbed & Volatile", "Thrown damaging flasks deal +1d4 damage and Scatter Caltrops deals +2 piercing damage."),
            new Talent("rog_am_3", "rogue", "amber", "Saboteur", 3, "Prey on the Hobbled", "Attacks against targets affected by crippled, chilled, poisoned, burning, bleeding, or prone gain +2 to hit and +2 damage."),
            new Talent("rog_ay_1", "rogue", "amethyst", "Phantom", 1, "Velvet Tread", "+2 to Stealth and Sleight of Hand checks."),
            new Talent("rog_ay_2", "rogue", "amethyst", "Phantom", 2, "Umbral Poise", "Using Shadowstep or Cunning Hide grants 4 temporary HP"),
            new Talent("rog_ay_3", "rogue", "amethyst", "Phantom", 3, "Ghostly Evasion", "+1 max guile and +2 to DEX saving throws."),
            new Talent("clr_em_1", "cleric", "emerald", "Life-Warden", 1, "Blessed Hands", "Healing Word, Aid, and Channel Divinity: Radiance heal +2 additional HP."),
            new Talent("clr_em_2", "cleric", "emerald", "Life-Warden", 2, "Aegis of Grace", "Healing Word also grants 3 temporary HP to the healed ally (Aid grants +3 extra temp HP)."),
            new Talent("clr_em_3", "cleric", "emerald", "Life-Warden", 3, "Sanctuary Aura", "Living party allies within 3 tiles of the Cleric (including self) gain +1 to all saving throws."),
            new Talent("clr_am_1", "cleric", "amber", "Radiant Judge", 1, "Searing Radiance", "Sacred Flame and Guiding Bolt deal +2 radiant damage."),
            new Talent("clr_am_2", "cleric", "amber", "Radiant Judge", 2, "Sanctified Focus", "+1 to Cleric Spell Attack rolls and +1 to Cleric Spell Save DCs."),
            new Talent("clr_am_3", "cleric", "amber", "Radiant Judge", 3, "Wrath of Dawn", "Channel Divinity: Rebuke and Spirit Guardians deal +1d6 additional radiant damage."),
            new Talent("clr_ay_1", "cleric", "amethyst", "Twilight Shepherd", 1, "Vigilant Shepherd", "+2 Initiative and +2 to Insight and Perception checks."),
            new Talent("clr_ay_2", "cleric", "amethyst", "Twilight Shepherd", 2, "Empowered Spectral Mace", "Spiritual Weapon gains +2 to attack rolls and +2 force damage."),
            new Talent("clr_ay_3", "cleric", "amethyst", "Twilight Shepherd", 3, "Unbreakable Vow", "Both Channel Divinities cool down 1 turn sooner, and Advantage on CON saves to maintain Concentration."),
            new Talent("wiz_em_1", "wizard", "emerald", "Evoker", 1, "Elemental Potency", "Fire Bolt, Ray of Frost, and Shocking Grasp deal +2 damage."),
            new Talent("wiz_em_2", "wizard", "emerald", "Evoker", 2, "Arcane Acuity", "+1 to Wizard Spell Attack rolls and +1 to Wizard Spell Save DCs."),
            new Talent("wiz_em_3", "wizard", "emerald", "Evoker", 3, "Overchannel Blast", "Shatter and Fireball deal +1d6 extra damage."),
            new Talent("wiz_am_1", "wizard", "amber", "Sculptor", 1, "Volatile Slick", "Grease save DC increases by +2, and creatures failing the save also take -1 speed (slowed 1 turn)."),
            new Talent("wiz_am_2", "wizard", "amber", "Sculptor", 2, "Fourth Dart / Force Amplification", "Magic Missile deals +1 force damage per dart (1d4+2 each)."),
            new Talent("wiz_am_3", "wizard", "amber", "Sculptor", 3, "Dimensional Slip", "Misty Step range increases by +2 tiles (8 tiles) and grants 4 temporary HP on arrival."),
            new Talent("wiz_ay_1", "wizard", "amethyst", "Abjurer", 1, "Reinforced Ward", "Arcane Ward maximum and current pool increase by +4, and levelled spells recharge +3 ward instead of +2."),
            new Talent("wiz_ay_2", "wizard", "amethyst", "Abjurer", 2, "Counter-Resonance", "Casting Shield or Counterspell recharges Arcane Ward by +4 (on top of the usual recharge)."),
            new Talent("wiz_ay_3", "wizard", "amethyst", "Abjurer", 3, "Spellbreaker Aegis", "+1 AC and +2 to saving throws while Arcane Ward has at least 1 point remaining."),
        };
        private static readonly SMap<Talent> ById = Index();
        private static SMap<Talent> Index()
        {
            var m = new SMap<Talent>();
            foreach (var t in All) m.Add(t.id, t);
            return m;
        }
        public static Talent Get(string id) => ById.Get(id);
        public static int PointsForLevel(int level) => System.Math.Max(0, System.Math.Min(5, level) - 1);
    }
}
