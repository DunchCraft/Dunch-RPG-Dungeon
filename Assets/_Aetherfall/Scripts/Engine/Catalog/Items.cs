// Weapons, armour, trinkets and consumables. The tables are built once and only ever read.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class Item
    {
        public string id, name, rarity, lore, slot, wardrobe;
        public string[] allowedClasses;
        /// <summary>heal, clarity or mend</summary>
        public string consumable;
        public bool twoHanded;
        public string mesh;
        public Weapon weapon;
        public int? acBase, maxDexBonus;
        public int acBonus, hpBonus, moveBonus, attackBonus, damageBonus, spellBonus, spellDcBonus, saveBonus;
        public SMap<int> skillBonuses;
        public string[] resist;
    }

    public static class Items
    {
        private static readonly string[] Martial = { "fighter", "cleric" };
        private static readonly string[] Casters = { "wizard", "cleric" };

        /// <summary>In the order they were authored; loot rolls index into this order.</summary>
        public static readonly IReadOnlyList<Item> All = BuildAll();
        private static readonly SMap<Item> ById = Index();

        public static Item Get(string id) => ById.Get(id);

        public static readonly string[] SampleLoot =
        {
            "shortbow", "light_crossbow", "hunters_bow", "sentinel_arbalest", "whisperstring", "reliquary_plate",
            "watch_helm", "veil", "warden_mail", "pickers", "stride", "heart", "signet", "girdle", "ashcrown_bone_greatsword",
            "fang", "crook", "knell", "bulwark", "healing_draught_item", "elixir_clarity", "scroll_arcane_mend",
        };

        /// <summary>A fresh copy of the starting equipment of a class.</summary>
        public static SMap<string> Starter(string classId)
        {
            var m = new SMap<string>();
            switch (classId)
            {
                case "fighter": m["main_hand"] = "longsword"; m["off_hand"] = "kite"; m["armor"] = "mail"; break;
                case "rogue": m["main_hand"] = "shortsword"; m["armor"] = "leather"; break;
                case "cleric": m["main_hand"] = "mace"; m["armor"] = "vestments"; break;
                case "wizard": m["main_hand"] = "staff"; m["armor"] = "robes"; break;
                default: throw new ArgumentException("unknown class " + classId);
            }
            return m;
        }

        private static SMap<Item> Index()
        {
            var m = new SMap<Item>();
            foreach (var i in All) m.Add(i.id, i);
            return m;
        }

        // Weapon entries carry intrinsic bonuses. The wielder supplies proficiency and ability.
        private static Item Blade(Item item, string label, string mesh, int sides, string type, string[] allowed, int plus = 0, bool light = false)
        {
            item.mesh = mesh;
            item.allowedClasses = allowed;
            item.weapon = new Weapon { label = label, bonus = plus, damage = new Dice(1, sides, plus), type = type, light = light };
            return item;
        }

        private static Item Bow(Item item, string label, string mesh, int sides, int range, int longRange, string[] allowed, int plus = 0)
        {
            item.twoHanded = true;
            item.mesh = mesh;
            item.allowedClasses = allowed;
            item.weapon = new Weapon { label = label, bonus = plus, damage = new Dice(1, sides, plus), type = "piercing", range = range, longRange = longRange };
            return item;
        }

        private static List<Item> BuildAll()
        {
            var list = new List<Item>();
            Item Add(string id, string name, string slot, string rarity, string lore)
            {
                var i = new Item { id = id, name = name, slot = slot, rarity = rarity, lore = lore };
                list.Add(i);
                return i;
            }
            SMap<int> Skill(string skill, int v) => new SMap<int> { { skill, v } };
            Item t;
            Blade(Add("longsword", "Longsword", "main_hand", "common", "A line of filed teeth marks the old guard oath."), "Longsword", "w_longsword", 8, "slashing", new[] { "fighter" });
            Blade(Add("shortsword", "Shortsword", "main_hand", "common", "A quiet blade in a felt sheath."), "Shortsword", "w_shortsword", 6, "piercing", new[] { "rogue" }, 0, true);
            Blade(Add("rapier", "Rapier", "main_hand", "common", "The point fits between two links of mail."), "Rapier", "w_rapier", 8, "piercing", new[] { "rogue" }, 0, true);
            Blade(Add("mace", "Mace", "main_hand", "common", "Each flange bears the name of a saint."), "Mace", "w_mace", 6, "bludgeoning", Martial);
            Blade(Add("staff", "Quarterstaff", "main_hand", "common", "A knot of grave oak crowns the shaft."), "Quarterstaff", "w_staff", 6, "bludgeoning", Casters);
            Bow(Add("shortbow", "Shortbow", "main_hand", "common", "Seasoned yew strung with waxed hemp."), "Shortbow", "w_bow", 6, 10, 24, new[] { "rogue", "fighter" });
            Bow(Add("light_crossbow", "Light Crossbow", "main_hand", "common", "An iron prod and a notched walnut stock from the border watch."), "Light Crossbow", "w_crossbow", 8, 10, 24, new[] { "fighter", "rogue", "cleric" });
            t = Add("kite", "Kite Shield", "off_hand", "common", "Pitch seals the old arrow holes."); t.acBonus = 2; t.mesh = "w_kiteshield"; t.allowedClasses = Martial;
            t = Add("mail", "Watch Mail", "armor", "common", "The links smell of lamp oil."); t.acBase = 15; t.maxDexBonus = 0; t.allowedClasses = new[] { "fighter" };
            t = Add("vestments", "Sanctum Mail", "armor", "common", "Blessed chain links worn beneath a chapel surcoat."); t.acBase = 16; t.maxDexBonus = 0; t.allowedClasses = new[] { "cleric" };
            t = Add("reliquary_plate", "Reliquary Plate", "armor", "rare", "Chapel bells are worked into the breastplate."); t.wardrobe = "vestments"; t.acBase = 18; t.maxDexBonus = 0; t.allowedClasses = Martial;
            t = Add("leather", "Black Leather", "armor", "common", "Waxed against cellar damp."); t.acBase = 11; t.maxDexBonus = 3; t.allowedClasses = new[] { "rogue" };
            t = Add("studded", "Studded Leather", "armor", "common", "Each black stud hides a nail of silver."); t.acBase = 12; t.maxDexBonus = 3; t.allowedClasses = new[] { "rogue" };
            t = Add("robes", "Scribe Robes", "armor", "common", "The cuffs are singed with tiny runes."); t.acBase = 10; t.allowedClasses = new[] { "wizard" };
            t = Add("watch_helm", "Helm of Vigil", "helm", "uncommon", "The last sentry left his dreams in the lining."); t.skillBonuses = Skill("perception", 2);
            t = Add("bone_crown", "Crown of Silence", "helm", "very_rare", "The whispers stop when the teeth touch your brow."); t.saveBonus = 1; t.resist = new[] { "necrotic" };
            t = Add("veil", "Veil of Soot", "cloak", "uncommon", "Ash swallows the sound of each breath."); t.skillBonuses = Skill("stealth", 2);
            t = Add("mantle", "Glass Mantle", "cloak", "rare", "A broken window still holds the winter at bay."); t.acBonus = 1; t.resist = new[] { "cold" };
            t = Add("warden_mail", "Warden Mail", "armor", "rare", "Cinder-black scales turn aside the pyre."); t.acBase = 17; t.maxDexBonus = 1; t.allowedClasses = Martial; t.resist = new[] { "fire" };
            t = Add("spectral_silk", "Spectral Silk", "armor", "very_rare", "A shroud unspooled from the loom of a ghost."); t.acBase = 13; t.spellBonus = 1; t.allowedClasses = new[] { "wizard", "rogue" };
            t = Add("pickers", "Locksmith Gloves", "gloves", "uncommon", "A dead thief guides the smallest finger."); t.skillBonuses = Skill("sleight_of_hand", 2);
            t = Add("iron_grip", "Gauntlets of the Headsman", "gloves", "rare", "The condemned still feel their grip."); t.damageBonus = 2;
            t = Add("stride", "Pilgrim Boots", "boots", "uncommon", "The soles remember a road under the earth."); t.moveBonus = 1;
            t = Add("shade_steps", "Shade Steps", "boots", "rare", "Your shadow arrives before you do."); t.moveBonus = 2; t.skillBonuses = Skill("acrobatics", 1);
            t = Add("heart", "Ember Heart", "amulet", "uncommon", "A coal beats against your ribs."); t.hpBonus = 4;
            t = Add("relic", "Saint’s Last Breath", "amulet", "very_rare", "The crystal clouds whenever a prayer is answered."); t.spellDcBonus = 2; t.allowedClasses = Casters;
            t = Add("signet", "Duelist Signet", "ring", "rare", "Its seal shows a blade piercing a closed eye."); t.attackBonus = 1;
            t = Add("hush", "Ring of Quiet Bells", "ring", "uncommon", "No funeral bell can toll for its bearer."); t.saveBonus = 1;
            t = Add("sash", "Gravekeeper Sash", "belt", "uncommon", "The knot tightens at the scent of venom."); t.resist = new[] { "poison" }; t.hpBonus = 2;
            t = Add("girdle", "Girdle of Nine Lives", "belt", "very_rare", "Only one of its nine buckles has rusted shut."); t.hpBonus = 8;
            Blade(Add("dawn", "Dawnsteel", "main_hand", "rare", "The edge catches a sunrise long buried."), "Dawnsteel", "w_longsword_ornate", 8, "slashing", new[] { "fighter" }, 1);
            t = Blade(Add("ashcrown_bone_greatsword", "Ashcrown Bone-Greatsword", "main_hand", "very_rare", "The Warden carved this blade from the spine of his first king."), "Ashcrown Bone-Greatsword", "w_greatsword_bone", 12, "slashing", new[] { "fighter" }, 2); t.twoHanded = true;
            Blade(Add("fang", "Widow Fang", "main_hand", "rare", "The widow took her vengeance before the wake."), "Widow Fang", "w_dagger_obsidian", 6, "piercing", new[] { "rogue" }, 2, true);
            Blade(Add("thorn", "Thorn of Night", "main_hand", "very_rare", "A black rose blooms along the fuller."), "Thorn of Night", "w_rapier_obsidian", 8, "piercing", new[] { "rogue" }, 2, true);
            Bow(Add("hunters_bow", "Crowwatch Recurve", "main_hand", "uncommon", "Horn-backed limbs recurved for the ridge wind."), "Crowwatch Recurve", "w_bow_ornate", 6, 12, 28, new[] { "rogue", "fighter" }, 1);
            Bow(Add("sentinel_arbalest", "Watchman’s Arbalest", "main_hand", "rare", "Stamped with the Highcairn gate-mark and wound on a steel ratchet."), "Watchman’s Arbalest", "w_crossbow_ornate", 8, 12, 28, new[] { "fighter", "rogue", "cleric" }, 1);
            t = Bow(Add("whisperstring", "Whisperstring", "main_hand", "very_rare", "Spider-silk cord draws without a creak in the dark."), "Whisperstring", "w_longbow_ornate", 8, 12, 30, new[] { "rogue", "fighter" }, 2); t.skillBonuses = Skill("stealth", 1);
            t = Blade(Add("crook", "Shepherd’s Crook", "main_hand", "rare", "It gathers lost spirits to the flock."), "Shepherd’s Crook", "w_staff_ornate", 6, "bludgeoning", Casters, 1); t.spellBonus = 1; t.spellDcBonus = 1; t.twoHanded = true;
            Blade(Add("knell", "Last Knell", "main_hand", "uncommon", "A chapel bell cast into a weapon."), "Last Knell", "w_mace_ornate", 8, "bludgeoning", Martial, 1);
            t = Add("bulwark", "Crypt Bulwark", "off_hand", "rare", "The names of the fallen line its rim."); t.acBonus = 3; t.mesh = "w_kiteshield_bone"; t.allowedClasses = Martial;
            t = Add("ember_guard", "Ember Guard", "off_hand", "uncommon", "Sparks die against the hammered bronze."); t.acBonus = 2; t.mesh = "w_roundshield_ornate"; t.allowedClasses = Martial; t.resist = new[] { "fire" };
            t = Add("healing_draught_item", "Healing Draught", null, "uncommon", "Red as the berries that grow on graves. Restores 2d4 + 2 HP."); t.consumable = "heal";
            t = Add("elixir_clarity", "Elixir of Clarity", null, "rare", "Distilled moonlight clears blindness, fear and poison."); t.consumable = "clarity";
            t = Add("scroll_arcane_mend", "Scroll of Arcane Mend", null, "rare", "Silver script stitches a barrier of 8 temporary HP."); t.consumable = "mend";
            return list;
        }
    }
}
