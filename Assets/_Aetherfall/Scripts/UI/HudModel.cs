// Engine state -> HUD snapshot. No visual elements here: the views draw exactly this.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;

namespace Aetherfall.UI
{
    public sealed class TipVM
    {
        public string icon, name, cost, desc, reason;
        public List<string> badges = new List<string>();
        public List<string> lines = new List<string>();
    }

    public sealed class CondVM { public string icon, label, tip; public int? turns; }
    public sealed class PoolVM { public string id, label, kind, tip; public int cur, max; }
    public sealed class TagVM { public string label, tip, tone; }

    public sealed class HeroVM
    {
        public string id, name, cls, portrait, badge, sub;
        /// <summary>roster trim colour; 0 for the class's own</summary>
        public int trim;
        public int level, hp, maxHp, temp, ward, wardMax, key;
        /// <summary>Hit points only a healing draught or a rest can win back.</summary>
        public int trauma;
        public List<PoolVM> pools;
        public List<CondVM> conds;
        public bool selected, active, isOut;
    }

    public sealed class TurnVM
    {
        public string id, name, portrait, faction, hpText;
        public int trim;
        public bool current, lost, unknown;
        public float hp;
        public int init;
        public List<CondVM> conds;
    }

    public sealed class SlotVM
    {
        public string id, icon, name, econ, cost, desc, key, count, reason;
        public List<string> badges = new List<string>();
        public bool on, armed;
        /// <summary>turns still to wait (0 = ready) and how many a use costs</summary>
        public int cooling, cooldown;
        public TipVM Tip() => new TipVM
        {
            icon = icon, name = name, desc = desc, reason = reason, badges = badges,
            cost = HudModel.EconLabel(econ) + (string.IsNullOrEmpty(cost) ? "" : " · " + cost) + (cooldown > 0 ? $" · Cooldown: {cooldown} Turn{(cooldown > 1 ? "s" : "")}" : ""),
        };
    }

    public sealed class BarVM
    {
        public string heroId, hero, sub;
        public bool tactical, mine, spentAct, spentBon, spentRx;
        public double moveLeft, moveMax, speed;
        public int action, actionMax, bonus, reaction;
        public List<TagVM> tags = new List<TagVM>();
        public List<PoolVM> pools = new List<PoolVM>();
        public SlotVM attack;
        public List<SlotVM> actions = new List<SlotVM>(), common = new List<SlotVM>(), bonusActions = new List<SlotVM>(),
            free = new List<SlotVM>(), reactions = new List<SlotVM>(), turn = new List<SlotVM>(), flasks = new List<SlotVM>();
        public string primaryLabel, primarySub;
    }

    public sealed class SummaryVM
    {
        public string outcome, room;
        public long seed;
        public int level, rounds, events, foes, relics;
        public List<(string name, string status)> roster = new List<(string, string)>();
        /// <summary>the party went through the waygate</summary>
        public bool actComplete;
    }

    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public sealed class HudModel
    {
        public bool tavern, tactical, canAct, floor;
        /// <summary>on one of the open-air boards</summary>
        public bool outdoor;
        public string room, statusLine, heroName;
        public List<HeroVM> heroes = new List<HeroVM>();
        public List<TurnVM> turns = new List<TurnVM>();
        public BarVM bar;
        public List<string> chips = new List<string>();
        public int points;
        public SummaryVM summary;

        public static string EconLabel(string econ) =>
            econ == "act" ? "Action" : econ == "bon" ? "Bonus Action" : econ == "rx" ? "Reaction" : "Free";

        static readonly Dictionary<string, string> PoolLabel = new Dictionary<string, string> { { "guile", "Guile" }, { "arcane_ward", "Arcane Ward" } };
        static readonly Dictionary<string, string> PoolKind = new Dictionary<string, string> { { "guile", "spark" } };
        static readonly Dictionary<string, string> PoolUnit = new Dictionary<string, string> { { "guile", "Guile" } };
        static readonly Dictionary<string, string> CondIcon = new Dictionary<string, string>
        {
            { "prone", "c_prone" }, { "burning", "c_fire" }, { "poisoned", "c_poison" }, { "blinded", "c_light" }, { "restrained", "c_bound" },
            { "frightened", "c_fear" }, { "stunned", "c_stun" }, { "stabilized", "c_bless" }, { "downed", "c_down" }, { "shade", "c_shade" },
            { "shocked", "c_stun" }, { "inspired_help", "c_bless" }, { "bleeding", "c_down" }, { "crippled", "c_slow" }, { "chilled", "c_slow" },
            { "turned", "c_fear" }, { "shielded", "c_guard" }, { "guiding_light", "c_light" }, { "glowing", "c_light" }, { "shadow_poise", "c_hidden" },
            { "slowed", "c_slow" }, { "spirit_guardians", "c_bless" }, { "blessed", "c_bless" }, { "regen_suppressed", "c_fire" },
        };

        public static string Words(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            var s = id.Replace('_', ' ');
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        public static string Signed(int n) => (n >= 0 ? "+" : "−") + Math.Abs(n);

        public static int TrimOf(Entity e) => e.kind == "pc" && e.faction == "party" ? e.tint ?? 0 : 0;

        public static string PortraitOf(Entity e)
        {
            if (e.id == "bramwell") return "hire_pc_fighter";
            if (e.id == "sera") return "hire_pc_cleric";
            if (e.kind == "npc") return "hire_" + e.asset;
            if (e.archetype != null) return e.archetype;
            if (e.kind == "pc" && e.classKit != null) return HeroPortraits.KeyOf(e);
            if (e.asset == "en_skeleton_archer") return "crypt_longbowman";
            if (e.asset == "en_skeleton_warrior") return "bone_thrall";
            return e.classKit?.classId ?? e.id;
        }

        public static List<CondVM> ConditionsOf(Entity e)
        {
            var list = new List<CondVM>();
            if (e.dead) list.Add(new CondVM { icon = "c_down", label = "Dead", tip = "Out of the fight." });
            if (e.surprised) list.Add(new CondVM { icon = "c_surprised", label = "Surprised", tip = "Loses the first turn and cannot react." });
            if (e.hidden) list.Add(new CondVM { icon = "c_hidden", label = "Hidden", tip = "Unseen. Attacking from hiding has advantage." });
            if (e.concentratingOn != null)
                list.Add(new CondVM { icon = "c_conc", label = "Concentrating", tip = $"Holding {AbilityName(e.concentratingOn)}. Damage forces a CON save or the spell ends." });
            if (e.conditions != null)
                foreach (var c in e.conditions)
                    list.Add(new CondVM
                    {
                        icon = CondIcon.TryGetValue(c.id, out var icon) ? icon : "c_misc", label = Words(c.id), turns = c.turnsLeft,
                        tip = c.turnsLeft > 0 ? $"{c.turnsLeft} turn{(c.turnsLeft > 1 ? "s" : "")} left" : "Until removed",
                    });
            return list;
        }

        static string AbilityName(string id) => AbilityDefs.All.FirstOrDefault(a => a.id == id)?.name ?? id;

        static List<PoolVM> PoolsOf(Entity e)
        {
            var list = new List<PoolVM>();
            if (e.classKit?.pools == null) return list;
            foreach (var pair in e.classKit.pools)
            {
                if (pair.Key == "arcane_ward") continue;
                var p = pair.Value;
                list.Add(new PoolVM
                {
                    id = pair.Key, label = PoolLabel.TryGetValue(pair.Key, out var label) ? label : Words(pair.Key), cur = p.cur, max = p.max,
                    kind = PoolKind.TryGetValue(pair.Key, out var kind) ? kind : p.max > 6 ? "num" : "spark",
                    tip = $"{p.cur} of {p.max} · refreshes on {p.refresh.Replace('_', ' ')}",
                });
            }
            return list;
        }

        static string EconOf(AbilityDef d) => d.action ? "act" : d.bonus ? "bon" : d.reaction || d.target == "reaction" ? "rx" : "free";

        static string CostOf(AbilityDef d) => d.pools == null ? "" :
            string.Join(" · ", d.pools.Select(p => p.Value + " " + (PoolUnit.TryGetValue(p.Key, out var unit) ? unit : Words(p.Key))));

        static int? SaveDcOf(Entity e, AbilityDef d)
        {
            if (e == null) return null;
            if (d.id == "maneuver_trip" || d.id == "maneuver_push")
                return 8 + Stats.Prof(e) + Stats.Mod(e, "STR") + (TalentRules.Has(e, "ftr_am_2") ? 2 : 0);
            if (d.id == "grease") return Abils.SpellDC(e) + (TalentRules.Has(e, "wiz_am_1") ? 2 : 0);
            if (d.spell) return Abils.SpellDC(e);
            return null;
        }

        static string DescOf(Entity e, AbilityDef d, int range)
        {
            var text = d.desc.Replace("up to 6 tiles", "up to " + range + " tiles").Replace("within 5", "within " + range);
            if (SaveDcOf(e, d) is int dc) text = Regex.Replace(text, @"DC \d+", "DC " + Str.Num(dc));
            if (d.spell && e != null) text = Regex.Replace(text, @"attack \+\d+", "attack +" + Str.Num(Abils.SpellAttackBonus(e)));
            if (e != null)
            {
                int k = Abils.Cantrip(e);
                if (d.id == "fire_bolt")
                {
                    int b = TalentRules.Has(e, "wiz_em_1") ? 2 : 0;
                    text = text.Replace("1d10 fire", $"{Str.Num(k)}d10{(b > 0 ? "+" + Str.Num(b) : "")} fire");
                }
                else if (d.id == "ray_of_frost" || d.id == "shocking_grasp")
                {
                    int b = TalentRules.Has(e, "wiz_em_1") ? 2 : 0;
                    text = Regex.Replace(text, @"1d8 (cold|lightning)", $"{Str.Num(k)}d8{(b > 0 ? "+" + Str.Num(b) : "")} $1");
                }
                else if (d.id == "sacred_flame")
                {
                    int b = TalentRules.Has(e, "clr_am_1") ? 2 : 0;
                    text = text.Replace("1d8 radiant", $"{Str.Num(k)}d8{(b > 0 ? "+" + Str.Num(b) : "")} radiant");
                }
                else if (d.id == "healing_word")
                {
                    int b = Stats.Mod(e, "WIS") + (TalentRules.Has(e, "clr_em_1") ? 2 : 0);
                    text = text.Replace("1d4 + 3", b >= 0 ? $"1d4 + {Str.Num(b)}" : $"1d4 - {Str.Num(-b)}");
                }
                else if (d.id == "magic_missile" && TalentRules.Has(e, "wiz_am_2"))
                    text = text.Replace("1d4+1", "1d4+2");
            }
            return text;
        }

        static List<string> BadgesOf(Entity e, AbilityDef d, int range)
        {
            var b = new List<string> { d.target == "self" ? "Self" : range <= 1 ? "Melee" : "Range " + range };
            if (d.shape != null) b.Add(d.shape == "square" ? $"{d.size}×{d.size} area" : "Radius " + d.size);
            var save = Regex.Match(d.desc, @"\b(STR|DEX|CON|INT|WIS|CHA) save(?: \(?DC (\d+)\)?)?");
            if (save.Success)
            {
                var dc = SaveDcOf(e, d);
                b.Add(save.Groups[1].Value + " save" + (dc != null ? " DC " + Str.Num(dc.Value) : save.Groups[2].Success ? " DC " + save.Groups[2].Value : ""));
            }
            if (d.spell) b.Add(d.leveled ? "Spell" : "Cantrip");
            return b;
        }

        /// <summary>The number-key order: Weapon Attack is 1, these follow.</summary>
        public static List<AbilityDef> Hotbar(Entity e) =>
            e?.classKit == null || e.classKit.classId == "monster" ? new List<AbilityDef>() :
            Abils.Of(e).Where(d => d.target != "passive" && d.target != "reaction").ToList();

        static readonly string[] SearchChips = { "Inspect the floor", "Listen for footsteps", "Search for traps" };

        public static List<string> StuntChips(EngineState s, Entity a)
        {
            var prompts = new List<string>();
            void Add(string p) { if (p != null && !prompts.Contains(p)) prompts.Add(p); }
            var candidates = new List<(Entity prop, string kind, int span)>();
            foreach (var e in s.entities.Values)
            {
                if (e.kind != "prop") continue;
                var kind = StuntRules.PropKind(e);
                bool flippable = e.tags.Contains("flippable") && e.state != "flipped" && Combat.DistTo(a, e) <= 1;
                bool stunt = kind != null && Combat.DistTo(a, e) <= (kind == "rug" || kind == "shelf" ? 1 : 12);
                if (flippable || stunt) candidates.Add((e, kind, Grid.Span(a.pos, e.pos)));
            }
            if (candidates.Count > 0)
            {
                candidates.Sort((x, y) => x.span != y.span ? x.span.CompareTo(y.span) : string.CompareOrdinal(x.prop.id, y.prop.id));
                var opaque = Los.OpaqueTiles(s);
                foreach (var (e, kind, _) in candidates)
                {
                    if (!Los.HasLineOfSight(s, a.pos, e.pos, opaque)) continue;
                    if (e.tags.Contains("flippable") && Combat.DistTo(a, e) <= 1 && e.state != "flipped") Add("Flip the table");
                    if (kind == null || Combat.DistTo(a, e) > (kind == "rug" || kind == "shelf" ? 1 : 12)) continue;
                    Add(kind == "rug" ? "Pull rug" : kind == "shelf" ? "Tip shelf" : kind == "brazier" ? "Shoot brazier" : kind == "chandelier" ? "Drop chandelier" :
                        kind == "barrel_oil" ? "Spill oil barrel" : kind == "barrel_water" ? "Break water barrel" : "Shoot keg");
                }
            }
            if (s.searchedRooms == null || !s.searchedRooms.Get(Grid.RoomKeyAt(s.grid, a.pos)))
                foreach (var p in SearchChips) Add(p);
            return prompts.Take(3).ToList();
        }

        public static List<Entity> Party(EngineState s) =>
            s.entities.Values.Where(x => x.faction == "party" && (x.kind == "pc" || x.kind == "npc")).ToList();

        public static bool Down(Entity e) => e.dead || Conditions.Has(e, "downed");

        public static HudModel Build(EngineState s, string selected, string room, string pending, string throwing)
        {
            var model = new HudModel
            {
                room = room, tactical = s.mode == "tactical", tavern = s.grid.roomId == "t00_boar_and_bone",
                floor = s.grid.roomId == "t00_act1_floor", outdoor = Aetherfall.Data.Zones.IsOutdoor(s),
            };
            var tactical = model.tactical;
            var party = Party(s);
            var pcs = party.Where(x => x.kind == "pc").ToList();
            foreach (var x in party)
            {
                var klass = x.classKit?.classId;
                var cls = klass != null && klass != "monster" ? Words(klass) : "";
                var ward = x.classKit?.pools.Get("arcane_ward");
                var index = pcs.IndexOf(x);
                model.heroes.Add(new HeroVM
                {
                    id = x.id, name = x.name, level = x.classKit?.level ?? 1, portrait = PortraitOf(x), trim = TrimOf(x), hp = x.hp ?? 0, maxHp = x.maxHp ?? 1,
                    ward = ward?.cur ?? 0, wardMax = ward?.max ?? 0, temp = x.tempHp ?? 0,
                    pools = PoolsOf(x).Where(p => p.id == "guile").ToList(), trauma = Trauma.Of(x),
                    conds = ConditionsOf(x), selected = x.id == selected, active = s.turn.active == x.id, isOut = Down(x), key = index < 0 ? 0 : index + 1,
                    cls = cls == x.name ? "" : cls, badge = x.hidden ? "hidden" : klass != null && klass != "monster" ? klass : "guest",
                    sub = Conditions.Has(x, "shade") ? "Shade" : x.deathSaves != null ? $"Death saves: {x.deathSaves.pass} passed, {x.deathSaves.fail} failed" : "",
                });
            }
            if (tactical)
                foreach (var i in s.initiative)
                {
                    var x = s.E(i.id);
                    if (x == null) continue;
                    int hp = x.hp ?? 0, max = x.maxHp ?? 0;
                    model.turns.Add(new TurnVM
                    {
                        id = x.id, name = x.disguised ? "Something" : x.name, portrait = PortraitOf(x), trim = TrimOf(x), faction = x.faction, current = s.turn.active == x.id, lost = x.dead,
                        hp = max > 0 ? Math.Max(0f, Math.Min(1f, (float)hp / max)) : 0,
                        hpText = x.faction == "party" ? $"{hp}/{max} HP" : hp <= 0 ? "Defeated" : hp < max / 2.0 ? "Bloodied" : hp < max ? "Wounded" : "Unhurt",
                        init = i.total, conds = ConditionsOf(x), unknown = x.disguised,
                    });
                }
            var active = s.turn.active != null ? s.E(s.turn.active) : null;
            var mine = s.turn.active == selected;
            model.statusLine = tactical ? $"Round {s.round} · {(mine ? "Your turn" : (active?.name ?? "Initiative") + "'s turn")}"
                : Waygate.Of(s)?.state == Waygate.Unsealed ? "The Waygate stands open" : "Exploration";
            model.points = pcs.Sum(x => Math.Max(0, Talents.PointsForLevel(x.classKit?.level ?? 1) - (x.talents?.Count ?? 0)));
            model.summary = Summary(s, party, room);

            var e = selected != null ? s.E(selected) : null;
            if (e == null) return model;
            model.canAct = true;
            model.heroName = e.name;
            model.chips = StuntChips(s, e);
            model.bar = Bar(s, e, tactical, mine, pending, throwing);
            return model;
        }

        static string Feet(double units) => $"{Math.Round(units * 5)} ft";

        static BarVM Bar(EngineState s, Entity e, bool tactical, bool mine, string pending, string throwing)
        {
            var id = e.id;
            var r = s.turn.res.Get(id);
            var kit = e.classKit;
            var shade = Conditions.Has(e, "shade");
            var myTurn = !tactical || mine;
            var down = Down(e);
            string Block(string extra = null) => shade ? "A Shade can only Help" : down ? e.name + " is down" : !myTurn ? "Not your turn" : extra;
            var needAction = tactical && mine && (r?.action ?? 0) < 1 && (r?.extraStrikes ?? 0) == 0 ? "No action left this turn" : null;
            var onlyCombat = !tactical ? "Only during combat" : !mine ? "Not your turn" : null;

            SlotVM Slot(string slotId, string name, string econ, string desc, string reason = null, bool on = false, string key = null, string icon = null, params string[] badges) =>
                new SlotVM { id = slotId, icon = icon ?? slotId, name = name, econ = econ, cost = "", desc = desc, reason = reason, on = on, key = key, badges = badges.ToList() };

            var wpn = Combat.WeaponOf(e);
            bool rangedWpn = Combat.IsRanged(wpn);
            string AbilityIcon(AbilityDef d) => d.id == "feinting_strike" ? (rangedWpn ? "pinning_arrow" : "sneak_attack") : d.id;

            var abilities = Hotbar(e).Select((d, i) =>
            {
                int rng = Abils.Range(e, d.id);
                return new SlotVM
                {
                    id = d.id, icon = AbilityIcon(d), name = d.name.Replace("Channel Divinity: ", ""), econ = EconOf(d), key = i < 8 ? (i + 2).ToString() : null, cost = CostOf(d),
                    badges = BadgesOf(e, d, rng), desc = DescOf(e, d, rng),
                    reason = shade || down || !myTurn ? Block() : Abils.Blocked(s, id, d), on = pending == "ability:" + d.id,
                    cooling = tactical ? Abils.CooldownLeft(e, d.id) : 0, cooldown = Abils.CooldownFor(e, d.id),
                    count = d.pools != null && d.pools.Count > 0 && kit.pools.Get(d.pools.Keys.First()) is Pool pool ? pool.cur.ToString() : null,
                };
            }).ToList();
            var reactions = kit == null || kit.classId == "monster" ? new List<SlotVM>() : Abils.Of(e).Where(d => d.target == "reaction").Select(d =>
            {
                int rng = Abils.Range(e, d.id);
                return new SlotVM
                {
                    id = d.id, icon = d.id, name = d.name, econ = "rx", cost = CostOf(d), badges = BadgesOf(e, d, rng), desc = DescOf(e, d, rng),
                    armed = kit.reactionsArmed.Get(d.id), reason = down ? e.name + " is down" : null,
                    cooling = tactical ? Abils.CooldownLeft(e, d.id) : 0, cooldown = Abils.CooldownFor(e, d.id),
                };
            }).ToList();

            var torch = e.light != null && e.faction == "party" ? e : s.entities.Values.FirstOrDefault(x => x.light != null && x.faction == "party");
            var flasks = Props.StartingPouch().Keys.Select(item => new SlotVM
            {
                id = item, icon = item, name = Props.ItemLabel(item), econ = "act", count = s.inventory.Get(item).ToString(), desc = "", cost = "",
            }).ToList();
            var flaskTotal = flasks.Sum(f => int.Parse(f.count));

            var throwSlot = Slot("throw", "Throw Flask", "act", "Throw one of the party's flasks at a tile. Pick which one first.",
                Block(flaskTotal < 1 ? "No flasks left" : needAction), pending == "throw", null, null, "Range " + Props.ThrowRange(e));
            throwSlot.count = flaskTotal.ToString();

            var bar = new BarVM
            {
                heroId = id, hero = e.name, sub = shade ? "Shade" : e.hp != null ? $"{e.hp}/{e.maxHp} HP" : "", tactical = tactical, mine = mine,
                action = r?.action ?? 0, actionMax = Math.Max(1, r?.action ?? 0), bonus = r?.bonus ?? 0, reaction = e.surprised ? 0 : r?.reaction ?? 1,
                attack = Slot("attack", "Weapon Attack", "act", "Strike with the weapon in hand. Click an enemy, or a barrel, to attack it.",
                    Block(needAction), pending == "attack", "1", rangedWpn ? "pinning_arrow" : null, rangedWpn ? "Range " + Str.Num(wpn.range.Value) : "Weapon"),
                actions = abilities.Where(a => a.econ == "act").ToList(),
                bonusActions = abilities.Where(a => a.econ == "bon").ToList(),
                free = abilities.Where(a => a.econ == "free" || a.econ == "rx").ToList(),
                reactions = reactions, flasks = flasks,
                primaryLabel = tactical ? "End Turn" : "Wait", primarySub = tactical ? "Space" : "Space · the world moves",
                spentAct = tactical && mine && (r?.action ?? 0) < 1 && (r?.extraStrikes ?? 0) == 0,
                spentBon = tactical && mine && (r?.bonus ?? 0) < 1,
                spentRx = tactical && (e.surprised ? 0 : r?.reaction ?? 1) < 1,
            };
            var leap = Feet(Jump.Range(e));
            bar.bonusActions.Add(Slot(Jump.Id, "Jump", "bon",
                $"Leap up to {leap} over chasms, traps and bad ground. Costs 10 ft of movement in a fight; free while exploring.",
                shade || down || !myTurn ? Block() : Jump.Blocked(s, id), pending == "jump", "J", null, "Range " + leap));
            bar.common.Add(Slot("dash", "Dash", "act", "Double your movement this turn.", Block(onlyCombat ?? needAction)));
            bar.common.Add(Slot("disengage", "Disengage", "act", "Your movement no longer provokes opportunity attacks this turn.", Block(onlyCombat ?? needAction)));
            bar.common.Add(Slot("dodge", "Dodge", "act", "Attacks against you have disadvantage until your next turn.", Block(onlyCombat ?? needAction)));
            bar.common.Add(Slot("shove", "Shove", "act", "Push an adjacent creature 1 tile (Athletics contest). Into fire, pits or off a ledge if you can.",
                Block(needAction), pending == "shove", null, null, "Melee"));
            bar.common.Add(Slot("trip", "Trip", "act", "Knock an adjacent creature prone (Athletics contest). Prone targets are easier to hit in melee.",
                Block(needAction), pending == "trip", null, null, "Melee"));
            bar.common.Add(throwSlot);
            bar.common.Add(Slot("stabilize", "Stabilize", "act", "Stop a downed ally next to you from dying (Medicine DC 10).",
                Block(needAction), pending == "stabilize", null, null, "Melee"));
            int draughts = s.stash.Get("healing_draught_item");
            var healSlot = Slot("heal", "Heal Draught", "act", "Pour a Healing Draught from the party stash into an adjacent ally, or drink it yourself.",
                Block(draughts < 1 ? "No Healing Draughts in stash" : needAction), pending == "heal", null, null, "Melee");
            healSlot.count = draughts.ToString();
            bar.common.Add(healSlot);
            if (shade) bar.common.Add(Slot("help", "Help", "act", "As a Shade: give an ally within 6 tiles advantage on their next roll.",
                !myTurn ? "Not your turn" : tactical && (r?.action ?? 0) < 1 ? "Already helped this turn" : null, pending == "help"));

            bar.turn.Add(Slot("hide", e.hidden ? "Stop Hiding" : "Hide", tactical && !e.hidden ? "act" : "free",
                e.hidden ? "Step out of hiding." : "Slip out of sight. Works best in shadow, behind cover, away from watchers.", Block(), e.hidden, "H"));
            bar.turn.Add(Slot("group_hide", "Group Hide", "free", "Douse the torch, then every hero not in plain sight tries to hide.",
                tactical ? "Exploring only. In combat each hero hides on their own turn" : Block(), false, "Shift+H"));
            var torchBlock = torch == null ? "No torch" : tactical && (s.turn.active != torch.id || (s.turn.res.Get(torch.id)?.freeInteract ?? 0) < 1)
                ? (s.turn.active != torch.id ? $"Not {torch.name}'s turn" : "No free interaction left") : null;
            bar.turn.Add(Slot("torch", torch == null ? "Torch" : torch.lightOff ? "Light Torch" : "Douse Torch", "free",
                torch == null ? "Nobody is carrying a torch." : torch.name + "'s torch. Light helps you see, and helps them see you.", torchBlock));
            bar.turn.Add(Slot("interact", "Interact", "free", "Loot a container or use a lever (free), or flip a table or push a prop (Action).", Block(), pending == "interact"));
            bar.turn.Add(Slot("delay", "Delay", "free", "Step back in the initiative order and act later this round.", Block(onlyCombat)));
            var restWhy = Abils.ShortRestBlocked(s);
            if (!string.IsNullOrEmpty(restWhy)) restWhy = char.ToUpperInvariant(restWhy[0]) + restWhy.Substring(1);
            int restsLeft = Abils.ShortRestsLeft(s);
            var shortRest = Slot("short_rest", "Short Rest", "free",
                $"Catch your breath ({restsLeft}/{Abils.MaxShortRests} left): clears Trauma, refreshes short-rest pools, and heals each wounded hero. Leave to the tavern for a Long Rest.",
                restWhy, false, null, null, $"{restsLeft}/{Abils.MaxShortRests} left");
            shortRest.count = restsLeft.ToString();
            bar.turn.Add(shortRest);
            var speakers = s.parley == null ? Parley.Nearby(s, id) : null;
            if (speakers != null && speakers.Count > 0)
                bar.turn.Insert(0, Slot("parley", "Parley", "free", "Talk to the nearest available speaker. Shift-click a guard to attack instead.", Block(), false, null, "speech", Parley.RangeOf(speakers[0]) + " tiles", "Line of sight"));

            if (r != null && r.disengaged && tactical) bar.tags.Add(new TagVM { label = "Disengaged", tip = "Moving does not provoke this turn.", tone = "steel" });
            if (r != null && r.dodging && tactical) bar.tags.Add(new TagVM { label = "Dodging", tip = "Attacks against you have disadvantage.", tone = "steel" });
            if (kit != null && kit.abilities.Contains("extra_attack"))
            {
                var strikes = r?.extraStrikes ?? 0;
                var left = tactical && mine ? strikes > 0 ? 1 : (r?.action ?? 0) > 0 ? 2 : 0 : 2;
                bar.tags.Add(new TagVM { label = $"Extra Attack {left}/2", tip = "The Attack action gives a second strike.", tone = "gold" });
            }
            if (e.concentratingOn != null)
                bar.tags.Add(new TagVM { label = AbilityName(e.concentratingOn), tip = "Concentration: taking damage means a CON save or the spell ends.", tone = "arcane" });
            var summon = s.entities.Values.FirstOrDefault(x => x.summon?.owner == id);
            if (summon != null) bar.tags.Add(new TagVM { label = "Spiritual Weapon · " + summon.summon.turnsLeft, tip = "Turns left before it fades.", tone = "arcane" });
            if (kit != null && kit.classId != "monster")
                foreach (var d in Abils.Of(e).Where(d => d.target == "passive" && !kit.pools.ContainsKey(d.id) && d.id != "extra_attack"))
                    bar.tags.Add(new TagVM { label = d.name + (d.id == "sneak_attack" && r != null && r.sneakUsed ? " (used)" : ""), tip = d.desc, tone = "ok" });
            if (kit != null && kit.classId != "monster") bar.pools = PoolsOf(e);

            var speed = Stats.EffectiveMove(e);
            var move = mine ? s.turn.moveLeft.Get(id) : speed;
            bar.speed = speed;
            bar.moveLeft = tactical ? mine ? move : 0 : 0;
            bar.moveMax = Math.Max(speed, move);
            return bar;
        }

        static SummaryVM Summary(EngineState s, List<Entity> party, string room)
        {
            var all = s.entities.Values.ToList();
            var floor = s.grid.roomId == "t00_act1_floor";
            var boss = all.FirstOrDefault(e => e.archetype == "vaelen_ashcrown");
            var outdoor = Aetherfall.Data.Zones.IsOutdoor(s);
            string Status(Entity e) => e.dead ? "Fallen" : Conditions.Has(e, "shade") ? "Shade" : Conditions.Has(e, "downed") ? "Downed" : "Standing";
            bool StillRollingDeathSaves(Entity e) => s.mode == "tactical" && Conditions.Has(e, "downed") && !Conditions.Has(e, "stabilized") && !e.dead && !Conditions.Has(e, "shade");
            var defeat = party.Any(e => e.kind == "pc") && party.All(e => Status(e) != "Standing" && !StillRollingDeathSaves(e));
            // out in the country or a practice room a fight can be lost, while victory belongs to the floor or boss trial
            if (!defeat && !floor && !outdoor && boss == null) return null;
            // a floor with a waygate is won by stepping through it, once the looting is done
            var gate = floor ? Waygate.Of(s) : null;
            var won = gate != null ? gate.state == Waygate.Entered : boss != null && boss.dead && s.mode == "free_roam";
            if (!defeat && !won) return null;
            bool Relic(string id) => Items.Get(id) is Item item && item.consumable == null && item.rarity != "common";
            var held = party.Where(e => e.equipped != null).SelectMany(e => e.equipped.Values).Count(Relic);
            return new SummaryVM
            {
                outcome = defeat ? "defeat" : "victory", actComplete = !defeat && gate != null, room = floor ? "Act I · The Whispering Cellars" : outdoor ? s.grid.name : room, seed = s.seed,
                level = party.FirstOrDefault(e => e.kind == "pc")?.classKit?.level ?? 1, rounds = s.round, events = s.seq,
                foes = all.Count(e => e.faction == "hostile" && e.dead),
                relics = held + s.stash.Where(p => Relic(p.Key)).Sum(p => p.Value),
                roster = party.Select(e => (e.name, Status(e))).ToList(),
            };
        }
    }
}
