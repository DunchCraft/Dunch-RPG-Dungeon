using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aetherfall.EditorTools;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Aetherfall.Tests.EditMode
{
    /// <summary>Checks the built assets on disk against the forge's catalog. Failures are gathered so one run names every bad asset.</summary>
    public sealed class AssetTests
    {
        ArtCatalog art;
        PrefabCatalog prefabs;
        List<string> bad;

        [OneTimeSetUp] public void Load() { art = ArtCatalog.Load(); prefabs = AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath); }
        [SetUp] public void Clear() => bad = new List<string>();
        [TearDown] public void Report() => Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
        void Need(bool ok, string message) { if (!ok) bad.Add(message); }

        // ---------------------------------------------------------------- references

        [Test]
        public void NothingUnderAetherfallHasABrokenReference()
        {
            var files = AssetDatabase.FindAssets("", new[] { ArtCatalog.Root }).Select(AssetDatabase.GUIDToAssetPath).Distinct()
                .Where(p => p.EndsWith(".prefab") || p.EndsWith(".mat") || p.EndsWith(".asset") || p.EndsWith("ontroller") || p.EndsWith(".mask")).ToArray();
            Assert.That(files.Length, Is.GreaterThan(700));
            foreach (var path in files)
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path)) Scan(o, path);
        }

        void Scan(UnityEngine.Object o, string where)
        {
            if (o == null) { bad.Add($"{where}: missing script"); return; }
            using var so = new SerializedObject(o);
            for (var p = so.GetIterator(); p.Next(true);)
                if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue == null && p.objectReferenceEntityIdValue != default) bad.Add($"{where}: {o.GetType().Name}.{p.propertyPath}");
        }

        [Test]
        public void EveryCatalogModelHasItsPrefab()
        {
            foreach (var id in art.Models.Select(a => a.id).Concat(art.archetypes.Keys)) Need(prefabs.TryGet(id, out var e) && e.prefab != null, id);
            Assert.That(prefabs.Entries.Select(e => e.id), Is.Unique);
            Assert.That(prefabs.Entries.Select(e => e.id), Is.Ordered.Using((System.Collections.IComparer)StringComparer.Ordinal));
        }

        [Test]
        public void EveryRendererHasItsMeshAndOurMaterials()
        {
            foreach (var e in prefabs.Entries)
                foreach (var r in e.prefab.GetComponentsInChildren<Renderer>(true))
                {
                    var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh;
                    if (mesh == null) { bad.Add($"{e.id}/{r.name}: no mesh"); continue; }
                    Need(r.sharedMaterials.Length == mesh.subMeshCount, $"{e.id}/{r.name}: {r.sharedMaterials.Length} materials for {mesh.subMeshCount} submeshes");
                    foreach (var m in r.sharedMaterials) Need(m != null && AssetDatabase.GetAssetPath(m).StartsWith(MaterialBuilder.Folder), $"{e.id}/{r.name}: {(m == null ? "none" : AssetDatabase.GetAssetPath(m))}");
                }
        }

        [Test]
        public void PrefabsKeepTheForgedSize()
        {
            foreach (var a in art.Models.Where(a => !a.IsHumanoid && a.kind != "creature"))
            {
                var b = Measure(prefabs.Get(a.id).prefab); var want = a.bounds.ToBounds();
                Need(Vector3.Distance(b.min, want.min) < 0.03f && Vector3.Distance(b.max, want.max) < 0.03f, $"{a.id}: {b.min:F3}..{b.max:F3}, catalog {want.min:F3}..{want.max:F3}");
            }
        }

        static Bounds Measure(GameObject prefab)
        {
            Bounds? all = null;
            foreach (var f in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.name.EndsWith("_LOD1")) continue;
                var toRoot = prefab.transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
                foreach (var v in f.sharedMesh.vertices) { var p = toRoot.MultiplyPoint3x4(v); if (all is Bounds b) { b.Encapsulate(p); all = b; } else all = new Bounds(p, Vector3.zero); }
            }
            return all.Value;
        }

        [Test]
        public void LargeStaticsSwitchToTheirLowerDetail()
        {
            foreach (var a in art.assets.Values.Where(a => a.kind == "static"))
            {
                var names = prefabs.Get(a.id).prefab.GetComponentsInChildren<Renderer>(true).Select(r => r.name).ToArray();
                if (!names.Any(n => n.EndsWith("_LOD1"))) continue;
                Need(prefabs.Get(a.id).prefab.TryGetComponent<LODGroup>(out var g) && g.lodCount == 2 && g.GetLODs().All(l => l.renderers.Length > 0 && l.renderers.All(r => r != null)), a.id);
            }
        }

        // ---------------------------------------------------------------- materials and textures

        [Test]
        public void MaterialsAreCompleteAndSrpBatchable()
        {
            var materials = AssetDatabase.FindAssets("t:Material", new[] { MaterialBuilder.Folder }).Select(g => AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
            Assert.That(materials.Length, Is.GreaterThan(330));
            foreach (var m in materials.Where(m => m.shader.name == MaterialBuilder.LitShader))
            {
                foreach (var t in new[] { "_BaseMap", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap" }) Need(m.GetTexture(t) != null, $"{m.name}: {t} is empty");
                foreach (var k in new[] { "_NORMALMAP", "_METALLICSPECGLOSSMAP", "_OCCLUSIONMAP" }) Need(m.IsKeywordEnabled(k), $"{m.name}: {k} is off");
                var glows = m.GetTexture("_EmissionMap") != null;
                Need(glows == m.IsKeywordEnabled("_EMISSION"), $"{m.name}: emission map and keyword disagree");
                if (glows) Need(m.GetColor("_EmissionColor").maxColorComponent > 1.4f, $"{m.name}: emission {m.GetColor("_EmissionColor").maxColorComponent} is not HDR");
            }
            var code = typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityCode", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.That(code, Is.Not.Null, "Unity renamed its SRP Batcher check");
            var reason = typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityIssueReason", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            foreach (var sample in materials.GroupBy(m => m.shader).Select(g => g.First()))
            {
                var s = sample.shader;
                for (var pass = 0; pass < sample.passCount; pass++) ShaderUtil.CompilePass(sample, pass, true);      // the check has no answer for a shader nothing has used yet
                sample.SetPass(0);
                var issue = (int)code.Invoke(null, new object[] { s, 0 });
                Need(s.isSupported && !ShaderUtil.ShaderHasError(s), $"{s.name} does not compile");
                Need(issue == 0, $"{s.name} is not SRP Batcher compatible: code {issue}, {reason?.Invoke(null, new object[] { s, 0, issue })}");
            }
        }

        [Test]
        public void TexturesImportWithTheRightEncoding()
        {
            var seen = 0;
            foreach (var a in art.assets.Values.Where(a => a.textures != null))
            {
                TextureImporter Get(string f) { seen++; return (TextureImporter)AssetImporter.GetAtPath($"{a.Folder}/{f}"); }
                var albedo = Get(a.textures.albedo);
                Need(albedo.sRGBTexture && albedo.mipMapsPreserveCoverage == a.textures.alphaClip, $"{a.id}: albedo");
                Need(Get(a.textures.normal).textureType == TextureImporterType.NormalMap, $"{a.id}: normal map");
                Need(!Get(a.textures.mask).sRGBTexture, $"{a.id}: the mask map must be linear");
                if (a.textures.emission != null) Need(Get(a.textures.emission).sRGBTexture, $"{a.id}: emission");
            }
            Assert.That(seen, Is.GreaterThan(1000));
        }

        // ---------------------------------------------------------------- rigs

        [Test]
        public void EveryHumanoidSharesOneValidAvatar()
        {
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(RigBuilder.AvatarPath);
            Assert.That(avatar != null && avatar.isValid && avatar.isHuman, "PolysplitHumanoidAvatar is not a valid humanoid");
            var rigs = art.assets.Values.Where(a => a.IsHumanoid).ToArray();
            Assert.That(rigs.Count(a => a.kind == "character"), Is.EqualTo(52)); Assert.That(rigs.Count(a => a.kind == "animation"), Is.EqualTo(16));
            foreach (var a in rigs)
            {
                var mi = (ModelImporter)AssetImporter.GetAtPath(a.fbx);
                Need(mi.animationType == ModelImporterAnimationType.Human && mi.sourceAvatar == avatar, $"{a.id}: import does not use the shared avatar");
                if (a.kind == "character")
                {
                    var animator = prefabs.Get(a.id).prefab.GetComponent<Animator>();
                    Need(animator.avatar == avatar && !animator.applyRootMotion && AssetDatabase.GetAssetPath(animator.runtimeAnimatorController) == ControllerBuilder.HeroPath, $"{a.id}: animator");
                }
                else
                {
                    var clip = ControllerBuilder.ClipsIn(a.fbx).Single();
                    Need(clip.name == a.clip && clip.isHumanMotion && clip.isLooping == a.loop && Mathf.Abs(clip.length * clip.frameRate + 1 - a.frames) < 1.5f, $"{a.id}: clip '{clip.name}' human {clip.isHumanMotion} loop {clip.isLooping} {clip.length:F2}s");
                }
            }
        }

        /// <summary>The bones a shared avatar cannot adapt: every body has to be built on exactly the skeleton the avatar was made from.</summary>
        [Test]
        public void EveryBodyHasTheAvatarsSkeleton()
        {
            var want = AssetDatabase.LoadAssetAtPath<Avatar>(RigBuilder.AvatarPath).humanDescription;
            var bones = want.skeleton.ToDictionary(s => s.name, s => s.position);
            var human = want.human.Select(h => h.boneName).ToArray();
            foreach (var a in art.assets.Values.Where(a => a.kind == "character"))
            {
                var parts = prefabs.Get(a.id).prefab.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                foreach (var b in human) Need(parts.TryGetValue(b, out var t) && Vector3.Distance(t.localPosition, bones[b]) < 0.002f, $"{a.id}: {b}");
            }
        }

        sealed class Pose { public float time = 0; public Dictionary<string, float[]> joints = null; }

        /// <summary>Plays every clip through the humanoid rig and compares joints with where Blender puts them (clip-poses.json, from clip_poses.py).</summary>
        [Test]
        public void RetargetedClipsLandWhereBlenderPutsThem()
        {
            var poses = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, Pose[]>>(File.ReadAllText(ArtCatalog.Root + "/Tests/EditMode/clip-poses.json"));
            Assert.That(poses.Count, Is.EqualTo(16));
            var go = UnityEngine.Object.Instantiate(prefabs.Get("chr_pc_fighter").prefab);
            try
            {
                var at = go.GetComponentsInChildren<Transform>().GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                var worst = new SortedDictionary<string, (float d, string clip)>(StringComparer.Ordinal);
                foreach (var a in art.assets.Values.Where(a => a.kind == "animation"))
                {
                    var clip = ControllerBuilder.ClipsIn(a.fbx).Single();
                    foreach (var pose in poses[a.clip])
                    {
                        clip.SampleAnimation(go, pose.time);
                        foreach (var j in pose.joints)
                        {
                            var d = Vector3.Distance(at[j.Key].position, ArtCatalog.V3(j.Value));
                            if (!worst.TryGetValue(j.Key, out var w) || d > w.d) worst[j.Key] = (d, $"{a.clip} at {pose.time:F2}s");
                            // cloth follows its own curves and is allowed a little more
                            Need(d < (RigBuilder.IsExtra(j.Key) ? 0.08f : 0.05f), $"{a.clip} at {pose.time:F2}s: {j.Key} is {d * 100:F1} cm off");
                        }
                    }
                }
                TestContext.WriteLine("Largest error per joint: " + string.Join(", ", worst.Select(w => $"{w.Key} {w.Value.d * 100:F1} cm ({w.Value.clip})")));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void CreaturesAreGenericWithTheirOwnClips()
        {
            var creatures = art.assets.Values.Where(a => a.kind == "creature").ToArray();
            Assert.That(creatures.Length, Is.EqualTo(5));
            foreach (var a in creatures)
            {
                Need(((ModelImporter)AssetImporter.GetAtPath(a.fbx)).animationType == ModelImporterAnimationType.Generic, $"{a.id}: not Generic");
                var clips = ControllerBuilder.ClipsIn(a.fbx).ToDictionary(c => c.name);
                foreach (var c in a.clips) Need(clips.TryGetValue(c.name, out var clip) && !clip.isHumanMotion && clip.isLooping == c.loop && Mathf.Abs(clip.length * clip.frameRate + 1 - c.frames) < 1.5f, $"{a.id}: clip {c.name}");
                var animator = prefabs.Get(a.id).prefab.GetComponent<Animator>();
                var o = animator.runtimeAnimatorController as AnimatorOverrideController;
                if (o == null || animator.avatar == null) { bad.Add($"{a.id}: animator is not set up"); continue; }
                Need(AssetDatabase.GetAssetPath(o.runtimeAnimatorController) == ControllerBuilder.CreaturePath, $"{a.id}: wrong base controller");
                var used = new List<KeyValuePair<AnimationClip, AnimationClip>>(); o.GetOverrides(used);
                foreach (var u in used) Need(u.Value != null && clips.ContainsValue(u.Value), $"{a.id}: {u.Key.name} has no clip");
                Need(a.clips.All(c => used.Any(u => u.Value != null && u.Value.name == c.name)), $"{a.id}: a forged clip is never played");
            }
        }

        [Test]
        public void StateMachinesHaveNoDeadEnds([Values(ControllerBuilder.HeroPath, ControllerBuilder.CreaturePath)] string path)
        {
            var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            var sm = c.layers[0].stateMachine; var names = c.parameters.Select(p => p.name).ToHashSet();
            var all = sm.states.SelectMany(s => s.state.transitions).Concat(sm.anyStateTransitions).ToArray();
            var entered = all.Select(t => t.destinationState).Append(sm.defaultState).ToHashSet();
            foreach (var s in sm.states.Select(s => s.state)) { Need(s.motion != null, $"{s.name} plays nothing"); Need(entered.Contains(s), $"{s.name} is never entered"); Need(s.transitions.Length > 0, $"{s.name} has no way out"); }
            foreach (var t in all) { Need(t.destinationState != null, "transition without a target"); foreach (var x in t.conditions) Need(names.Contains(x.parameter), $"unknown parameter {x.parameter}"); }
            // any layer above is a held pose for one hand: a single state behind a mask, off until a token turns it on
            foreach (var layer in c.layers.Skip(1))
                Need(path == ControllerBuilder.HeroPath && layer.avatarMask != null && layer.defaultWeight == 0 && layer.stateMachine.states.Length == 1 && layer.stateMachine.defaultState.motion != null, $"layer {layer.name}");
        }

        // ---------------------------------------------------------------- sockets and bounds

        [Test]
        public void SocketsAreWiredAndHoldTheirGear()
        {
            foreach (var a in art.Models.Where(a => a.sockets != null && a.sockets.Count > 0))
            {
                var rig = prefabs.Get(a.id).prefab.GetComponent<SocketRig>();
                if (rig == null) { bad.Add($"{a.id}: no SocketRig"); continue; }
                foreach (var s in a.sockets) Need(rig.Find(s.Key) != null && rig.Find(s.Key).name == s.Value, $"{a.id}: socket {s.Key}");
                foreach (var g in a.gear ?? new Dictionary<string, string>()) Need(rig.Sockets.Single(s => s.name == g.Key).attached?.name == g.Value, $"{a.id}: {g.Key} hand should hold {g.Value}");
            }
        }

        [Test]
        public void WeaponsPointForwardAndHatsSitUpright()
        {
            var body = prefabs.Get("chr_pc_fighter").prefab.GetComponent<SocketRig>();
            Vector3 Aim(string socket, Hand hand, string grip) => body.Find(socket).rotation * prefabs.Grip(hand, grip) * Vector3.forward;
            Need(Vector3.Angle(Aim("right", Hand.Right, "blade"), Vector3.forward) < 2, "right-hand blade"); Need(Vector3.Angle(Aim("left", Hand.Left, "blade"), Vector3.forward) < 2, "left-hand blade");
            // as in the reference game a staff runs back along the outstretched arm, which stands it upright once the arm hangs down
            Need(Vector3.Angle(Aim("right", Hand.Right, "staff"), Vector3.left) < 2, "right-hand staff"); Need(Vector3.Angle(Aim("left", Hand.Left, "staff"), Vector3.right) < 2, "left-hand staff");
            Need(Vector3.Angle(body.Find("head").rotation * prefabs.HeadRotation * Vector3.up, Vector3.up) < 0.5f, "headwear");
            Assert.That(art.assets.Values.Where(a => a.kind == "weapon").Select(a => a.grip).Distinct().Except(prefabs.Grips.Select(g => g.grip)).ToArray(), Is.EquivalentTo(new[] { "none" }));
        }

        [Test]
        public void ArchetypesFollowTheirRecipe()
        {
            foreach (var t in art.archetypes.Values)
            {
                var p = prefabs.Get(t.id).prefab;
                Need(Mathf.Approximately(p.transform.localScale.x, t.scale), $"{t.id}: scale {p.transform.localScale.x}");
                foreach (var h in t.hideMeshes ?? Array.Empty<string>()) Need(!p.GetComponentsInChildren<Transform>(true).Single(x => x.name == h).gameObject.activeSelf, $"{t.id}: {h} is still shown");
                foreach (var g in t.gear ?? new Dictionary<string, string>()) Need(p.GetComponent<SocketRig>().Sockets.Single(s => s.name == g.Key).attached?.name == g.Value, $"{t.id}: {g.Key} gear");
                if (t.tint != null) foreach (var r in p.GetComponentsInChildren<SkinnedMeshRenderer>(true)) Need(r.sharedMaterials.All(m => m.isVariant && m.GetColor("_BaseColor") != Color.white && m.GetTexture("_BaseMap") == m.parent.GetTexture("_BaseMap")), $"{t.id}: tint");
            }
        }

        [Test]
        public void PropStatesShowOneStateAtATime([Values("prop_waygate_act2", "prop_soul_brazier")] string id)
        {
            var go = UnityEngine.Object.Instantiate(prefabs.Get(id).prefab);
            try
            {
                var p = go.GetComponent<PropStates>();
                Need(p.States.Count == 2 && p.Current == art[id].meshInfo.First(m => m.stateOf != null && !m.defaultHidden).stateOf, $"{id}: starts as {p.Current}");
                foreach (var s in p.States) { p.Show(s.name); foreach (var o in p.States) Need(o.objects.All(x => x.activeSelf == (o.name == s.name)), $"{id}: {o.name} while {s.name}"); }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        /// <summary>Skinned meshes are culled by fixed bounds, so those must hold every pose, or creatures blink out while attacking.</summary>
        [Test]
        public void BoundsHoldEveryPose()
        {
            var mesh = new Mesh();
            var bodies = art.assets.Values.Where(a => a.kind == "character" || a.kind == "creature").Select(a => a.id);
            foreach (var id in bodies)
            {
                var a = art[id]; var go = UnityEngine.Object.Instantiate(prefabs.Get(id).prefab);
                var clips = a.IsHumanoid ? art.assets.Values.Where(x => x.kind == "animation").Select(x => ControllerBuilder.ClipsIn(x.fbx).Single()) : ControllerBuilder.ClipsIn(a.fbx);
                foreach (var clip in clips) for (var i = 0; i <= 5; i++)
                {
                    clip.SampleAnimation(go, clip.length * i / 5);
                    foreach (var s in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        s.BakeMesh(mesh, true); var room = s.localBounds; room.Expand(0.001f);
                        var stray = mesh.vertices.Select(v => s.rootBone.InverseTransformPoint(s.transform.TransformPoint(v))).Where(v => !room.Contains(v)).Take(1).ToArray();
                        if (stray.Length > 0) { bad.Add($"{id}/{s.name}: {clip.name} reaches {stray[0]:F2}, outside {room.min:F2}..{room.max:F2}"); goto next; }
                    }
                }
                next: UnityEngine.Object.DestroyImmediate(go);
            }
            UnityEngine.Object.DestroyImmediate(mesh);
        }
    }
}
