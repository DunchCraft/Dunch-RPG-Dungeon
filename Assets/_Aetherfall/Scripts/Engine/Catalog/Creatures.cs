// The Act I party and the enemy bestiary: ten archetypes, the plain skeleton guards and the boss.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class VaelenLine
    {
        public int hp = 85, ac = 17, hit = 8;
        public Dice Sword => new Dice(2, 8, 6);
        public Dice Rider => new Dice(2, 6);
    }

    public static class Creatures
    {
        private static Entity Base(string id, string name, string asset, Tile pos)
        {
            var cls = name.ToLowerInvariant();
            var equipped = Items.Starter(cls);
            return new Entity
            {
                id = id, kind = "pc", name = name, talents = new List<string>(), equipped = equipped, gear = Equipment.GearFor(equipped), asset = asset,
                faction = "party", pos = pos, size = new Size(), facing = 0, blocks = true, opaque = false, move = 6, classKit = Classes.KitFor(cls),
            };
        }

        private static SMap<string> Skills(params string[] pairs)
        {
            var m = new SMap<string>();
            for (int i = 0; i < pairs.Length; i += 2) m[pairs[i]] = pairs[i + 1];
            return m;
        }
        private static List<string> L(params string[] items) => new List<string>(items);

        /// <summary>A level 1 party member.</summary>
        public static Entity Pc(string cls, Tile pos, string id = null)
        {
            id = id ?? cls;
            Entity e;
            switch (cls)
            {
                case "fighter":
                    e = Base(id, "Fighter", "pc_fighter", pos);
                    e.hp = 12; e.maxHp = 12; e.ac = 17; e.stats = new Abilities(16, 12, 15, 10, 12, 10); e.saves = L("STR", "CON");
                    e.skills = Skills("intimidation", "prof", "athletics", "prof", "perception", "prof");
                    e.attack = new Weapon { label = "Longsword", bonus = 5, damage = new Dice(1, 8, 3), type = "slashing" };
                    e.light = new LightSpec(4, 8);
                    break;
                case "rogue":
                    e = Base(id, "Rogue", "pc_rogue", pos);
                    e.hp = 9; e.maxHp = 9; e.ac = 14; e.darkvision = 12; e.stats = new Abilities(10, 16, 12, 12, 13, 12); e.saves = L("DEX", "INT");
                    e.skills = Skills("deception", "prof", "persuasion", "prof", "stealth", "expert", "perception", "expert", "acrobatics", "prof", "sleight_of_hand", "prof", "investigation", "prof");
                    e.attack = new Weapon { label = "Shortsword", bonus = 5, damage = new Dice(1, 6, 3), type = "piercing", light = true };
                    break;
                case "wizard":
                    e = Base(id, "Wizard", "pc_wizard", pos);
                    e.hp = 7; e.maxHp = 7; e.ac = 12; e.darkvision = 12; e.stats = new Abilities(8, 14, 13, 16, 12, 10); e.saves = L("INT", "WIS");
                    e.skills = Skills("investigation", "prof", "perception", "prof");
                    e.attack = new Weapon { label = "Quarterstaff", bonus = 1, damage = new Dice(1, 6, -1), type = "bludgeoning" };
                    break;
                case "cleric":
                    e = Base(id, "Cleric", "pc_cleric", pos);
                    e.hp = 10; e.maxHp = 10; e.ac = 16; e.darkvision = 12; e.stats = new Abilities(14, 10, 14, 10, 16, 12); e.saves = L("WIS", "CHA");
                    e.skills = Skills("persuasion", "prof", "insight", "prof", "medicine", "prof");
                    e.attack = new Weapon { label = "Mace", bonus = 4, damage = new Dice(1, 6, 2), type = "bludgeoning" };
                    break;
                default: throw new ArgumentException("unknown class " + cls);
            }
            return e;
        }

        public static Entity Skeleton(string id, Tile pos, bool archer = false, int facing = 4) => new Entity
        {
            id = id, kind = "monster", name = archer ? "Skeleton Archer" : "Skeleton", asset = archer ? "en_skeleton_archer" : "en_skeleton_warrior", faction = "hostile",
            pos = pos, facing = facing, blocks = true, opaque = false, move = 6, hp = 13, maxHp = 13, ac = 13, darkvision = 12,
            stats = new Abilities(10, 14, 15, 6, 8, 5),
            attack = archer
                ? new Weapon { label = "Shortbow", bonus = 4, damage = new Dice(1, 6, 2), type = "piercing", range = 16, longRange = 64 }
                : new Weapon { label = "Rusted blade", bonus = 4, damage = new Dice(1, 6, 2), type = "slashing" },
            vulnerable = L("bludgeoning"), immune = L("poison"), rank = "minion",
            vision = archer ? new Vision(90, 10, 8) : new Vision(120, 8, 6),
            awareness = "UNAWARE",
        };

        /// <summary>
        /// A hero at level 1 to 5: proficiency +2/+3, fixed hit points (hit die + CON at 1st, then die/2+1+CON per level),
        /// the 4th level boost (+2 to the primary stat, to at most 18), slots and unlocks from the class kit, and an attack
        /// line that follows the stats. Arcane Ward = 2 x level + INT modifier.
        /// </summary>
        public static Entity Hero(string cls, Tile pos, int level = 1, string id = null)
        {
            var e = Pc(cls, pos, id);
            int L = Math.Max(1, Math.Min(5, level));
            if (L == 1) return e;
            var st = e.stats.Copy();
            var prim = Classes.Primary(cls);
            if (L >= 4) st[prim] = Math.Max(st[prim], 18);
            int Mod(string a) => Stats.AbilityMod(st[a]);
            int pb = Classes.ProfFor(L);
            int hd = e.classKit.hitDie;
            int maxHp = hd + Mod("CON") + (L - 1) * (hd / 2 + 1 + Mod("CON"));
            var atkStat = cls == "rogue" ? "DEX" : "STR";
            // the Rogue's starting loadout upgrades to a rapier (1d8 finesse) and studded leather at level 3
            if (cls == "rogue" && L >= 3)
            {
                e.attack = e.attack.Copy();
                e.attack.label = "Rapier";
                e.attack.damage = new Dice(e.attack.damage.count, 8, e.attack.damage.bonus);
                e.ac = 15;
                e.equipped = new SMap<string> { { "armor", "studded" }, { "main_hand", "rapier" } };
                e.gear = Equipment.GearFor(e.equipped);
            }
            var kit = Classes.KitFor(cls, L);
            var ward = kit.pools.Get("arcane_ward");
            if (ward != null) { ward.cur = 2 * L + Mod("INT"); ward.max = 2 * L + Mod("INT"); }
            e.stats = st; e.profBonus = pb; e.hp = maxHp; e.maxHp = maxHp; e.classKit = kit;
            e.attack = e.attack.Copy();
            e.attack.bonus = Mod(atkStat) + pb;
            e.attack.damage = new Dice(e.attack.damage.count, e.attack.damage.sides, Mod(atkStat));
            return e;
        }

        public static List<Entity> Party(IList<Tile> spawns) => new List<Entity>
        {
            Pc("fighter", spawns[0]), Pc("rogue", spawns[1]), Pc("wizard", spawns[2]), Pc("cleric", spawns[3]),
        };

        public static readonly string[] Archetypes =
        {
            "bone_thrall", "crypt_longbowman", "ossuary_shield_guard", "cult_initiate", "cult_cinder_priest",
            "cistern_ooze", "treasure_mimic", "poltergeist_blade_swarm", "gloom_wisp_lantern", "vaelen_ashcrown",
        };

        /// <summary>What walks the roads and camps above ground. The cellar's tuned rosters draw only on the list above.</summary>
        public static readonly string[] Overland =
        {
            "goblin_skirmisher", "orc_raider", "hill_troll", "ogre_brute", "road_bandit", "bandit_archer", "army_deserter", "town_guard",
        };

        public static string ArchetypeName(string kind)
        {
            switch (kind)
            {
                case "bone_thrall": return "Bone-Thrall";
                case "crypt_longbowman": return "Crypt Longbowman";
                case "ossuary_shield_guard": return "Ossuary Shield-Guard";
                case "cult_initiate": return "Ashen Cult Initiate";
                case "cult_cinder_priest": return "Cult Cinder-Priest";
                case "cistern_ooze": return "Cistern Ooze";
                case "treasure_mimic": return "Treasure Mimic";
                case "poltergeist_blade_swarm": return "Poltergeist Blade-Swarm";
                case "gloom_wisp_lantern": return "Gloom-Wisp Lantern";
                case "vaelen_ashcrown": return "Vaelen Ashcrown, the Oath-Chained";
                case "goblin_skirmisher": return "Goblin Skirmisher";
                case "orc_raider": return "Orc Raider";
                case "hill_troll": return "Hill Troll";
                case "ogre_brute": return "Ogre Brute";
                case "road_bandit": return "Road Bandit";
                case "bandit_archer": return "Bandit Archer";
                case "army_deserter": return "Army Deserter";
                case "town_guard": return "Town Guard";
                default: throw new ArgumentException("unknown archetype " + kind);
            }
        }

        private static ClassKit MonsterKit(string[] abilities, params (string key, int uses)[] pools)
        {
            var k = new ClassKit { classId = "monster", level = 1, hitDie = 8, abilities = new List<string>(abilities) };
            foreach (var (key, uses) in pools) k.pools[key] = new Pool(uses, uses, "encounter");
            return k;
        }

        /// <summary>The boss's tuned stat line.</summary>
        public static readonly VaelenLine Vaelen = new VaelenLine();

        public static Entity Enemy(string kind, string id, Tile pos, int facing = 4)
        {
            var e = new Entity
            {
                id = id, kind = "monster", faction = "hostile", pos = pos, facing = facing, blocks = true, opaque = false, move = 6,
                awareness = "UNAWARE", archetype = kind, name = ArchetypeName(kind),
            };
            void Body(string asset, int hp, int ac, string rank, Abilities stats)
            {
                e.asset = asset; e.hp = hp; e.maxHp = hp; e.ac = ac; e.rank = rank; e.stats = stats;
            }
            void Undead()
            {
                e.undead = true; e.vulnerable = L("bludgeoning"); e.immune = L("poison"); e.darkvision = 12;
            }
            switch (kind)
            {
                case "bone_thrall":
                    Undead(); Body("en_skeleton_warrior", 9, 12, "minion", new Abilities(12, 12, 13, 4, 8, 4));
                    e.attack = new Weapon { label = "Bone claws", bonus = 4, damage = new Dice(1, 6, 1), type = "slashing" };
                    e.vision = new Vision(120, 8, 6); e.classKit = MonsterKit(new[] { "pack_swarm" });
                    break;
                case "crypt_longbowman":
                    Undead(); Body("en_skeleton_archer", 12, 13, "minion", new Abilities(10, 14, 13, 6, 10, 4));
                    e.attack = new Weapon { label = "Shortbow", bonus = 4, damage = new Dice(1, 6, 2), type = "piercing", range = 12, longRange = 48 };
                    e.vision = new Vision(90, 10, 8); e.classKit = MonsterKit(new[] { "pinning_arrow" }, ("pinning_arrow", 1));
                    break;
                case "ossuary_shield_guard":
                    Undead(); Body("en_skeleton_warrior", 18, 15, "elite", new Abilities(15, 10, 15, 6, 10, 4));
                    e.gear = new Gear { left = "w_kiteshield", right = "w_mace" };
                    e.skills = Skills("athletics", "prof");
                    e.attack = new Weapon { label = "Bone mace", bonus = 4, damage = new Dice(1, 8, 2), type = "bludgeoning" };
                    e.vision = new Vision(120, 8, 6); e.classKit = MonsterKit(new[] { "shield_wall" });
                    break;
                case "cult_initiate":
                    Body("pc_rogue", 11, 13, "minion", new Abilities(10, 14, 12, 10, 10, 12));
                    e.tint = 0x7a1414; e.tags = L("canParley");
                    e.persona = new Persona
                    {
                        role = "Ashen Tithe-Initiate", disposition = "wary", patience = 2, maxPatience = 2,
                        motive = "Terrified of Vaelen’s soul-chains and half-starved on crypt watch", bestApproach = "intimidate",
                        secret = "Vaelen’s Soul-Ward holds while his two Soul-Braziers burn. Watch for spiked floor plates ahead.",
                    };
                    e.skills = Skills("stealth", "prof");
                    e.attack = new Weapon { label = "Ritual dagger", bonus = 4, damage = new Dice(1, 4, 2), type = "piercing", light = true };
                    e.vision = new Vision(120, 8, 6); e.classKit = MonsterKit(new[] { "cult_fire_flask" }, ("fire_flask", 1));
                    break;
                case "cult_cinder_priest":
                    Body("pc_wizard", 22, 13, "elite", new Abilities(9, 12, 12, 12, 16, 14));
                    e.tint = 0x2b2416; e.tags = L("canParley");
                    e.persona = new Persona
                    {
                        role = "Keeper of the Ash-Censer", disposition = "wary", patience = 3, maxPatience = 3,
                        motive = "Covets lamp oil and resents the undead shield-guards outranking the living", bestApproach = "persuade",
                        secret = "A cracked wall in the western crypt gallery hides the old reliquary chest.",
                    };
                    e.darkvision = 12; e.saves = L("WIS"); e.skills = Skills("perception", "prof");
                    e.attack = new Weapon { label = "Ashwood staff", bonus = 3, damage = new Dice(1, 6, 0), type = "bludgeoning" };
                    e.vision = new Vision(120, 8, 6);
                    e.classKit = MonsterKit(new[] { "cinder_bolt", "ignite_shroud", "dark_blessing" }, ("ignite_shroud", 1), ("dark_blessing", 2));
                    break;
                case "goblin_skirmisher":
                    Body("en_goblin", 7, 13, "minion", new Abilities(8, 14, 10, 10, 8, 8));
                    e.darkvision = 12; e.skills = Skills("stealth", "prof");
                    e.attack = new Weapon { label = "Knotted club", bonus = 4, damage = new Dice(1, 6, 2), type = "bludgeoning" };
                    e.vision = new Vision(120, 10, 8); e.classKit = MonsterKit(new[] { "pack_tactics", "nimble_escape" });
                    break;
                case "orc_raider":
                    Body("en_orc", 16, 13, "minion", new Abilities(16, 12, 16, 7, 11, 10));
                    e.darkvision = 12; e.skills = Skills("intimidation", "prof");
                    e.attack = new Weapon { label = "Notched cleaver", bonus = 5, damage = new Dice(1, 10, 3), type = "slashing" };
                    e.vision = new Vision(120, 10, 8); e.classKit = MonsterKit(new[] { "blood_rush" });
                    break;
                case "hill_troll":
                    Body("en_troll", 52, 13, "elite", new Abilities(18, 10, 18, 7, 9, 7));
                    e.darkvision = 12;
                    e.attack = new Weapon { label = "Rending claws", bonus = 6, damage = new Dice(2, 6, 4), type = "slashing" };
                    e.vision = new Vision(120, 8, 6); e.classKit = MonsterKit(new[] { "troll_regen" });
                    break;
                case "ogre_brute":
                    Body("en_ogre", 42, 11, "elite", new Abilities(19, 8, 16, 5, 7, 7));
                    e.darkvision = 12;
                    e.attack = new Weapon { label = "Great club", bonus = 6, damage = new Dice(2, 8, 4), type = "bludgeoning" };
                    e.vision = new Vision(120, 8, 6); e.classKit = MonsterKit(new[] { "sweeping_club" });
                    break;
                case "road_bandit":
                    Body("en_bandit", 11, 12, "minion", new Abilities(12, 13, 12, 10, 10, 10));
                    e.tags = L("canParley");
                    e.persona = new Persona
                    {
                        role = "Toll-taker of the frontier road", disposition = "wary", patience = 2, maxPatience = 2,
                        motive = "Wants coin without a fight he might lose", bestApproach = "intimidate",
                        secret = "The camp behind the palisade sleeps in turns, and the gate is never barred.",
                    };
                    e.attack = new Weapon { label = "Hand axe", bonus = 3, damage = new Dice(1, 6, 1), type = "slashing" };
                    e.vision = new Vision(120, 10, 8); e.classKit = MonsterKit(new[] { "pocket_grit" }, ("pocket_grit", 1));
                    break;
                case "bandit_archer":
                    Body("en_bandit_archer", 11, 12, "minion", new Abilities(11, 14, 12, 10, 11, 10));
                    e.attack = new Weapon { label = "Hunting bow", bonus = 4, damage = new Dice(1, 6, 2), type = "piercing", range = 12, longRange = 48 };
                    e.vision = new Vision(90, 12, 10); e.classKit = MonsterKit(new[] { "pinning_arrow" }, ("pinning_arrow", 1));
                    break;
                case "army_deserter":
                    Body("en_deserter", 16, 14, "minion", new Abilities(14, 12, 13, 10, 11, 9));
                    e.tags = L("canParley");
                    e.persona = new Persona
                    {
                        role = "Soldier who walked away from the border war", disposition = "wary", patience = 3, maxPatience = 3,
                        motive = "Fears being dragged back to the gallows more than any sword", bestApproach = "persuade",
                        secret = "The watch in the tower looks north; the south side of the camp is blind at dusk.",
                    };
                    e.attack = new Weapon { label = "Campaign blade", bonus = 4, damage = new Dice(1, 6, 2), type = "piercing" };
                    e.vision = new Vision(120, 10, 8); e.classKit = MonsterKit(new[] { "shield_wall" });
                    break;
                case "town_guard":
                    Body("npc_guard_m", 16, 15, "minion", new Abilities(14, 12, 13, 10, 12, 10));
                    e.tags = L("canParley"); e.skills = Skills("perception", "prof");
                    e.persona = new Persona
                    {
                        role = "Watch on the town gate", disposition = "neutral", patience = 3, maxPatience = 3,
                        motive = "Wants a quiet shift and no trouble inside the walls", bestApproach = "persuade",
                        secret = "Strangers with a sealed writ are waved through without questions.",
                    };
                    e.attack = new Weapon { label = "Watch spear", bonus = 4, damage = new Dice(1, 6, 2), type = "piercing" };
                    e.vision = new Vision(120, 10, 8); e.classKit = MonsterKit(new[] { "shield_wall" });
                    break;
                case "cistern_ooze":
                    Body("ooze", 34, 8, "elite", new Abilities(16, 6, 16, 1, 6, 1));
                    e.move = 4; e.mindless = true; e.resist = L("slashing", "piercing"); e.immune = L("acid", "poison");
                    e.darkvision = 0; e.vision = new Vision(360, 4, 4, true);
                    e.attack = new Weapon { label = "Pseudopod", bonus = 4, damage = new Dice(2, 6, 2), type = "acid", onHit = new OnHit { condition = "restrained", turns = 1 } };
                    e.classKit = MonsterKit(Array.Empty<string>());
                    break;
                case "treasure_mimic":
                    e.name = "Wooden Chest";
                    Body("chest_wood", 30, 13, "elite", new Abilities(17, 12, 15, 5, 13, 8));
                    e.move = 5; e.disguised = true; e.darkvision = 12;
                    e.vision = new Vision(360, 6, 6);
                    e.attack = new Weapon { label = "Adhesive jaws", bonus = 5, damage = new Dice(2, 8, 3), type = "piercing", onHit = new OnHit { condition = "restrained", turns = 1 } };
                    e.classKit = MonsterKit(Array.Empty<string>());
                    break;
                case "poltergeist_blade_swarm":
                    Body("blade_swarm", 20, 14, "elite", new Abilities(10, 16, 12, 4, 10, 6));
                    e.move = 7; e.undead = true; e.flying = true; e.darkvision = 12;
                    e.resist = L("slashing", "piercing"); e.vulnerable = L("force", "thunder"); e.immune = L("poison");
                    e.attack = new Weapon { label = "Whirling slash", bonus = 5, damage = new Dice(2, 4, 2), type = "slashing", onHit = new OnHit { condition = "bleeding", turns = 2 } };
                    e.vision = new Vision(360, 6, 6); e.classKit = MonsterKit(Array.Empty<string>());
                    break;
                case "gloom_wisp_lantern":
                    Body("wisp_lantern", 14, 14, "minion", new Abilities(4, 16, 12, 8, 12, 6));
                    e.undead = true; e.flying = true; e.darkvision = 12; e.immune = L("lightning", "poison");
                    e.light = new LightSpec(3, 5); e.skills = Skills("perception", "prof");
                    e.attack = new Weapon { label = "Arc zap", bonus = 4, damage = new Dice(1, 8, 2), type = "lightning", range = 6, longRange = 6, element = "lightning" };
                    e.vision = new Vision(360, 6, 6); e.classKit = MonsterKit(Array.Empty<string>());
                    break;
                case "vaelen_ashcrown":
                    Body("en_skeleton_warrior", Vaelen.hp, Vaelen.ac, "boss", new Abilities(18, 11, 16, 12, 14, 16));
                    e.gear = new Gear { right = "w_greatsword_bone" };
                    e.tint = 0x3a3f4a; e.scale = 1.35; e.undead = true;
                    e.tags = L("anchored"); e.saves = L("STR", "CON", "WIS"); e.profBonus = 3; e.darkvision = 12;
                    e.immune = L("poison"); e.resist = L("necrotic");
                    e.vision = new Vision(160, 10, 8);
                    e.attack = new Weapon { label = "Ashcrown greatsword", bonus = Vaelen.hit, damage = Vaelen.Sword, type = "slashing", rider = new Rider { dice = Vaelen.Rider, type = "necrotic" } };
                    e.classKit = MonsterKit(new[] { "extra_attack", "oath_chain" }, ("oath_chain", 2));
                    break;
            }
            return e;
        }
    }
}
