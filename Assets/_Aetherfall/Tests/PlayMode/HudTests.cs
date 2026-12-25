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
using Aetherfall.Data;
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
                ("boards", () => hud.Modals.Boards()), ("quest", () => hud.Modals.Quest()), ("roster", () => hud.Modals.Ledger()),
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
            Assert.That(Root.Q(className: "rail-entry").Q(className: "trauma"), Is.Null, "an unhurt party carries no trauma");
        }

        [UnityTest]
        public IEnumerator CooldownsTraumaAndJumpShowOnTheHud([ValueSource(nameof(Sizes))] string size)
        {
            var suffix = size.Split('x')[0];
            yield return Make(Room, size);
            yield return Fight();
            var id = board.Selected;
            var hero = board.State.E(id);
            var slot = hud.Model.bar.actions.Concat(hud.Model.bar.bonusActions).First(s => AbilityDefs.Get(s.id)?.cooldown > 0);
            hero.classKit.cooldowns[slot.id] = 2;
            hero.trauma = 3;
            hero.hp = hero.maxHp - 4;
            hud.Refresh();
            yield return Settle();
            Assert.That(Root.Q(className: "cooling"), Is.Not.Null, "a cooling slot is veiled");
            Assert.That(Root.Query(className: "cooling-turns").ToList().Select(e => ((Label)e).text), Does.Contain("2T"));
            Assert.That(Root.Q(className: "trauma"), Is.Not.Null, "the wound shows on the party card");

            board.CommonAction("jump");
            // across the view, so the arc is not hidden behind the jumper in the picture
            float Across(Tile t) => Mathf.Abs(board.Rig.Camera.WorldToViewportPoint(new Vector3((float)(t.x + 0.5) * 2, 0, -(float)(t.y + 0.5) * 2)).x
                - board.Rig.Camera.WorldToViewportPoint(board.Token(id).Position).x);
            var spot = Enumerable.Range(0, 81).Select(i => new Tile(hero.pos.x + i % 9 - 4, hero.pos.y + i / 9 - 4))
                .Where(t => Jump.Check(board.State, id, t) == null).OrderByDescending(Across).First();
            board.Hover(new Ray(new Vector3((float)(spot.x + 0.5) * 2, 10, -(float)(spot.y + 0.5) * 2), Vector3.down));
            board.Preview();
            yield return Frames(6);
            Assert.That(board.Hint, Does.Contain("Jump"));
            var problems = new List<string>();
            Fits(problems, "fight " + size);
            yield return Capture("phase15a_jump_cooldown_trauma_" + suffix);

            board.Click();
            yield return Frames(120);
            Assert.That(board.State.E(id).pos.Dist(spot), Is.LessThan(0.75), "the leap was made");
            Assert.That(board.Token(id).Moving, Is.False, "and has landed");

            hud.Pick(id);
            hud.Tome.Open(TomeTab.Character);
            yield return Settle();
            Assert.That(Root.Q(className: "t-hpbar").Q(className: "trauma"), Is.Not.Null, "the tome's health bar shows the wound");
            Fits(problems, "tome " + size);
            yield return Capture("phase15a_tome_trauma_" + suffix);
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [UnityTest]
        public IEnumerator ShiftClickWalksOverAndTalks()
        {
            yield return Make(Scenarios.Tavern, "1280x760");
            var from = board.State.E(board.Selected).pos;
            var npc = board.State.entities.Values.Where(e => e.kind == "npc" && e.faction == "neutral" && Parley.CanTalk(e))
                .OrderByDescending(e => from.Dist(e.pos)).First();
            PointAt(npc.pos);
            board.Click(true);
            yield return Frames(900);
            Assert.That(board.State.parley?.npcId, Is.EqualTo(npc.id));
        }

        [UnityTest]
        public IEnumerator ShiftClickOnAnEnemyAttacksIt()
        {
            yield return Make(Room, "1280x760");
            yield return Fight();
            var id = board.Selected;
            var hero = board.State.E(id);
            var foe = board.State.entities.Values.First(e => e.faction == "hostile" && !e.dead && e.kind != "prop");
            foe.pos = new[] { new Tile(1, 0), new Tile(-1, 0), new Tile(0, 1), new Tile(0, -1) }
                .Select(d => new Tile(hero.pos.x + d.x, hero.pos.y + d.y)).First(t => Pathfinding.CanStand(board.State, foe.id, t));
            var seen = new List<EngineEvent>();
            board.Fed += seen.AddRange;
            PointAt(foe.pos);
            board.Click(true);
            yield return Frames(60);
            Assert.That(seen.OfType<Ev.Attacked>().Any(a => a.attacker == id && a.target == foe.id), "the click was an attack, not a walk");
        }

        void PointAt(Tile at)
        {
            board.Hover(new Ray(new Vector3((float)(at.x + 0.5) * 2, 10, -(float)(at.y + 0.5) * 2), Vector3.down));
            board.Preview();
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
        public IEnumerator CaptureWaygate([ValueSource(nameof(Sizes))] string size)
        {
            var suffix = size.Split('x')[0];
            yield return Make(Scenarios.Tavern, size);
            var floor = Scenarios.Contract(new FloorOptions { seed = 731 });
            var state = floor.state;
            var gate = Waygate.Of(state);
            var boss = state.entities.Values.Single(e => e.archetype == Waygate.Warden);
            foreach (var id in state.entities.Values.Where(e => e.faction == "hostile" && e != boss).Select(e => e.id).ToList()) state.entities.Remove(id);
            var places = new[] { (0, -2), (2, -2), (-1, -3), (3, -3) };
            var heroes = Campaign.Members(state);
            for (var i = 0; i < heroes.Count; i++) heroes[i].pos = new Tile(gate.pos.x + places[i].Item1, gate.pos.y + places[i].Item2);
            boss.pos = new Tile(gate.pos.x - 3, gate.pos.y - 4);
            var view = new Rect((float)gate.pos.x - 3, (float)gate.pos.y - 7, 9, 8);
            // square on to the far wall, with the gate clear of the side panels
            void Face()
            {
                board.Rig.Yaw = 0;
                board.Rig.Zoom = 1.2f;
                board.Rig.Look(new Vector3((float)(gate.pos.x + 1.5) * 2, 0, -(float)(gate.pos.y - 2) * 2));
            }
            board.Load(state, floor.dressing, floor.title, view);
            Face();
            yield return Frames(30);
            yield return Capture("phase15c_waygate_sealed_" + suffix);

            var fallen = board.State.Copy();
            fallen.E(boss.id).dead = true;
            fallen.E(boss.id).hp = 0;
            board.Load(fallen, floor.dressing, floor.title, view);
            Face();
            board.Dispatch(new In.Roll { sides = 20, tag = "test" });
            Assert.That(board.State.E(gate.id).state, Is.EqualTo(Waygate.Unsealed));
            yield return Frames(150);
            yield return Capture("phase15c_waygate_unsealed_" + suffix);
        }

        [UnityTest]
        public IEnumerator CaptureChasmPassageAndTheRunUnderWay([ValueSource(nameof(Sizes))] string size)
        {
            var suffix = size.Split('x')[0];
            yield return Make(Scenarios.Tavern, size);
            var seed = 1;
            while (!FloorBuilder.Build(seed).connections.Any(c => c.chasm != null && c.dir == "S")) seed++;
            var passage = FloorBuilder.Build(seed).connections.First(c => c.chasm != null && c.dir == "S");
            var floor = Scenarios.Contract(new FloorOptions { seed = seed });
            var ledge = passage.corridor[0];
            var rogue = floor.state.E("hero_2");
            rogue.pos = ledge;
            board.Load(floor.state, floor.dressing, floor.title, new Rect((float)ledge.x - 3, (float)ledge.y - 3, 7, 8));
            board.Select(rogue.id);
            board.Rig.Yaw = Mathf.PI / 5;
            board.Rig.Zoom = 1.5f;
            board.Rig.Look(new Vector3((float)(passage.corridor[1].x + 0.5) * 2, 0, -(float)(passage.corridor[1].y + 0.5) * 2));
            board.CommonAction("jump");
            var landing = passage.corridor[2];
            board.Hover(new Ray(new Vector3((float)(landing.x + 0.5) * 2, 10, -(float)(landing.y + 0.5) * 2), Vector3.down));
            board.Preview();
            yield return Frames(30);
            Assert.That(board.Hint, Does.Contain("Jump"));
            yield return Capture("phase15c_chasm_gate_" + suffix);

            var folder = Path.Combine(Application.temporaryCachePath, "run-window-" + suffix);
            Directory.CreateDirectory(folder);
            var run = Encounters.BuildFloorEncounter(FloorBuilder.Build(731), new FloorOptions { seed = 731 });
            File.WriteAllText(Path.Combine(folder, SaveCodec.FileName), SaveCodec.Write(new SoloSave
            {
                guideSeen = true, carryover = Campaign.Extract(run), roster = Aetherfall.Data.Party.Default(), partyLevel = 1,
                activeRun = new SavedRun { seed = 731, state = run, layout = FloorBuilder.Version },
            }));
            var solo = board.gameObject.AddComponent<SoloSaveManager>();
            solo.Setup(board, hud, null, null, folder);
            hud.solo = solo;
            solo.Launch();
            yield return Settle();
            hud.Modals.Quest();
            yield return Capture("phase15c_run_under_way_" + suffix);
            var problems = new List<string>();
            Fits(problems, "run under way " + size);
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
            Object.DestroyImmediate(solo);
            Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator HeroPortraitsAndTheRosterShowTheLookThatWasChosen()
        {
            yield return Make(Scenarios.Tavern, "1920x1080");
            var hero = board.State.entities.Values.First(e => e.kind == "pc" && e.classKit != null);

            var key = HeroPortraits.KeyOf(hero);
            var mine = hud.Kit.Looks(key);
            Assert.That(mine, Is.Not.Null, "a head shot of the hero's own body and gear");
            Assert.That(hud.Kit.Looks(key), Is.SameAs(mine), "drawn once");
            var pixels = mine.texture.GetPixels32();
            Assert.That(pixels.Count(p => p.a > 200), Is.InRange(pixels.Length / 8, pixels.Length * 9 / 10), "a head and shoulders on a clear ground");

            var helmed = hero.Copy();
            helmed.equipped["helm"] = "bone_crown";
            Assert.That(HeroPortraits.KeyOf(helmed), Is.Not.EqualTo(key), "new headgear is a new picture");
            var booted = hero.Copy();
            booted.equipped["boots"] = "stride";
            Assert.That(HeroPortraits.KeyOf(booted), Is.EqualTo(key), "boots are not in a head shot");

            hud.Modals.Roster("Roster Ledger", "Muster", Aetherfall.Data.Party.Of("fighter", "cleric"), (_, __) => { });
            yield return Settle();
            Assert.That(Q("roster-beard-0").ClassListContains("off"), Is.False);
            Assert.That(Q("roster-beard-1").ClassListContains("off"), Is.True, "the cleric starts as a woman");
            var miniature = Pixels(Q("roster-preview-0").resolvedStyle.backgroundImage.renderTexture);
            Click(Q("roster-sex-0"));
            Click(Q("roster-build-0"));
            Click(Q("roster-hair-0"));
            yield return Settle();
            yield return Frames(30);
            Assert.That(hud.Modals.Draft[0].look, Is.EqualTo("f-slender-1"));
            Assert.That(hud.Modals.Draft[1].look, Is.Null, "an untouched hero keeps the class's own look");
            Assert.That(Pixels(Q("roster-preview-0").resolvedStyle.backgroundImage.renderTexture), Is.Not.EqualTo(miniature), "the miniature follows");
            yield return Capture("18b_roster_looks");
            var problems = new List<string>();
            Fits(problems, "roster");
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
            hud.Modals.CloseAll();

            yield return Fight();
            yield return Capture("18b_hud_portraits");

            // in the running game the elbows are eased after the animator has posed them
            var body = Object.FindObjectsByType<ElbowEase>(FindObjectsInactive.Exclude).First().gameObject;
            var animator = body.GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var deepest = 0f;
            animator.Play(AnimParams.CastBuff, 0, 0);
            for (var i = 0; i < 90; i++)
            {
                yield return null;       // the transforms still hold the frame just drawn
                var bend = body.GetComponent<ElbowEase>();
                deepest = Mathf.Max(deepest, bend.Bend(true), bend.Bend(false));
            }
            Assert.That(deepest, Is.InRange(ElbowEase.From, ElbowEase.Most + 0.5f), "the casting arm bends, but not shut");
            hud.Tome.Open(TomeTab.Inventory);
            yield return Capture("18b_tome_hero");
        }

        [UnityTest]
        public IEnumerator CaptureRoster([ValueSource(nameof(Sizes))] string size)
        {
            var suffix = size.Split('x')[0];
            var problems = new List<string>();
            yield return Make(Scenarios.Tavern, size);
            var party = Aetherfall.Data.Party.Of("fighter", "fighter", "wizard", "wizard");
            party[1].name = "Mira Stonehand";
            party[3].tint = 3;
            hud.Modals.Roster("Roster Ledger", "Muster", party, (_, __) => { });
            yield return Capture("phase15b_roster_" + suffix);
            Fits(problems, "roster of four");
            foreach (var i in new[] { 0, 1, 2, 3 })
                Assert.That(Q("roster-preview-" + i).resolvedStyle.backgroundImage.renderTexture, Is.Not.Null, "a miniature for slot " + i);

            for (var i = 3; i > 0; i--) { Click(Q("roster-remove-" + i)); yield return Settle(); }
            Assert.That(hud.Modals.Draft, Has.Count.EqualTo(1));
            Assert.That(Q("roster-remove-0").ClassListContains("off"), Is.True, "a party is never empty");
            yield return Capture("phase15b_roster_solo_" + suffix);
            Fits(problems, "roster of one");
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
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
