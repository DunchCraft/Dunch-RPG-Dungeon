using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Aetherfall.EditorTools
{
    /// <summary>
    /// One pass from the forge's output to game-ready assets: rigs, materials, animator controllers, prefabs, PrefabCatalog,
    /// render settings and the look-test scene. Safe to run again after re-forging; assets are updated in place.
    /// Command line: Unity.exe -batchmode -quit -projectPath . -executeMethod Aetherfall.EditorTools.AetherfallAssetBuilder.BuildAll
    /// </summary>
    public static class AetherfallAssetBuilder
    {
        [MenuItem("Aetherfall/Build All Assets")]
        public static void BuildAll()
        {
            var clock = Stopwatch.StartNew();
            var catalog = ArtCatalog.Load();
            var missing = catalog.assets.Values.Where(a => a.fbx != null && AssetImporter.GetAtPath(a.fbx) == null).Select(a => a.id).ToArray();
            if (missing.Length > 0) throw new InvalidOperationException("Not imported: " + string.Join(", ", missing));

            RigBuilder.BuildAll(catalog); Log(clock, "rigs");
            var materials = MaterialBuilder.BuildAll(catalog); Log(clock, $"{materials.Count} materials");
            var hero = ControllerBuilder.BuildHero(catalog);
            var creature = ControllerBuilder.BuildCreature();
            var overrides = catalog.assets.Values.Where(a => a.kind == "creature").ToDictionary(a => a.id, a => ControllerBuilder.BuildOverride(creature, a));
            AssetDatabase.SaveAssets(); Log(clock, "controllers");
            var prefabs = PrefabBuilder.BuildAll(catalog, materials, hero, overrides); Log(clock, $"{prefabs.Entries.Count} prefabs");
            RenderSetup.BuildAll(); Log(clock, "render settings");
            LookTestBuilder.Build(); Log(clock, "look-test scene");
            AssetDatabase.SaveAssets();
        }

        static void Log(Stopwatch clock, string what) => Debug.Log($"[Aetherfall] {clock.Elapsed.TotalSeconds:F0}s {what}");
    }
}
