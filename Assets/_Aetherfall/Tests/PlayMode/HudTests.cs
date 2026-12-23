#if UNITY_EDITOR
// Step 5 gate: the HUD is laid out for real at both target sizes and measured. The board is drawn into a picture that
// sits behind the panel, so a capture shows what a player would see.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aetherfall.Engine;
using Aetherfall.UI;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Aetherfall.Tests.PlayMode
{
    public class HudTests
    {
        const float Dt = 1f / 60;
        const string Room = "t04_guardhouse_barracks";
        static readonly string[] Sizes = { "1280x760", "1920x1080" };

        TabletopAssets assets;
        UiAssets ui;
        TabletopBoard board;
        HudController hud;
        RenderTexture screen, world;
        VisualElement backdrop;
        int width, height;
        bool asyncShaders;

        [SetUp]
        public void Load()
        {
            assets = AssetDatabase.LoadAssetAtPath<TabletopAssets>("Assets/_Aetherfall/Settings/TabletopAssets.asset");
            ui = AssetDatabase.LoadAssetAtPath<UiAssets>("Assets/_Aetherfall/UI/UiAssets.asset");
            Assert.That(assets, Is.Not.Null, "run Aetherfall/Build Tabletop Scene first");
            Assert.That(ui, Is.Not.Null, "run Aetherfall/Build UI Kit first");
            asyncShaders = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
        }

        [TearDown]
        public void Unload()
        {
            ShaderUtil.allowAsyncCompilation = asyncShaders;
            if (board != null)
            {
                board.Rig.Camera.targetTexture = null;
                Object.DestroyImmediate(board.gameObject);
            }
            foreach (var t in new[] { screen, world }) if (t != null) { t.Release(); Object.DestroyImmediate(t); }
            board = null; hud = null; screen = world = null;
        }

        // ---------------------------------------------------------------- the table

        IEnumerator Make(string key, string size)
        {
            var parts = size.Split('x');
            width = int.Parse(parts[0]);
            height = int.Parse(parts[1]);
            screen = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            world = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            board = TabletopBoard.Create(assets);
            board.AutoTick = false;
            board.AiEnabled = false;
            hud = HudController.Create(board, ui);
            hud.load = Travel;
            hud.Document.panelSettings.targetTexture = screen;
            hud.Document.panelSettings.clearColor = true;
            backdrop = new VisualElement { pickingMode = PickingMode.Ignore };
            backdrop.style.position = Position.Absolute;
            backdrop.style.left = backdrop.style.top = backdrop.style.right = backdrop.style.bottom = 0;
            backdrop.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(world));
            hud.Document.rootVisualElement.Insert(0, backdrop);
            board.Rig.Camera.targetTexture = world;
            Travel(key);
            yield return Frames(60);
        }

        void Travel(string key)
        {
            var scenario = Scenarios.Build(key);
            board.Load(scenario.state, scenario.dressing, scenario.title, scenario.focus);
        }

        IEnumerator Frames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                board.Advance(Dt);
                if (i % 6 == 0 || i > count - 4) yield return null;
            }
        }

        IEnumerator Fight()
        {
            board.Dispatch(new In.EnterTactical());
            for (var i = 0; i < 20 && board.State.E(board.State.turn.active)?.faction != "party"; i++) board.Dispatch(new In.EndTurn());
            board.Select(board.State.turn.active);
            yield return Frames(360);
        }

        VisualElement Root => hud.Root;
        VisualElement Q(string name) => Root.Q(name) ?? throw new AssertionException("no element named " + name);

        static void Click(VisualElement e)
        {
            using (var click = ClickEvent.GetPooled())
            {
                click.target = e;
                e.SendEvent(click);
            }
        }

        // ---------------------------------------------------------------- measuring

        static bool Shown(VisualElement e)
        {
            for (var v = e; v != null; v = v.parent)
                if (v.resolvedStyle.display == DisplayStyle.None || v.resolvedStyle.visibility == Visibility.Hidden) return false;
            return e.panel != null;
        }

        static readonly string[] Containers =
        {
            "t-column", "window", "deck", "member", "telemetry", "button", "navbtn", "t-inspect", "card", "tooltip", "plaque", "title", "dock-title",
            "deck-pill", "approach", "t-who", "t-tab", "t-node", "t-attr", "t-pill", "reaction", "mini", "t-item", "t-filter", "guide-card", "paperbox",
        };

        static bool Inside(Rect inner, Rect outer, bool vertical) =>
            inner.xMin >= outer.xMin - 1.5f && inner.xMax <= outer.xMax + 1.5f && (!vertical || inner.yMin >= outer.yMin - 1.5f && inner.yMax <= outer.yMax + 1.5f);

        static string Name(VisualElement e) => !string.IsNullOrEmpty(e.name) ? e.name : string.Join(".", e.GetClasses().Where(c => !c.StartsWith("unity")));

        /// <summary>Every piece of text on the screen that doesn't fit: its own box, the frame it sits in, or the screen.</summary>
        List<string> Overflows()
        {
            var found = new List<string>();
            var all = hud.Document.rootVisualElement.worldBound;
            foreach (var label in Root.Query<TextElement>().ToList())
            {
                if (string.IsNullOrEmpty(label.text) || !Shown(label) || label.ClassListContains("unity-text-element--inner-input-field-component")) continue;
                var box = label.contentRect;
                var wraps = label.resolvedStyle.whiteSpace == WhiteSpace.Normal;
                var need = label.MeasureTextSize(label.text, wraps ? box.width : 0, wraps ? VisualElement.MeasureMode.Exactly : VisualElement.MeasureMode.Undefined,
                    0, VisualElement.MeasureMode.Undefined);
                var where = $"'{label.text}' ({Name(label)} in {Name(label.parent)})";
                if (!wraps && need.x > box.width + 1.5f) found.Add($"{where} is {need.x - box.width:0} wider than its box");
                if (need.y > box.height + 2.5f) found.Add($"{where} is {need.y - box.height:0} taller than its box");
                var scrolled = false;
                // count and key badges sit on their slot's corner on purpose
                var badge = label.ClassListContains("count") || label.ClassListContains("slot-key") || label.ClassListContains("nav-badge");
                for (var v = label.parent; !badge && v != null && v != Root; v = v.parent)
                {
                    if (v is ScrollView) scrolled = true;
                    // a deck's heading and the tome's title plaque hang over their frame on purpose
                    if (v.ClassListContains("deck-head") || v.ClassListContains("t-crown")) break;
                    if (!Containers.Any(v.ClassListContains)) continue;
                    if (!Inside(label.worldBound, v.worldBound, !scrolled)) { found.Add($"{where} leaves {Name(v)}: {label.worldBound} of {v.worldBound}"); break; }
                }
                if (!scrolled && !Inside(label.worldBound, all, true)) found.Add($"{where} leaves the screen: {label.worldBound}");
            }
            foreach (var control in Root.Query(className: "button").ToList().Concat(Root.Query(className: "field").ToList()).Concat(Root.Query(className: "approach").ToList()))
            {
                if (!Shown(control)) continue;
                for (var v = control.parent; v != null && v != Root && !(v is ScrollView); v = v.parent)
                    if (v.ClassListContains("window") || v.ClassListContains("t-column") || v.ClassListContains("card"))
                    {
                        if (!Inside(control.worldBound, v.worldBound, true)) found.Add($"control {Name(control)} leaves {Name(v)}: {control.worldBound} of {v.worldBound}");
                        break;
                    }
            }
            return found;
        }

        void Fits(List<string> problems, string page) => problems.AddRange(Overflows().Select(p => page + ": " + p));

        void Apart(List<string> problems, string page, string a, string b)
        {
            var one = Root.Q(name: a) ?? Root.Q(className: a);
            var two = Root.Q(name: b) ?? Root.Q(className: b);
            if (one == null || two == null || !Shown(one) || !Shown(two)) return;
            foreach (var x in Solid(one).Where(r => r.width >= 1 && r.height >= 1))
                foreach (var y in Solid(two).Where(r => r.width >= 1 && r.height >= 1))
                    if (x.Overlaps(y)) { problems.Add($"{page}: {a} overlaps {b} ({x} and {y})"); return; }
        }

        /// <summary>The boxes a region really occupies: itself if it takes the pointer, else its children.</summary>
        static IEnumerable<Rect> Solid(VisualElement e) =>
            e.pickingMode == PickingMode.Position || e.childCount == 0 ? new[] { e.worldBound } : e.Children().Where(Shown).SelectMany(Solid);

        void Regions(List<string> problems, string page)
        {
            foreach (var (a, b) in new[] { ("title", "nav"), ("plaque", "title"), ("codex", "bar"), ("rail", "bar"), ("codex", "rail"), ("ribbon", "rail"), ("ribbon", "title"), ("forecast", "codex"), ("forecast", "bar") })
                Apart(problems, page, a, b);
        }

        IEnumerator Settle()
        {
            hud.Invalidate();
            yield return Frames(4);
            hud.Codex.FinishTyping();
            yield return Frames(3);
        }

        // ---------------------------------------------------------------- tests

        [UnityTest]
        public IEnumerator TextFitsOnEveryPage([ValueSource(nameof(Sizes))] string size)
        {
            var problems = new List<string>();
            yield return Make(Scenarios.Tavern, size);
            yield return Settle();
            Fits(problems, "tavern"); Regions(problems, "tavern");

            board.Dispatch(new In.GrantSampleLoot());
            foreach (var tab in new[] { TomeTab.Character, TomeTab.Inventory, TomeTab.Talents })
                foreach (var hero in hud.Model.heroes.Where(h => h.key > 0).Select(h => h.id).ToList())
                {
                    hud.Pick(hero);
                    hud.Tome.Open(tab);
                    yield return Settle();
                    Fits(problems, $"tome {tab} {hero}");
                }
            hud.Tome.Close();

            var windows = new (string name, Action open)[]
            {
                ("guide", () => hud.Modals.Guide()), ("key", () => hud.Modals.Key()), ("lobby", () => hud.Modals.Lobby()),
                ("boards", () => hud.Modals.Boards()), ("quest", () => hud.Modals.Quest()),
            };
            foreach (var (name, open) in windows)
            {
                open();
                yield return Settle();
                Fits(problems, name);
                hud.Modals.CloseAll();
            }

            foreach (var npc in board.State.entities.Values.Where(e => e.kind == "npc" && e.faction != "party").Select(e => e.id).ToList())
            {
                board.Dispatch(new In.StartParley { entity = board.Selected, target = npc });
                if (board.State.parley != null) break;
            }
            Assert.That(board.State.parley, Is.Not.Null, "no one in the tavern would talk");
            yield return Settle();
            Fits(problems, "parley"); Apart(problems, "parley", "parley", "codex"); Apart(problems, "parley", "parley", "rail");
            Click(Q("approach-read_intent"));
            yield return Settle();
            var why = Root.Q("why");
            Assert.That(why, Is.Not.Null, "a parley check leaves a Why? button in the Codex");
            Fits(problems, "parley answered");
            Click(why);
            yield return Settle();
            Assert.That(hud.Modals.Top, Is.EqualTo("why"));
            Fits(problems, "why card");
            hud.Modals.CloseAll();

            Travel(Room);
            yield return Frames(30);
            yield return Fight();
            yield return Settle();
            Fits(problems, "combat"); Regions(problems, "combat");
            foreach (var hero in hud.Model.heroes.Where(h => h.key > 0).Select(h => h.id).ToList())
            {
                hud.Pick(hero);
                yield return Settle();
                Fits(problems, "combat bar " + hero); Regions(problems, "combat " + hero);
            }
            Click(Q("codex-fold"));
            yield return Settle();
            Fits(problems, "combat codex open"); Regions(problems, "combat codex open");

            Assert.That(problems, Is.Empty, string.Join("\n", problems.Distinct().Take(60)));
        }

        [UnityTest]
        public IEnumerator TheCodexNeverMovesAsTheHoverChanges([ValueSource(nameof(Sizes))] string size)
        {
            yield return Make(Room, size);
            yield return Fight();
            Click(Q("codex-fold"));
            yield return Settle();
            var parts = new[] { hud.Codex.Panel, Root.Q(className: "dockhead"), Root.Q(className: "scroll"), Root.Q(className: "rune") };
            var before = parts.Select(p => p.worldBound).ToList();
            Assert.That(before[0].height, Is.GreaterThan(120), "the Codex is open");

            var hints = new HashSet<string>();
            var grid = board.State.grid;
            var hero = board.State.E(board.Selected).pos;
            foreach (var offset in new[] { (1, 0), (0, 1), (-1, 0), (3, 2), (6, 0), (0, 6), (9, 9) })
            {
                var at = new Aetherfall.Engine.Tile(Mathf.Clamp((int)hero.x + offset.Item1, 0, grid.w - 1), Mathf.Clamp((int)hero.y + offset.Item2, 0, grid.h - 1));
                board.Hover(new Ray(new Vector3((float)(at.x + 0.5) * 2, 10, -(float)(at.y + 0.5) * 2), Vector3.down));
                board.Preview();
                yield return Frames(6);
                hints.Add(board.Hint);
                for (var i = 0; i < parts.Length; i++) Assert.That(parts[i].worldBound, Is.EqualTo(before[i]), $"part {i} of the Codex moved on hint '{board.Hint}'");
            }
            board.Say("A much longer passing message, to be sure that it pushes nothing around either.");
            yield return Frames(6);
            for (var i = 0; i < parts.Length; i++) Assert.That(parts[i].worldBound, Is.EqualTo(before[i]));
            Assert.That(hints.Count, Is.GreaterThan(2), "the forecast should have changed: " + string.Join(" / ", hints));
        }

        [UnityTest]
        public IEnumerator TheCodexFoldsInCombatAndThePointerPassesTheForecast()
        {
            yield return Make(Room, "1280x760");
            yield return Settle();
            Assert.That(hud.Codex.Folded, Is.False, "open while exploring");
            yield return Fight();
            yield return Settle();
            Assert.That(hud.Codex.Folded, Is.True, "folded in combat");
            Assert.That(hud.Codex.Forecast.Query().ToList().All(e => e.pickingMode == PickingMode.Ignore), "the forecast lets clicks through");

            Vector2 Screen(VisualElement e) => new Vector2(e.worldBound.center.x, Root.worldBound.height - e.worldBound.center.y) * hud.Document.panelSettings.scale;
            Assert.That(hud.Covers(Screen(Q("primary"))), "the action bar takes clicks");
            Assert.That(hud.Covers(new Vector2(width * 0.4f, height * 0.5f)), Is.False, "open board takes none");
        }

        [UnityTest]
        public IEnumerator ThePaperdollShowsAWeaponSwapAndSleepsWhenClosed()
        {
            yield return Make(Scenarios.Tavern, "1280x760");
            board.Dispatch(new In.GrantSampleLoot());
            Assert.That(hud.Tome.Stage.Active, Is.False, "nothing is filmed while the tome is closed");

            var tried = 0;
            foreach (var hero in hud.Model.heroes.Where(h => h.key > 0).Select(h => h.id).ToList())
            {
                hud.Pick(hero);
                hud.Tome.Open(TomeTab.Inventory);
                yield return Settle();
                var entity = board.State.E(hero);
                var worn = Items.Get(entity.equipped?.Get("main_hand"));
                var other = hud.Tome.Model.stash.FirstOrDefault(i => i.item.slot == "main_hand" && i.reason == null && i.item.mesh != null && i.item.mesh != worn?.mesh);
                if (other == null) continue;
                tried++;
                var key = hud.Tome.Stage.Key;
                var before = Pixels(hud.Tome.Stage.Texture);
                Assert.That(before.Count(p => p.a > 200), Is.GreaterThan(2000), "the miniature is in the picture");
                Click(Q("item-" + other.item.id));
                yield return Settle();
                Click(Q("inspect-use"));
                yield return Settle();
                yield return Frames(30);
                Assert.That(board.State.E(hero).equipped.Get("main_hand"), Is.EqualTo(other.item.id));
                Assert.That(hud.Tome.Stage.Key, Is.Not.EqualTo(key));
                var after = Pixels(hud.Tome.Stage.Texture);
                var changed = 0;
                for (var i = 0; i < before.Length; i++)
                    if ((before[i].a > 127) != (after[i].a > 127)) changed++;
                Assert.That(changed, Is.GreaterThan(300), hero + "'s silhouette did not change with the new weapon");
                var cells = Root.Query(className: "t-item").ToList();
                Assert.That(cells.Count, Is.GreaterThanOrEqualTo(20));
                Assert.That(cells.Take(5).Select(c => c.worldBound.y).Distinct().Count(), Is.EqualTo(1), "the stash is five cells wide");
                Assert.That(cells[5].worldBound.y, Is.GreaterThan(cells[0].worldBound.y));
            }
            Assert.That(tried, Is.GreaterThan(0), "no hero had another weapon to take up");
            Click(Q("tome-close"));
            yield return Frames(3);
            Assert.That(hud.Tome.IsOpen, Is.False);
            Assert.That(hud.Tome.Stage.Active, Is.False);
        }

        [UnityTest]
        public IEnumerator TalentsAreSpentAndResetFromTheTome()
        {
            yield return Make(Scenarios.Tavern, "1920x1080");
            board.Dispatch(new In.LevelUpParty());
            board.Dispatch(new In.LevelUpParty());
            hud.Tome.Open(TomeTab.Talents);
            yield return Settle();
            var node = hud.Tome.Model.branches.SelectMany(b => b.nodes).First(n => n.available);
            Click(Q("talent-" + node.talent.id));
            yield return Settle();
            Assert.That(board.State.E(board.Selected).talents, Does.Contain(node.talent.id));
            Click(Q("reset-talents"));
            yield return Settle();
            Assert.That(board.State.E(board.Selected).talents ?? new List<string>(), Is.Empty);
        }

        [UnityTest]
        public IEnumerator TheHealthBarHasATraumaTrackOnTheRight()
        {
            yield return Make(Scenarios.Tavern, "1280x760");
            var bar = hud.Gauge("fill_hp", 5, 10, "5/10", "hp", 3);
            bar.style.width = 100;
            Root.Add(bar);
            yield return Frames(3);
            var lost = bar.Q(className: "trauma");
            Assert.That(lost.worldBound.width, Is.EqualTo(30).Within(1.5f));
            Assert.That(lost.worldBound.xMax, Is.EqualTo(bar.worldBound.xMax).Within(1.5f));
            Assert.That(Root.Q(className: "rail-entry").Q(className: "trauma"), Is.Null, "no rule deals trauma yet");
        }

        // ---------------------------------------------------------------- pictures to look at

        static Color32[] Pixels(RenderTexture source)
        {
            var copy = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(source, copy);
            var was = RenderTexture.active;
            RenderTexture.active = copy;
            var picture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            picture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            picture.Apply();
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(copy);
            var pixels = picture.GetPixels32();
            Object.DestroyImmediate(picture);
            return pixels;
        }

        IEnumerator Capture(string name)
        {
            yield return Settle();
            yield return Frames(20);
            Picture(name);
        }

        void Picture(string name)
        {
            var was = RenderTexture.active;
            RenderTexture.active = screen;
            var picture = new Texture2D(width, height, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            picture.Apply();
            RenderTexture.active = was;
            Directory.CreateDirectory("Builds/Screenshots");
            File.WriteAllBytes($"Builds/Screenshots/{name}.png", picture.EncodeToPNG());
            var lit = picture.GetPixels32().Average(p => (p.r + p.g + p.b) / 3f);
            Object.DestroyImmediate(picture);
            Assert.That(lit, Is.InRange(3f, 200f), name + " is black or blown out");
        }

        [UnityTest]
        public IEnumerator CaptureHud([ValueSource(nameof(Sizes))] string size)
        {
            var suffix = size.Split('x')[0];
            yield return Make(Scenarios.Tavern, size);
            yield return Capture("unity_hud_explore_" + suffix);

            board.Dispatch(new In.GrantSampleLoot());
            board.Dispatch(new In.LevelUpParty());
            board.Dispatch(new In.LevelUpParty());
            hud.Tome.Open(TomeTab.Inventory);
            yield return Capture(suffix == "1920" ? "unity_tome_inv" : "unity_tome_inv_" + suffix);
            hud.Tome.Open(TomeTab.Talents);
            yield return Settle();
            var node = hud.Tome.Model.branches.SelectMany(b => b.nodes).First(n => n.available);
            Click(Q("talent-" + node.talent.id));
            yield return Capture(suffix == "1920" ? "unity_tome_talents" : "unity_tome_talents_" + suffix);
            hud.Tome.Open(TomeTab.Character);
            yield return Capture("unity_tome_character_" + suffix);
            hud.Tome.Close();
            hud.Modals.Guide();
            yield return Capture("unity_guide_" + suffix);
            hud.Modals.CloseAll();

            foreach (var npc in board.State.entities.Values.Where(e => e.kind == "npc" && e.faction != "party").Select(e => e.id).ToList())
            {
                board.Dispatch(new In.StartParley { entity = board.Selected, target = npc });
                if (board.State.parley != null) break;
            }
            yield return Settle();
            Click(Q("approach-read_intent"));
            yield return Capture("unity_parley_" + suffix);

            Travel(Room);
            yield return Frames(30);
            yield return Fight();
            yield return Capture("unity_hud_" + suffix);
            yield return Settle();
            var slot = Root.Q(className: "slot");
            using (var enter = PointerEnterEvent.GetPooled()) { enter.target = slot; slot.SendEvent(enter); }
            yield return Frames(6);
            Picture("unity_tooltip_" + suffix);
        }
    }
}
#endif
