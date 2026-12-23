// The heads-up display: one UI Toolkit panel over the board. It draws a snapshot of the game, redrawing a part only when
// the game has changed, and turns clicks and hot keys into the board's orders.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aetherfall.Engine;
using Aetherfall.View;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aetherfall.UI
{
    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public sealed class HudController : MonoBehaviour
    {
        public const float RailWidth = 300, SouthHeight = 168;

        public TabletopBoard board;
        /// <summary>Asked to put another board on the table.</summary>
        public Action<string> load;
        /// <summary>Asked to put a board already built on the table (a contract, a saved run).</summary>
        public Action<Scenario> put;
        public IDungeonMaster dm = new NoDungeonMaster();
        public ICoopTable coop = new NoCoopTable();
        /// <summary>The save, on the launch scene; null elsewhere.</summary>
        public SoloSaveManager solo;

        public UiAssets Assets { get; private set; }
        public Kit Kit { get; private set; }
        public HudModel Model { get; private set; }
        public UIDocument Document { get; private set; }
        public VisualElement Root { get; private set; }
        public CrownView Crown { get; private set; }
        public CodexView Codex { get; private set; }
        public ActionBarView Bar { get; private set; }
        public ModalViews Modals { get; private set; }
        public HeroTomeController Tome { get; private set; }
        /// <summary>The panel size in its own units, after scaling.</summary>
        public Vector2 Size { get; private set; }

        PanelSettings panel;
        VisualElement ribbon, rail, south;
        string signature;
        bool dirty;

        public static HudController Create(TabletopBoard board, UiAssets assets)
        {
            var go = new GameObject("HUD");
            go.transform.SetParent(board.transform, false);
            var hud = go.AddComponent<HudController>();
            hud.Init(board, assets);
            return hud;
        }

        void Init(TabletopBoard target, UiAssets assets)
        {
            board = target;
            Assets = assets;
            Kit = new Kit(assets);
            // a copy, so the scale and a test's render target never touch the asset
            panel = Instantiate(assets.panel);
            var holder = new GameObject("Document");
            holder.transform.SetParent(transform, false);
            holder.SetActive(false);
            Document = holder.AddComponent<UIDocument>();
            Document.panelSettings = panel;
            Document.visualTreeAsset = assets.root;
            holder.SetActive(true);

            var top = Document.rootVisualElement;
            top.pickingMode = PickingMode.Ignore;
            top.StretchToParentSize();
            top.styleSheets.Add(assets.kit);
            top.styleSheets.Add(assets.styles);
            Root = top.Q("hud");
            foreach (var name in new[] { "ribbon", "rail", "floaters", "south", "codex", "forecast", "bar", "parley", "tome-layer", "modal-layer", "tip-layer" })
                Root.Q(name).pickingMode = PickingMode.Ignore;
            ribbon = Root.Q("ribbon");
            rail = Root.Q("rail");
            south = Root.Q("south");
            Kit.TipLayer(Root.Q("tip-layer"));

            Crown = new CrownView(this, Root.Q("crown"));
            Codex = new CodexView(this, Root.Q("codex"), Root.Q("forecast"), Root.Q("floaters"));
            Bar = new ActionBarView(this, Root.Q("bar"));
            Modals = new ModalViews(this, Root.Q("modal-layer"), Root.Q("parley"));
            Tome = new HeroTomeController(this, Root.Q("tome-layer"));

            board.Loaded += OnLoaded;
            board.Fed += OnFed;
            if (board.Store != null) OnLoaded();
        }

        void OnDestroy()
        {
            if (board != null) { board.Loaded -= OnLoaded; board.Fed -= OnFed; }
            Tome?.Dispose();
            if (panel != null) Destroy(panel);
        }

        void OnLoaded()
        {
            Kit.Hide();
            Tome.Close();
            Modals.CloseAll();
            Codex.Reset();
            Invalidate();
        }

        void OnFed(IReadOnlyList<EngineEvent> events) => Codex.Record(events);

        /// <summary>Redraw on the next frame whether or not the game has changed.</summary>
        public void Invalidate() => dirty = true;

        /// <summary>Draw everything now.</summary>
        public void Refresh()
        {
            if (board == null || board.Store == null) return;
            var s = board.State;
            var pending = board.Pending;
            var kind = pending == null ? null : pending.kind == "ability" ? "ability:" + pending.ability : pending.kind;
            Model = HudModel.Build(s, board.Selected, board.Title, kind, pending?.item);
            signature = Signature();
            dirty = false;
            Kit.Hide();
            Crown.Draw(Model);
            DrawInitiative();
            DrawParty();
            Codex.Draw(Model);
            Bar.Draw(Model);
            Modals.Draw(Model);
            Tome.Draw(Model);
        }

        string Signature()
        {
            var s = board.State;
            var p = board.Pending;
            var text = new StringBuilder();
            text.Append(s.seq).Append('|').Append(board.Selected).Append('|').Append(board.Title).Append('|').Append(s.mode).Append('|').Append(s.turn.active)
                .Append('|').Append(board.Sound.Muted).Append('|').Append(board.Effects);
            if (p != null) text.Append('|').Append(p.kind).Append(p.ability).Append(p.item).Append(p.picks.Count);
            return text.ToString();
        }

        void Update()
        {
            if (board == null || board.Store == null) return;
            Rescale();
            Keys(Keyboard.current);
            if (dirty || signature != Signature()) Refresh();
            Codex.Tick(Time.unscaledDeltaTime);
            Tome.Tick();
            Modals.Tick(Time.unscaledDeltaTime);
            board.WorldRuns = !Modals.Open && !Tome.IsOpen && !Codex.Typing;
        }

        /// <summary>The whole HUD grows on large screens so it keeps its weight; the art is drawn at twice its size.</summary>
        void Rescale()
        {
            var target = panel.targetTexture;
            float w = target != null ? target.width : Screen.width, h = target != null ? target.height : Screen.height;
            var scale = w >= 2300 && h >= 1250 ? 1.5f : w >= 1700 && h >= 900 ? 1.2f : 1f;
            if (!Mathf.Approximately(panel.scale, scale)) panel.scale = scale;
            var size = new Vector2(w / scale, h / scale);
            if (size != Size)
            {
                Size = size;
                Root.EnableInClassList("narrow", size.x < 1420);
                Root.EnableInClassList("wide-screen", size.x >= 1720);
                Root.EnableInClassList("tall", size.y >= 860);
                dirty = true;
            }
            var rig = board.Rig;
            rig.InsetRight = RailWidth * scale;
            rig.InsetBottom = SouthHeight * scale;
        }

        /// <summary>Whether a screen point (origin bottom left) is over something of the HUD's.</summary>
        public bool Covers(Vector2 screen)
        {
            if (Root?.panel == null) return false;
            var target = panel.targetTexture;
            var height = target != null ? target.height : Screen.height;
            var at = RuntimePanelUtils.ScreenToPanel(Root.panel, new Vector2(screen.x, height - screen.y));
            return Root.panel.Pick(at) != null;
        }

        /// <summary>Keys belong to the HUD: a text box has them, or a window is open over the board.</summary>
        public bool Capturing => Codex.Typing || Modals.Typing || Modals.Open || Tome.IsOpen;

        static readonly Key[] Digits = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };

        void Keys(Keyboard k)
        {
            if (k == null || Model == null) return;
            if (k.escapeKey.wasPressedThisFrame)
            {
                if (Modals.Open) Modals.CloseTop();
                else if (Tome.IsOpen) Tome.Close();
            }
            if (Codex.Typing || Modals.Typing) return;
            var shift = k.shiftKey.isPressed;
            if (k.slashKey.wasPressedThisFrame && shift) { Modals.Guide(); return; }
            if (k.cKey.wasPressedThisFrame) Tome.Toggle(TomeTab.Character);
            if (k.iKey.wasPressedThisFrame) Tome.Toggle(TomeTab.Inventory);
            if (k.tKey.wasPressedThisFrame) Tome.Toggle(TomeTab.Talents);
            if (Modals.Open) return;

            var pcs = Model.heroes.Where(h => h.key > 0).ToList();
            var fkeys = new[] { k.f1Key, k.f2Key, k.f3Key, k.f4Key };
            for (var i = 0; i < fkeys.Length && i < pcs.Count; i++)
                if (fkeys[i].wasPressedThisFrame && (i != 2 || shift)) Pick(pcs[i].id);
            if (k.tabKey.wasPressedThisFrame && pcs.Count > 0)
            {
                var at = pcs.FindIndex(h => h.id == board.Selected);
                Pick(pcs[(at + (shift ? pcs.Count - 1 : 1)) % pcs.Count].id);
            }
            if (Tome.IsOpen || Model.bar == null) return;
            for (var i = 0; i < Digits.Length; i++)
                if (k[Digits[i]].wasPressedThisFrame) Hotkey(i + 1);
        }

        /// <summary>1 is the weapon; 2 onwards are the hero's abilities in the order the bar shows them.</summary>
        public void Hotkey(int number)
        {
            var bar = Model?.bar;
            if (bar == null) return;
            var slot = number == 1 ? bar.attack : bar.actions.Concat(bar.bonusActions).Concat(bar.free).FirstOrDefault(a => a.key == number.ToString());
            if (slot != null) Bar.Use(slot);
        }

        public void Pick(string hero)
        {
            board.Select(hero);
            Invalidate();
        }

        public void Travel(string key)
        {
            Modals.CloseAll();
            load?.Invoke(key);
        }

        public void Put(Scenario s)
        {
            if (put != null) put(s);
            else board.Load(s.state, s.dressing, s.title, s.focus);
        }

        // ---------------------------------------------------------------- initiative

        void DrawInitiative()
        {
            ribbon.Clear();
            var first = true;
            foreach (var t in Model.turns)
            {
                var turn = Kit.El("turn " + t.faction + (t.current ? " current" : "") + (t.lost ? " lost" : ""));
                if (!first) ribbon.Add(Kit.Sprite("init_arrow", 13, "turn-link"));
                first = false;
                var size = t.current ? 62 : 48;
                if (t.current)
                {
                    var halo = Kit.Sprite("halo", 108, "halo");
                    halo.style.left = (size - 108) / 2f + 4;
                    halo.style.top = (size - 108) / 2f;
                    turn.Add(halo);
                }
                turn.Add(Kit.Medallion(t.portrait, size, t.current ? "ring_gold" : t.faction == "party" ? "ring_party" : t.faction == "hostile" ? "ring_foe" : "ring_bronze", t.unknown));
                var track = Kit.Layer("tinyhp");
                Kit.Skin(track, "track", 0.2f);
                var fill = Kit.Layer("fill");
                Kit.Skin(fill, t.faction == "party" ? "fill_ok" : "fill_hp", 0.15f);
                fill.style.width = Length.Percent(Mathf.Max(t.hp > 0 ? 10 : 0, t.hp * 100));
                fill.style.display = t.hp > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                track.Add(fill);
                turn.Add(track);
                if (t.conds.Count > 0)
                {
                    var conds = Kit.Layer("tconds");
                    foreach (var c in t.conds.Take(3)) conds.Add(Kit.Icon(c.icon, 13));
                    turn.Add(conds);
                }
                var id = t.id;
                var lines = new List<string> { t.hpText };
                lines.AddRange(t.conds.Select(c => c.label + (c.turns != null ? $" ({c.turns})" : "")));
                var tip = new TipVM { name = t.name, lines = lines };
                tip.badges.Add("Initiative " + t.init);
                tip.badges.Add(t.faction == "party" ? "Party" : t.faction == "hostile" ? "Hostile" : "Neutral");
                Kit.Tip(turn, tip);
                if (t.faction == "party") Kit.Press(turn, () => Pick(id));
                ribbon.Add(turn);
            }
        }

        // ---------------------------------------------------------------- party rail

        static readonly Dictionary<string, (string full, string empty)> Pips = new Dictionary<string, (string, string)>
        {
            { "die", ("pip_die", "pip_die_off") }, { "spark", ("pip_spark", "pip_spark_off") }, { "burst", ("pip_burst", "pip_burst_off") },
            { "slot", ("pip_slot", "pip_slot_off") }, { "slot2", ("pip_slot2", "pip_slot_off") }, { "slot3", ("pip_slot3", "pip_slot_off") },
        };
        static readonly Dictionary<string, string> Short = new Dictionary<string, string>
        {
            { "maneuver_dice", "Dice" }, { "guile", "Guile" }, { "faith", "Faith" }, { "slots_1", "L1" }, { "slots_2", "L2" }, { "slots_3", "L3" },
        };

        public VisualElement Pool(PoolVM p, float size)
        {
            var pool = Kit.El("pool", Kit.Text(Short.TryGetValue(p.id, out var label) ? label : p.label, "pool-label"));
            if (Pips.TryGetValue(p.kind, out var art))
                for (var i = 0; i < p.max; i++) pool.Add(Kit.Sprite(i < p.cur ? art.full : art.empty, size));
            else pool.Add(Kit.Text($"{p.cur}/{p.max}", "pool-count"));
            Kit.Tip(pool, new TipVM { name = p.label, lines = new List<string> { p.tip } });
            return pool;
        }

        public VisualElement Gauge(string fill, double value, double max, string text, string classes = null, int trauma = 0)
        {
            var bar = Kit.Layer("bar " + classes);
            Kit.Skin(bar, "track", 0.4f);
            var f = Mathf.Clamp01((float)(value / Math.Max(1, max)));
            if (f > 0)
            {
                var i = Kit.Layer("fill");
                Kit.Skin(i, fill, 0.35f);
                i.style.width = Length.Percent(Mathf.Max(4, f * 100));
                bar.Add(i);
            }
            if (trauma > 0)
            {
                var lost = Kit.Layer("fill trauma");
                Kit.Skin(lost, "fill_trauma", 0.35f);
                lost.style.width = Length.Percent(Mathf.Clamp01((float)(trauma / Math.Max(1, max))) * 100);
                bar.Add(lost);
            }
            if (text != null) bar.Add(Kit.Text(text, "bar-text"));
            return bar;
        }

        void DrawParty()
        {
            rail.Clear();
            foreach (var h in Model.heroes)
            {
                var entry = Kit.Layer("rail-entry");
                var card = Kit.El("member" + (h.selected ? " selected" : "") + (h.active ? " active" : "") + (h.isOut ? " out" : ""));
                card.name = "member-" + h.id;
                Kit.Skin(card, "party_card");
                var bust = Kit.Layer("bust");
                bust.Add(Kit.Medallion(h.portrait, 70, h.active ? "ring_gold" : "ring_bronze"));
                bust.Add(Kit.Sprite("sub_" + h.badge, 26, "sub-badge"));
                var details = Kit.Layer("details");
                var who = Kit.Layer("who", Kit.Text(h.name, "who-name"), Kit.Text($"Lvl {h.level}{(h.cls.Length > 0 ? " " + h.cls : "")}", "who-class"));
                if (h.key > 0) who.Add(Kit.Text("F" + h.key, "keycap"));
                details.Add(who);
                if (h.sub.Length > 0) details.Add(Kit.Text(h.sub, "who-sub"));
                details.Add(Kit.Layer("gauge", Kit.Text("HP", "gauge-label"), Gauge("fill_hp", h.hp, h.maxHp, $"{h.hp}/{h.maxHp}", "hp", h.trauma)));
                if (h.wardMax > 0 || h.temp > 0)
                {
                    var text = h.wardMax > 0 ? $"{h.ward}/{h.wardMax}{(h.temp > 0 ? " +" + h.temp : "")}" : h.temp.ToString();
                    details.Add(Kit.Layer("gauge", Kit.Text(h.wardMax > 0 ? "Ward" : "Temp", "gauge-label"),
                        Gauge(h.wardMax > 0 ? "fill_ward" : "fill_temp", h.ward + h.temp, h.wardMax + h.temp, text, "ward")));
                }
                if (h.pools.Count > 0)
                {
                    var pools = Kit.Layer("pools");
                    foreach (var p in h.pools) pools.Add(Pool(p, 16));
                    details.Add(pools);
                }
                if (h.conds.Count > 0)
                {
                    var conds = Kit.Layer("conds");
                    foreach (var c in h.conds)
                    {
                        var chip = Kit.El("cond" + (c.icon == "c_hidden" ? " hidden" : ""), Kit.Icon(c.icon, 13), Kit.Text(c.label + (c.turns != null ? " " + c.turns : ""), "cond-label"));
                        Kit.Tip(chip, new TipVM { icon = c.icon, name = c.label, lines = new List<string> { c.tip } });
                        conds.Add(chip);
                    }
                    details.Add(conds);
                }
                card.Add(details);
                var id = h.id;
                Kit.Press(card, () => Pick(id));
                entry.Add(card);
                entry.Add(bust);
                if (h.selected && h.key > 0)
                {
                    var quick = Kit.Layer("quick-tome");
                    foreach (var (letter, tab, label) in new[] { ("C", TomeTab.Character, "Character"), ("I", TomeTab.Inventory, "Equipment & Inventory"), ("T", TomeTab.Talents, "Talents") })
                    {
                        var b = Kit.El("quick", Kit.Text(letter, "quick-label"));
                        b.name = "quick-" + letter;
                        var t = tab;
                        Kit.Press(b, () => Tome.Open(t));
                        Kit.Tip(b, "Open " + label, null, "codex", letter);
                        quick.Add(b);
                    }
                    entry.Add(quick);
                }
                rail.Add(entry);
            }
        }
    }
}
