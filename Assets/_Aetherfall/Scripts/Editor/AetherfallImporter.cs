using System.IO;
using UnityEditor;
using UnityEngine;

namespace Aetherfall.EditorTools
{
    /// <summary>
    /// Import settings for everything the Blender forge writes, decided by folder and file suffix so a re-forged file
    /// always comes back in the same way. Rigs and clips are finished by <see cref="RigBuilder"/>.
    /// </summary>
    public sealed class AetherfallImporter : AssetPostprocessor
    {
        public override uint GetVersion() => 1;

        bool Ours => assetPath.StartsWith(ArtCatalog.ArtRoot + "/");

        void OnPreprocessTexture()
        {
            if (!Ours) return;
            var ti = (TextureImporter)assetImporter;
            var name = Path.GetFileNameWithoutExtension(assetPath);
            var cut = name.LastIndexOf('_');
            var suffix = cut < 0 ? "" : name.Substring(cut + 1);

            ti.textureType = suffix == "Normal" ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = suffix == "Albedo" || suffix == "Emission";      // normals and mask maps hold numbers, not colours
            ti.alphaSource = suffix == "Albedo" || suffix == "MaskMap" ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = true;
            ti.streamingMipmaps = true;
            ti.anisoLevel = 4;
            ti.maxTextureSize = assetPath.Contains("/Heroes/") ? 4096 : 2048;     // one atlas holds a whole wardrobe
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.wrapMode = assetPath.Contains("/SharedMaterials/") ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;

            // thin cut-outs (webs, leaves, lashes) keep their coverage in the small mips instead of dissolving
            var cutout = suffix == "Albedo" && (assetPath.Contains("/Heroes/") || ArtCatalog.Load().assets.TryGetValue(name.Substring(0, cut), out var a) && a.textures != null && a.textures.alphaClip);
            ti.mipMapsPreserveCoverage = cutout;
            ti.alphaTestReferenceValue = 0.5f;
        }

        void OnPreprocessModel()
        {
            if (!Ours) return;
            var mi = (ModelImporter)assetImporter;
            mi.globalScale = 1;
            mi.useFileScale = true;
            mi.importBlendShapes = false;
            mi.isReadable = assetPath.Contains("/Heroes/");      // the assembler merges their meshes at run time
            mi.importCameras = false;
            mi.importLights = false;
            mi.importVisibility = false;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            var rigged = assetPath.Contains("/Animations/") || Path.GetFileName(assetPath).StartsWith("chr_");
            mi.importAnimation = rigged;
            if (!rigged) mi.animationType = ModelImporterAnimationType.None;
        }
    }
}
