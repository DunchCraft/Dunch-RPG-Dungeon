// The Hero Tome: a three column book over the board with the character sheet (C), the paperdoll and shared stash (I) and
// the talent tree with its ascension preview (T). It reads a TomeModel and only ever dispatches intents.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aetherfall.UI
{
    public enum TomeTab { Character, Inventory, Talents }

    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public sealed class HeroTomeController : IDisposable
    {
        static readonly (TomeTab tab, string name, string label)[] Tabs =
        {
            (TomeTab.Character, "character", "Character [C]"), (TomeTab.Inventory, "inventory", "Equipment & Inventory [I]"), (TomeTab.Talents, "talents", "Talents & Ascension [T]"),
        };
        static readonly Dictionary<string, string> AbilityIcons = new Dictionary<string, string>
        {
            { "STR", "sword" }, { "DEX", "pinning_arrow" }, { "CON", "shield_wall" }, { "INT", "tome" }, { "WIS", "c_light" }, { "CHA", "speech" },
        };
        static readonly string[] Left = { "helm", "cloak", "armor", "main_hand", "boots" }, Right = { "amulet", "gloves", "belt", "ring", "off_hand" };
        static readonly Dictionary<string, string> Anchors = new Dictionary<string, string>
        {
            { "helm", "head" }, { "cloak", "shoulder" }, { "armor", "chest" }, { "main_hand", "main" }, { "boots", "foot" },
            { "amulet", "neck" }, { "gloves", "hand" }, { "belt", "waist" }, { "ring", "finger" }, { "off_hand", "off" },
        };
        static readonly string[] Filters = { "All", "Weapons & Shields", "Armor", "Accessories", "Consumables" };
        // the doll is laid out in fixed pixels so the leader lines always meet the slots and the miniature
        const float DollW = 340, DollH = 425, Row = 85, IconSize = 46, Column = 92, ShotW = 283, ShotH = 425;

        readonly HudController hud;
        readonly VisualElement layer;
        readonly PaperdollStage stage;
        VisualElement veil, window, page, lines;
        TomeTab tab = TomeTab.Character;
        string filter = "All", picked, over, shownHero;
        int path;
        VisualElement inspect;

        public bool IsOpen => veil != null;
        public TomeTab Page => tab;
        public PaperdollStage Stage => stage;
        public TomeModel Model { get; private set; }

        public HeroTomeController(HudController hud, VisualElement layer)
        {
            this.hud = hud;
            this.layer = layer;
            stage = new PaperdollStage(hud.board, hud.transform);
        }

        public void Open(TomeTab to)
        {
            if (hud.Model == null || hud.board.Selected == null) return;
            tab = to;
            if (veil == null)
            {
                hud.Kit.Hide();
                hud.Root.AddToClassList("tome-open");
                veil = Kit.El("veil tome-veil");
                veil.name = "tome-veil";
                veil.RegisterCallback<ClickEvent>(e => { if (e.target == veil) Close(); });
                layer.Add(veil);
            }
            Draw(hud.Model);
        }

        public void Toggle(TomeTab to)
        {
            if (IsOpen && tab == to) Close();
            else Open(to);
        }

        public void Close()
        {
            if (veil == null) return;
            veil.RemoveFromHierarchy();
            hud.Root.RemoveFromClassList("tome-open");
            veil = window = page = lines = inspect = null;
            stage.Hide();
            hud.Kit.Hide();
            hud.Invalidate();
        }

        public void Tick() => stage.Tick();

        public void Dispose() => stage.Dispose();

        public void Draw(HudModel m)
        {
            if (veil == null) return;
            var selected = hud.board.Selected;
            var hero = m.heroes.FirstOrDefault(h => h.id == selected);
            Model = hero == null ? null : TomeModel.Build(hud.board.State, hero);
            if (Model == null) { Close(); return; }
            if (shownHero != hero.id) { shownHero = hero.id; path = 0; picked = over = null; }
            hud.Kit.Hide();
            veil.Clear();
            lines = null;
            var kit = hud.Kit;
            window = kit.Window("tome", 0.5f);
            window.name = "tome";
            veil.Add(window);
            foreach (var corner in new[] { "tl", "tr", "bl", "br" }) window.Add(kit.Sprite("corner_" + corner, 62, "bracket " + corner));
            var crown = Kit.El("t-crown", Kit.Text("Aetherfall: The Living Codex", "t-crown-text"));
            kit.Skin(crown, "plaque_title", 0.4f);
            window.Add(crown);

            var switcher = Kit.Layer("t-switch");
            foreach (var h in m.heroes.Where(h => h.key > 0))
            {
                var id = h.id;
                var on = id == hero.id;
                var button = Kit.El("t-who" + (on ? " on" : ""), Kit.Trimmed(kit.Medallion(h.portrait, 24, on ? "ring_gold" : "ring_bronze"), h.trim), Kit.Text($"{h.name}  Lvl {h.level}", "t-who-name"));
                button.name = "tome-hero-" + id;
                kit.Skin(button, on ? "btn_gold" : "btn", 0.34f);
                Kit.Press(button, () => hud.Pick(id));
                switcher.Add(button);
            }
            window.Add(switcher);
            var close = Kit.El("t-close");
            close.name = "tome-close";
            kit.Skin(close, "btn_close", 0.4f);
            close.Add(kit.Icon("close", 12));
            Kit.Press(close, Close);
            kit.Tip(close, "Close", "Press Esc");
            window.Add(close);

            var tabs = Kit.Layer("t-tabs");
            foreach (var (which, name, label) in Tabs)
            {
                var button = Kit.El("t-tab" + (tab == which ? " on" : ""), Kit.Text(label, "t-tab-label"));
                button.name = "tab-" + name;
                kit.Skin(button, tab == which ? "tab_on" : "tab_off", 0.4f);
                var to = which;
                Kit.Press(button, () => Open(to));
                tabs.Add(button);
            }
            window.Add(tabs);
            var tactical = hud.board.State.mode == "tactical";
            var locked = hero.isOut ? "This hero cannot act" : tactical && hud.board.State.turn.active != hero.id ? "Waiting for their turn" : null;
            window.Add(Kit.Text(locked == null ? "" : $"Inspecting {hero.name} · {locked}", "t-locked"));

            page = Kit.Layer("t-page");
            window.Add(page);
            if (tab == TomeTab.Character) Character(Model);
            else if (tab == TomeTab.Inventory) Inventory(Model, m);
            else Talents(Model);
            if (tab != TomeTab.Inventory) stage.Hide();
        }

        // ---------------------------------------------------------------- shared pieces

        static string Title(HeroVM h) => $"{h.name} · Level {h.level}{(h.cls != null ? " " + h.cls : "")}";

        VisualElement Panel(string classes, string heading)
        {
            var column = Kit.El("t-column " + classes);
            hud.Kit.Skin(column, "frame", 0.45f);
            if (heading != null)
            {
                var head = Kit.El("t-head", Kit.Text(heading, "t-head-text"));
                hud.Kit.Skin(head, "header", 0.34f);
                column.Add(head);
            }
            return column;
        }

        VisualElement Plaque(string text)
        {
            var label = Kit.El("t-plaque-pill", Kit.Text(text, "t-plaque-text"));
            hud.Kit.Skin(label, "pill_slate", 0.34f);
            return Kit.Layer("t-plaque", label);
        }

        VisualElement Cell(string frame, string icon, float size)
        {
            var cell = Kit.El("t-cell");
            cell.style.width = cell.style.height = size;
            hud.Kit.Skin(cell, frame, 0.4f);
            var painted = hud.Kit.Assets.Painted(icon);
            cell.Add(hud.Kit.Icon(icon, Mathf.Round(size * (painted ? 0.84f : 0.6f))));
            return cell;
        }

        VisualElement Gauge(int value, int max, int trauma)
        {
            var bar = Kit.El("bar t-hpbar");
            hud.Kit.Skin(bar, "track", 0.4f);
            var fill = Kit.Layer("fill");
            hud.Kit.Skin(fill, "fill_hp", 0.35f);
            fill.style.width = Length.Percent(max > 0 ? Mathf.Clamp01((float)value / max) * 100 : 0);
            bar.Add(fill);
            if (trauma > 0)
            {
                // the wound is the part of the track healing cannot reach, taken from the right
                var lost = Kit.Layer("fill trauma");
                hud.Kit.Skin(lost, "fill_trauma", 0.35f);
                lost.style.width = Length.Percent(max > 0 ? Mathf.Clamp01((float)trauma / max) * 100 : 0);
                bar.Add(lost);
            }
            return bar;
        }

        static TipVM Tip(string name, string icon, IEnumerable<string> tipLines, params string[] badges)
        {
            var tip = new TipVM { name = name, icon = icon };
            tip.lines.AddRange(tipLines);
            tip.badges.AddRange(badges);
            return tip;
        }

        void Sheet(VisualElement column, TomeModel v, bool full)
        {
            var kit = hud.Kit;
            var h = v.hero;
            var body = Kit.Layer("t-sheet");
            column.Add(body);
            var hp = Kit.Layer("t-vitals",
                Kit.Text($"HP: {h.hp} / {h.maxHp}" + (h.wardMax > 0 ? $"   Ward {h.ward}/{h.wardMax}" : ""), "t-hp"),
                Gauge(h.hp, h.maxHp, h.trauma),
                Kit.Text($"Move: {v.speed:0.#} tiles ({v.speed * 5:0} ft)", "t-hp"));
            if (h.trauma > 0)
                kit.Tip(hp, $"HP: {h.hp} / {h.maxHp} ({h.trauma} Trauma)", "Trauma is a wound healing cannot close. A healing draught mends it; a rest clears it.");
            var ac = Kit.El("t-ac", kit.Sprite("ac_shield", full ? 80 : 70), Kit.Layer("t-ac-text", Kit.Text("AC", "t-ac-label"), Kit.Text(v.ac.ToString(), "t-ac-value")));
            ac.name = "tome-ac";
            kit.Tip(ac, Tip("Armor Class " + v.ac, "shield", v.armorLines));
            body.Add(Kit.Layer("t-hero", Kit.Trimmed(kit.Medallion(h.portrait, full ? 88 : 70, "ring_gold"), h.trim), hp, ac));

            body.Add(Plaque("Attributes"));
            var attributes = Kit.Layer("t-attributes");
            foreach (var a in v.attributes)
            {
                var plate = Kit.El("t-attr" + (a.trained ? " trained" : ""), kit.Icon(AbilityIcons[a.id], 22),
                    Kit.Layer("t-attr-text", Kit.Text($"{a.id}: {a.score}", "t-attr-score"), Kit.Text($"Save {HudModel.Signed(a.save)}{(a.trained ? " · Prof." : "")}", "t-attr-save")),
                    Kit.Text($"({HudModel.Signed(a.mod)})", "t-attr-mod"));
                plate.name = "attr-" + a.id;
                kit.Skin(plate, a.trained ? "attr_plaque_on" : "attr_plaque", 0.34f);
                kit.Tip(plate, Tip($"{a.id} saving throw {HudModel.Signed(a.save)}", AbilityIcons[a.id], a.lines));
                attributes.Add(plate);
            }
            body.Add(attributes);

            body.Add(Plaque("Skills & Proficiencies"));
            var half = (v.skills.Count + 1) / 2;
            var left = Kit.Layer("t-skillcol");
            var right = Kit.Layer("t-skillcol");
            for (var i = 0; i < v.skills.Count; i++)
            {
                var s = v.skills[i];
                var pip = s.training == null ? Kit.Layer("t-dotless") : Kit.Layer("t-pip", kit.Sprite(s.training == "expert" ? "pip_star" : "pip_dia", 12));
                var line = Kit.El("t-skill" + (s.training != null ? " " + s.training : ""), pip, Kit.Text($"{s.name}: {HudModel.Signed(s.bonus)}", "t-skill-name"));
                var badges = s.training == null ? new[] { s.stat } : new[] { s.stat, s.training == "expert" ? "Expertise" : "Proficient" };
                kit.Tip(line, Tip(s.name, null, s.lines, badges));
                (i < half ? left : right).Add(line);
            }
            body.Add(Kit.Layer("t-skills", left, right));
            body.Add(Kit.Layer("t-key", kit.Sprite("pip_star", 11), Kit.Text("Expertise", "t-key-text"), kit.Sprite("pip_dia", 11), Kit.Text("Proficient", "t-key-text")));
            body.Add(Plaque("Passive Stats"));
            body.Add(Kit.Layer("t-passive", Kit.Text($"Perception: {v.perception}", "t-passive-item"), Kit.Text($"Insight: {v.insight}", "t-passive-item"),
                Kit.Text("Darkvision: " + (v.darkvision > 0 ? (v.darkvision * 5).ToString("0") + " ft" : "None"), "t-passive-item")));
        }

        // ---------------------------------------------------------------- character

        void Character(TomeModel v)
        {
            var kit = hud.Kit;
            var sheet = Panel("t-wide", Title(v.hero));
            Sheet(sheet, v, true);
            var ledger = Panel("t-wide", "Combat Ledger");
            var body = Kit.Layer("t-sheet");
            ledger.Add(body);
            if (v.hero.pools.Count > 0)
            {
                var pools = Kit.Layer("t-pools");
                foreach (var p in v.hero.pools) pools.Add(hud.Pool(p, 18));
                body.Add(pools);
            }
            var rows = new[]
            {
                ("Armor Class", v.ac.ToString()), ("Hit Points · d" + v.hitDie, $"{v.hero.hp} / {v.hero.maxHp}" + (v.hero.trauma > 0 ? $" ({v.hero.trauma} Trauma)" : "")), ("Initiative", HudModel.Signed(v.initiative)),
                ("Speed", $"{v.speed:0.#} tiles"), (v.weapon, HudModel.Signed(v.attack) + " to hit"), ("Damage", v.damage),
                ("Spell Attack", HudModel.Signed(v.spellAttack)), ("Spell Save DC", v.spellDc.ToString()),
            };
            foreach (var (label, value) in rows)
            {
                var line = Kit.El("ledger-line", Kit.Text(label, "ledger-label"), Kit.Text(value, "ledger-value"));
                if (label == "Armor Class") kit.Tip(line, Tip("Armor Class", "shield", v.armorLines));
                body.Add(line);
            }
            body.Add(Plaque("Build Passives"));
            var traits = Kit.Layer("t-traits");
            foreach (var (name, desc) in v.passives)
            {
                var trait = Kit.El("t-trait", Kit.Text(name, "t-trait-name"));
                kit.Skin(trait, "pill_slate", 0.34f);
                kit.Tip(trait, name, desc);
                traits.Add(trait);
            }
            if (v.passives.Count == 0) traits.Add(Kit.Text("Equip enchanted gear or learn a talent to gain passives.", "dim"));
            body.Add(traits);
            page.Add(Kit.Layer("t-char", sheet, ledger));
        }

        // ---------------------------------------------------------------- equipment, stash and inspection card

        void Inventory(TomeModel v, HudModel m)
        {
            var kit = hud.Kit;
            var entity = v.hero.id;
            stage.Show(hud.board.State.E(entity));

            var doll = Panel("t-doll-col", "Equipment • Paperdoll");
            var frame = Kit.Layer("doll");
            frame.style.width = DollW;
            frame.style.height = DollH;
            var shot = new Image { image = stage.Texture, scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            shot.name = "doll-shot";
            shot.userData = stage.Key;
            shot.AddToClassList("doll-shot");
            shot.style.left = (DollW - ShotW) / 2;
            shot.style.width = ShotW;
            shot.style.height = ShotH;
            frame.Add(shot);
            lines = Kit.Layer("leaders");
            lines.name = "leaders";
            lines.generateVisualContent += Leaders;
            frame.Add(lines);
            frame.Add(Slots(v, Left, true));
            frame.Add(Slots(v, Right, false));
            doll.Add(frame);
            doll.Add(Kit.Layer("doll-name", Kit.Text(v.hero.name, "doll-hero"), Kit.Text($"{v.weapon} · {HudModel.Signed(v.attack)} to hit · {v.damage}", "doll-weapon")));

            var visible = v.stash.Where(i => filter == "All" || i.category == filter).ToList();
            var cells = Math.Max(20, (visible.Count + 4) / 5 * 5);
            var vault = Panel("t-vault", $"Inventory ({v.stash.Count}/{Math.Max(20, (v.stash.Count + 4) / 5 * 5)} Slots)");
            var bar = Kit.Layer("t-filters");
            foreach (var name in Filters)
            {
                var chip = Kit.El("t-filter" + (filter == name ? " on" : ""), Kit.Text(name == "Weapons & Shields" ? "Weapons" : name, "t-filter-label"));
                chip.name = "filter-" + name.Split(' ')[0];
                kit.Skin(chip, filter == name ? "btn_gold" : "btn", 0.34f);
                var to = name;
                Kit.Press(chip, () => { filter = to; over = null; Draw(hud.Model); });
                bar.Add(chip);
            }
            vault.Add(bar);

            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            scroll.AddToClassList("t-items");
            var grid = Kit.Layer("t-grid");
            var shown = visible.FirstOrDefault(i => i.item.id == picked) ?? visible.FirstOrDefault();
            foreach (var g in visible)
            {
                var item = g;
                var cell = Kit.El("t-item" + (shown == g ? " sel" : ""), kit.Icon(g.icon, kit.Assets.Painted(g.icon) ? 48 : 34));
                cell.name = "item-" + g.item.id;
                kit.Skin(cell, "slot_" + g.item.rarity, 0.4f);
                if (shown == g)
                {
                    var lit = Kit.Layer("t-lit");
                    kit.Skin(lit, "slot_selected", 0.4f);
                    cell.Add(lit);
                }
                if (g.qty > 1) cell.Add(Kit.Text(g.qty.ToString(), "t-count"));
                kit.Tip(cell, () => item.tip);
                cell.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.clickCount > 1) { Use(item, entity); return; }
                    picked = item.item.id;
                    over = null;
                    Draw(hud.Model);
                });
                cell.RegisterCallback<PointerEnterEvent>(_ => { over = item.item.id; Inspect(v, item, m); });
                grid.Add(cell);
            }
            for (var i = visible.Count; i < cells; i++)
            {
                var empty = Kit.El("t-item empty");
                kit.Skin(empty, "inv_cell", 0.4f);
                grid.Add(empty);
            }
            grid.RegisterCallback<PointerLeaveEvent>(_ => { over = null; Inspect(v, shown, m); });
            scroll.Add(grid);
            vault.Add(scroll);
            inspect = Kit.El("t-inspect");
            inspect.name = "inspect";
            vault.Add(inspect);
            Inspect(v, shown, m);

            var summary = Panel("t-summary", Title(v.hero));
            Sheet(summary, v, false);
            page.Add(Kit.Layer("t-inv", doll, vault, summary));
            // the anchors need the miniature posed by one frame of its idle before the lines are drawn
            lines.schedule.Execute(() => lines?.MarkDirtyRepaint()).StartingIn(60);
        }

        VisualElement Slots(TomeModel v, string[] ids, bool left)
        {
            var kit = hud.Kit;
            var entity = v.hero.id;
            var column = Kit.Layer("t-slots " + (left ? "left" : "right"));
            foreach (var id in ids)
            {
                var slot = v.slots.First(x => x.id == id);
                var g = slot.gear;
                var holder = Kit.El("t-slot" + (slot.reason != null ? " blocked" : ""));
                holder.name = "doll-" + id;
                if (g != null) holder.Add(Cell("slot_" + g.item.rarity, g.icon, IconSize));
                else
                {
                    var painted = kit.Assets.Find("slot/" + id);
                    var cell = Kit.El("t-cell", painted != null ? Kit.Picture(painted, 34, classes: "ghost") : kit.Sprite("slot_bg_" + id, 30, "ghost"));
                    cell.style.width = cell.style.height = IconSize;
                    kit.Skin(cell, "inv_cell", 0.4f);
                    holder.Add(cell);
                }
                holder.Add(Kit.Text(g != null ? g.item.name : slot.name, "gname"));
                holder.Add(Kit.Text(g != null ? HudModel.Words(g.item.rarity) : slot.reason != null ? "Two-handed" : "Empty", "rar" + (g != null ? " r-" + g.item.rarity : "")));
                TipVM tip;
                if (g != null)
                {
                    tip = new TipVM { icon = g.tip.icon, name = g.tip.name, cost = g.tip.cost, desc = g.tip.desc, reason = g.reason };
                    tip.badges.AddRange(g.tip.badges);
                    tip.lines.Add("Click to unequip");
                    tip.lines.AddRange(g.tip.lines);
                }
                else tip = new TipVM { name = slot.name, desc = $"Empty {slot.name.ToLowerInvariant()} slot", reason = slot.reason };
                kit.Tip(holder, tip);
                if (g != null)
                {
                    var key = id;
                    Kit.Press(holder, () => hud.board.Dispatch(new In.UnequipItem { entity = entity, slot = key }), g.reason != null);
                }
                column.Add(holder);
            }
            return column;
        }

        void Leaders(MeshGenerationContext context)
        {
            if (Model == null) return;
            var p = context.painter2D;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            foreach (var (ids, left) in new[] { (Left, true), (Right, false) })
                for (var i = 0; i < ids.Length; i++)
                {
                    var worn = Model.slots.First(x => x.id == ids[i]).gear != null;
                    var path = LeaderPath(ids[i], i, left);
                    void Stroke(Color colour, float width)
                    {
                        p.strokeColor = colour;
                        p.lineWidth = width;
                        p.BeginPath();
                        p.MoveTo(path[0]);
                        for (var k = 1; k < path.Count; k++) p.LineTo(path[k]);
                        p.Stroke();
                    }
                    Stroke(new Color(0.03f, 0.02f, 0.01f, 0.75f), 4);
                    Stroke(worn ? new Color(0.93f, 0.77f, 0.43f) : new Color(0.55f, 0.44f, 0.27f, 0.75f), 1.6f);
                    var end = path[path.Count - 1];
                    void Dot(Color colour, float radius)
                    {
                        p.fillColor = colour;
                        p.BeginPath();
                        p.Arc(end, radius, 0, 360);
                        p.Fill();
                    }
                    if (worn) Dot(new Color(1, 0.82f, 0.45f, 0.28f), 6);
                    Dot(worn ? new Color(1, 0.88f, 0.6f) : new Color(0.6f, 0.5f, 0.32f), 2.6f);
                }
        }

        /// <summary>Level from the slot first, then 45 degrees into the body; when the drop is steeper than the gap, 45 degrees and then straight down.</summary>
        public List<Vector2> LeaderPath(string slot, int index, bool left)
        {
            var at = stage.Anchor(Anchors[slot]);
            var ax = (DollW - ShotW) / 2 + at.x * ShotW;
            var ay = at.y * ShotH;
            float dir = left ? 1 : -1;
            var sx = left ? Column / 2 + IconSize / 2 : DollW - Column / 2 - IconSize / 2;
            var sy = index * Row + IconSize / 2;
            var room = (ax - sx) * dir;
            var rise = Mathf.Abs(ay - sy);
            var path = new List<Vector2> { new Vector2(sx, sy) };
            if (room - rise >= 6) path.Add(new Vector2(ax - dir * rise, sy));
            else
            {
                path.Add(new Vector2(sx + dir * 6, sy));
                path.Add(new Vector2(ax, sy + Mathf.Sign(ay - sy) * Mathf.Max(0, room - 6)));
            }
            path.Add(new Vector2(ax, ay));
            return path;
        }

        void Use(ItemVM g, string entity)
        {
            hud.Kit.Hide();
            if (g.reason != null) { hud.board.Say(g.reason); return; }
            hud.board.Dispatch(g.item.consumable != null ? new In.UseItem { entity = entity, item = g.item.id } : (Intent)new In.EquipItem { entity = entity, item = g.item.id });
        }

        void Inspect(TomeModel v, ItemVM shown, HudModel m)
        {
            if (inspect == null) return;
            var kit = hud.Kit;
            inspect.Clear();
            inspect.userData = shown?.item.id;
            if (shown == null)
            {
                inspect.Add(Kit.Text(v.stash.Count > 0 ? "No items in this category." : "The party stash is empty.", "dim"));
                if (v.stash.Count == 0 && hud.solo == null && (hud.coop as CoopTable)?.Seated != true)
                {
                    var load = kit.Button("Load Sample Vault", "btn_gold", () => hud.board.Dispatch(new In.GrantSampleLoot()), "wide");
                    load.name = "load-vault";
                    inspect.Add(load);
                }
                return;
            }
            var item = shown;
            var use = kit.Button(shown.item.consumable != null ? "Use" : "Equip", "btn_gold", () => Use(item, v.hero.id), "wide", shown.reason != null);
            use.name = "inspect-use";
            inspect.Add(Kit.Layer("t-inspect-head r-" + shown.item.rarity,
                Kit.Layer("t-inspect-title", Kit.Text(shown.item.name, "t-inspect-name"),
                    Kit.Text($"{HudModel.Words(shown.item.rarity)} {shown.kind}{(shown.qty > 1 ? " · ×" + shown.qty : "")}", "rar r-" + shown.item.rarity)),
                use));
            var facts = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            facts.AddToClassList("t-facts");
            if (shown.stats.Count > 0) facts.Add(Kit.Text(string.Join(" · ", shown.stats), "t-stats"));
            if (shown.passives.Count > 0 || shown.against != null)
            {
                var callout = Kit.Layer("callout");
                if (shown.passives.Count > 0) callout.Add(Kit.Text("Passive: " + string.Join(" · ", shown.passives), "callout-text"));
                if (shown.against != null) callout.Add(Kit.Text($"Versus {shown.against}: {(shown.delta.Count > 0 ? string.Join(", ", shown.delta) : "no stat change")}", "callout-text"));
                facts.Add(callout);
            }
            facts.Add(Kit.Text(shown.item.lore, "t-lore"));
            if (shown.reason != null) facts.Add(Kit.Text(shown.reason, "reason"));
            inspect.Add(facts);
        }

        // ---------------------------------------------------------------- talents and ascension

        void Talents(TomeModel v)
        {
            var kit = hud.Kit;
            var h = v.hero;
            var entity = h.id;
            path = Mathf.Clamp(path, 0, v.ascensions.Length - 1);
            var p = v.ascensions[path];
            var main = v.attributes.First(x => x.id == v.primary);
            var best = v.skills.Aggregate((a, b) => b.bonus > a.bonus ? b : a);

            var card = Panel("t-card", null);
            card.Add(Plaque(Title(h)));
            card.Add(Kit.Layer("t-portrait", Kit.Trimmed(kit.Medallion(h.portrait, 84, "ring_gold"), h.trim)));
            var pills = Kit.Layer("t-pills");
            void Pill(VisualElement picture, string text, TipVM tip)
            {
                var pill = Kit.El("t-pill", picture, Kit.Text(text, "t-pill-text"));
                kit.Skin(pill, "pill_slate", 0.34f);
                kit.Tip(pill, tip);
                pills.Add(pill);
            }
            Pill(kit.Icon(AbilityIcons[main.id], 14), $"{main.id}: {main.score}", Tip("Primary attribute", AbilityIcons[main.id], main.lines));
            Pill(kit.Sprite("pip_star", 12), $"{best.name}: {HudModel.Signed(best.bonus)}", Tip("Best skill", null, best.lines));
            var pool = h.pools.FirstOrDefault();
            if (pool != null) Pill(kit.Sprite("pip_spark", 12), $"{pool.label}: {pool.cur}/{pool.max}", Tip(pool.label, null, new[] { pool.tip }));
            card.Add(pills);

            var paths = Panel("t-paths", null);
            var circle = kit.Sprite("ascension_circle", 156, "circle");
            var crest = kit.Sprite("crest_" + v.classId, 86, "crest");
            var ribbon = Kit.Layer("t-banner", kit.Sprite("ascension_ribbon", 92, "ribbon"),
                Kit.Layer("t-banner-text", Kit.Text("Level 10 Ascension Preview", "t-banner-small"), Kit.Text(p.name, "t-banner-name")));
            paths.Add(Kit.Layer("t-ritual", Kit.Layer("t-center", circle), Kit.Layer("t-center", crest), ribbon));
            paths.Add(Kit.Text(p.classes.Length == 1 ? $"Pure {HudModel.Words(p.classes[0])} Mastery" : string.Join(" + ", p.classes.Select(HudModel.Words)) + " Hybrid Evolution", "t-path-kind"));
            paths.Add(Kit.Text($"{p.title}. {p.summary}", "t-path-text"));
            paths.Add(Kit.Text("Keystone: " + p.keystone, "t-path-text"));
            var medals = Kit.Layer("t-medals");
            for (var i = 0; i < v.ascensions.Length; i++)
            {
                var ascension = v.ascensions[i];
                var index = i;
                var face = Kit.Layer("t-medal-face", kit.Sprite(i == path ? "path_on" : "path_off", 46),
                    Kit.Layer("t-center", kit.Icon(ascension.icon, 24)), kit.Sprite("badge_padlock", 17, "lock"));
                var medal = Kit.El("t-medal" + (i == path ? " on" : ""), face, Kit.Text(ascension.name, "t-medal-name"));
                medal.name = "path-" + ascension.id;
                Kit.Press(medal, () => { path = index; Draw(hud.Model); });
                kit.Tip(medal, Tip(ascension.name, ascension.icon, new[] { ascension.summary }, "Unlocks at level 10"));
                medals.Add(medal);
            }
            paths.Add(medals);

            var tree = Panel("t-tree", null);
            var points = Kit.El("t-points", kit.Sprite("crest_" + v.classId, 30), Kit.Text($"{v.className} Base Talent Tree", "t-points-title"));
            kit.Skin(points, "header", 0.34f);
            void Count(string text, bool some)
            {
                var pill = Kit.El("t-pill" + (some ? " some" : ""), Kit.Text(text, "t-pill-text"));
                kit.Skin(pill, "pill_slate", 0.34f);
                points.Add(pill);
            }
            Count($"{v.learned} / {v.learned + v.unspent} Points Allocated", false);
            Count($"{v.unspent} Point{(v.unspent == 1 ? "" : "s")} Available", v.unspent > 0);
            tree.Add(points);

            var branches = Kit.Layer("t-branches");
            foreach (var b in v.branches)
            {
                var column = Kit.El("t-branch " + b.skin);
                kit.Skin(column, b.skin == "act" ? "tray_act" : b.skin == "bon" ? "tray_bon" : "tray_rx", 0.4f);
                column.Add(Kit.Layer("t-branch-name", Kit.Layer("t-center", kit.Sprite("ribbon_" + b.skin, 58)), Kit.Text(b.name, "t-branch-title")));
                var metal = b.skin == "act" ? "em" : b.skin == "bon" ? "am" : "ay";
                for (var i = 0; i < b.nodes.Count; i++)
                {
                    var node = b.nodes[i];
                    var t = node.talent;
                    if (i > 0)
                    {
                        var link = $"pipe_{metal}_{(b.nodes[i - 1].learned ? "on" : "off")}";
                        column.Add(Kit.Layer("t-pipe", kit.Sprite(link, 36), kit.Sprite(link, 36), kit.Sprite(link, 36)));
                    }
                    var jewel = Kit.Layer("t-jewel", kit.Sprite(node.learned ? $"slot_{b.skin}_on" : node.available ? "slot_" + b.skin : "slot_off", 62),
                        Kit.Layer("t-center", kit.Icon(node.icon, kit.Assets.Painted(node.icon) ? 46 : 30)));
                    if (!node.learned && !node.available) jewel.Add(kit.Sprite("badge_padlock", 20, "lock"));
                    // a ring of light marks what can be learned now
                    if (node.available) jewel.Insert(0, kit.Sprite("halo", 94, "halo"));
                    var view = Kit.El("t-node " + (node.learned ? "learned" : node.available ? "available" : "sealed"), jewel,
                        Kit.Text(t.name, "t-node-name"), Kit.Text((node.learned ? "[1/1]" : "[0/1]") + (node.available ? " · Learn" : ""), "t-node-rank"));
                    view.name = "talent-" + t.id;
                    var tip = new TipVM { name = $"{t.name} · Tier {t.tier} {(node.learned ? "[1/1]" : "[0/1]")}", icon = node.icon, desc = t.description, reason = node.learned ? null : node.reason };
                    tip.badges.Add("Passive");
                    tip.badges.Add(b.name);
                    tip.badges.Add(node.learned ? "Learned" : "1 point");
                    kit.Tip(view, tip);
                    Kit.Press(view, () => hud.board.Dispatch(new In.SpendTalent { entity = entity, talent = t.id }), !node.available);
                    column.Add(view);
                }
                branches.Add(column);
            }
            tree.Add(branches);
            var foot = Kit.El("t-foot", Kit.Text("Heroes earn 1 point per level from 2 to 5.", "t-foot-text"));
            kit.Skin(foot, "header", 0.34f);
            var reset = kit.Button("Reset Talents", "btn_oct_gold", () => hud.board.Dispatch(new In.ResetTalents { entity = entity }), "wide", v.resetReason != null);
            reset.name = "reset-talents";
            kit.Tip(reset, () => new TipVM { name = "Reset talents", desc = "Refund all learned talents outside combat.", reason = v.resetReason });
            foot.Add(reset);
            tree.Add(foot);
            page.Add(Kit.Layer("t-tal", Kit.Layer("t-side", card, paths), tree));
        }
    }
}
