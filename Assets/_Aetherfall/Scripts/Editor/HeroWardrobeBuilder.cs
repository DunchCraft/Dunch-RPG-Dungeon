using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aetherfall.View;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aetherfall.EditorTools
{
    /// <summary>
    /// Turns the forge's wardrobe files (Art/Remastered/Heroes) into prefabs a <see cref="ModularHeroAssembler"/> can
    /// dress, lists them in the PrefabCatalog, and renders contact sheets of them.
    /// </summary>
    public static class HeroWardrobeBuilder
    {
        public const string Art = ArtCatalog.ArtRoot + "/Remastered/Heroes", Folder = PrefabBuilder.Folder + "/Heroes";

        /// <summary>Headwear that closes over the whole head, by sex.</summary>
        static string[] CoversHair(string sex) => sex == "m" ? new[] { "watch_helm" } : Array.Empty<string>();

        /// <summary>Just the heroes: rebuild their prefabs and put them in the catalog that is already there.</summary>
        [MenuItem("Aetherfall/Build Hero Wardrobes")]
        public static void Rebuild()
        {
            var art = ArtCatalog.Load();
            ControllerBuilder.BuildHero(art);      // and the jump clip with it
            var made = Build(art);
            var catalog = AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath);
            var entries = catalog.Entries.Where(e => made.All(m => m.id != e.id)).Concat(made).OrderBy(e => e.id, StringComparer.Ordinal).ToList();
            catalog.Fill(entries, catalog.Grips.ToList(), catalog.HeadRotation);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
        }

        public static List<PrefabEntry> Build(ArtCatalog catalog)
        {
            var entries = new List<PrefabEntry>();
            if (!Directory.Exists(Art)) return entries;
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(RigBuilder.AvatarPath) ?? throw new InvalidOperationException("Build the art first: there is no shared avatar");
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerBuilder.HeroPath);
            AssetDatabase.Refresh();

            foreach (var folder in Directory.GetDirectories(Art).Select(d => d.Replace('\\', '/')).OrderBy(d => d, StringComparer.Ordinal))
            {
                var made = new Dictionary<string, Material>(StringComparer.Ordinal);
                var files = Directory.GetFiles(folder, "chr_hero_*.fbx").Select(f => f.Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal).ToArray();
                if (files.Length == 0) continue;
                var sex = Path.GetFileNameWithoutExtension(files[0]).Split('_')[2];
                var stem = "hero_" + sex;
                var set = new ArtCatalog.Asset
                {
                    id = stem, category = "heroes", fbx = files[0],
                    textures = new ArtCatalog.Textures { albedo = stem + "_Albedo.png", normal = stem + "_Normal.png", mask = stem + "_MaskMap.png", alphaClip = true },
                };
                AssetFiles.EnsureFolder($"{MaterialBuilder.Folder}/Heroes/M_{stem}.mat");
                MaterialBuilder.Lit(made, set, "M_" + stem, true, null);

                foreach (var file in files)
                {
                    var importer = (ModelImporter)AssetImporter.GetAtPath(file);
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    importer.sourceAvatar = avatar;
                    importer.optimizeGameObjects = false;
                    importer.SaveAndReimport();
                    entries.Add(Wrap(file, made["M_" + stem], avatar, controller, CoversHair(sex)));
                }
            }
            AssetDatabase.SaveAssets();
            return entries;
        }

        static PrefabEntry Wrap(string file, Material material, Avatar avatar, RuntimeAnimatorController controller, string[] coversHair)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(file));
            try
            {
                go.name = name;
                var animator = go.TryGetComponent<Animator>(out var a) ? a : go.AddComponent<Animator>();
                animator.avatar = avatar;
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

                var parts = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderBy(r => r.name, StringComparer.Ordinal).ToArray();
                var reach = Reach(go, parts);
                var standing = Standing(go, parts.Where(p => p.name.StartsWith("plain_", StringComparison.Ordinal) || p.name == "head" || p.name == "hair0"));
                foreach (var part in parts) { part.sharedMaterial = material; part.gameObject.SetActive(false); }
                go.AddComponent<ModularHeroAssembler>().Fill(parts, material, reach, coversHair);
                go.AddComponent<ElbowEase>();

                Transform Joint(string joint) => go.GetComponentsInChildren<Transform>(true).First(t => t.name == joint);
                go.AddComponent<SocketRig>().Fill(new[] { ("head", "head_joint"), ("left", "L_equip_joint"), ("right", "R_equip_joint") }
                    .Select(s => new SocketRig.Socket { name = s.Item1, transform = Joint(s.Item2) }).ToArray());

                var path = $"{Folder}/{name}.prefab";
                AssetFiles.EnsureFolder(path);
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, path, out var ok);
                if (!ok) throw new InvalidOperationException($"{path} could not be saved");
                return new PrefabEntry { id = name, kind = AssetKind.Character, prefab = prefab, bounds = standing };
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        /// <summary>The rest-pose box of some parts, around the hero's own feet.</summary>
        static Bounds Standing(GameObject go, IEnumerable<SkinnedMeshRenderer> parts)
        {
            var mesh = new Mesh();
            Bounds? all = null;
            foreach (var p in parts)
            {
                p.BakeMesh(mesh, true);
                var place = go.transform.worldToLocalMatrix * p.transform.localToWorldMatrix;
                foreach (var v in mesh.vertices)
                {
                    var at = place.MultiplyPoint3x4(v);
                    if (all is Bounds b) { b.Encapsulate(at); all = b; } else all = new Bounds(at, Vector3.zero);
                }
            }
            UnityEngine.Object.DestroyImmediate(mesh);
            return all.Value;
        }

        /// <summary>Every part played through every clip: what the merged mesh's culling box must hold.</summary>
        static Bounds Reach(GameObject go, SkinnedMeshRenderer[] parts)
        {
            var mesh = new Mesh();
            var reach = new Bounds(Vector3.up, Vector3.zero);
            foreach (var clip in AllClips())
                for (int i = 0, steps = Mathf.CeilToInt(clip.length / 0.08f); i <= steps; i++)
                {
                    clip.SampleAnimation(go, clip.length * i / steps);
                    foreach (var p in parts)
                    {
                        p.BakeMesh(mesh, true);
                        var place = go.transform.worldToLocalMatrix * p.transform.localToWorldMatrix;
                        foreach (var v in mesh.vertices) reach.Encapsulate(place.MultiplyPoint3x4(v));
                    }
                }
            UnityEngine.Object.DestroyImmediate(mesh);
            // the FBX stands the parts up again: put the rest pose back before the prefab is saved
            AllClips().First(c => c.name == "idle").SampleAnimation(go, 0);
            reach.Expand(0.5f);
            return reach;
        }

        /// <summary>Every clip a hero can play: the sixteen retargeted ones and the jump.</summary>
        public static AnimationClip[] AllClips() => ArtCatalog.Load().assets.Values.Where(a => a.kind == "animation")
            .Select(a => ControllerBuilder.ClipsIn(a.fbx).Single(c => c.name == a.clip))
            .Append(AssetDatabase.LoadAssetAtPath<AnimationClip>(JumpClipBuilder.Path))
            .OrderBy(c => c.name, StringComparer.Ordinal).ToArray();

        // ---------------------------------------------------------------- contact sheets

        const int Cell = 360;
        static readonly float[] Moments = { 0.35f, 0.65f };

        public static readonly string[] Armours = { "plain", "robes", "leather", "studded", "mail", "vestments", "warden_mail", "spectral_silk" };

        /// <summary>The weapons whose grips are looked at, each with the clips a hero holding it plays.</summary>
        public static readonly (string weapon, string[] clips)[] GripUses =
        {
            ("w_longsword", new[] { "idle", "idle_combat", "slash", "slash_heavy", "slash_2h", "run" }),
            ("w_staff_ornate", new[] { "idle", "idle_combat", "cast_1h", "cast_2h", "cast_buff", "walk" }),
        };

        /// <summary>Poses a hero through its controller, in the state that plays `clip`, with the right hand closed or not.</summary>
        public static void Play(GameObject hero, string clip, float moment, bool closed)
        {
            var animator = hero.GetComponent<Animator>();
            var state = clip switch
            {
                "idle" => "Idle", "idle_combat" => "IdleCombat", "walk" or "run" => "Move",
                "slash" => AnimParams.Slash, "slash_heavy" => AnimParams.SlashHeavy, "slash_2h" => AnimParams.SlashTwoHanded,
                "bow_shot" => AnimParams.Shoot, "cast_1h" => AnimParams.CastOneHanded, "cast_2h" => AnimParams.CastTwoHanded,
                "cast_buff" => AnimParams.CastBuff, _ => throw new ArgumentException(clip),
            };
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;     // nothing need be looking
            animator.Rebind();
            animator.SetFloat(AnimParams.SpeedId, clip == "run" ? 3.4f : clip == "walk" ? 1f : 0f);
            animator.SetLayerWeight(animator.GetLayerIndex(AnimParams.GripRight), closed ? 1 : 0);
            animator.Play(state, 0, moment);
            animator.Update(0);
            hero.GetComponent<ElbowEase>().Apply();
        }

        /// <summary>A clip sampled onto a hero by hand, finished the way the game finishes it.</summary>
        public static void Pose(GameObject hero, AnimationClip clip, float moment)
        {
            clip.SampleAnimation(hero, clip.length * moment);
            hero.GetComponent<ElbowEase>().Apply();
        }

        /// <summary>Outfits mixed as the game can mix them: every gloves, boots, helm and cloak against another armour.</summary>
        public static (string name, HeroLook look, string right, string left)[] Mixes() => new[]
        {
            ("mix1", new HeroLook { torso = "robes", legs = "robes", hands = "iron_grip", feet = "stride", helm = "watch_helm", cloak = "veil", beard = true }, "w_staff_ornate", (string)null),
            ("mix2", new HeroLook { torso = "vestments", legs = "vestments", hands = "pickers", feet = "shade_steps", helm = "bone_crown", cloak = "mantle", hair = 1 }, "w_longsword", "w_kiteshield"),
            ("mix3", new HeroLook { torso = "mail", legs = "mail", hands = "iron_grip", feet = "shade_steps", cloak = "veil", hair = 2, beard = true }, "w_longsword", "w_kiteshield"),
            ("mix4", new HeroLook { torso = "spectral_silk", legs = "spectral_silk", hands = "pickers", feet = "stride", helm = "bone_crown", cloak = "veil", hair = 3 }, "w_staff_ornate", (string)null),
        };

        /// <summary>Needs a GPU, so no -nographics. Writes Builds/Screenshots/18b_*.png.</summary>
        [MenuItem("Aetherfall/Capture Hero Wardrobes")]
        public static void Capture()
        {
            Rebuild();
            const string shots = "Builds/Screenshots";
            Directory.CreateDirectory(shots);
            var wait = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                var camera = Stage();
                var clips = AllClips();
                var idle = clips.Single(c => c.name == "idle");
                var prefabs = AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath);
                var heroes = Directory.GetFiles(Folder, "*.prefab").Select(f => f.Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal).ToArray();

                // line-ups, standing: a row per build; each armour as it comes, then the mixed sets
                foreach (var sex in heroes.GroupBy(p => Path.GetFileNameWithoutExtension(p).Split('_')[2]))
                {
                    var line = new List<Texture2D>();
                    var columns = Armours.Length + Mixes().Length;
                    foreach (var path in sex)
                    {
                        foreach (var armor in Armours)
                        {
                            var hero = Dressed(prefabs, path, HeroLook.Of(armor), null, null);
                            line.Add(Shot(camera, hero, idle, 0.1f, 15, Cell, Cell * 2));
                            UnityEngine.Object.DestroyImmediate(hero);
                        }
                        foreach (var (_, look, right, left) in Mixes())
                        {
                            var hero = Dressed(prefabs, path, look, right, left);
                            line.Add(Shot(camera, hero, idle, 0.1f, 15, Cell, Cell * 2));
                            UnityEngine.Object.DestroyImmediate(hero);
                        }
                    }
                    Save($"{shots}/18b_lineup_{sex.Key}.png", line, columns);

                    // and from behind, where a hole or a poke-through hides from the front
                    var backs = new List<Texture2D>();
                    foreach (var path in sex)
                        foreach (var armour in Armours)
                        {
                            var hero = Dressed(prefabs, path, HeroLook.Of(armour), null, null);
                            backs.Add(Shot(camera, hero, idle, 0.1f, 195, Cell, Cell * 2));
                            UnityEngine.Object.DestroyImmediate(hero);
                        }
                    Save($"{shots}/18b_backs_{sex.Key}.png", backs, Armours.Length);
                }

                // every clip at the moment its joints are bent furthest, in every mix
                foreach (var path in heroes)
                {
                    var moving = new List<Texture2D>();
                    foreach (var (_, look, right, left) in Mixes())
                    {
                        var hero = Dressed(prefabs, path, look, right, left);
                        foreach (var clip in clips) moving.Add(Shot(camera, hero, clip, Extremes(hero, clip).First(), 35, Cell, Cell));
                        UnityEngine.Object.DestroyImmediate(hero);
                    }
                    Save($"{shots}/18b_{Path.GetFileNameWithoutExtension(path).Substring(4)}_motion.png", moving, clips.Length);
                }

                // the grips up close: each pair of hands holding each arm through the clips that use it, posed by the game's
                // own controller so that the closed-fist layers apply as they do in play
                foreach (var path in heroes)
                {
                    var grips = new List<Texture2D>();
                    foreach (var hands in new[] { "bare", "pickers", "iron_grip" })
                        foreach (var (weapon, names) in GripUses)
                        {
                            var look = HeroLook.Of("mail"); look.hands = hands;
                            var hero = Dressed(prefabs, path, look, weapon, null);
                            foreach (var name in names)
                            {
                                Play(hero, name, 0.5f, true);
                                grips.Add(Shot(camera, hero, null, 0, 35, Cell, Cell, "R_equip_joint"));
                            }
                            UnityEngine.Object.DestroyImmediate(hero);
                        }
                    Save($"{shots}/18b_{Path.GetFileNameWithoutExtension(path).Substring(4)}_grips.png", grips, 6);
                }
                Debug.Log($"[Aetherfall] wardrobe sheets: {heroes.Length} builds, {clips.Length} clips ({string.Join(" ", clips.Select(c => c.name))})");
            }
            finally { ShaderUtil.allowAsyncCompilation = wait; }
        }

        /// <summary>Writes Builds/Screenshots/18b_jump.png: the jump clip from start to finish, on one hero of each sex.</summary>
        public static void CaptureJump()
        {
            var camera = Stage();
            var prefabs = AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath);
            var jump = AssetDatabase.LoadAssetAtPath<AnimationClip>(JumpClipBuilder.Path);
            var cells = new List<Texture2D>();
            foreach (var name in new[] { "chr_hero_f_slender", "chr_hero_m_muscular" })
            {
                var hero = Dressed(prefabs, $"{Folder}/{name}.prefab", HeroLook.Of(name.Contains("_f_") ? "vestments" : "plain"), "w_longsword", null);
                var floor = "";
                foreach (var m in new[] { 0f, 0.14f, 0.23f, 0.32f, 0.45f, 0.55f, 0.8f, 0.95f })
                {
                    cells.Add(Shot(camera, hero, jump, m, 80, Cell, Cell));
                    floor += $" {m:F2}:{Lowest(hero):F2}";
                }
                Debug.Log($"[Aetherfall] jump, lowest point of {name} (m):{floor}");
                UnityEngine.Object.DestroyImmediate(hero);
            }
            Save("Builds/Screenshots/18b_jump.png", cells, 8);
        }

        /// <summary>
        /// Writes Builds/Screenshots/18b_flagged_*.png: for each look the clipping check's worst pose, with the skin it
        /// found showing through painted magenta.
        /// </summary>
        public static void CaptureFlagged()
        {
            var camera = Stage();
            var prefabs = AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath);
            var paint = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            paint.SetColor("_BaseColor", Color.magenta);
            paint.SetFloat("_Cull", 0);
            var clips = AllClips();
            var baked = new Mesh();
            var looks = Armours.Select(a => (name: a, look: HeroLook.Of(a))).Concat(Mixes().Select(m => (m.name, m.look))).ToArray();
            foreach (var body in new[] { "chr_hero_f_muscular", "chr_hero_f_slender", "chr_hero_m_muscular", "chr_hero_m_slender" })
            {
                var cells = new List<Texture2D>();
                foreach (var (name, look) in looks)
                {
                    var hero = Dressed(prefabs, $"{Folder}/{body}.prefab", look, null, null);
                    var wardrobe = hero.GetComponent<ModularHeroAssembler>();
                    var pieces = wardrobe.PartsOf(look).Select(p => HeroClipping.Read(wardrobe.Part(p))).ToList();
                    var worst = (area: -1f, clip: clips[0], at: 0f);
                    var standing = HeroClipping.ShowingThrough(pieces, baked);
                    foreach (var clip in clips)
                        foreach (var moment in Extremes(hero, clip))
                        {
                            Pose(hero, clip, moment);
                            var area = HeroClipping.ShowingThrough(pieces, baked);
                            if (area > worst.area) worst = (area, clip, moment);
                        }
                    var found = new List<Vector3>();
                    hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    Pose(hero, worst.clip, worst.at);
                    HeroClipping.ShowingThrough(pieces, baked, found);
                    var marks = new GameObject("marks");
                    var mesh = new Mesh();
                    var lift = new List<Vector3>();
                    // the three biggest patches, each seen close and head on: first as the game shows it, then marked
                    var patches = new List<(Vector3 centre, Vector3 facing, float area)>();
                    for (var i = 0; i < found.Count; i += 3)
                    {
                        var cross = Vector3.Cross(found[i + 1] - found[i], found[i + 2] - found[i]);
                        var n = cross.normalized * 0.002f;
                        lift.Add(found[i] + n); lift.Add(found[i + 1] + n); lift.Add(found[i + 2] + n);
                        var middle = (found[i] + found[i + 1] + found[i + 2]) / 3;
                        var size = cross.magnitude * 5000f;
                        var near = patches.FindIndex(p => Vector3.Distance(p.centre, middle) < 0.12f);
                        if (near < 0) patches.Add((middle, cross * 5000f, size));
                        else
                        {
                            var p = patches[near];
                            patches[near] = ((p.centre * p.area + middle * size) / (p.area + size), p.facing + cross * 5000f, p.area + size);
                        }
                    }
                    mesh.SetVertices(lift);
                    mesh.SetTriangles(Enumerable.Range(0, lift.Count).ToArray(), 0);
                    marks.AddComponent<MeshFilter>().sharedMesh = mesh;
                    marks.AddComponent<MeshRenderer>().sharedMaterial = paint;
                    var top = patches.OrderByDescending(p => p.area).Take(3).ToList();
                    for (var i = 0; i < 3; i++)
                    {
                        var (centre, facing, _) = i < top.Count ? top[i] : (new Vector3(0, -5, 0), Vector3.forward, 0f);
                        marks.SetActive(false);
                        cells.Add(Shot(camera, hero, worst.clip, worst.at, 0, Cell, Cell, null, centre, facing));
                        marks.SetActive(true);
                        cells.Add(Shot(camera, hero, worst.clip, worst.at, 0, Cell, Cell, null, centre, facing));
                    }
                    Debug.Log($"[Aetherfall] flagged {body} {name}: {worst.area:F0} cm2 in {worst.clip.name} at {worst.at:F2}, {standing:F0} as built");
                    UnityEngine.Object.DestroyImmediate(marks);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    UnityEngine.Object.DestroyImmediate(hero);
                }
                Save($"Builds/Screenshots/18b_flagged_{body.Substring(4)}.png", cells, 6);
            }
            UnityEngine.Object.DestroyImmediate(baked);
            UnityEngine.Object.DestroyImmediate(paint);
        }

        /// <summary>How low the posed hero reaches.</summary>
        static float Lowest(GameObject hero)
        {
            var body = hero.GetComponent<ModularHeroAssembler>().Body;
            var mesh = new Mesh();
            body.BakeMesh(mesh, true);
            var place = body.transform.localToWorldMatrix;
            var low = mesh.vertices.Min(v => place.MultiplyPoint3x4(v).y);
            UnityEngine.Object.DestroyImmediate(mesh);
            return low;
        }

        /// <summary>An empty scene with two suns and a camera for the contact sheets.</summary>
        static Camera Stage()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.42f, 0.42f, 0.48f);
            Sun(new Vector3(42, 205, 0), new Color(1, 0.93f, 0.83f), 1.5f);
            Sun(new Vector3(20, 90, 0), new Color(0.7f, 0.8f, 1), 0.6f);
            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.16f, 0.17f, 0.2f);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            return camera;
        }

        /// <summary>The bones whose bending is what tears clothing.</summary>
        static readonly string[] Bending =
        {
            "L_shoulder_joint", "R_shoulder_joint", "L_elbow_joint", "R_elbow_joint", "L_thigh_joint", "R_thigh_joint",
            "L_knee_joint", "R_knee_joint", "waist_joint", "chest_joint", "neck_joint",
        };

        /// <summary>
        /// The moments of a clip (0..1) at which some joint is bent furthest from how it stands at rest: the hardest poses on
        /// clothing. The first is the moment all of them together are bent furthest. Leaves the hero in some other pose.
        /// </summary>
        public static float[] Extremes(GameObject hero, AnimationClip clip)
        {
            var joints = Bending.Select(n => hero.GetComponentsInChildren<Transform>().First(t => t.name == n)).ToArray();
            var bind = hero.GetComponent<ModularHeroAssembler>().Wardrobe.SelectMany(p => p.bones.Select((b, i) => (b.name, pose: p.sharedMesh.bindposes[i])))
                .GroupBy(x => x.name).ToDictionary(g => g.Key, g => g.First().pose.inverse.rotation);
            Quaternion Local(Transform t) => Quaternion.Inverse(bind.TryGetValue(t.parent.name, out var p) ? p : Quaternion.identity) * (bind.TryGetValue(t.name, out var o) ? o : Quaternion.identity);
            var most = new float[joints.Length];
            var when = new float[joints.Length];
            float total = -1, together = 0;
            var steps = Mathf.Max(8, Mathf.CeilToInt(clip.length * clip.frameRate));
            for (var i = 0; i <= steps; i++)
            {
                var moment = i / (float)steps;
                clip.SampleAnimation(hero, clip.length * moment);
                var sum = 0f;
                for (var j = 0; j < joints.Length; j++)
                {
                    var bent = Quaternion.Angle(joints[j].localRotation, Local(joints[j]));
                    sum += bent;
                    if (bent > most[j]) { most[j] = bent; when[j] = moment; }
                }
                if (sum > total) { total = sum; together = moment; }
            }
            return new[] { together }.Concat(when).Distinct().ToArray();
        }

        static GameObject Dressed(PrefabCatalog prefabs, string path, HeroLook look, string right, string left)
        {
            var go = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            go.GetComponent<ModularHeroAssembler>().Wear(look);
            var rig = go.GetComponent<SocketRig>();
            foreach (var (socket, hand, item) in new[] { (SocketRig.Right, Hand.Right, right), (SocketRig.Left, Hand.Left, left) })
                if (item != null && prefabs.TryGet(item, out var entry)) rig.Attach(socket, UnityEngine.Object.Instantiate(entry.prefab), prefabs.Grip(hand, entry.grip));
            return go;
        }

        static void Sun(Vector3 angles, Color colour, float power)
        {
            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(angles);
            light.color = colour;
            light.intensity = power;
        }

        /// <summary>One pose, baked to a plain mesh so that what is drawn is exactly the pose sampled.</summary>
        static Texture2D Shot(Camera camera, GameObject hero, AnimationClip clip, float moment, float yaw, int w, int h, string close = null, Vector3? at = null, Vector3 from = default)
        {
            hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            if (clip != null) Pose(hero, clip, moment);       // else the caller has posed it
            var stand = new List<GameObject>();
            var skinned = hero.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s => s.enabled && s.sharedMesh != null).ToArray();
            foreach (var s in skinned)
            {
                var mesh = new Mesh();
                s.BakeMesh(mesh, true);
                var copy = new GameObject("baked");
                copy.transform.SetPositionAndRotation(s.transform.position, s.transform.rotation);
                copy.AddComponent<MeshFilter>().sharedMesh = mesh;
                copy.AddComponent<MeshRenderer>().sharedMaterials = s.sharedMaterials;
                stand.Add(copy);
                s.forceRenderingOff = true;
            }

            var look = Quaternion.Euler(8, 180 + yaw, 0);
            var centre = new Vector3(0, h > w ? 1.05f : 0.95f, 0);
            camera.orthographicSize = h > w ? 1.3f : 1.35f;
            if (close != null)
            {
                centre = hero.GetComponentsInChildren<Transform>().First(t => t.name == close).position;
                camera.orthographicSize = 0.32f;
            }
            if (at.HasValue)
            {
                centre = at.Value;
                camera.orthographicSize = 0.18f;
                look = Quaternion.LookRotation(-from.normalized);
            }
            camera.transform.SetPositionAndRotation(centre - look * Vector3.forward * 3, look);
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.defaultRenderPipeline;
            var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = pipeline.msaaSampleCount };
            camera.targetTexture = target;
            camera.Render(); camera.Render();
            camera.targetTexture = null;
            var screen = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(target, screen);
            var shot = new Texture2D(w, h, TextureFormat.RGB24, false);
            var was = RenderTexture.active; RenderTexture.active = screen;
            shot.ReadPixels(new Rect(0, 0, w, h), 0, 0); shot.Apply();
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(screen);
            target.Release();

            foreach (var g in stand) { UnityEngine.Object.DestroyImmediate(g.GetComponent<MeshFilter>().sharedMesh); UnityEngine.Object.DestroyImmediate(g); }
            foreach (var s in skinned) s.forceRenderingOff = false;
            return shot;
        }

        static void Save(string path, List<Texture2D> cells, int columns)
        {
            int w = cells[0].width, h = cells[0].height, rows = (cells.Count + columns - 1) / columns;
            var sheet = new Texture2D(w * columns, h * rows, TextureFormat.RGB24, false);
            sheet.SetPixels32(new Color32[w * columns * h * rows]);
            for (var i = 0; i < cells.Count; i++)
                sheet.SetPixels32(i % columns * w, (rows - 1 - i / columns) * h, w, h, cells[i].GetPixels32());
            sheet.Apply();
            File.WriteAllBytes(path, sheet.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(sheet);
            foreach (var c in cells) UnityEngine.Object.DestroyImmediate(c);
        }
    }
}
