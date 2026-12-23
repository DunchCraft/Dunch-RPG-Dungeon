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
        public int level, hp, maxHp, temp, ward, wardMax, key;
        /// <summary>Hit points locked away until a long rest. No rule deals it yet, so it is always 0.</summary>
        public int trauma;
        public List<PoolVM> pools;
        public List<CondVM> conds;
        public bool selected, active, isOut;
    }

    public sealed class TurnVM
    {
        public string id, name, portrait, faction, hpText;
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
        public TipVM Tip() => new TipVM
        {
            icon = icon, name = name, desc = desc, reason = reason, badges = badges,
            cost = HudModel.EconLabel(econ) + (string.IsNullOrEmpty(cost) ? "" : " · " + cost),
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
    }

    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public sealed class HudModel
    {
        public bool tavern, tactical, canAct;
        public string room, statusLine, heroName;
        public List<HeroVM> heroes = new List<HeroVM>();
        public List<TurnVM> turns = new List<TurnVM>();
        public BarVM bar;
        public List<string> chips = new List<string>();
        public int points;
        public SummaryVM summary;

        public static string EconLabel(string econ) =>
            econ == "act" ? "Action" : econ == "bon" ? "Bonus Action" : econ == "rx" ? "Reaction" : "Free";

        static readonly Dictionary<string, string> PoolLabel = new Dictionary<string, string>
        {
            { "maneuver_dice", "Maneuver d8" }, { "second_wind", "Second Wind" }, { "guile", "Guile" }, { "faith", "Channel Divinity" },
            { "slots_1", "Level 1 slots" }, { "slots_2", "Level 2 slots" }, { "slots_3", "Level 3 slots" }, { "arcane_recovery", "Arcane Recovery" },
            { "arcane_ward", "Arcane Ward" }, { "action_surge", "Action Surge" },
        };
        static readonly Dictionary<string, string> PoolKind = new Dictionary<string, string>
        {
            { "maneuver_dice", "die" }, { "guile", "spark" }, { "faith", "burst" }, { "slots_1", "slot" }, { "slots_2", "slot2" }, { "slots_3", "slot3" },
        };
        static readonly Dictionary<string, string> PoolUnit = new Dictionary<string, string>
        {
            { "maneuver_dice", "die" }, { "second_wind", "use" }, { "guile", "Guile" }, { "faith", "Faith" }, { "slots_1", "L1 slot" },
            { "slots_2", "L2 slot" }, { "slots_3", "L3 slot" }, { "arcane_recovery", "use" }, { "action_surge", "use" },
        };
        static readonly Dictionary<string, string> CondIcon = new Dictionary<string, string>
        {
            { "prone", "c_prone" }, { "burning", "c_fire" }, { "poisoned", "c_poison" }, { "blinded", "c_light" }, { "restrained", "c_bound" },
            { "frightened", "c_fear" }, { "stunned", "c_stun" }, { "stabilized", "c_bless" }, { "downed", "c_down" }, { "shade", "c_shade" },
            { "shocked", "c_stun" }, { "inspired_help", "c_bless" }, { "bleeding", "c_down" }, { "crippled", "c_slow" }, { "chilled", "c_slow" },
            { "turned", "c_fear" }, { "shielded", "c_guard" }, { "guiding_light", "c_light" }, { "glowing", "c_light" }, { "shadow_poise", "c_hidden" },
            { "slowed", "c_slow" }, { "spirit_guardians", "c_bless" }, { "blessed", "c_bless" },
        };

        public static string Words(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            var s = id.Replace('_', ' ');
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        public static string Signed(int n) => (n >= 0 ? "+" : "−") + Math.Abs(n);

        public static string PortraitOf(Entity e)
        {
            if (e.id == "bramwell") return "hire_pc_fighter";
            if (e.id == "sera") return "hire_pc_cleric";
            if (e.kind == "npc") return "hire_" + e.asset;
            if (e.archetype != null) return e.archetype;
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

        static List<string> BadgesOf(AbilityDef d, int range)
        {
            var b = new List<string> { d.target == "self" ? "Self" : range <= 1 ? "Melee" : "Range " + range };
            if (d.shape != null) b.Add(d.shape == "square" ? $"{d.size}×{d.size} area" : "Radius " + d.size);
            var save = Regex.Match(d.desc, @"\b(STR|DEX|CON|INT|WIS|CHA) save(?: \(DC (\d+)\))?");
            if (save.Success) b.Add(save.Groups[1].Value + " save" + (save.Groups[2].Success ? " DC " + save.Groups[2].Value : ""));
            if (d.spell) b.Add(d.slotted ? "Spell" : "Cantrip");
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
            foreach (var e in s.entities.Values.Where(x => x.kind == "prop").OrderBy(x => Grid.Span(a.pos, x.pos)))
            {
                var kind = StuntRules.PropKind(e);
                if (!Los.HasLineOfSight(s, a.pos, e.pos)) continue;
                if (e.tags.Contains("flippable") && Combat.DistTo(a, e) <= 1 && e.state != "flipped") Add("Flip the table");
                if (kind == null || Combat.DistTo(a, e) > (kind == "rug" || kind == "shelf" ? 1 : 12)) continue;
                Add(kind == "rug" ? "Pull rug" : kind == "shelf" ? "Tip shelf" : kind == "brazier" ? "Shoot brazier" : kind == "chandelier" ? "Drop chandelier" :
                    kind == "barrel_oil" ? "Spill oil barrel" : kind == "barrel_water" ? "Break water barrel" : "Shoot keg");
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
            var model = new HudModel { room = room, tactical = s.mode == "tactical", tavern = s.grid.roomId == "t00_boar_and_bone" };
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
                    id = x.id, name = x.name, level = x.classKit?.level ?? 1, portrait = PortraitOf(x), hp = x.hp ?? 0, maxHp = x.maxHp ?? 1,
                    ward = ward?.cur ?? 0, wardMax = ward?.max ?? 0, temp = x.tempHp ?? 0,
                    pools = PoolsOf(x).Where(p => p.id == "maneuver_dice" || p.id == "guile" || p.id == "faith" || p.id.StartsWith("slots_", StringComparison.Ordinal)).ToList(),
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
                        id = x.id, name = x.disguised ? "Something" : x.name, portrait = PortraitOf(x), faction = x.faction, current = s.turn.active == x.id, lost = x.dead,
                        hp = max > 0 ? Math.Max(0f, Math.Min(1f, (float)hp / max)) : 0,
                        hpText = x.faction == "party" ? $"{hp}/{max} HP" : hp <= 0 ? "Defeated" : hp < max / 2.0 ? "Bloodied" : hp < max ? "Wounded" : "Unhurt",
                        init = i.total, conds = ConditionsOf(x), unknown = x.disguised,
                    });
                }
            var active = s.turn.active != null ? s.E(s.turn.active) : null;
            var mine = s.turn.active == selected;
            model.statusLine = tactical ? $"Round {s.round} · {(mine ? "Your turn" : (active?.name ?? "Initiative") + "'s turn")}" : "Exploration";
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

            var abilities = Hotbar(e).Select((d, i) => new SlotVM
            {
                id = d.id, icon = d.id, name = d.name.Replace("Channel Divinity: ", ""), econ = EconOf(d), key = i < 8 ? (i + 2).ToString() : null, cost = CostOf(d),
                badges = BadgesOf(d, Abils.Range(e, d.id)), desc = d.desc.Replace("up to 6 tiles", "up to " + Abils.Range(e, d.id) + " tiles"),
                reason = shade || down || !myTurn ? Block() : Abils.Blocked(s, id, d), on = pending == "ability:" + d.id,
                count = d.pools != null && d.pools.Count > 0 && kit.pools.Get(d.pools.Keys.First()) is Pool pool ? pool.cur.ToString() : null,
            }).ToList();
            var reactions = kit == null || kit.classId == "monster" ? new List<SlotVM>() : Abils.Of(e).Where(d => d.target == "reaction").Select(d => new SlotVM
            {
                id = d.id, icon = d.id, name = d.name, econ = "rx", cost = CostOf(d), badges = BadgesOf(d, Abils.Range(e, d.id)), desc = d.desc,
                armed = kit.reactionsArmed.Get(d.id), reason = down ? e.name + " is down" : null,
            }).ToList();

            var torch = s.entities.Values.FirstOrDefault(x => x.light != null && x.faction == "party");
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
                    Block(needAction), pending == "attack", "1", null, "Weapon"),
                actions = abilities.Where(a => a.econ == "act").ToList(),
                bonusActions = abilities.Where(a => a.econ == "bon").ToList(),
                free = abilities.Where(a => a.econ == "free" || a.econ == "rx").ToList(),
                reactions = reactions, flasks = flasks,
                primaryLabel = tactical ? "End Turn" : "Wait", primarySub = tactical ? "Space" : "Space · the world moves",
                spentAct = tactical && mine && (r?.action ?? 0) < 1 && (r?.extraStrikes ?? 0) == 0,
                spentBon = tactical && mine && (r?.bonus ?? 0) < 1,
                spentRx = tactical && (e.surprised ? 0 : r?.reaction ?? 1) < 1,
            };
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
            bar.common.Add(Slot("heal", "Heal Draught", "act", "Pour a healing draught into an adjacent ally, or drink it yourself.",
                Block(needAction), pending == "heal", null, null, "Melee"));
            if (shade) bar.common.Add(Slot("help", "Help", "free", "As a Shade: give an ally advantage on their next roll.", null, pending == "help"));

            bar.turn.Add(Slot("hide", e.hidden ? "Stop Hiding" : "Hide", tactical && !e.hidden ? "act" : "free",
                e.hidden ? "Step out of hiding." : "Slip out of sight. Works best in shadow, behind cover, away from watchers.", Block(), e.hidden, "H"));
            bar.turn.Add(Slot("group_hide", "Group Hide", "free", "Douse the torch, then every hero not in plain sight tries to hide.",
                tactical ? "Exploring only. In combat each hero hides on their own turn" : Block(), false, "Shift+H"));
            bar.turn.Add(Slot("torch", torch == null ? "Torch" : torch.lightOff ? "Light Torch" : "Douse Torch", "free",
                torch == null ? "Nobody is carrying a torch." : torch.name + "'s torch. Light helps you see, and helps them see you.", torch == null ? "No torch" : null));
            bar.turn.Add(Slot("interact", "Interact", "free", "Loot a container or use a lever (free), or flip a table or push a prop (Action).", Block(), pending == "interact"));
            bar.turn.Add(Slot("delay", "Delay", "free", "Step back in the initiative order and act later this round.", Block(onlyCombat)));
            bar.turn.Add(Slot("short_rest", "Short Rest", "free", "Catch your breath: short-rest pools refill and each hero may spend a Hit Die.", tactical ? "Not during combat" : null));
            if (s.parley == null && Parley.Nearby(s, id).Count > 0)
                bar.turn.Insert(0, Slot("parley", "Parley", "free", "Talk to the nearest available speaker. Shift-click a guard to attack instead.", Block(), false, null, "speech", "8 tiles", "Line of sight"));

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
            if (!floor && boss == null) return null;
            string Status(Entity e) => e.dead ? "Fallen" : Conditions.Has(e, "shade") ? "Shade" : Conditions.Has(e, "downed") ? "Downed" : "Standing";
            var defeat = party.Any(e => e.kind == "pc") && party.All(e => Status(e) != "Standing");
            if (!defeat && !(boss != null && boss.dead && s.mode == "free_roam")) return null;
            bool Relic(string id) => Items.Get(id) is Item item && item.consumable == null && item.rarity != "common";
            var held = party.Where(e => e.equipped != null).SelectMany(e => e.equipped.Values).Count(Relic);
            return new SummaryVM
            {
                outcome = defeat ? "defeat" : "victory", room = floor ? "Act I · The Whispering Cellars" : room, seed = s.seed,
                level = party.FirstOrDefault(e => e.kind == "pc")?.classKit?.level ?? 1, rounds = s.round, events = s.seq,
                foes = all.Count(e => e.faction == "hostile" && e.dead),
                relics = held + s.stash.Where(p => Relic(p.Key)).Sum(p => p.Value),
                roster = party.Select(e => (e.name, Status(e))).ToList(),
            };
        }
    }
}
