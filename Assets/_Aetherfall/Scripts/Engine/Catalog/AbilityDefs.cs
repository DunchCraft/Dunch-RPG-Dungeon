// Declarative ability definitions: cost, targeting, range, area, animation. Pure data the rules read.
// Generated from the reference's abilityDefs table, row for row.
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class AbilityDef
    {
        public string id, name, owner;
        public bool action, bonus, reaction;
        public SMap<int> pools;
        /// <summary>the creature's own turns before it can be used again; 0 = every turn</summary>
        public int cooldown;
        /// <summary>enemy, ally, self, tile, enemy_or_tile, multi_enemy, passive or reaction</summary>
        public string target;
        public int range;
        /// <summary>square, radius or self_radius; null for a single tile</summary>
        public string shape;
        /// <summary>side of a square, or radius</summary>
        public int size;
        public bool leveled, spell;
        public string anim, fx, desc;
        public int level;

        public AbilityDef WithRange(int r)
        {
            var d = (AbilityDef)MemberwiseClone();
            d.range = r;
            return d;
        }
    }

    public static class AbilityDefs
    {
        public static readonly IReadOnlyList<AbilityDef> All = new[]
        {
            new AbilityDef { id = "maneuver_trip", name = "Precision Trip", owner = "fighter", action = true, target = "enemy", range = 1, cooldown = 2, anim = "slash_heavy", fx = "none", desc = "Weapon attack +1d8. On a hit the target makes a STR save (DC 13) or falls prone." },
            new AbilityDef { id = "maneuver_push", name = "Driving Push", owner = "fighter", action = true, target = "enemy", range = 1, cooldown = 2, anim = "slash_heavy", fx = "none", desc = "Weapon attack +1d8. On a hit, shove the target up to 2 tiles (elites STR save DC 13; bosses won't move). Walls deal +1d4; chasms follow D25." },
            new AbilityDef { id = "second_wind", name = "Second Wind", owner = "fighter", bonus = true, target = "self", range = 0, cooldown = 4, anim = "cast_buff", fx = "heal", desc = "Heal 1d10 + level; shake off bleeding, burning and poison." },
            new AbilityDef { id = "riposte", name = "Riposte", owner = "fighter", reaction = true, target = "reaction", range = 1, cooldown = 2, anim = "slash", fx = "none", desc = "Armed reaction: when an adjacent foe misses you in melee, strike back (weapon +1d8)." },
            new AbilityDef { id = "intercept", name = "Intercept", owner = "fighter", reaction = true, target = "reaction", range = 1, cooldown = 2, anim = "none", fx = "ward", desc = "Armed reaction: when an attack hits an ally next to you, cut the damage by 1d8 + proficiency." },
            new AbilityDef { id = "sneak_attack", name = "Sneak Attack", owner = "rogue", target = "passive", range = 0, anim = "none", fx = "none", desc = "Once per turn: +1d6 on a hit with advantage, or when an ally threatens the target." },
            new AbilityDef { id = "feinting_strike", name = "Feinting Strike", owner = "rogue", action = true, pools = new SMap<int> { { "guile", 1 } }, target = "enemy", range = 1, cooldown = 2, anim = "none", fx = "none", desc = "Weapon attack (melee or ranged) made with advantage, opening the target for Sneak Attack." },
            new AbilityDef { id = "ruthless_gouge", name = "Ruthless Gouge", owner = "rogue", action = true, pools = new SMap<int> { { "guile", 2 } }, target = "enemy", range = 1, cooldown = 2, anim = "slash", fx = "none", desc = "Attack that always counts for Sneak Attack and makes the target bleed (1d4 for 2 turns)." },
            new AbilityDef { id = "cunning_dash", name = "Cunning Dash", owner = "rogue", bonus = true, target = "self", range = 0, anim = "none", fx = "none", desc = "Dash as a bonus action." },
            new AbilityDef { id = "cunning_disengage", name = "Cunning Disengage", owner = "rogue", bonus = true, target = "self", range = 0, anim = "none", fx = "none", desc = "Disengage as a bonus action." },
            new AbilityDef { id = "cunning_hide", name = "Cunning Hide", owner = "rogue", bonus = true, target = "self", range = 0, anim = "none", fx = "none", desc = "Hide as a bonus action." },
            new AbilityDef { id = "smoke_bomb_rogue", name = "Shadow Smoke", owner = "rogue", bonus = true, pools = new SMap<int> { { "guile", 1 } }, target = "tile", range = 5, shape = "square", size = 2, cooldown = 3, anim = "cast_1h", fx = "smoke", desc = "2×2 smoke cloud for 2 rounds: blocks sight, lets you hide." },
            new AbilityDef { id = "caltrops", name = "Scatter Caltrops", owner = "rogue", bonus = true, pools = new SMap<int> { { "guile", 1 } }, target = "tile", range = 3, shape = "square", size = 2, cooldown = 3, anim = "cast_1h", fx = "none", desc = "2×2 caltrops for 3 rounds: 1d4 piercing and crippled (−2 move) when entered." },
            new AbilityDef { id = "sacred_flame", name = "Sacred Flame", owner = "cleric", action = true, target = "enemy", range = 8, spell = true, anim = "cast_1h", fx = "pillar", desc = "DEX save (DC 13, cover doesn't help) or 1d8 radiant; the target glows and can't stay hidden." },
            new AbilityDef { id = "guidance", name = "Guidance", owner = "cleric", reaction = true, target = "reaction", range = 6, spell = true, anim = "none", fx = "ring_gold", desc = "Armed reaction: when an ally within 6 tiles misses a skill check by 1-4, add 1d4." },
            new AbilityDef { id = "healing_word", name = "Healing Word", owner = "cleric", bonus = true, target = "ally", range = 8, leveled = true, spell = true, cooldown = 3, anim = "cast_buff", fx = "heal", desc = "Heal 1d4 + 3 at range — brings a downed ally back up." },
            new AbilityDef { id = "guiding_bolt", name = "Guiding Bolt", owner = "cleric", action = true, target = "enemy", range = 10, leveled = true, spell = true, cooldown = 3, anim = "cast_2h", fx = "bolt_radiant", desc = "Spell attack +5, 4d6 radiant; the next attack against the target has advantage." },
            new AbilityDef { id = "cd_radiance", name = "Channel Divinity: Radiance", owner = "cleric", action = true, target = "self", range = 0, shape = "self_radius", size = 3, cooldown = 4, anim = "cast_buff", fx = "ring_gold", desc = "Heal every ally within 3 tiles (downed too) for 2 + 2×level." },
            new AbilityDef { id = "cd_rebuke", name = "Channel Divinity: Rebuke", owner = "cleric", action = true, target = "self", range = 0, shape = "self_radius", size = 3, cooldown = 4, anim = "cast_2h", fx = "ring_gold", desc = "Foes within 3 tiles: WIS save DC 13 (undead at disadvantage), 2d6 radiant (half on a save); on a fail they are turned and flee." },
            new AbilityDef { id = "fire_bolt", name = "Fire Bolt", owner = "wizard", action = true, target = "enemy_or_tile", range = 10, spell = true, anim = "cast_1h", fx = "bolt_fire", desc = "Spell attack +5, 1d10 fire. Ignites oil and melts ice where it lands — or target the floor directly." },
            new AbilityDef { id = "ray_of_frost", name = "Ray of Frost", owner = "wizard", action = true, target = "enemy_or_tile", range = 8, spell = true, anim = "cast_1h", fx = "bolt_frost", desc = "Spell attack +5, 1d8 cold and chilled (−2 move). Freezes water where it lands." },
            new AbilityDef { id = "shocking_grasp", name = "Shocking Grasp", owner = "wizard", action = true, target = "enemy", range = 1, spell = true, anim = "cast_1h", fx = "grasp", desc = "Melee spell attack +5 (advantage vs AC 15+), 1d8 lightning, no reactions. Electrifies water underfoot." },
            new AbilityDef { id = "magic_missile", name = "Magic Missile", owner = "wizard", action = true, target = "multi_enemy", range = 10, leveled = true, spell = true, cooldown = 2, anim = "cast_2h", fx = "missile", desc = "Three darts that never miss: 1d4+1 force each (blocked by Shield)." },
            new AbilityDef { id = "grease", name = "Grease", owner = "wizard", action = true, target = "tile", range = 8, shape = "square", size = 3, leveled = true, spell = true, cooldown = 3, anim = "cast_2h", fx = "none", desc = "3×3 of oil; everyone in it makes a DEX save (DC 13) or falls prone." },
            new AbilityDef { id = "shield_spell", name = "Shield", owner = "wizard", reaction = true, target = "reaction", range = 0, leveled = true, spell = true, cooldown = 3, anim = "none", fx = "ward", desc = "Armed reaction: +5 AC until your next turn — only fires when it turns a hit into a miss." },
            new AbilityDef { id = "arcane_recovery", name = "Arcane Recovery", owner = "wizard", bonus = true, target = "self", range = 0, cooldown = 5, anim = "cast_buff", fx = "ward", desc = "Take 1 turn off every other ability that is cooling down." },
            new AbilityDef { id = "arcane_ward", name = "Arcane Ward", owner = "wizard", target = "passive", range = 0, anim = "none", fx = "ward", desc = "A ward of 5 points soaks damage first; +2 whenever you cast a levelled spell." },
            new AbilityDef { id = "action_surge", name = "Action Surge", owner = "fighter", target = "self", range = 0, cooldown = 5, anim = "cast_buff", fx = "ring_gold", level = 3, desc = "Free: gain one extra Action this turn." },
            new AbilityDef { id = "extra_attack", name = "Extra Attack", owner = "fighter", target = "passive", range = 0, anim = "none", fx = "none", level = 5, desc = "Taking the Attack action (or a weapon maneuver) gives a second free weapon strike this turn; you may move between them." },
            new AbilityDef { id = "shadowstep", name = "Shadowstep", owner = "rogue", bonus = true, pools = new SMap<int> { { "guile", 1 } }, target = "tile", range = 5, cooldown = 2, anim = "none", fx = "blink", level = 3, desc = "Teleport to an empty tile within 5 that lies in dim light, darkness, smoke or thicket cover; your next weapon attack this turn has advantage." },
            new AbilityDef { id = "uncanny_dodge", name = "Uncanny Dodge", owner = "rogue", reaction = true, target = "reaction", range = 0, anim = "none", fx = "ward", level = 5, desc = "Armed reaction: when an attacker you can see hits you, halve the damage." },
            new AbilityDef { id = "aid", name = "Aid", owner = "cleric", action = true, target = "self", range = 0, shape = "self_radius", size = 3, leveled = true, spell = true, cooldown = 4, anim = "cast_buff", fx = "heal", level = 3, desc = "Up to 3 allies within 3 tiles heal 5 HP and gain 5 temporary HP." },
            new AbilityDef { id = "spiritual_weapon", name = "Spiritual Weapon", owner = "cleric", bonus = true, target = "tile", range = 6, leveled = true, spell = true, cooldown = 4, anim = "cast_1h", fx = "summon", level = 3, desc = "A spectral mace appears for 4 rounds. At the end of each of your turns it floats up to 3 tiles toward the nearest foe and strikes for 1d8 + WIS force. One at a time." },
            new AbilityDef { id = "spirit_guardians", name = "Spirit Guardians", owner = "cleric", action = true, target = "self", range = 0, shape = "self_radius", size = 2, leveled = true, spell = true, cooldown = 5, anim = "cast_2h", fx = "guardians", level = 5, desc = "Concentration, 4 rounds: foes within 2 tiles are slowed, and when they start their turn there or first enter on a turn they make a WIS save or take 2d8 radiant (half on a save; tuned from 3d8)." },
            new AbilityDef { id = "misty_step", name = "Misty Step", owner = "wizard", bonus = true, target = "tile", range = 6, leveled = true, spell = true, cooldown = 3, anim = "none", fx = "blink", level = 3, desc = "Teleport up to 6 tiles to an empty floor tile you can see. No opportunity attacks." },
            new AbilityDef { id = "shatter", name = "Shatter", owner = "wizard", action = true, target = "tile", range = 8, shape = "radius", size = 2, leveled = true, spell = true, cooldown = 3, anim = "cast_2h", fx = "shatter", level = 3, desc = "CON save or 3d8 thunder (half on a save). Double damage to props and constructs; cracked walls in the blast collapse. Very loud." },
            new AbilityDef { id = "fireball", name = "Fireball", owner = "wizard", action = true, target = "tile", range = 10, shape = "radius", size = 2, leveled = true, spell = true, cooldown = 5, anim = "cast_2h", fx = "fireball", level = 5, desc = "DEX save or 5d6 fire (half on a save; tuned from 8d6). Sculpt Spell: the ally nearest the blast takes nothing, other allies count as saving. Ignites oil and flammable props." },
            new AbilityDef { id = "counterspell", name = "Counterspell", owner = "wizard", reaction = true, target = "reaction", range = 10, leveled = true, spell = true, cooldown = 4, anim = "none", fx = "counter", level = 5, desc = "Armed reaction: when a foe you can see within 10 tiles casts a spell, cancel it." },
            new AbilityDef { id = "pinning_arrow", name = "Pinning Arrow", owner = "monster", action = true, pools = new SMap<int> { { "pinning_arrow", 1 } }, target = "enemy", range = 12, anim = "bow_shot", fx = "none", desc = "Bow attack; on a hit the target is crippled (−2 move)." },
            new AbilityDef { id = "cult_fire_flask", name = "Fire Flask", owner = "monster", action = true, pools = new SMap<int> { { "fire_flask", 1 } }, target = "tile", range = 5, shape = "square", size = 3, anim = "cast_1h", fx = "bolt_fire", desc = "Hurls burning oil: DEX save DC 12, 1d6 fire, sets oil ablaze." },
            new AbilityDef { id = "cinder_bolt", name = "Cinder Bolt", owner = "monster", action = true, target = "enemy_or_tile", range = 8, spell = true, anim = "cast_1h", fx = "bolt_cinder", desc = "Spell attack +5, 2d6 fire; ignites oil where it lands." },
            new AbilityDef { id = "ignite_shroud", name = "Ignite Shroud", owner = "monster", action = true, pools = new SMap<int> { { "ignite_shroud", 1 } }, target = "tile", range = 8, shape = "square", size = 3, spell = true, anim = "cast_2h", fx = "fireball", desc = "3×3 burst: DEX save DC 13 or 2d6 fire (half on a save); sets the ground alight. Once per fight." },
            new AbilityDef { id = "dark_blessing", name = "Dark Blessing", owner = "monster", bonus = true, pools = new SMap<int> { { "dark_blessing", 1 } }, target = "self", range = 6, spell = true, anim = "cast_buff", fx = "ring_dark", desc = "Two allies within 6 tiles gain 5 temporary HP and advantage on their next attack. A prime Counterspell target." },
            new AbilityDef { id = "oath_chain", name = "Oath-Chain Pull", owner = "monster", action = true, pools = new SMap<int> { { "oath_chain", 1 } }, target = "enemy", range = 6, anim = "cast_2h", fx = "chain", desc = "STR save DC 14 or be dragged up to 3 tiles toward Vaelen and restrained for a turn." },
            new AbilityDef { id = "shield_wall", name = "Shield Wall", owner = "monster", target = "passive", range = 0, anim = "none", fx = "none", desc = "+2 AC against attacks from its front 90°." },
            new AbilityDef { id = "pack_swarm", name = "Pack Swarm", owner = "monster", target = "passive", range = 0, anim = "none", fx = "none", desc = "+1 to hit for each other undead next to its target." },
            new AbilityDef { id = "pack_tactics", name = "Pack Tactics", owner = "monster", target = "passive", range = 0, anim = "none", fx = "none", desc = "+1 to hit for each ally next to its target." },
            new AbilityDef { id = "nimble_escape", name = "Nimble Escape", owner = "monster", bonus = true, target = "self", range = 0, cooldown = 2, anim = "none", fx = "none", desc = "Disengage as a bonus action to slip out of melee without opportunity attacks." },
            new AbilityDef { id = "pocket_grit", name = "Pocket Grit", owner = "monster", bonus = true, pools = new SMap<int> { { "pocket_grit", 1 } }, target = "enemy", range = 2, anim = "cast_1h", fx = "smoke", desc = "Fling road dust into a nearby foe's eyes: CON save DC 11 or blinded for 1 turn." },
            new AbilityDef { id = "blood_rush", name = "Blood Rush", owner = "monster", bonus = true, target = "self", range = 0, cooldown = 2, anim = "cast_buff", fx = "none", desc = "Bonus action: surge +3 tiles of movement toward the fray." },
            new AbilityDef { id = "sweeping_club", name = "Sweeping Club", owner = "monster", action = true, target = "enemy", range = 1, cooldown = 2, anim = "slash_heavy", fx = "none", desc = "Heavy club blow: on a hit, hurls the target up to 2 tiles back and forces a STR save DC 14 or prone." },
            new AbilityDef { id = "troll_regen", name = "Troll Regeneration", owner = "monster", target = "passive", range = 0, anim = "none", fx = "heal", desc = "Regenerates 5 HP at the start of its turn unless scorched by fire or acid since its last turn." },
        };

        private static readonly Dictionary<string, AbilityDef> ById = Index();
        private static Dictionary<string, AbilityDef> Index()
        {
            var map = new Dictionary<string, AbilityDef>(System.StringComparer.Ordinal);
            foreach (var d in All) map.Add(d.id, d);
            return map;
        }

        public static AbilityDef Get(string id) => id != null && ById.TryGetValue(id, out var d) ? d : null;

        /// <summary>Tiles an area ability covers, given its anchor (top left for squares, centre for radii).</summary>
        public static List<Tile> AreaTiles(AbilityDef def, Tile anchor)
        {
            var res = new List<Tile>();
            if (def.shape == null) { res.Add(anchor); return res; }
            if (def.shape == "square")
            {
                var c = anchor.Cell;
                int off = def.size == 3 ? -1 : 0;
                for (int dy = 0; dy < def.size; dy++)
                    for (int dx = 0; dx < def.size; dx++) res.Add(new Tile(c.x + off + dx, c.y + off + dy));
            }
            else
            {
                int r = def.size;
                var c = anchor.Cell;
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        var t = new Tile(c.x + dx, c.y + dy);
                        if (Grid.Span(anchor, t) <= r) res.Add(t);
                    }
            }
            return res;
        }
    }
}
