using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.EditorTools;
using Aetherfall.Engine;
using Aetherfall.Net;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.Tests.EditMode
{
    /// <summary>The modular heroes: every item shows, every look is one mesh that moves as its parts would, and old saves look the same.</summary>
    public class HeroWardrobeTests
    {
        static readonly string[] Bodies = { "chr_hero_f_muscular", "chr_hero_f_slender", "chr_hero_m_muscular", "chr_hero_m_slender" };
        static readonly string[] Slots = { "armor", "gloves", "boots", "helm", "cloak" };

        static PrefabCatalog Catalog => AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath);
        static TabletopAssets Tabletop => AssetDatabase.LoadAssetAtPath<TabletopAssets>(TabletopBuilder.AssetsPath);

        static ModularHeroAssembler Hero(string body)
        {
            Assert.That(Catalog.TryGet(body, out var entry), Is.True, body + " is not in the catalog: run Aetherfall > Build Hero Wardrobes");
            return Object.Instantiate(entry.prefab).GetComponent<ModularHeroAssembler>();
        }

        static int Triangles(Mesh m) => (int)m.GetIndexCount(0) / 3;

        /// <summary>Where a renderer's vertices stand in the posed scene, whatever space its own transform puts them in.</summary>
        static Vector3[] Posed(SkinnedMeshRenderer r, Mesh scratch)
        {
            r.BakeMesh(scratch, true);
            var place = r.transform.localToWorldMatrix;
            return scratch.vertices.Select(v => place.MultiplyPoint3x4(v)).ToArray();
        }

        static IEnumerable<string> ItemsIn(string slot) => Items.All.Where(i => i.slot == slot).Select(i => i.id);

        [TestCaseSource(nameof(Bodies))]
        public void EveryItemThatCanBeWornHasItsPieces(string body)
        {
            var hero = Hero(body);
            try
            {
                var missing = new List<string>();
                foreach (var slot in Slots)
                {
                    Assert.That(ItemsIn(slot), Is.Not.Empty, slot);
                    foreach (var item in ItemsIn(slot))
                        foreach (var part in hero.PartsOf(HeroLook.Wearing(new SMap<string> { [slot] = item })))
                            if (hero.Part(part) == null) missing.Add($"{item}: {part}");
                }
                foreach (var part in new[] { "plain_torso", "plain_legs", "plain_feet", "bare_hands" }) if (hero.Part(part) == null) missing.Add(part);
                Assert.That(missing, Is.Empty);
                Assert.That(hero.HairStyles, Is.EqualTo(Appearance.HairStyles));
                Assert.That(hero.Part("beard") != null, Is.EqualTo(body.Contains("_m_")), "a beard is offered to men");
            }
            finally { Object.DestroyImmediate(hero.gameObject); }
        }

        [TestCaseSource(nameof(Bodies))]
        public void AnyGearBecomesOneRendererHoldingItsParts(string body)
        {
            var hero = Hero(body);
            try
            {
                var armours = ItemsIn("armor").Prepend(null).ToArray();
                var slots = new[] { "gloves", "boots", "helm", "cloak" };
                var others = slots.Select(s => ItemsIn(s).Prepend(null).ToArray()).ToArray();
                var n = 0;
                // every armour against every item of each other slot, the slots stepping at different rates
                foreach (var armor in armours)
                for (var turn = 0; turn < 9; turn++, n++)
                {
                    var worn = new SMap<string>();
                    if (armor != null) worn["armor"] = armor;
                    var picks = new[] { turn % 3, turn / 3, (turn + turn / 3) % 3, (turn + 2 * (turn / 3)) % 3 };
                    for (var s = 0; s < slots.Length; s++)
                        if (others[s][picks[s]] is string item) worn[slots[s]] = item;
                    var look = HeroLook.Wearing(worn, n % Appearance.HairStyles, n % 2 == 0);
                    hero.Wear(look);
                    Assert.That(hero.GetComponentsInChildren<Renderer>(), Is.EqualTo(new Renderer[] { hero.Body }), "one draw whatever is worn");
                    Assert.That(Triangles(hero.Body.sharedMesh), Is.EqualTo(hero.PartsOf(look).Sum(p => Triangles(hero.Part(p).sharedMesh))));
                    Assert.That(hero.Body.bones, Has.None.Null);
                    Assert.That(hero.Body.sharedMesh.bindposes.Length, Is.EqualTo(hero.Body.bones.Length));
                }
            }
            finally { Object.DestroyImmediate(hero.gameObject); }
        }

        [Test]
        public void ArmourGlovesBootsHelmAndCloakEachChangeTheirOwnPieces()
        {
            var look = HeroLook.Wearing(new SMap<string>
            {
                ["armor"] = "mail", ["gloves"] = "iron_grip", ["boots"] = "stride", ["helm"] = "watch_helm", ["cloak"] = "veil",
                ["amulet"] = "heart", ["ring"] = "signet", ["belt"] = "girdle", ["main_hand"] = "longsword",
            });
            Assert.That(new[] { look.torso, look.legs, look.hands, look.feet, look.helm, look.cloak },
                Is.EqualTo(new[] { "mail", "mail", "iron_grip", "stride", "watch_helm", "veil" }));
            var none = HeroLook.Wearing(null);
            Assert.That(new[] { none.torso, none.legs, none.hands, none.feet, none.helm, none.cloak }, Is.EqualTo(new[] { "plain", "plain", "bare", "plain", null, null }));
            Assert.That(HeroLook.Wearing(new SMap<string> { ["armor"] = "no such thing" }).torso, Is.EqualTo("plain"));

            var man = Hero("chr_hero_m_muscular");
            var woman = Hero("chr_hero_f_muscular");
            try
            {
                Assert.That(man.PartsOf(look).Any(p => p.StartsWith("hair")), Is.False, "the sentry's coif covers a man's whole head");
                Assert.That(woman.PartsOf(look).Any(p => p.StartsWith("hair")), Is.True, "the kettle hat does not");
            }
            finally { Object.DestroyImmediate(man.gameObject); Object.DestroyImmediate(woman.gameObject); }
        }

        [Test]
        public void ChangingClothesFreesTheMeshWornBefore()
        {
            var hero = Hero("chr_hero_m_muscular");
            try
            {
                hero.Wear(HeroLook.Of("mail"));
                var first = hero.Body.sharedMesh;
                hero.Wear(HeroLook.Of("robes"));
                Assert.That(first == null, Is.True);
                Assert.That(hero.Body.sharedMesh == null, Is.False);
            }
            finally { Object.DestroyImmediate(hero.gameObject); }
        }

        [TestCaseSource(nameof(Bodies))]
        public void TheMergedHeroMovesAsItsPartsDoInEveryClip(string body)
        {
            var hero = Hero(body);
            var baked = new Mesh();
            try
            {
                var look = HeroWardrobeBuilder.Mixes()[0].look;
                hero.Wear(look);
                var clips = HeroWardrobeBuilder.AllClips();
                Assert.That(clips.Length, Is.EqualTo(17), "sixteen retargeted clips and the jump");
                var reach = hero.Body.localBounds;
                foreach (var clip in clips)
                {
                    clip.SampleAnimation(hero.gameObject, clip.length * 0.5f);
                    var apart = new List<Vector3>();
                    foreach (var name in hero.PartsOf(look))
                    {
                        var part = hero.Part(name);
                        part.gameObject.SetActive(true);
                        apart.AddRange(Posed(part, baked));
                        part.gameObject.SetActive(false);
                    }
                    var together = Posed(hero.Body, baked);
                    Assert.That(together.Length, Is.EqualTo(apart.Count), clip.name);
                    for (var i = 0; i < together.Length; i += 7)
                    {
                        Assert.That(Vector3.Distance(together[i], apart[i]), Is.LessThan(0.001f), $"{clip.name}, vertex {i}");
                        Assert.That(reach.Contains(hero.transform.InverseTransformPoint(together[i])), Is.True, $"{clip.name} leaves the culling bounds");
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(baked);
                Object.DestroyImmediate(hero.gameObject);
            }
        }

        [TestCase("m"), TestCase("f")]
        public void TheMuscularBuildIsThickerThanTheSlenderOne(string sex)
        {
            float Depth(string build)
            {
                var hero = Hero($"chr_hero_{sex}_{build}");
                var baked = new Mesh();
                var part = hero.Part("bare_torso");
                part.gameObject.SetActive(true);
                var points = Posed(part, baked);
                var depth = points.Max(p => p.z) - points.Min(p => p.z);
                Object.DestroyImmediate(baked);
                Object.DestroyImmediate(hero.gameObject);
                return depth;
            }
            Assert.That(Depth("muscular"), Is.GreaterThan(Depth("slender") * 1.1f));
        }

        // ---------------------------------------------------------------- the game's own tokens

        static string Fingerprint(TokenView token)
        {
            var mesh = token.Root.GetComponentInChildren<ModularHeroAssembler>().Body.sharedMesh;
            return $"{token.ModelId}:{mesh.vertexCount}";
        }

        [Test]
        public void TokensShowEachHeroesOwnBodyAndGearAndFollowAChange()
        {
            var assets = Tabletop;
            var materials = new TabletopMaterials(assets);
            var tokens = new List<TokenView>();
            try
            {
                TokenView Stand(Entity e)
                {
                    var t = new TokenView(null, assets.catalog, materials, e);
                    tokens.Add(t);
                    return t;
                }
                // a party as old saves hold it: no look chosen, so each class keeps the sex its miniature had
                foreach (var (cls, body) in new[] { ("fighter", "chr_hero_m_muscular"), ("wizard", "chr_hero_m_slender"), ("cleric", "chr_hero_f_muscular"), ("rogue", "chr_hero_f_slender") })
                {
                    var hero = Creatures.Hero(cls, new Tile(0, 0), 1);
                    Assert.That(hero.look, Is.Null);
                    Assert.That(Stand(hero).ModelId, Is.EqualTo(body), cls);
                }

                var slot = Party.Of("fighter")[0];
                slot.look = "f-slender-1";
                var chosen = Party.Hero(slot, new Tile(0, 0), 1);
                var token = Stand(chosen);
                Assert.That(token.ModelId, Is.EqualTo("chr_hero_f_slender"));
                var before = Fingerprint(token);
                var animator = token.Root.GetComponentInChildren<Animator>();
                float Closed(string hand) => animator.GetLayerWeight(animator.GetLayerIndex(hand));
                Assert.That(new[] { Closed(AnimParams.GripRight), Closed(AnimParams.GripLeft) },
                    Is.EqualTo(new[] { chosen.equipped.ContainsKey("main_hand") ? 1f : 0f, chosen.equipped.ContainsKey("off_hand") ? 1f : 0f }), "a hand closes on what it holds");
                var worn = chosen.equipped.Copy();
                worn["armor"] = "vestments"; worn["helm"] = "bone_crown";
                token.SetGear(Equipment.GearFor(worn), worn);
                Assert.That(Fingerprint(token), Is.Not.EqualTo(before), "new armour is put on at once");

                var disguised = chosen.Copy();
                disguised.disguised = true;
                Assert.That(Stand(disguised).ModelId, Is.EqualTo("chest_wood"));
            }
            finally
            {
                foreach (var t in tokens) t.Dispose();
                materials.Dispose();
            }
        }

        // ---------------------------------------------------------------- hands that hold, and the jump

        static readonly HumanBodyBones[] Fingertips = { HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal };

        [TestCaseSource(nameof(Bodies))]
        public void AStaffOrSwordStaysInAClosedHandInEveryClipThatUsesIt(string body)
        {
            var hero = Hero(body).gameObject;
            var prefabs = Catalog;
            try
            {
                var animator = hero.GetComponent<Animator>();
                var rig = hero.GetComponent<SocketRig>();
                foreach (var (weapon, clips) in HeroWardrobeBuilder.GripUses)
                {
                    var entry = prefabs.Get(weapon);
                    var held = Object.Instantiate(entry.prefab);
                    rig.Attach(SocketRig.Right, held, prefabs.Grip(Hand.Right, entry.grip));
                    var meshes = held.GetComponentsInChildren<MeshFilter>();

                    // how far each fingertip joint is from the surface of what the hand holds
                    float[] Reach() => Fingertips.Select(f =>
                    {
                        var tip = animator.GetBoneTransform(f).position;
                        return meshes.Min(m =>
                        {
                            var place = m.transform.localToWorldMatrix;
                            var v = m.sharedMesh.vertices.Select(x => place.MultiplyPoint3x4(x)).ToArray();
                            var t = m.sharedMesh.triangles;
                            var best = float.MaxValue;
                            for (var i = 0; i < t.Length; i += 3) best = Mathf.Min(best, Distance(tip, v[t[i]], v[t[i + 1]], v[t[i + 2]]));
                            return best;
                        });
                    }).ToArray();
                    Quaternion[] Pose() => Fingertips.Select(f => animator.GetBoneTransform(f).localRotation).ToArray();

                    Quaternion[] fist = null;
                    foreach (var clip in clips)
                        foreach (var moment in new[] { 0.15f, 0.5f, 0.85f })
                        {
                            HeroWardrobeBuilder.Play(hero, clip, moment, true);
                            var now = Pose();
                            fist ??= now;
                            for (var i = 0; i < now.Length; i++) Assert.That(Quaternion.Angle(now[i], fist[i]), Is.LessThan(1f), $"{weapon}, {clip} at {moment}: a finger moves");
                            Assert.That(Reach().Average(), Is.LessThan(0.04f), $"{weapon}, {clip} at {moment}: the fingers are off the handle");
                        }

                    // the control: without the closed hand the cast opens the fingers well away from that fist
                    HeroWardrobeBuilder.Play(hero, "cast_2h", 0.5f, false);
                    var open = Pose();
                    Assert.That(Enumerable.Range(0, open.Length).Max(i => Quaternion.Angle(open[i], fist[i])), Is.GreaterThan(20f));
                    TestContext.WriteLine($"{body} {weapon}: fingertips {Reach().Average() * 100:F1} cm from the weapon with the hand open");
                    HeroWardrobeBuilder.Play(hero, "cast_2h", 0.5f, true);
                    TestContext.WriteLine($"{body} {weapon}: {Reach().Average() * 100:F1} cm closed");
                    Object.DestroyImmediate(held);
                }
            }
            finally { Object.DestroyImmediate(hero); }
        }

        static float Distance(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var n = Vector3.Cross(b - a, c - a).normalized;
            var q = p - n * Vector3.Dot(p - a, n);
            if (Vector3.Dot(Vector3.Cross(b - a, q - a), n) >= 0 && Vector3.Dot(Vector3.Cross(c - b, q - b), n) >= 0 && Vector3.Dot(Vector3.Cross(a - c, q - c), n) >= 0)
                return Vector3.Distance(p, q);
            float Edge(Vector3 from, Vector3 to)
            {
                var along = Mathf.Clamp01(Vector3.Dot(p - from, to - from) / Mathf.Max((to - from).sqrMagnitude, 1e-12f));
                return Vector3.Distance(p, Vector3.Lerp(from, to, along));
            }
            return Mathf.Min(Edge(a, b), Mathf.Min(Edge(b, c), Edge(c, a)));
        }

        [TestCaseSource(nameof(Bodies))]
        public void NoClipFoldsAnElbowFurtherThanASleeveHasRoomFor(string body)
        {
            var hero = Object.Instantiate(AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath).Get(body).prefab);
            try
            {
                var ease = hero.GetComponent<ElbowEase>();
                var deepest = 0f;
                foreach (var clip in HeroWardrobeBuilder.AllClips())
                    for (var i = 0; i <= 40; i++)
                    {
                        clip.SampleAnimation(hero, clip.length * i / 40f);
                        var raw = new[] { ease.Bend(true), ease.Bend(false) };
                        ease.Apply();
                        var eased = new[] { ease.Bend(true), ease.Bend(false) };
                        ease.Apply();       // as on a frame the animator has not rewritten
                        for (var side = 0; side < 2; side++)
                        {
                            var where = $"{clip.name} at {i / 40f:F2}, from {raw[side]:F0}";
                            deepest = Mathf.Max(deepest, raw[side]);
                            Assert.That(eased[side], Is.EqualTo(ElbowEase.Eased(raw[side])).Within(0.5f), where);
                            Assert.That(eased[side], Is.LessThan(ElbowEase.Most + 0.5f), where);
                            Assert.That(ease.Bend(side == 0), Is.EqualTo(eased[side]).Within(0.01f), where + ": eased twice");
                        }
                    }
                Assert.That(deepest, Is.GreaterThan(140), "the clips that needed easing are gone: is it still wanted?");
            }
            finally { Object.DestroyImmediate(hero); }
        }

        [TestCaseSource(nameof(Bodies))]
        public void TheJumpStartsAndLandsOnTheFloorAndLeavesItBetween(string body)
        {
            var hero = Hero(body).gameObject;
            var baked = new Mesh();
            try
            {
                var jump = HeroWardrobeBuilder.AllClips().Single(c => c.name == "jump");
                var wardrobe = hero.GetComponent<ModularHeroAssembler>();
                wardrobe.Wear(HeroLook.Of("leather"));
                float Lowest(float moment)
                {
                    jump.SampleAnimation(hero, jump.length * moment);
                    return Posed(wardrobe.Body, baked).Min(p => p.y);
                }
                foreach (var moment in new[] { 0f, 0.14f, 0.8f, 1f })
                    Assert.That(Lowest(moment), Is.InRange(-0.09f, 0.09f), $"feet at {moment}");
                Assert.That(Lowest(0.55f), Is.GreaterThan(0.08f), "tucked at the top of the arc");
            }
            finally
            {
                Object.DestroyImmediate(baked);
                Object.DestroyImmediate(hero);
            }
        }

        // ---------------------------------------------------------------- the choice and its keeping

        [Test]
        public void ALookIsKeptThroughThePartyAndTheSaveAndNothingIsAddedForTheClassOwn()
        {
            var plain = Party.Of("fighter", "rogue");
            Assert.That(plain.Select(s => s.look), Is.All.Null);
            Assert.That(Codec.Write(Party.Hero(plain[0], new Tile(0, 0), 1)), Does.Not.Contain("\"look\""), "heroes without a choice hash as they always did");

            var draft = Party.Of("fighter", "rogue");
            draft[0].look = "f-muscular-3";
            draft[1].look = "m-muscular-2-beard";
            var (party, _) = Party.Muster(draft, null);
            var board = Scenarios.Build(Scenarios.Tavern, 7, party);
            Assert.That(Party.On(board.state).Select(s => s.look), Is.EqualTo(new[] { "f-muscular-3", "m-muscular-2-beard" }));

            var save = new SoloSave { roster = party };
            var back = SaveCodec.Read(SaveCodec.Write(save));
            Assert.That(back.roster.Select(s => s.look), Is.EqualTo(new[] { "f-muscular-3", "m-muscular-2-beard" }));

            // and to the other players of a co-op table, in the room the host keeps
            var room = Codec.Read<RoomMeta>(Codec.Write(new RoomMeta { scenario = new TableScenario { party = party } }));
            Assert.That(room.scenario.party.Select(s => s.look), Is.EqualTo(new[] { "f-muscular-3", "m-muscular-2-beard" }));
        }

        [Test]
        public void ADamagedLookFromOutsideIsTheClassOwn()
        {
            foreach (var code in new[] { "", "x", "m-huge-0", "m-slender-99", "m-slender--1", "a-b-c-d-e" })
                Assert.That(Appearance.Read(code, "rogue"), Is.EqualTo(Appearance.Of("rogue")), code);
            Assert.That(Appearance.Read("f-slender-1-beard", "fighter").beard, Is.False);
            var chosen = Appearance.Read("m-slender-2-beard", "cleric");
            Assert.That(Appearance.Read(chosen.Code, "cleric"), Is.EqualTo(chosen));
        }
    }
}
