using System.Linq;
using Aetherfall.EditorTools;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aetherfall.Tests.EditMode
{
    public sealed class RenderTests
    {
        [Test]
        public void PipelineMatchesTheSpec()
        {
            var p = (UniversalRenderPipelineAsset)GraphicsSettings.defaultRenderPipeline;
            Assert.That(AssetDatabase.GetAssetPath(p), Is.EqualTo(RenderSetup.PipelinePath));
            Assert.That(QualitySettings.names[QualitySettings.GetQualityLevel()], Is.EqualTo("PC"));
            Assert.That(QualitySettings.renderPipeline, Is.EqualTo(p));
            Assert.That(p.msaaSampleCount, Is.EqualTo(4)); Assert.That(p.supportsHDR, Is.True); Assert.That(p.useSRPBatcher, Is.True);
            Assert.That(p.mainLightShadowmapResolution, Is.EqualTo(2048)); Assert.That(p.additionalLightsShadowmapResolution, Is.EqualTo(2048)); Assert.That(p.supportsSoftShadows, Is.True);
            Assert.That(p.supportsCameraDepthTexture && p.supportsCameraOpaqueTexture, "the ooze needs the depth and opaque textures");
            var r = (UniversalRendererData)p.rendererDataList[0];
            Assert.That(r.renderingMode, Is.EqualTo(RenderingMode.ForwardPlus));
            Assert.That(r.rendererFeatures.Single(f => f.GetType().Name == "ScreenSpaceAmbientOcclusion").isActive);
            Assert.That(PlayerSettings.colorSpace, Is.EqualTo(ColorSpace.Linear));
        }

        [Test]
        public void LookTestSceneIsCompleteAndUnbroken()
        {
            var scene = EditorSceneManager.OpenScene(LookTestBuilder.ScenePath, OpenSceneMode.Single);
            var volume = Object.FindObjectsByType<Volume>().Single();
            Assert.That(volume.isGlobal);
            Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tone) && tone.active && tone.mode.value == TonemappingMode.ACES && tone.mode.overrideState);
            Assert.That(volume.sharedProfile.TryGet<Bloom>(out var bloom) && bloom.active && bloom.IsActive()); Assert.That(bloom.threshold.value, Is.EqualTo(1.08f)); Assert.That(bloom.threshold.overrideState);
            Assert.That(volume.sharedProfile.TryGet<Vignette>(out var vignette) && vignette.active); Assert.That(vignette.intensity.value, Is.EqualTo(0.16f)); Assert.That(vignette.intensity.overrideState);
            Assert.That(Camera.main.GetUniversalAdditionalCameraData().renderPostProcessing);

            var broken = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Where(t =>
                t.GetComponents<Component>().Any(c => c == null) || PrefabUtility.IsPrefabAssetMissing(t.gameObject)
                || t.TryGetComponent<Renderer>(out var r) && r.sharedMaterials.Any(m => m == null) || t.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh == null).Select(t => t.name).ToArray();
            Assert.That(broken, Is.Empty);

            foreach (var room in new[] { "T06 Crypt", "Boar & Bone Tavern" }) Assert.That(scene.GetRootGameObjects().Any(g => g.name == room), room);
            var here = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include).Select(t => t.name).ToHashSet();
            var forged = ArtCatalog.Load().assets.Values.Where(a => a.category == "generated").Select(a => a.archetype ?? a.id).ToArray();
            Assert.That(forged.Length, Is.EqualTo(18)); Assert.That(forged.Except(here), Is.Empty, "forged models missing from the scene");
        }

        [Test]
        public void PlacedCharactersLeaveTheTPose()
        {
            EditorSceneManager.OpenScene(LookTestBuilder.ScenePath, OpenSceneMode.Single);
            var people = Object.FindObjectsByType<PoseOnLoad>().Where(p => p.GetComponent<Animator>().isHuman).ToArray();
            Assert.That(people.Length, Is.GreaterThan(10));
            foreach (var p in people)
            {
                p.Apply();
                var a = p.GetComponent<Animator>();
                // hands level with the shoulders and a full arm span apart is the T-pose
                var span = Vector3.Distance(a.GetBoneTransform(HumanBodyBones.LeftHand).position, a.GetBoneTransform(HumanBodyBones.RightHand).position) / p.transform.lossyScale.x;
                Assert.That(span, Is.LessThan(1.6f), p.name);
            }
        }
    }
}
