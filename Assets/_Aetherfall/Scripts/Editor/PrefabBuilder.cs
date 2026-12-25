using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.View;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Aetherfall.EditorTools
{
    /// <summary>Wraps every imported model in a ready-to-place prefab and lists them all in the PrefabCatalog.</summary>
    [NoAutoStaticsCleanup]
    public static class PrefabBuilder
    {
        public const string Folder = ArtCatalog.Root + "/Prefabs", CatalogPath = Folder + "/PrefabCatalog.asset";
        /// <summary>Share of the screen height at which a model drops to LOD1. Nothing is ever culled for being small.</summary>
        const float LodSwitch = 0.12f, LodCull = 0.0005f;

        static readonly Dictionary<string, string> Folders = new Dictionary<string, string>
        {
            ["arch"] = "Architecture", ["props"] = "Props", ["wild"] = "Wildlands", ["chars"] = "Characters", ["weapons"] = "Weapons", ["headwear"] = "Headwear"
        };

        public static string PathOf(ArtCatalog.Asset a) =>
            $"{Folder}/{(a.category == "generated" ? a.kind == "creature" ? "Creatures" : a.kind == "ui" ? "Ui" : "Props" : Folders[a.category])}/{a.id}.prefab";

        public static string PathOf(ArtCatalog.Archetype a) => $"{Folder}/Archetypes/{a.id}.prefab";

        public static PrefabCatalog BuildAll(ArtCatalog catalog, Dictionary<string, Material> materials, AnimatorController hero, Dictionary<string, AnimatorOverrideController> creatures)
        {
            var grips = Grips(catalog);
            var head = HeadRotation(catalog);
            var bodyBounds = HumanoidBounds(catalog, materials);

            // plain models first: characters carry weapons, and archetypes are built from characters
            foreach (var pass in new Func<ArtCatalog.Asset, bool>[] { a => a.kind != "character", a => a.kind == "character" })
            {
                var batch = catalog.Models.Where(pass).ToArray();
                foreach (var a in batch) AssetFiles.EnsureFolder(PathOf(a));
                AssetDatabase.StartAssetEditing();
                try { foreach (var a in batch) BuildModel(catalog, a, materials, hero, creatures, grips, bodyBounds); }
                finally { AssetDatabase.StopAssetEditing(); }
            }
            foreach (var t in catalog.archetypes.Values) BuildArchetype(catalog, t, grips);

            var entries = catalog.Models.Select(a => Entry(a, Kind(a))).Concat(catalog.archetypes.Values.Select(t => ArchetypeEntry(catalog, t))).Concat(ExtraPieces.BuildAll(catalog, materials)).Concat(HeroWardrobeBuilder.Build(catalog)).OrderBy(e => e.id, StringComparer.Ordinal).ToList();
            var asset = AssetFiles.LoadOrCreate(CatalogPath, ScriptableObject.CreateInstance<PrefabCatalog>);
            asset.Fill(entries, grips, head);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            return asset;
        }

        // ---------------------------------------------------------------- one model

        static void BuildModel(ArtCatalog catalog, ArtCatalog.Asset a, Dictionary<string, Material> materials, AnimatorController hero, Dictionary<string, AnimatorOverrideController> creatures, List<GripPose> grips, Bounds bodyBounds)
        {
            var go = Instance(a.fbx, a.id);
            try
            {
                Dress(go, a, materials);
                if (go.TryGetComponent<LODGroup>(out var lod))
                {
                    var lods = lod.GetLODs();
                    for (var i = 0; i < lods.Length; i++) lods[i].screenRelativeTransitionHeight = i == lods.Length - 1 ? LodCull : LodSwitch;
                    lod.SetLODs(lods);
                    lod.fadeMode = LODFadeMode.CrossFade; lod.animateCrossFading = true;
                }
                if (a.sockets != null && a.sockets.Count > 0)
                    go.AddComponent<SocketRig>().Fill(a.sockets.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => new SocketRig.Socket { name = s.Key, transform = Child(go, s.Value) }).ToArray());
                if (a.IsHumanoid) { Humanize(go); Animate(go, hero, bodyBounds); }
                else if (a.kind == "creature") Animate(go, creatures[a.id], Union(a.clips.Select(c => c.bounds.ToBounds())));
                if (a.gear != null) Equip(catalog, go, a.gear, grips);
                States(go, a);
                Save(go, PathOf(a));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        static GameObject Instance(string path, string name)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(path) ?? throw new InvalidOperationException($"{path} did not import");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(source);
            go.name = name;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            return go;
        }

        static void Save(GameObject go, string path)
        {
            AssetFiles.EnsureFolder(path);
            PrefabUtility.SaveAsPrefabAsset(go, path, out var ok);
            if (!ok) throw new InvalidOperationException($"{path} could not be saved");
        }

        /// <summary>Swaps the placeholder materials from the FBX for ours, matched by name.</summary>
        static void Dress(GameObject go, ArtCatalog.Asset a, Dictionary<string, Material> materials)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterials = r.sharedMaterials.Select(m =>
                    m != null && materials.TryGetValue(m.name, out var ours) ? ours : throw new InvalidOperationException($"{a.id}/{r.name}: no material for slot '{(m == null ? "none" : m.name)}'")).ToArray();
                var info = a.meshInfo?.FirstOrDefault(m => m.name == r.name);
                var ghost = info != null && info.surface == "transparent" && !info.refraction;
                r.shadowCastingMode = ghost ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
            }
        }

        /// <summary>Unity imports a model that copies its avatar from elsewhere without an Animator, so it is added here.</summary>
        static void Humanize(GameObject go)
        {
            var animator = go.TryGetComponent<Animator>(out var a) ? a : go.AddComponent<Animator>();
            animator.avatar = AssetDatabase.LoadAssetAtPath<Avatar>(RigBuilder.AvatarPath);
        }

        static void Animate(GameObject go, RuntimeAnimatorController controller, Bounds reach)
        {
            var animator = go.GetComponent<Animator>();
            if (animator == null) throw new InvalidOperationException($"{go.name} has no Animator");
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            // bounds follow the token, not a bone, and are wide enough for every clip, so nobody vanishes mid-swing at the screen edge
            reach.Expand(0.1f);
            foreach (var s in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) { s.rootBone = go.transform; s.localBounds = reach; s.updateWhenOffscreen = false; }
        }

        static void States(GameObject go, ArtCatalog.Asset a)
        {
            var states = a.meshInfo?.Where(m => m.stateOf != null).ToArray();
            if (states == null || states.Length == 0) return;
            go.AddComponent<PropStates>().Fill(
                states.GroupBy(m => m.stateOf).Select(g => new PropStates.State { name = g.Key, objects = g.Select(m => Child(go, m.name).gameObject).ToArray() }).ToArray(),
                states.First(m => !m.defaultHidden).stateOf);
        }

        static void Equip(ArtCatalog catalog, GameObject go, Dictionary<string, string> gear, List<GripPose> grips)
        {
            var rig = go.GetComponent<SocketRig>();
            foreach (var g in gear.OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var weapon = catalog[g.Value];
                var hand = g.Key == "left" ? Hand.Left : Hand.Right;
                rig.Attach(g.Key, Instance(PathOf(weapon), weapon.id), grips.Single(x => x.hand == hand && x.grip == weapon.grip).rotation);
            }
        }

        // ---------------------------------------------------------------- archetypes

        static void BuildArchetype(ArtCatalog catalog, ArtCatalog.Archetype t, List<GripPose> grips)
        {
            var go = Instance(PathOf(catalog[t.asset]), t.id);
            try
            {
                foreach (var n in t.hideMeshes ?? Array.Empty<string>()) Child(go, n).gameObject.SetActive(false);
                if (t.tint != null)
                    foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) r.sharedMaterials = r.sharedMaterials.Select(m => MaterialBuilder.Tinted(m, t.id, t.tint)).ToArray();
                if (t.gear != null) Equip(catalog, go, t.gear, grips);
                go.transform.localScale = Vector3.one * t.scale;
                Save(go, PathOf(t));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        // ---------------------------------------------------------------- catalog

        static AssetKind Kind(ArtCatalog.Asset a) => a.kind switch
        {
            "static" => AssetKind.Static, "prop" => AssetKind.Prop, "character" => AssetKind.Character, "creature" => AssetKind.Creature,
            "weapon" => AssetKind.Weapon, "headwear" => AssetKind.Headwear, "ui" => AssetKind.Ui, _ => throw new InvalidOperationException($"{a.id}: unknown kind '{a.kind}'")
        };

        static PrefabEntry Entry(ArtCatalog.Asset a, AssetKind kind) => new PrefabEntry
        {
            id = a.id, kind = kind, prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PathOf(a)), bounds = a.bounds.ToBounds(), sourcePivot = ArtCatalog.V3(a.sourcePivot),
            grip = a.grip, tier = a.tier, rarity = a.rarity, weaponType = a.weaponType, tags = a.tags ?? Array.Empty<string>()
        };

        static PrefabEntry ArchetypeEntry(ArtCatalog catalog, ArtCatalog.Archetype t)
        {
            var e = Entry(catalog[t.asset], AssetKind.Archetype);
            e.id = t.id; e.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PathOf(t));
            e.bounds = new Bounds(e.bounds.center * t.scale, e.bounds.size * t.scale);
            return e;
        }

        static List<GripPose> Grips(ArtCatalog catalog) =>
            (from side in new[] { ("right", Hand.Right), ("left", Hand.Left) }
             from p in catalog.grips[side.Item1].Properties()
             where p.Name != "bone"
             let q = p.Value.ToObject<float[]>()
             select new GripPose { hand = side.Item2, grip = p.Name, rotation = new Quaternion(q[0], q[1], q[2], q[3]) }).ToList();

        static Quaternion HeadRotation(ArtCatalog catalog)
        {
            var body = AssetDatabase.LoadAssetAtPath<GameObject>(catalog["chr_pc_fighter"].fbx);
            return Quaternion.Inverse(Child(body, "head_joint").rotation);
        }

        /// <summary>The space the bodies can reach in any clip, measured by playing them all on a small and a large build.</summary>
        static Bounds HumanoidBounds(ArtCatalog catalog, Dictionary<string, Material> materials)
        {
            var reach = new Bounds(Vector3.up, Vector3.zero);
            var mesh = new Mesh();
            var vertices = new List<Vector3>();
            foreach (var a in catalog.assets.Values.Where(a => a.kind == "character"))
            {
                var go = Instance(a.fbx, a.id);
                Humanize(go);
                foreach (var clip in catalog.assets.Values.Where(x => x.kind == "animation").Select(x => ControllerBuilder.ClipsIn(x.fbx).Single(c => c.name == x.clip)))
                    for (int i = 0, steps = Mathf.CeilToInt(clip.length / 0.08f); i <= steps; i++)     // a cape whips a metre in a tenth of a second when its wearer falls
                    {
                        clip.SampleAnimation(go, clip.length * i / steps);
                        foreach (var s in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                        {
                            s.BakeMesh(mesh, true);
                            mesh.GetVertices(vertices); var place = s.transform.localToWorldMatrix;
                            foreach (var v in vertices) reach.Encapsulate(place.MultiplyPoint3x4(v));
                        }
                    }
                UnityEngine.Object.DestroyImmediate(go);
            }
            UnityEngine.Object.DestroyImmediate(mesh);
            reach.Expand(0.5f);      // moments between the samples, and blends from one clip to another
            return reach;
        }

        static Bounds Union(IEnumerable<Bounds> all) => all.Aggregate((x, y) => { x.Encapsulate(y); return x; });

        static Transform Child(GameObject go, string name) =>
            go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name) ?? throw new InvalidOperationException($"{go.name} has no '{name}'");
    }
}
