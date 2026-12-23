using System;
using System.IO;
using UnityEditor;

namespace Aetherfall.EditorTools
{
    static class AssetFiles
    {
        public static void EnsureFolder(string assetPath)
        {
            var dir = Path.GetDirectoryName(assetPath)!.Replace('\\', '/');
            if (AssetDatabase.IsValidFolder(dir)) return;
            EnsureFolder(dir);
            AssetDatabase.CreateFolder(Path.GetDirectoryName(dir)!.Replace('\\', '/'), Path.GetFileName(dir));
        }

        /// <summary>Reuses the asset when it exists, so its GUID and every reference to it survive a rebuild.</summary>
        public static T LoadOrCreate<T>(string path, Func<T> make) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;
            EnsureFolder(path);
            asset = make();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }
    }
}
