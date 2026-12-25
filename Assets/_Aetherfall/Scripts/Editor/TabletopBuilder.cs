using System;
using System.IO;
using System.Linq;
using Aetherfall.UI;
using Aetherfall.View;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aetherfall.EditorTools
{
    /// <summary>Writes the playable scene: an empty one holding the bootstrap and everything the board needs.</summary>
    public static class TabletopBuilder
    {
        public const string ScenePath = ArtCatalog.Root + "/Scenes/Tabletop.unity";
        public const string LaunchPath = ArtCatalog.Root + "/Scenes/AetherfallLaunch.unity";
        public const string DevPath = ArtCatalog.Root + "/Scenes/DevBoard.unity";
        public const string PlayerPath = "Builds/Windows/Aetherfall.exe";
        public const string AssetsPath = ArtCatalog.Root + "/Settings/TabletopAssets.asset";
        const string AudioPath = ArtCatalog.Root + "/Settings/AudioOverrides.asset";

        [MenuItem("Aetherfall/Build Tabletop Scene")]
        public static void BuildAll()
        {
            RenderSetup.BuildAll();
            var assets = AssetFiles.LoadOrCreate(AssetsPath, ScriptableObject.CreateInstance<TabletopAssets>);
            assets.catalog = Load<PrefabCatalog>(PrefabBuilder.CatalogPath);
            assets.overlay = Find("Aetherfall/Overlay");
            assets.rim = Find("Aetherfall/Rim");
            assets.fog = Find("Hidden/Aetherfall/FogOfWar");
            assets.terrain = Find("Aetherfall/OutdoorTerrain");
            assets.d20 = DieFaces();
            assets.audio = AssetFiles.LoadOrCreate(AudioPath, ScriptableObject.CreateInstance<AudioOverrideCatalog>);
            assets.reflection = LookTestBuilder.Reflection();
            assets.post = Load<VolumeProfile>(RenderSetup.PostPath);
            EditorUtility.SetDirty(assets);
            AssetDatabase.SaveAssets();

            AetherfallUiAssetBuilder.BuildAll();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // the asset was saved above: reload it so the scene keeps the reference
            var bootstrap = new GameObject("Tabletop bootstrap").AddComponent<TabletopBootstrap>();
            bootstrap.assets = Load<TabletopAssets>(AssetsPath);
            bootstrap.ui = Load<UiAssets>(AetherfallUiAssetBuilder.AssetsPath);
            AssetFiles.EnsureFolder(ScenePath);
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new InvalidOperationException("Tabletop.unity could not be saved");
            var others = EditorBuildSettings.scenes.Where(s => s.path != ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) }.Concat(others).ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("Aetherfall: Tabletop scene written");
            BuildScenes();
        }

        /// <summary>The two scenes that ship: the tavern the game opens in, and the developer board.</summary>
        [MenuItem("Aetherfall/Build Launch and Dev Scenes")]
        public static void BuildScenes()
        {
            Write(LaunchPath, "Aetherfall", b => { b.board = Scenarios.Tavern; b.saves = true; });
            Write(DevPath, "Developer board", b => { b.board = "t06_pillared_crypt"; b.inspector = true; });
            var shipped = new[] { LaunchPath, DevPath };
            var others = EditorBuildSettings.scenes.Where(s => !shipped.Contains(s.path)).Select(s => new EditorBuildSettingsScene(s.path, false));
            EditorBuildSettings.scenes = shipped.Select(p => new EditorBuildSettingsScene(p, true)).Concat(others).ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("Aetherfall: launch and developer scenes written");
        }

        static void Write(string path, string name, Action<TabletopBootstrap> setup)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var bootstrap = new GameObject(name).AddComponent<TabletopBootstrap>();
            bootstrap.assets = Load<TabletopAssets>(AssetsPath);
            bootstrap.ui = Load<UiAssets>(AetherfallUiAssetBuilder.AssetsPath);
            setup(bootstrap);
            AssetFiles.EnsureFolder(path);
            if (!EditorSceneManager.SaveScene(scene, path)) throw new InvalidOperationException(path + " could not be saved");
        }

        /// <summary>The Windows game, from the scenes enabled in the build settings.</summary>
        [MenuItem("Aetherfall/Build Windows Player")]
        public static void BuildWindows()
        {
            var assets = AssetDatabase.LoadAssetAtPath<TabletopAssets>(AssetsPath);
            bool dirtyAssets = false;
            if (assets != null && assets.terrain == null)
            {
                assets.terrain = Find("Aetherfall/OutdoorTerrain");
                EditorUtility.SetDirty(assets);
                dirtyAssets = true;
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { MaterialBuilder.Folder }))
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (mat != null && !mat.enableInstancing)
                {
                    mat.enableInstancing = true;
                    EditorUtility.SetDirty(mat);
                    dirtyAssets = true;
                }
            }
            if (dirtyAssets) AssetDatabase.SaveAssets();
            PlayerSettings.productName = "Aetherfall";
            PlayerSettings.runInBackground = true;      // a co-op host behind another window must keep answering
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { LaunchPath, DevPath },
                locationPathName = PlayerPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            var s = report.summary;
            Debug.Log($"Aetherfall: Windows build {s.result}, {s.totalErrors} errors, {s.totalWarnings} warnings, {s.totalSize / (1024 * 1024)} MB at {PlayerPath}");
            if (s.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) throw new InvalidOperationException("The Windows build failed");
        }

        static T Load<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException($"Missing asset: {path}");

        static Shader Find(string name) => Shader.Find(name) ?? throw new InvalidOperationException($"Shader '{name}' is missing");

        static DieFace[] DieFaces()
        {
            var catalog = JObject.Parse(File.ReadAllText(ArtCatalog.FilePath));
            var faces = catalog["assets"] is JObject byId ? byId["ui_tabletop_d20"]?["faces"] : catalog["assets"]?.First(a => (string)a["id"] == "ui_tabletop_d20")["faces"];
            if (faces == null) throw new InvalidOperationException("asset-catalog.json has no die faces");
            Vector3 V(JToken t) => new Vector3((float)t[0], (float)t[1], (float)t[2]);
            return faces.Select(f => new DieFace { value = (int)f["value"], normal = V(f["normal"]), up = V(f["up"]) }).ToArray();
        }
    }
}
