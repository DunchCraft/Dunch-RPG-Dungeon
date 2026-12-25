using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aetherfall.EditorTools
{
    /// <summary>Forward+ renderer with contact shadows, and the shared post-processing look.</summary>
    public static class RenderSetup
    {
        const string Folder = ArtCatalog.Root + "/Settings";
        public const string PipelinePath = Folder + "/AetherfallURP.asset", RendererPath = Folder + "/AetherfallRenderer.asset", PostPath = Folder + "/AetherfallPost.asset";
        public const string FogMaterialPath = Folder + "/AetherfallFog.mat", FogFeatureName = "FogOfWar";
        const string TemplatePipeline = "Assets/Settings/PC_RPAsset.asset", TemplateRenderer = "Assets/Settings/PC_Renderer.asset";

        public static UniversalRenderPipelineAsset BuildAll()
        {
            var renderer = Copy<UniversalRendererData>(TemplateRenderer, RendererPath);
            renderer.renderingMode = RenderingMode.ForwardPlus;
            Edit(renderer, so =>
            {
                so.FindProperty("m_DepthPrimingMode").intValue = (int)DepthPrimingMode.Disabled;       // MSAA rules it out
                // Unity's template still points at light probe debug assets that no longer exist
                var probes = so.FindProperty("probeVolumeResources"); var end = probes?.GetEndProperty();
                if (probes != null) while (probes.Next(true) && !SerializedProperty.EqualContents(probes, end))
                    if (probes.propertyType == SerializedPropertyType.ObjectReference && probes.objectReferenceValue == null) probes.objectReferenceValue = null;
            });
            var ssao = renderer.rendererFeatures.Single(f => f.GetType().Name == "ScreenSpaceAmbientOcclusion");
            ssao.SetActive(true);
            Edit(ssao, so =>
            {
                var s = so.FindProperty("m_Settings");
                s.FindPropertyRelative("Downsample").boolValue = true;
                s.FindPropertyRelative("AfterOpaque").boolValue = false;
                s.FindPropertyRelative("Source").intValue = 0;               // depth only (eliminates full-scene DepthNormals prepass)
                s.FindPropertyRelative("NormalSamples").intValue = 1;
                s.FindPropertyRelative("Intensity").floatValue = 1.6f;
                s.FindPropertyRelative("DirectLightingStrength").floatValue = 0.35f;
                s.FindPropertyRelative("Radius").floatValue = 0.28f;
                s.FindPropertyRelative("Samples").intValue = 1;              // medium
                s.FindPropertyRelative("BlurQuality").intValue = 1;          // medium
            });

            AddFog(renderer);

            var pipeline = Copy<UniversalRenderPipelineAsset>(TemplatePipeline, PipelinePath);
            Edit(pipeline, so =>
            {
                var list = so.FindProperty("m_RendererDataList");
                list.arraySize = 1; list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                so.FindProperty("m_DefaultRendererIndex").intValue = 0;
                so.FindProperty("m_MSAA").intValue = 4;
                so.FindProperty("m_SupportsHDR").boolValue = true;
                so.FindProperty("m_RequireDepthTexture").boolValue = true;
                so.FindProperty("m_RequireOpaqueTexture").boolValue = true;  // the ooze bends it
                so.FindProperty("m_OpaqueDownsampling").intValue = (int)Downsampling._2xBilinear;
                so.FindProperty("m_GPUResidentDrawerMode").intValue = 1;     // InstancedDrawing
                so.FindProperty("m_MainLightShadowmapResolution").intValue = 2048;
                so.FindProperty("m_AdditionalLightsRenderingMode").intValue = (int)LightRenderingMode.PerPixel;
                so.FindProperty("m_AdditionalLightShadowsSupported").boolValue = true;
                so.FindProperty("m_AdditionalLightsShadowmapResolution").intValue = 2048;
                so.FindProperty("m_SoftShadowsSupported").boolValue = true;
                so.FindProperty("m_SoftShadowQuality").intValue = (int)SoftShadowQuality.High;
                so.FindProperty("m_ShadowDistance").floatValue = 70;
                so.FindProperty("m_ShadowCascadeCount").intValue = 2;
                so.FindProperty("m_UseSRPBatcher").boolValue = true;
            });

            // the PC quality level is what the game ships on; the template's Mobile level is left as it was
            GraphicsSettings.defaultRenderPipeline = pipeline;
            Edit(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset").Single(), so =>
            {
                var levels = so.FindProperty("m_QualitySettings");
                for (var i = 0; i < levels.arraySize; i++)
                    if (levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == "PC") levels.GetArrayElementAtIndex(i).FindPropertyRelative("customRenderPipeline").objectReferenceValue = pipeline;
            });
            BuildPost();
            AssetDatabase.SaveAssets();
            return pipeline;
        }

        /// <summary>The full-screen pass that multiplies the lit board by fog of war and the room light map.</summary>
        static void AddFog(UniversalRendererData renderer)
        {
            var shader = Shader.Find("Hidden/Aetherfall/FogOfWar") ?? throw new InvalidOperationException("The fog of war shader is missing");
            var material = AssetFiles.LoadOrCreate(FogMaterialPath, () => new Material(shader));
            var fog = renderer.rendererFeatures.OfType<FullScreenPassRendererFeature>().FirstOrDefault(f => f.name == FogFeatureName);
            if (fog == null)
            {
                fog = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
                fog.name = FogFeatureName;
                fog.hideFlags |= HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(fog, renderer);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(fog, out _, out long localId);
                Edit(renderer, so =>
                {
                    var features = so.FindProperty("m_RendererFeatures");
                    features.arraySize++;
                    features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = fog;
                    var map = so.FindProperty("m_RendererFeatureMap");
                    map.arraySize++;
                    map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                });
            }
            fog.passMaterial = material;
            fog.passIndex = 0;
            fog.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingTransparents;     // overlays stay bright
            fog.requirements = ScriptableRenderPassInput.Depth;
            fog.fetchColorBuffer = false;
            EditorUtility.SetDirty(fog);
        }

        static VolumeProfile BuildPost()
        {
            var p = AssetFiles.LoadOrCreate(PostPath, ScriptableObject.CreateInstance<VolumeProfile>);
            Override<Tonemapping>(p).mode.Override(TonemappingMode.ACES);
            var bloom = Override<Bloom>(p);
            bloom.threshold.Override(1.08f); bloom.intensity.Override(1f); bloom.scatter.Override(0.62f); bloom.highQualityFiltering.Override(true);
            var vignette = Override<Vignette>(p);
            vignette.intensity.Override(0.16f); vignette.smoothness.Override(0.45f);
            EditorUtility.SetDirty(p);
            return p;
        }

        static T Override<T>(VolumeProfile p) where T : VolumeComponent
        {
            if (p.TryGet<T>(out var c)) return c;
            c = p.Add<T>();
            c.name = typeof(T).Name; c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(c, p);
            return c;
        }

        static T Copy<T>(string from, string to) where T : UnityEngine.Object
        {
            var have = AssetDatabase.LoadAssetAtPath<T>(to);
            if (have != null) return have;
            AssetFiles.EnsureFolder(to);
            if (!AssetDatabase.CopyAsset(from, to)) throw new InvalidOperationException($"Could not copy {from} to {to}");
            return AssetDatabase.LoadAssetAtPath<T>(to);
        }

        static void Edit(UnityEngine.Object o, Action<SerializedObject> change)
        {
            var so = new SerializedObject(o);
            change(so);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(o);
        }
    }
}
