using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Rendering.Universal.ShaderGUI;
using UnityEngine;

namespace Aetherfall.EditorTools
{
    /// <summary>Turns the forge's texture sets into URP Lit materials, one per material name used in the FBX files.</summary>
    public static class MaterialBuilder
    {
        public const string Folder = ArtCatalog.Root + "/Materials";
        public const string LitShader = "Universal Render Pipeline/Lit", OozeShader = "Aetherfall/Refractive Ooze", FlameShader = "Aetherfall/Flame";
        /// <summary>Emission below this never clears the bloom threshold, so nothing that should glow is allowed under it.</summary>
        const float MinGlow = 1.5f, DefaultGlow = 2.6f;
        /// <summary>The forge judged its intensities without tone mapping. The painted maps peak at half to nine tenths, so this lifts them clear of the bloom threshold.</summary>
        const float GlowGain = 2.4f;

        public static Dictionary<string, Material> BuildAll(ArtCatalog catalog)
        {
            var made = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (var a in catalog.assets.Values)
            {
                if (a.textures == null) continue;
                if (a.kind == "material") { Lit(made, a, "M_" + a.id, a.doubleSided || a.textures.alphaClip, null); continue; }
                var named = false;
                foreach (var m in a.meshInfo ?? Array.Empty<ArtCatalog.MeshInfo>())
                {
                    if (m.material == null) continue;
                    named = true;
                    if (m.refraction) Ooze(made, a, m); else Lit(made, a, m.material, a.doubleSided, m);
                }
                if (!named) Lit(made, a, "M_" + a.id, a.doubleSided, null);
            }
            Flame(made);
            AssetDatabase.SaveAssets();
            return made;
        }

        static string PathOf(ArtCatalog.Asset a, string name) => $"{Folder}/{char.ToUpperInvariant(a.category[0]) + a.category.Substring(1)}/{name}.mat";

        static Material Begin(string path, string shaderName)
        {
            var shader = Shader.Find(shaderName) ?? throw new InvalidOperationException($"Shader '{shaderName}' is missing");
            var m = AssetFiles.LoadOrCreate(path, () => new Material(shader));
            if (m.shader != shader) m.shader = shader;
            m.enableInstancing = true;      // compatible with SRP Batcher and Unity 6 GPU Resident Drawer
            return m;
        }

        static Texture Tex(ArtCatalog.Asset a, string file)
        {
            if (file == null) return null;
            var path = $"{a.Folder}/{file}";
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path) ?? throw new InvalidOperationException($"{path} did not import");
        }

        internal static void Lit(Dictionary<string, Material> made, ArtCatalog.Asset a, string name, bool doubleSided, ArtCatalog.MeshInfo info)
        {
            if (made.ContainsKey(name)) return;
            var m = Begin(PathOf(a, name), LitShader);
            var mask = Tex(a, a.textures.mask);
            m.SetTexture("_BaseMap", Tex(a, a.textures.albedo));
            m.SetTexture("_BumpMap", Tex(a, a.textures.normal)); m.SetFloat("_BumpScale", 1);
            m.SetTexture("_MetallicGlossMap", mask); m.SetFloat("_Metallic", 1); m.SetFloat("_Smoothness", 1); m.SetFloat("_SmoothnessTextureChannel", 0);
            m.SetTexture("_OcclusionMap", mask); m.SetFloat("_OcclusionStrength", 1);

            // a mesh the catalog lists without an intensity shares an atlas with something that glows, but does not glow itself
            var glow = a.textures.emission == null ? 0 : info == null ? DefaultGlow : info.emissionIntensity is float e ? Mathf.Max(MinGlow, e * GlowGain) : 0;
            m.SetTexture("_EmissionMap", glow > 0 ? Tex(a, a.textures.emission) : null);
            m.SetColor("_EmissionColor", new Color(glow, glow, glow, 1));
            // URP switches _EMISSION on from this flag, and again on every import, so setting the keyword alone does not last
            m.globalIlluminationFlags = glow > 0 ? MaterialGlobalIlluminationFlags.RealtimeDirectEmission : MaterialGlobalIlluminationFlags.EmissiveIsBlack;

            var clear = info != null && info.surface == "transparent";
            m.SetFloat("_Surface", clear ? 1 : 0);
            m.SetFloat("_Blend", 0);
            m.SetColor("_BaseColor", new Color(1, 1, 1, clear ? info.alpha : 1));
            m.SetFloat("_AlphaClip", a.textures.alphaClip ? 1 : 0); m.SetFloat("_Cutoff", 0.5f);
            m.SetFloat("_Cull", doubleSided ? 0 : 2);
            // whatever hangs inside a clear body must not go dark in that body's shadow
            m.SetFloat("_ReceiveShadows", a.meshInfo != null && a.meshInfo.Any(x => x.refraction) ? 0 : 1);
            LitGui(m);
            made[name] = m;
        }

        /// <summary>Lets URP derive the keywords, blend state and queue exactly as its material inspector does.</summary>
        static void LitGui(Material m)
        {
            UnityEditor.BaseShaderGUI.SetupMaterialBlendMode(m);
            UnityEditor.BaseShaderGUI.SetMaterialKeywords(m, LitGUI.SetMaterialKeywords);
            EditorUtility.SetDirty(m);
        }

        static void Ooze(Dictionary<string, Material> made, ArtCatalog.Asset a, ArtCatalog.MeshInfo info)
        {
            var m = Begin(PathOf(a, info.material), OozeShader);
            m.SetTexture("_BaseMap", Tex(a, a.textures.albedo)); m.SetTexture("_BumpMap", Tex(a, a.textures.normal));
            m.SetTexture("_MetallicGlossMap", Tex(a, a.textures.mask)); m.SetTexture("_EmissionMap", Tex(a, a.textures.emission));
            var glow = Mathf.Max(MinGlow, info.emissionIntensity ?? DefaultGlow);
            m.SetColor("_EmissionColor", new Color(glow, glow, glow, 1));
            m.SetFloat("_Opacity", info.alpha); m.SetFloat("_Ior", info.ior);
            EditorUtility.SetDirty(m);
            made[info.material] = m;
        }

        static void Flame(Dictionary<string, Material> made)
        {
            var m = Begin(Folder + "/Fx/M_fx_flame.mat", FlameShader);
            EditorUtility.SetDirty(m);
            made["M_fx_flame"] = m;
        }

        /// <summary>A material variant that shifts the palette, for archetypes that reuse another body.</summary>
        public static Material Tinted(Material parent, string archetype, string hex)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out var tint)) throw new FormatException($"{archetype}: bad tint '{hex}'");
            var m = Begin($"{Folder}/Archetypes/{parent.name}__{archetype}.mat", parent.shader.name);
            m.parent = parent;
            m.RevertAllPropertyOverrides();
            m.SetColor("_BaseColor", Color.Lerp(Color.white, tint.linear, 0.55f).gamma);
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
