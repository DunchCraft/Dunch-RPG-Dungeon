// Head shots of the heroes as they are now: rendered from their own body and gear the first time a look is asked for,
// then kept. A portrait is named "look:class|body|hair|beard|torso|helm|cloak", which is everything a head shot shows.
using System;
using System.Collections.Generic;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.View;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Aetherfall.UI
{
    public sealed class HeroPortraits : IDisposable
    {
        public const string Prefix = "look:";
        const int Drawn = 256;
        /// <summary>far off the board and away from the paperdoll stages</summary>
        static readonly Vector3 Spot = new Vector3(-500, 0, 700);

        readonly PrefabCatalog catalog;
        readonly Transform parent;
        readonly Dictionary<string, Sprite> made = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        GameObject root;
        Camera camera;

        public HeroPortraits(PrefabCatalog catalog, Transform parent) { this.catalog = catalog; this.parent = parent; }

        public static string KeyOf(Entity e)
        {
            var a = Appearance.Read(e.look, e.classKit.classId);
            var look = HeroLook.Wearing(e.equipped, a.hair, a.beard);
            return $"{Prefix}{e.classKit.classId}|{a.Body}|{Str.Num(a.hair)}|{(a.beard ? "1" : "0")}|{look.torso}|{look.helm}|{look.cloak}";
        }

        /// <summary>The class in a portrait's name, for the painted-in stand-in.</summary>
        public static string ClassOf(string key) => key.Substring(Prefix.Length).Split('|')[0];

        /// <summary>The picture for a key, or null where nothing can be drawn.</summary>
        public Sprite Get(string key)
        {
            if (made.TryGetValue(key, out var known)) return known;
            var parts = key.Substring(Prefix.Length).Split('|');
            if (parts.Length != 7 || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || !catalog.TryGet(parts[1], out var entry)) return made[key] = null;
            if (root == null) Build();

            var hero = Object.Instantiate(entry.prefab, root.transform);
            var baked = new Mesh();
            var still = new GameObject("still");
            try
            {
                var wardrobe = hero.GetComponent<ModularHeroAssembler>();
                int.TryParse(parts[2], out var hair);
                var look = HeroLook.Of(parts[4]);
                look.hair = hair; look.beard = parts[3] == "1";
                look.helm = parts[5].Length > 0 ? parts[5] : null;
                look.cloak = parts[6].Length > 0 ? parts[6] : null;
                wardrobe.Wear(look);
                hero.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(0, -18, 0));
                var animator = hero.GetComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;     // not on screen yet, but it must take its stance
                animator.Update(0);

                // a still of the pose, drawn as a plain mesh: a body made this frame has not been skinned yet
                var body = wardrobe.Body;
                body.BakeMesh(baked, true);
                still.transform.SetParent(root.transform, false);
                still.transform.SetPositionAndRotation(body.transform.position, body.transform.rotation);
                still.AddComponent<MeshFilter>().sharedMesh = baked;
                still.AddComponent<MeshRenderer>().sharedMaterial = body.sharedMaterial;
                body.forceRenderingOff = true;

                var head = hero.GetComponent<SocketRig>().Find("head").position;
                var focus = head + new Vector3(0, 0.08f, 0);
                camera.transform.position = focus + new Vector3(0, 0.6f, 9);
                camera.transform.LookAt(focus);
                return made[key] = Shoot(key);
            }
            finally
            {
                hero.SetActive(false);
                still.SetActive(false);
                Kill.Object(hero);
                Kill.Object(still);
                Kill.Object(baked);
            }
        }

        Sprite Shoot(string name)
        {
            var target = RenderTexture.GetTemporary(Drawn, Drawn, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            var previous = RenderTexture.active;
            Texture2D texture = null;
            try
            {
                if (!RenderPipeline.SupportsRenderRequest(camera, request)) return null;
                texture = new Texture2D(Drawn, Drawn, TextureFormat.RGBA32, true) { name = name, filterMode = FilterMode.Trilinear };
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, Drawn, Drawn), 0, 0);
                texture.Apply(true);
            }
            catch
            {
                if (texture != null) Kill.Object(texture);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
            return Sprite.Create(texture, new Rect(0, 0, Drawn, Drawn), new Vector2(0.5f, 0.5f), Drawn);
        }

        void Build()
        {
            root = new GameObject("Portrait booth");
            root.transform.SetParent(parent, false);
            root.transform.position = Spot;
            camera = new GameObject("Camera").AddComponent<Camera>();
            camera.transform.SetParent(root.transform, false);
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = 0.28f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 20;
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.requiresDepthOption = CameraOverrideOption.Off;
            data.requiresColorOption = CameraOverrideOption.Off;

            void Lamp(Color colour, float power, Vector3 at)
            {
                var light = new GameObject("Lamp").AddComponent<Light>();
                light.transform.SetParent(root.transform, false);
                light.transform.localPosition = at;
                light.type = LightType.Point;
                light.color = colour;
                light.intensity = power;
                light.range = 8;
            }
            Lamp(Coords.Hex(0xffdda5), 9, new Vector3(1.4f, 2.6f, 2));
            Lamp(Coords.Hex(0x7fdfff), 8, new Vector3(-1.6f, 2.2f, -1.2f));
            Lamp(Coords.Hex(0xfff1dd), 4, new Vector3(-1, 1.6f, 2.2f));
        }

        public void Dispose()
        {
            foreach (var sprite in made.Values)
                if (sprite != null)
                {
                    Kill.Object(sprite.texture);
                    Kill.Object(sprite);
                }
            made.Clear();
            if (root != null) Kill.Object(root);
        }
    }
}
