// What the Hero Tome shows about one hero, worked out from the engine. No visual elements here.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;

namespace Aetherfall.UI
{
    public sealed class ItemVM
    {
        public Item item;
        public int qty;
        public string icon, category, reason, kind, against;
        public List<string> stats = new List<string>(), passives = new List<string>(), delta = new List<string>();
        public TipVM tip;
    }

    public sealed class SlotGearVM { public string id, name, reason; public ItemVM gear; }
    public sealed class AttributeVM { public string id; public int score, mod, save; public bool trained; public List<string> lines; }
    public sealed class SkillVM { public string id, name, stat, training; public int bonus; public List<string> lines; }
    public sealed class NodeVM { public Talent talent; public bool learned, available; public string reason, icon; }
    public sealed class BranchVM { public string name, skin; public List<NodeVM> nodes; }

    public sealed class Ascension
    {
        public string id, name, title, summary, keystone, icon;
        public string[] classes;
        public Ascension(string name, string icon, string title, string summary, string keystone, params string[] classes)
        {
            id = name.ToLowerInvariant().Replace(' ', '_');
            this.name = name; this.icon = icon; this.title = title; this.summary = summary; this.keystone = keystone; this.classes = classes;
        }
    }

    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public sealed class TomeModel
    {
        static readonly Ascension Blade = new Ascension("Spellblade", "magic_missile", "Runesmith", "Bind a spell into tempered steel.", "Release a stored spell on a critical hit.", "fighter", "wizard");
        static readonly Ascension Oath = new Ascension("Oathbound Paladin", "aid", "Dawn Sentinel", "Shield the faithful with a sworn vow.", "Intercept a blow and smite its source.", "fighter", "cleric");
        static readonly Ascension Master = new Ascension("Blademaster", "riposte", "Duelist", "Read the smallest gap in a guard.", "Turn a successful dodge into a flanking strike.", "fighter", "rogue");
        static readonly Ascension Dance = new Ascension("Sword Dancer", "shadowstep", "Mirror Step", "Weave illusions between lunges.", "Leave a striking double after teleporting.", "rogue", "wizard");
        static readonly Ascension Judge = new Ascension("Inquisitor", "cd_rebuke", "Truthseeker", "Unmask hidden foes by candlelight.", "Mark a revealed foe for a radiant execution.", "rogue", "cleric");
        static readonly Ascension Mystic = new Ascension("Mystic Theurge", "cd_radiance", "Twin Flame", "Blend prayer with arcane geometry.", "Restore a ward when an ally receives healing.", "cleric", "wizard");

        static readonly Dictionary<string, Ascension[]> Ascensions = new Dictionary<string, Ascension[]>
        {
            { "fighter", new[] { new Ascension("Grandmaster Champion", "action_surge", "Iron Laureate", "Master every form of war.", "Chain a finishing blow into a free maneuver.", "fighter"), Blade, Oath, Master } },
            { "rogue", new[] { new Ascension("Nightblade Assassin", "sneak_attack", "Black Veil", "Hunt in absolute silence.", "Vanish after a lethal sneak attack.", "rogue"), Dance, Judge, Master } },
            { "cleric", new[] { new Ascension("High Hierophant", "spirit_guardians", "Voice of Dawn", "Carry the sanctuary into battle.", "Send excess healing to a wounded ally.", "cleric"), Oath, Judge, Mystic } },
            { "wizard", new[] { new Ascension("Archmage Savant", "counterspell", "Keeper of the Ninth Seal", "Bend the shape of a spell in flight.", "Echo a spell from a second point of origin.", "wizard"), Blade, Dance, Mystic } },
        };

        static readonly Dictionary<string, string> MeshIcons = new Dictionary<string, string>
        {
            { "w_kiteshield", "shield" }, { "w_kiteshield_bone", "shield" }, { "w_roundshield_ornate", "shield" },
            { "w_staff", "staff" }, { "w_staff_ornate", "staff" },
            { "w_longsword", "sword" }, { "w_longsword_ornate", "sword" }, { "w_shortsword", "sword" }, { "w_rapier", "sword" }, { "w_rapier_obsidian", "sword" },
            { "w_greatsword_bone", "greatsword" }, { "w_dagger", "dagger" }, { "w_dagger_obsidian", "dagger" },
            { "w_mace", "mace" }, { "w_mace_ornate", "mace" },
            { "w_bow", "pinning_arrow" }, { "w_bow_ornate", "pinning_arrow" }, { "w_longbow", "pinning_arrow" }, { "w_longbow_ornate", "pinning_arrow" },
            { "w_crossbow", "pinning_arrow" }, { "w_crossbow_ornate", "pinning_arrow" },
        };
        static readonly Dictionary<string, string[]> NodeIcons = new Dictionary<string, string[]>
        {
            { "ftr", new[] { "attack", "riposte", "action_surge", "dash", "maneuver_trip", "maneuver_push", "shield", "second_wind", "intercept" } },
            { "rog", new[] { "attack", "sneak_attack", "ruthless_gouge", "throw", "caltrops", "smoke_bomb_rogue", "cunning_hide", "shadowstep", "uncanny_dodge" } },
            { "clr", new[] { "healing_word", "aid", "spirit_guardians", "sacred_flame", "guiding_bolt", "cd_rebuke", "c_light", "spiritual_weapon", "c_bless" } },
            { "wiz", new[] { "fire_bolt", "ray_of_frost", "fireball", "grease", "magic_missile", "misty_step", "arcane_ward", "counterspell", "shield_spell" } },
        };
        public static readonly string[] SkillIds = { "acrobatics", "athletics", "deception", "insight", "intimidation", "investigation", "medicine", "perception", "persuasion", "sleight_of_hand", "stealth" };
        static readonly string[] Rarities = { "very_rare", "rare", "uncommon", "common" };

        public HeroVM hero;
        public string classId, className, primary, locked, weapon, damage, resetReason;
        public int learned, unspent, ac, hitDie, initiative, attack, spellAttack, spellDc, perception, insight;
        public double speed, darkvision;
        public List<string> armorLines;
        public List<SlotGearVM> slots = new List<SlotGearVM>();
        public List<ItemVM> stash = new List<ItemVM>();
        public List<AttributeVM> attributes = new List<AttributeVM>();
        public List<SkillVM> skills = new List<SkillVM>();
        public List<BranchVM> branches = new List<BranchVM>();
        public Ascension[] ascensions;
        public List<(string name, string desc)> passives = new List<(string, string)>();

        static List<string> Lines(List<Mod> mods) => mods.Select(m => m.label + " " + HudModel.Signed(m.value)).ToList();

        static (List<string> stats, List<string> passives) Facts(Item i)
        {
            var stats = new List<string>();
            var extra = new List<string>();
            var w = i.weapon;
            if (w != null)
            {
                stats.Add($"{w.damage.count}d{w.damage.sides}{(w.damage.bonus != 0 ? HudModel.Signed(w.damage.bonus) : "")} {w.type}{(w.bonus != 0 ? " · " + HudModel.Signed(w.bonus) + " to hit" : "")}");
                if (w.range != null) stats.Add($"Range {Str.Num(w.range.Value)}{(w.longRange != null && w.longRange != w.range ? "/" + Str.Num(w.longRange.Value) : "")} tiles");
            }
            if (i.acBase != null) stats.Add("Base AC " + i.acBase + (i.maxDexBonus != null ? " · DEX cap " + i.maxDexBonus : ""));
            void Bonus(int value, string label) { if (value != 0) extra.Add(HudModel.Signed(value) + " " + label); }
            Bonus(i.acBonus, "AC"); Bonus(i.hpBonus, "HP"); Bonus(i.moveBonus, "speed"); Bonus(i.attackBonus, "attack"); Bonus(i.damageBonus, "damage");
            Bonus(i.spellBonus, "spell attack"); Bonus(i.spellDcBonus, "spell DC"); Bonus(i.saveBonus, "all saves");
            if (i.skillBonuses != null) foreach (var pair in i.skillBonuses) extra.Add(HudModel.Signed(pair.Value) + " " + HudModel.Words(pair.Key));
            if (i.resist != null) extra.Add("Resists " + string.Join(", ", i.resist));
            return (stats, extra);
        }

        /// <summary>What changes if this hero puts the item on.</summary>
        static List<string> Compare(Entity e, Item item)
        {
            var changes = new List<string>();
            if (item.slot == null) return changes;
            var worn = e.equipped == null ? new SMap<string>() : e.equipped.Copy();
            worn[item.slot] = item.id;
            if (item.twoHanded) worn.Remove("off_hand");
            if (item.slot == "off_hand" && Items.Get(worn.Get("main_hand"))?.twoHanded == true) worn.Remove("main_hand");
            var next = e.At(e.pos);
            next.equipped = worn;

            (string label, double value)[] Stat(Entity x)
            {
                var w = Combat.WeaponOf(x);
                var d = w.damage;
                return new (string, double)[]
                {
                    ("AC", Stats.Ac(x)), ("HP", Equipment.Bonus(x, i => i.hpBonus)), ("Speed", Stats.EffectiveMove(x)), ("Attack", w.bonus),
                    ("avg damage", d.count * (d.sides + 1) / 2.0 + d.bonus), ("spell attack", Abils.SpellAttackBonus(x)), ("spell DC", Abils.SpellDC(x)),
                    ("all saves", Equipment.Bonus(x, i => i.saveBonus)),
                };
            }
            var before = Stat(e);
            var after = Stat(next);
            for (var i = 0; i < before.Length; i++)
            {
                var diff = after[i].value - before[i].value;
                if (diff != 0) changes.Add((diff > 0 ? "+" : "−") + Math.Abs(diff).ToString("0.#") + " " + before[i].label);
            }
            foreach (var skill in SkillIds)
            {
                var diff = Stats.SkillBonus(next, skill) - Stats.SkillBonus(e, skill);
                if (diff != 0) changes.Add(HudModel.Signed(diff) + " " + HudModel.Words(skill));
            }
            var old = new SortedSet<string>(Equipment.Worn(e).Where(i => i.resist != null).SelectMany(i => i.resist), StringComparer.Ordinal);
            var now = new SortedSet<string>(Equipment.Worn(next).Where(i => i.resist != null).SelectMany(i => i.resist), StringComparer.Ordinal);
            foreach (var r in now) if (!old.Contains(r)) changes.Add("Gain " + r + " resistance");
            foreach (var r in old) if (!now.Contains(r)) changes.Add("Lose " + r + " resistance");
            if (e.equipped != null)
                foreach (var slot in Stunts.EquipSlots)
                    if (e.equipped.Get(slot) is string had && worn.Get(slot) == null) changes.Add("Returns " + Items.Get(had).name);
            return changes;
        }

        public static TomeModel Build(EngineState s, HeroVM hero)
        {
            var e = s.E(hero.id);
            var kit = e?.classKit;
            if (kit == null || kit.classId == "monster") return null;
            var cls = kit.classId;
            var tactical = s.mode == "tactical";
            var unspent = Talents.PointsForLevel(kit.level) - (e.talents?.Count ?? 0);
            var incapacitated = hero.isOut || Conditions.Has(e, "shade") || Conditions.Has(e, "stunned");

            string CostLock(bool use)
            {
                if (incapacitated) return "Hero cannot act";
                if (!tactical) return null;
                if (s.turn.active != e.id) return "Wait for your turn";
                var r = s.turn.res.Get(e.id);
                return (use ? r?.bonus ?? 0 : r?.action ?? 0) < 1 ? use ? "No bonus action left" : "No action left" : null;
            }

            ItemVM Card(Item item, int qty, bool equipped)
            {
                var slot = item.slot;
                var use = item.consumable != null;
                var index = slot == null ? -1 : Array.IndexOf(Stunts.EquipSlots, slot);
                var category = slot == null ? "Consumables" : slot.EndsWith("_hand", StringComparison.Ordinal) ? "Weapons & Shields" : index < 5 ? "Armor" : "Accessories";
                var icon = item.mesh != null && MeshIcons.TryGetValue(item.mesh, out var mesh) ? mesh : slot ?? (item.consumable == "mend" ? "scroll_item" : "potion");
                var reason = CostLock(use) ?? (!equipped && item.allowedClasses != null && !item.allowedClasses.Contains(cls)
                    ? "Requires " + string.Join(" or ", item.allowedClasses.Select(HudModel.Words)) : null);
                var (stats, extra) = Facts(item);
                var card = new ItemVM
                {
                    item = item, qty = qty, icon = icon, category = category, reason = reason, stats = stats, passives = extra,
                    delta = equipped ? new List<string>() : Compare(e, item),
                    kind = string.Join(" · ", new[] { slot == null ? "Consumable" : HudModel.Words(slot), item.twoHanded ? "Two-handed" : null, item.weapon?.range != null ? "Ranged" : null, item.weapon?.light == true ? "Light" : null }.Where(x => x != null)),
                    against = slot == null || equipped ? null : Items.Get(e.equipped?.Get(slot))?.name ?? "an empty slot",
                };
                var lines = stats.Concat(extra).ToList();
                if (card.against != null) lines.Add("Compared with " + card.against + " · " + (card.delta.Count > 0 ? string.Join(", ", card.delta) : "No stat change"));
                card.tip = new TipVM { icon = icon, name = item.name, reason = reason, cost = !tactical ? "Free" : use ? "1 Bonus Action" : "1 Action", desc = item.lore, lines = lines };
                card.tip.badges.Add(HudModel.Words(item.rarity));
                card.tip.badges.Add(slot == null ? "Consumable" : HudModel.Words(slot));
                return card;
            }

            var tome = new TomeModel
            {
                hero = hero, classId = cls, className = HudModel.Words(cls), primary = Classes.Primary(cls), learned = e.talents?.Count ?? 0, unspent = unspent,
                ac = Stats.Ac(e), armorLines = Lines(Stats.AcMods(e)), hitDie = kit.hitDie,
                initiative = Stats.Mod(e, "DEX") + (TalentRules.Has(e, "clr_ay_1") ? 2 : 0), speed = Stats.EffectiveMove(e),
                spellAttack = Abils.SpellAttackBonus(e), spellDc = Abils.SpellDC(e), perception = Stats.Passive(e, "perception"), insight = Stats.Passive(e, "insight"),
                darkvision = e.darkvision ?? 0, ascensions = Ascensions[cls],
                resetReason = tactical ? "Resetting talents requires calm (out of combat)" : e.dead ? "Hero is dead" : (e.talents?.Count ?? 0) == 0 ? "No talents learned" : null,
            };
            var w = Combat.WeaponOf(e);
            tome.weapon = w.label;
            tome.attack = w.bonus;
            tome.damage = $"{w.damage.count}d{w.damage.sides}{(w.damage.bonus != 0 ? HudModel.Signed(w.damage.bonus) : "")} {w.type}";

            foreach (var id in Stunts.EquipSlots)
            {
                var item = Items.Get(e.equipped?.Get(id));
                var blocked = id == "off_hand" && Items.Get(e.equipped?.Get("main_hand"))?.twoHanded == true;
                tome.slots.Add(new SlotGearVM { id = id, name = HudModel.Words(id), gear = item == null ? null : Card(item, 1, true), reason = blocked ? "Locked by two-handed weapon" : null });
            }
            int SlotOrder(Item i) => Array.IndexOf(Stunts.EquipSlots, i.slot ?? "off_hand");
            tome.stash = s.stash.Where(p => p.Value > 0 && Items.Get(p.Key) != null).Select(p => Card(Items.Get(p.Key), p.Value, false))
                .OrderBy(c => Array.IndexOf(Rarities, c.item.rarity)).ThenBy(c => SlotOrder(c.item)).ThenBy(c => c.item.name, StringComparer.Ordinal).ToList();

            foreach (var id in new[] { "STR", "DEX", "CON", "INT", "WIS", "CHA" })
            {
                var save = Stats.SaveMods(e, id, s);
                var score = Stats.Of(e)[id];
                tome.attributes.Add(new AttributeVM { id = id, score = score, mod = Stats.AbilityMod(score), save = Stats.Sum(save), trained = e.saves?.Contains(id) == true, lines = Lines(save) });
            }
            foreach (var id in SkillIds)
            {
                var mods = Stats.SkillMods(e, id);
                tome.skills.Add(new SkillVM { id = id, name = string.Join(" ", id.Split('_').Select(HudModel.Words)), stat = Stats.SkillAbility(id), training = e.skills?.Get(id), bonus = Stats.Sum(mods), lines = Lines(mods) });
            }
            var branchIds = new[] { "emerald", "amber", "amethyst" };
            var skins = new[] { "act", "bon", "rx" };
            var levels = new[] { 2, 3, 5 };
            for (var b = 0; b < 3; b++)
            {
                var list = Talents.All.Where(t => t.classId == cls && t.branch == branchIds[b]).OrderBy(t => t.tier).ToList();
                var nodes = new List<NodeVM>();
                for (var i = 0; i < list.Count; i++)
                {
                    var talent = list[i];
                    var has = TalentRules.Has(e, talent.id);
                    var previous = i > 0 ? list[i - 1] : null;
                    var reason = has ? "Already learned" : e.dead ? "Hero is dead" : kit.level < levels[i] ? "Requires level " + levels[i] :
                        previous != null && !TalentRules.Has(e, previous.id) ? "Requires " + previous.name : unspent < 1 ? "No unspent talent points" : null;
                    nodes.Add(new NodeVM { talent = talent, learned = has, reason = reason, available = reason == null, icon = NodeIcons[talent.id.Substring(0, 3)][b * 3 + i] });
                }
                tome.branches.Add(new BranchVM { name = list[0].tree, skin = skins[b], nodes = nodes });
            }
            foreach (var id in e.talents ?? new List<string>()) { var t = Talents.Get(id); tome.passives.Add((t.name, t.description)); }
            foreach (var i in Equipment.Worn(e).Where(i => i.rarity != "common"))
            {
                var (stats, extra) = Facts(i);
                tome.passives.Add((i.name, string.Join(" · ", stats.Concat(extra))));
            }
            return tome;
        }
    }
}
