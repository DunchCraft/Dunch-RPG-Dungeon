using System.IO;
using System.Linq;
using Aetherfall.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aetherfall.EditorTools
{
    /// <summary>Renders every camera in LookTest.unity to Builds/Screenshots and joins them into unity_looktest.png. Needs a GPU, so no -nographics.</summary>
    public static class LookTestCapture
    {
        const string Folder = "Builds/Screenshots";
        const int W = 1920, H = 1080;

        [MenuItem("Aetherfall/Rebuild and Capture Look Test")]
        public static void RebuildAndCapture() { MaterialBuilder.BuildAll(ArtCatalog.Load()); RenderSetup.BuildAll(); LookTestBuilder.Build(); Capture(); }

        [MenuItem("Aetherfall/Capture Look Test")]
        public static void Capture()
        {
            Directory.CreateDirectory(Folder);
            var wait = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;       // or the first frames show the cyan placeholder
            try
            {
                EditorSceneManager.OpenScene(LookTestBuilder.ScenePath, OpenSceneMode.Single);
                foreach (var p in Object.FindObjectsByType<PoseOnLoad>()) p.Apply();
                var shots = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include).OrderBy(c => c.name, System.StringComparer.Ordinal).Select(Render).ToArray();
                for (var i = 0; i < shots.Length; i++) File.WriteAllBytes($"{Folder}/unity_looktest_{i + 1}.png", shots[i].EncodeToPNG());

                // the two rooms on top, the close-ups below
                const int w = 2880, big = w / 2 * H / W, small = w / (4) * H / W;
                var sheet = new Texture2D(w, big + small, TextureFormat.RGB24, false);
                for (var i = 0; i < 2; i++) Blit(sheet, shots[i], i * w / 2, small, w / 2, big);
                for (var i = 2; i < 6; i++) Blit(sheet, shots[i], (i - 2) * w / 4, 0, w / 4, small);
                sheet.Apply();
                File.WriteAllBytes($"{Folder}/unity_looktest.png", sheet.EncodeToPNG());
                Debug.Log($"[Aetherfall] captured {shots.Length} shots, brightest pixel average {shots.Max(s => s.GetPixels32().Average(p => (p.r + p.g + p.b) / 3f)):F1}");
            }
            finally { ShaderUtil.allowAsyncCompilation = wait; }
        }

        static Texture2D Render(Camera c)
        {
            // URP copies the target's format and sample count into its working buffers: an 8-bit target would clip HDR before bloom and drop the anti-aliasing
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.defaultRenderPipeline;
            var target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = pipeline.msaaSampleCount };
            c.targetTexture = target;
            c.enabled = true;
            c.Render(); c.Render();      // the second pass has settled shadows and textures
            c.enabled = c.CompareTag("MainCamera");
            c.targetTexture = null;
            var screen = RenderTexture.GetTemporary(W, H, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(target, screen);
            var shot = Read(screen, W, H);
            RenderTexture.ReleaseTemporary(screen);
            target.Release();
            return shot;
        }

        static Texture2D Read(RenderTexture from, int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGB24, false);
            var was = RenderTexture.active; RenderTexture.active = from;
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
            RenderTexture.active = was;
            return t;
        }

        static void Blit(Texture2D sheet, Texture2D shot, int x, int y, int w, int h)
        {
            var small = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(shot, small);
            sheet.SetPixels(x, y, w, h, Read(small, w, h).GetPixels());
            RenderTexture.ReleaseTemporary(small);
        }
    }
}
