using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.View;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aetherfall.EditorTools
{
    /// <summary>
    /// Builds LookTest.unity: T06 Pillared Crypt and the Boar &amp; Bone Tavern from their real floor plans, dressed, lit and
    /// populated with the forged monsters. It judges the art only; the runtime room renderer arrives with the tabletop view.
    /// Layouts are in the reference game's tile units: x east, y south, quarter turns, heights in metres.
    /// </summary>
    [NoAutoStaticsCleanup]
    public static class LookTestBuilder
    {
        public const string ScenePath = ArtCatalog.Root + "/Scenes/LookTest.unity";
        internal const string ReflectionPath = ArtCatalog.Root + "/Settings/LookTestReflection.asset";
        const float Tile = 2;

        static PrefabCatalog prefabs;

        [MenuItem("Aetherfall/Rebuild Look Test Scene")]
        public static void Build()
        {
            prefabs = AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Mood();
            var crypt = Crypt();
            var tavern = Tavern();
            Shots(crypt, tavern);
            Yard();
            AssetFiles.EnsureFolder(ScenePath);
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new InvalidOperationException("LookTest.unity could not be saved");
        }

        // ---------------------------------------------------------------- the two rooms

        static Room Crypt()
        {
            var r = new Room("T06 Crypt", Vector3.zero, "dng", "SW", new[]
            {
                "###......###", "###......###", "###......###", "............", "............", "............", "............",
                "............", "............", "............", "............", "............", ":...........", "::.........:"
            });
            r.Floor(); r.Walls();
            foreach (var x in new[] { 3, 4, 7, 8 }) r.LowWall(x, 2, 'S');
            r.LowWall(0, 5, 'S'); r.LowWall(0, 8, 'S'); r.LowWall(0, 6, 'E'); r.LowWall(0, 7, 'E'); r.LowWall(0, 8, 'E');
            foreach (var (x, y) in new[] { (3, 3), (5, 3), (7, 3), (9, 3), (0, 6), (1, 6), (1, 7), (1, 8), (1, 9), (0, 9) }) r.Post(x, y);
            r.Doors(5, 2);
            foreach (var (x, y) in new[] { (2, 5), (9, 5), (2, 8), (9, 8), (2, 11), (9, 11) }) r.Pillar(x, y);

            r.Prop("tomb_lidded", 4, 5, 1, 2); r.Prop("tomb_open", 7, 5, 1, 2); r.Prop("tomb_lidded", 4, 9, 1, 2); r.Prop("coffin", 7, 9, 1, 2);
            r.Prop("altar", 5, 1, 2, 1); r.Prop("chest_wood", 0, 6); r.Prop("bonepile", 10, 12); r.Rug("rug_dng", 5, 4, 2, 3);
            r.Prop("table_dng", 3, 10); r.Prop("barrel_dng", 1, 9); r.Prop("barrel_ale", 10, 9); r.Prop("trap_spikes", 6, 10);

            // dressing, from t06_dressing.ts; the north-east torch gives way to the waygate
            foreach (var (x, y, side) in new[] { (1.5f, 3.03f, 'N'), (0.03f, 4.4f, 'W'), (0.03f, 11.2f, 'W'), (3.03f, 1f, 'W'), (8.97f, 1f, 'E'), (11.97f, 6f, 'E'), (11.97f, 11f, 'E') }) r.Torch(x, y, side);
            r.Put("banner", 4.2f, 0.05f); r.Put("banner", 7.8f, 0.05f); r.Put("throne", 6, 0.45f);
            r.Put("candles_cluster", 5.35f, 1.25f, h: 0.8f); r.Put("candles_cluster", 6.65f, 1.3f, h: 0.8f); r.Put("skull", 6, 1.6f, 2, 0.8f);
            r.Put("spiderweb", 8.6f, 0.25f, 3, 2.4f);
            r.Put("brazier", 3.6f, 0.6f, h: 3.95f); r.Put("brazier", 8.4f, 0.6f, h: 3.95f);
            r.Put("candles_small", 0.5f, 7.75f); r.Put("goldpile", 0.5f, 6.75f, s: 0.4f);
            r.Put("skull", 10.9f, 12.5f, 1); r.Put("skull", 1.3f, 12.6f, h: 0.15f); r.Put("dirtpile", 0.7f, 13.4f); r.Put("dirtpile", 11.4f, 13.3f, 1);
            foreach (var x in new[] { 3.3f, 8.7f }) Lamp(r.Put("torch_standing", x, 12.7f));
            r.Put("candles_cluster", 4.5f, 5.45f, h: 1.05f); r.Put("dng_floor_stone_broken", 9.6f, 9.6f); r.Put("dng_floor_stone", 2.6f, 9.8f);
            foreach (var (x, y) in new[] { (3.6f, 0.6f), (8.4f, 0.6f) }) { r.Light(x, y, 1.75f, 0xff7a28, 22, 11, true); r.Flame(x, y, 1.3f, 0.75f); }
            r.Light(6, 1.4f, 1.4f, 0xffc070, 6, 6);
            foreach (var x in new[] { 3.3f, 8.7f }) { r.Light(x, 12.7f, 2.15f, 0xff9a4a, 16, 10, true); r.Flame(x, 12.7f, 1.72f, 0.45f); }
            r.Light(0.5f, 7.5f, 0.9f, 0xffb060, 4, 4);

            // the forged set pieces; their lights hang clear of them so the glow keeps its own colour
            r.Put("prop_waygate_act2", 10.5f, 3.55f); r.Light(10.5f, 4.9f, 2.6f, 0x9a80ff, 7, 8);
            r.Prop("prop_soul_brazier", 8, 8); r.Light(8.5f, 8.5f, 2.6f, 0x5dffb0, 9, 7);
            r.Put("prop_soul_brazier", 10.6f, 10.6f).GetComponent<PropStates>().Show("shattered");

            // Vaelen's guard holds the rug; the party comes up from the south door
            r.Token("vaelen_ashcrown", 6, 5.3f, 4, "IdleCombat", 0.1f);
            r.Token("bone_thrall", 5.1f, 7.2f, 4, "IdleCombat", 0.3f); r.Token("ossuary_shield_guard", 6.7f, 7.25f, 4, "IdleCombat", 0.6f);
            r.Token("crypt_longbowman", 3.4f, 7.1f, 3, "Shoot", 0.45f); r.Token("cult_initiate", 8.4f, 7.1f, 5, "IdleCombat", 0.8f); r.Token("cult_cinder_priest", 11.35f, 4.9f, 5, "CastTwoHanded", 0.45f);
            r.Token("cistern_ooze", 6.05f, 9.15f, 4, "Idle", 0.4f); r.Token("poltergeist_blade_swarm", 4.9f, 8.5f, 4, "Idle", 0.2f);
            r.Token("gloom_wisp_lantern", 6.75f, 8.3f, 4, "Idle", 0.5f); r.Token("treasure_mimic", 7.45f, 8.65f, 4, "Attack", 0.35f);
            r.Token("chr_en_ghoul", 9.7f, 7.4f, 5, "IdleCombat", 0.45f);
            r.Token("chr_pc_fighter", 5.4f, 10.5f, 0, "IdleCombat", 0); r.Token("chr_pc_cleric", 5.4f, 11.8f, 0, "CastOneHanded", 0.4f);
            r.Token("chr_pc_rogue", 4.3f, 12.1f, 1, "Hide", 0); r.Token("chr_pc_wizard", 7.3f, 12.0f, 0, "CastTwoHanded", 0.5f);
            r.Token("spiritual_weapon", 5.35f, 9.45f, 1, "Idle", 0.3f); r.Light(5.6f, 10.4f, 2.6f, 0xffd98a, 6, 5);
            r.Light(6, 7.5f, 4.2f, 0xa8baff, 19, 15, true);     // the reference's cold fill over the middle of the gallery
            return r;
        }

        static Room Tavern()
        {
            var r = new Room("Boar & Bone Tavern", new Vector3(80, 0, 0), "int", "SW", Enumerable.Repeat("............", 10).ToArray()) { Hole = (10, 1) };
            r.Floor(); r.Walls();
            r.QuestBoard(6, 1); r.Prop("prop_cellar_stairwell", 10, 1);
            r.Prop("chest_wood", 4, 4); r.Prop("fireplace", 2, 0); r.Prop("cabinet", 6, 0); r.Prop("barrel_ale", 8, 0); r.Prop("barrel_ale", 11, 3);
            r.Prop("table_long", 2, 4); r.Prop("table_round", 8, 6); r.Prop("table_round", 8, 3);
            foreach (var (x, y) in new[] { (3, 2), (9, 8), (3, 7), (9, 2) }) r.Prop("int_column", x, y);

            // dressing, from tavern.ts
            r.Put("firewood", 1.4f, 0.6f); r.Put("rug_tavern", 5.7f, 4.2f, h: 0.012f); r.Put("shelf_wall", 6.2f, 0.06f, h: 1.7f); r.Put("shield_wall", 2.5f, 0.06f, h: 2.9f);
            r.Put("int_window", 9, 0.06f, h: 1.75f); r.Put("bench", 2.5f, 3.9f); r.Put("bench", 2.5f, 5.1f, 2);
            r.Put("food_plate", 2.5f, 4.5f, h: 0.89f); r.Put("mug", 2.75f, 4.42f, h: 0.89f); r.Put("bread", 2.83f, 4.61f, h: 0.89f); r.Put("candle_holder", 2.14f, 4.5f, h: 0.89f);
            r.Put("chair_tavern", 8.5f, 6.02f); r.Put("stool", 9, 6.6f); r.Put("mug", 8.65f, 6.4f, h: 0.89f); r.Put("candle_holder", 8.5f, 6.5f, h: 0.89f);
            r.Put("lantern", 8.5f, 3.5f, h: 0.89f + 0.5f); r.Put("stool", 9, 3.6f); r.Put("sack", 11.4f, 2.6f); r.Put("lantern", 11.55f, 2.3f, h: 0.5f);
            r.Put("bottle", 6.05f, 0.1f, h: 2.07f); r.Put("bottle", 6.3f, 0.1f, h: 2.07f);
            r.Light(2.5f, 0.95f, 1.0f, 0xff792d, 20, 12, true); r.Flame(2.5f, 0.42f, 0.18f, 1.05f);
            foreach (var (x, y) in new[] { (2.14f, 4.5f), (8.5f, 6.5f) }) { r.Light(x, y, 1.9f, 0xffab51, 4.5f, 6, true); r.Flame(x, y, 1.11f, 0.1f); }
            r.Light(8.5f, 3.5f, 1.95f, 0xffab51, 4.5f, 6, true); r.Light(10.5f, 1.7f, 2.2f, 0xffc766, 7, 7);
            r.Light(5.8f, 6.8f, 4.2f, 0xffcf9a, 28, 16, true);      // soft fill over the common floor

            r.Token("chr_npc_m_cook", 4.5f, 3.1f, 4, "Idle", 0.1f); r.Token("chr_npc_f_noble", 7.5f, 4.5f, 5, "Idle", 0.4f);
            r.Token("chr_pc_fighter", 5.1f, 5.4f, 1, "Idle", 0.2f); r.Token("chr_pc_wizard", 6.5f, 5.6f, 5, "Idle", 0.55f);
            r.Token("chr_pc_rogue", 5.0f, 6.9f, 3, "Idle", 0.75f); r.Token("chr_pc_cleric", 6.7f, 7.0f, 6, "Idle", 0.9f);
            r.Token("chr_npc_m_blacksmith", 1.7f, 6.7f, 2, "Idle", 0.35f); r.Token("chr_npc_f_commoner", 9.9f, 5.7f, 5, "Idle", 0.65f);
            var die = r.Put("ui_tabletop_d20", 8.32f, 6.62f, h: 0.89f + 0.075f, s: 0.16f); die.transform.rotation *= Quaternion.Euler(20, 35, 0);
            return r;
        }

        /// <summary>The forged buildings and camp pieces of the outdoor boards, stood in a row off to one side.</summary>
        static void Yard()
        {
            var r = new Room("Wildlands Yard", new Vector3(160, 0, 0), "int", "SW", Enumerable.Repeat("..............................", 8).ToArray());
            var x = 1f;
            foreach (var id in new[] { "wld_palisade_wall", "wld_palisade_gate", "wld_watchtower", "wld_cottage", "wld_townhouse", "wld_stone_hall", "wld_market_stall", "wld_supply_wagon", "wld_banner" })
            {
                r.Put(id, x, 4);
                x += 3.2f;
            }
        }

        // ---------------------------------------------------------------- mood and cameras

        static void Mood()
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.43f, 0.45f, 0.56f);
            RenderSettings.ambientEquatorColor = new Color(0.33f, 0.31f, 0.33f);
            RenderSettings.ambientGroundColor = new Color(0.19f, 0.15f, 0.13f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = Reflection();
            RenderSettings.reflectionIntensity = 0.8f;

            var moon = new GameObject("Moonlight").AddComponent<Light>();
            moon.type = LightType.Directional; moon.color = Hex(0x8ea6ff); moon.intensity = 0.8f; moon.shadows = LightShadows.Soft;
            moon.transform.rotation = Quaternion.Euler(58, 38, 0);
            RenderSettings.sun = moon;

            var volume = new GameObject("Post FX (global)").AddComponent<Volume>();
            volume.isGlobal = true; volume.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(RenderSetup.PostPath);
        }

        /// <summary>Metal needs something to reflect: a dim room with warm light low down and cool dark above.</summary>
        internal static Cubemap Reflection()
        {
            const int n = 32;
            var cube = AssetFiles.LoadOrCreate(ReflectionPath, () => new Cubemap(n, TextureFormat.RGBAHalf, true));
            foreach (var f in new[] { CubemapFace.PositiveX, CubemapFace.NegativeX, CubemapFace.PositiveY, CubemapFace.NegativeY, CubemapFace.PositiveZ, CubemapFace.NegativeZ })
            {
                var px = new Color[n * n];
                for (var y = 0; y < n; y++) for (var x = 0; x < n; x++)
                {
                    float u = 2 * (x + 0.5f) / n - 1, v = 1 - 2 * (y + 0.5f) / n;
                    var up = f == CubemapFace.PositiveY ? 1 : f == CubemapFace.NegativeY ? -1 : v / Mathf.Sqrt(1 + u * u + v * v);
                    var glow = Mathf.Exp(-Mathf.Pow((up - 0.12f) * 3.2f, 2));
                    px[y * n + x] = Color.Lerp(new Color(0.05f, 0.04f, 0.03f), new Color(0.10f, 0.12f, 0.18f), Mathf.InverseLerp(-0.4f, 0.8f, up)) + new Color(0.42f, 0.25f, 0.12f) * glow;
                }
                cube.SetPixels(px, f);
            }
            cube.Apply(true);
            EditorUtility.SetDirty(cube);
            return cube;
        }

        static void Shots(Room crypt, Room tavern)
        {
            Shot("Shot 1 Crypt", crypt, 6.0f, 7.2f, 0, 20, 48, 39).tag = "MainCamera";
            Shot("Shot 2 Tavern", tavern, 6.5f, 5.1f, 0, 20, 46, 32);
            Shot("Shot 3 Crypt fight", crypt, 6.2f, 8.3f, 0.7f, 14, 34, 15);
            Shot("Shot 4 Forged monsters", crypt, 6.15f, 8.2f, 0.85f, 6, 25, 8.3f);
            Shot("Shot 5 Tavern floor", tavern, 6.0f, 5.2f, 0.8f, 12, 28, 13);
            Shot("Shot 6 Waygate", crypt, 10.45f, 4.1f, 1.75f, -5, 11, 6.6f);
            foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include)) c.enabled = c.CompareTag("MainCamera");
        }

        static GameObject Shot(string name, Room room, float x, float y, float h, float yaw, float pitch, float distance)
        {
            var go = new GameObject(name);
            var c = go.AddComponent<Camera>();
            c.fieldOfView = 38; c.nearClipPlane = 0.3f; c.farClipPlane = 150; c.allowHDR = true; c.allowMSAA = true;
            c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = new Color(0.012f, 0.012f, 0.018f);
            var turn = Quaternion.Euler(pitch, yaw, 0);
            go.transform.SetPositionAndRotation(room.At(x, y, h) - turn * Vector3.forward * distance, turn);
            c.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            return go;
        }

        /// <summary>A lamp must not throw its own shadow across the light that stands in for its flame.</summary>
        static void Lamp(GameObject go) { foreach (var x in go.GetComponentsInChildren<Renderer>()) x.shadowCastingMode = ShadowCastingMode.Off; }

        static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        // ---------------------------------------------------------------- room kit

        /// <summary>A room under construction: the reference game's planner and placement rules, trimmed to what a still scene needs.</summary>
        sealed class Room
        {
            readonly Transform root; readonly Vector3 origin; readonly string kit, cut; readonly string[] plan;
            readonly Dictionary<string, Transform> groups = new Dictionary<string, Transform>();
            /// <summary>Tile whose floor is open for the stairwell.</summary>
            public (int x, int y) Hole = (-1, -1);

            public Room(string name, Vector3 origin, string kit, string cut, string[] plan)
            {
                root = new GameObject(name).transform; root.position = origin;
                this.origin = origin; this.kit = kit; this.cut = cut; this.plan = plan;
            }

            public Vector3 At(float x, float y, float h) => origin + new Vector3(x * Tile, h, -y * Tile);

            Transform Group(string name)
            {
                if (groups.TryGetValue(name, out var g)) return g;
                g = new GameObject(name).transform; g.SetParent(root, false);
                return groups[name] = g;
            }

            GameObject Spawn(string id, string group)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefabs.Get(id).prefab, Group(group));
                go.name = id;
                return go;
            }

            /// <summary>Places a model by its artist's origin, as the source layouts do.</summary>
            GameObject Set(string group, string id, float x, float y, float turns, float h, Vector3 scale)
            {
                var go = Spawn(id, group);
                var rot = Quaternion.Euler(0, 180 - 90 * turns, 0);
                go.transform.SetPositionAndRotation(At(x, y, h) - rot * Vector3.Scale(prefabs.Get(id).sourcePivot, scale), rot);
                go.transform.localScale = scale;
                return go;
            }

            public GameObject Put(string id, float x, float y, float r = 0, float h = 0, float s = 1) => Set("Dressing", id, x, y, r, h, Vector3.one * s);

            bool Open(int x, int y) => y >= 0 && y < plan.Length && x >= 0 && x < plan[y].Length && plan[y][x] != '#';

            public void Floor()
            {
                var used = new HashSet<(int, int)>();
                bool Free(int x, int y) => Open(x, y) && !used.Contains((x, y)) && (x, y) != Hole;
                for (var y = 0; y < plan.Length; y++) for (var x = 0; x < plan[y].Length; x++)
                {
                    if (plan[y][x] == ':') for (var i = 0; i < 3; i++) Set("Floor", i == 2 ? "dirtpile" : "rubble", x + 0.2f + 0.3f * i, y + 0.25f + 0.25f * ((i * 2 + x) % 3), i + x, 0, Vector3.one * 1.1f);
                    if ((x, y) == Hole) { Spawn(kit + "_floor_hole", "Floor").transform.position = At(x + 0.5f, y + 0.5f, 0); continue; }
                    if (!Free(x, y)) continue;
                    var big = Free(x + 1, y) && Free(x, y + 1) && Free(x + 1, y + 1);
                    for (var i = 0; i < (big ? 4 : 1); i++) used.Add((x + i % 2, y + i / 2));
                    Set("Floor", kit + "_floor_4x4", x, y, 0, 0, big ? Vector3.one : new Vector3(0.5f, 1, 0.5f));
                }
            }

            public void Walls()
            {
                var corners = new Dictionary<(int, int), HashSet<char>>();
                void Corner(int x, int y, char side) { if (!corners.TryGetValue((x, y), out var s)) corners[(x, y)] = s = new HashSet<char>(); s.Add(side); }
                foreach (var (side, dx, dy) in new[] { ('N', 0, -1), ('S', 0, 1), ('E', 1, 0), ('W', -1, 0) })
                {
                    var across = dx == 0; var done = new HashSet<(int, int)>();
                    bool Edge(int x, int y) => Open(x, y) && !Open(x + dx, y + dy);
                    for (var y = 0; y < plan.Length; y++) for (var x = 0; x < plan[y].Length; x++)
                    {
                        if (!Edge(x, y) || !done.Add((x, y))) continue;
                        var next = across ? (x: x + 1, y) : (x, y: y + 1);
                        var len = Edge(next.x, next.y) && done.Add(next) ? 2 : 1;
                        Wall(side, x, y, len);
                        var (ax, ay) = side == 'E' ? (x + 1, y) : side == 'S' ? (x, y + 1) : (x, y);
                        Corner(ax, ay, side); Corner(across ? ax + len : ax, across ? ay : ay + len, side);
                    }
                }
                foreach (var c in corners.Where(c => c.Value.Overlaps("NS") && c.Value.Overlaps("EW")))
                {
                    var (x, y) = c.Key;
                    if (c.Value.All(s => cut.Contains(s))) { Set("Walls", "dng_column_base", x, y, 0, 0, new Vector3(0.42f, 0.55f, 0.42f)); continue; }
                    // the tavern's post is only a skin of corner bricks, so it needs both of its walls standing
                    if (kit == "int") { if (!c.Value.Any(s => cut.Contains(s))) Set("Walls", "int_wall_corner_post", x, y, 0, 0, Vector3.one); }
                    else Set("Walls", "dng_column", x, y, 0, 0, new Vector3(0.42f, 1.02f, 0.42f));
                }
            }

            /// <summary>Walls between the camera and the room are cut down to their base trim.</summary>
            void Wall(char side, int x, int y, int len)
            {
                var (px, py, r) = Face(side, x, y, len); var s = new Vector3(len / 2f, 1, 1);
                Set("Walls", kit + "_walltrim_4", px, py, r, 0, s);
                if (cut.Contains(side)) return;
                Set("Walls", kit + "_wall_4", px, py, r, 0, s);
                if (kit == "int" && len == 2) Set("Walls", (x + y) % 4 != 0 ? "int_wall_beams_a" : "int_wall_beams_b", px, py, r, 0, Vector3.one);
            }

            static (float x, float y, int r) Face(char side, int x, int y, int len) => side switch
            {
                'N' => (x, y, 0), 'S' => (x + len, y + 1, 2), 'W' => (x, y + len, 1), _ => (x + 1, y, 3)
            };

            public void LowWall(int x, int y, char dir)
            {
                var half = new Vector3(0.5f, 1, 1);
                var a = Face(dir, x, y, 1); var b = dir == 'S' ? Face('N', x, y + 1, 1) : Face('W', x + 1, y, 1);
                foreach (var f in new[] { a, b }) { Set("Interior walls", "dng_wall_4_low", f.x, f.y, f.r, 0, half); Set("Interior walls", "dng_walltrim_4", f.x, f.y, f.r, 0, half); }
            }

            public void Post(int x, int y) => Set("Interior walls", "dng_column", x, y, 0, 0, new Vector3(0.3f, 0.66f, 0.3f));

            /// <summary>A pair of iron leaves on the south edge of (x, y) and (x + 1, y), the west one ajar.</summary>
            public void Doors(int x, int y)
            {
                foreach (var (px, r, open) in new[] { (x, 0, 62f), (x + 2, 2, 0f) })
                {
                    var hinge = new GameObject("Door").transform; hinge.SetParent(Group("Interior walls"), false);
                    var leaf = Set("Interior walls", "dng_door_iron", px, y + 1, r, 0, new Vector3(0.5f, 0.62f, 0.6f));
                    hinge.position = At(px, y + 1, 0); leaf.transform.SetParent(hinge, true);
                    hinge.Rotate(0, open, 0);
                }
            }

            public void Pillar(int x, int y)
            {
                foreach (var (id, h) in new[] { ("dng_column_base", 0f), ("dng_column", 0f), ("dng_column_capital", 3.6f) }) { var go = Spawn(id, "Pillars"); go.transform.position = At(x + 0.5f, y + 0.5f, h); }
            }

            /// <summary>Furniture stands in the middle of its footprint with its long side along the footprint's.</summary>
            public GameObject Prop(string id, int x, int y, int w = 1, int d = 1)
            {
                var size = prefabs.Get(id).bounds.size; var turn = w != d && (w > d) != (size.x > size.z);
                var go = Spawn(id, "Props");
                go.transform.SetPositionAndRotation(At(x + w / 2f, y + d / 2f, 0), Quaternion.Euler(0, turn ? 90 : 180, 0));
                return go;
            }

            public void Rug(string id, int x, int y, int w, int d)
            {
                var size = prefabs.Get(id).bounds.size; var go = Prop(id, x, y, w, d); var turned = (w > d) != (size.x > size.z);
                go.transform.position += Vector3.up * 0.012f;
                go.transform.localScale = new Vector3((turned ? d : w) * Tile * 0.92f / size.x, 1, (turned ? w : d) * Tile * 0.92f / size.z);
            }

            /// <summary>A notice board on its own two posts, built from trim beams and a painting.</summary>
            public void QuestBoard(int x, int y)
            {
                var board = new GameObject("quest_board").transform; board.SetParent(Group("Props"), false); board.position = At(x + 0.5f, y + 0.5f, 0);
                var trim = prefabs.Get("int_walltrim_4").bounds.size;
                void Beam(float bx, float by, float length, bool upright)
                {
                    var b = Spawn("int_walltrim_4", "Props").transform; b.SetParent(board, false);
                    b.localScale = new Vector3(length / trim.x, 0.6f, 1);
                    b.localPosition = upright ? new Vector3(bx - 0.09f, by, 0.08f) : new Vector3(bx, by - 0.09f, 0.08f);
                    b.localRotation = Quaternion.Euler(0, 180, upright ? 90 : 0);      // their moulded side faces the room
                }
                Beam(-0.74f, 1.2f, 2.4f, true); Beam(0.74f, 1.2f, 2.4f, true); Beam(0, 2.36f, 1.75f, false); Beam(0, 0.62f, 1.5f, false);
                var face = Spawn("painting", "Props").transform; face.SetParent(board, false);
                face.localScale = Vector3.one * 1.7f; face.SetLocalPositionAndRotation(new Vector3(0, 1.5f - prefabs.Get("painting").bounds.size.y * 0.85f, -0.08f), Quaternion.Euler(0, 180, 0));
            }

            /// <summary>Facing counts eighths clockwise from north.</summary>
            public GameObject Token(string id, float x, float y, int facing, string state, float moment)
            {
                var go = Spawn(id, "Tokens");
                go.transform.SetPositionAndRotation(At(x, y, 0), Quaternion.Euler(0, facing * 45, 0));
                var pose = go.AddComponent<PoseOnLoad>(); pose.state = state; pose.moment = moment;
                return go;
            }

            public void Torch(float x, float y, char wall)
            {
                if (cut.Contains(wall)) { Light(x + (wall == 'W' ? 0.2f : 0), y - (wall == 'S' ? 0.2f : 0), 2.9f, 0xff8a3c, 14, 9); return; }
                var r = "NWSE".IndexOf(wall);
                var torch = Set("Dressing", "torch_wall", x, y, r, 2.4f, Vector3.one).transform;
                var top = prefabs.Get("torch_wall").bounds; var tip = torch.TransformPoint(new Vector3(0, top.max.y - 0.12f, top.max.z * 0.62f));
                Flame(tip, 0.38f);
                Lamp(torch.gameObject);
                var into = torch.forward * 0.3f;
                Light(tip + into * 1.6f + Vector3.up * 0.3f, 0xff8a3c, 11, 9, true);
            }

            public void Flame(float x, float y, float h, float size) => Flame(At(x, y, h), size);

            void Flame(Vector3 at, float size)
            {
                var f = Spawn("fx_flame", "Lights").transform; f.position = at; f.localScale = Vector3.one * size;
            }

            public void Light(float x, float y, float h, int color, float intensity, float range, bool shadows = false) => Light(At(x, y, h), color, intensity, range, shadows);

            void Light(Vector3 at, int color, float intensity, float range, bool shadows)
            {
                var go = new GameObject("Light"); go.transform.SetParent(Group("Lights"), false); go.transform.position = at;
                var l = go.AddComponent<Light>();
                l.type = LightType.Point; l.color = Color.Lerp(Hex(color), Color.white, 0.18f); l.intensity = intensity * LightScale; l.range = range * 1.3f;
                l.shadows = shadows ? LightShadows.Soft : LightShadows.None; l.shadowStrength = 0.9f; l.shadowBias = 0.05f; l.shadowNormalBias = 0.6f;
                var data = new SerializedObject(go.AddComponent<UniversalAdditionalLightData>());
                data.FindProperty("m_AdditionalLightsShadowResolutionTier").intValue = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;     // a room's worth of point lights fits the 2048 atlas
                data.ApplyModifiedPropertiesWithoutUndo();
            }

            /// <summary>The reference lights were tuned for three.js falloff; this brings them to the same brightness under inverse square.</summary>
            const float LightScale = 2.5f;
        }
    }
}
