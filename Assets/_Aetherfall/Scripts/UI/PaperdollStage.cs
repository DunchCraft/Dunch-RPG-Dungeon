// The hero's own miniature on a stone plinth, filmed by a camera of its own into a picture for the tome. It stands far
// off the board, where the fog of war never reaches, and is switched off (no cost at all) while the tome is closed.
using System;
using System.Linq;
using Aetherfall.Engine;
using Aetherfall.View;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.UI
{
    public sealed class PaperdollStage : IDisposable
    {
        public const int Width = 566, Height = 850;
        /// <summary>stages stand well apart, so one hero's lamps never light another</summary>
        readonly Vector3 spot;

        readonly TabletopBoard board;
        readonly GameObject root;
        readonly Camera camera;
        TokenView token;
        SocketRig cachedRig;
        Transform cachedHead, cachedNeck;
        float clock, renderWait;

        public RenderTexture Texture { get; }
        /// <summary>Which hero and arms the picture shows; changes when either does.</summary>
        public string Key { get; private set; }
        public bool Active => root.activeSelf;

        public PaperdollStage(TabletopBoard board, Transform parent, int place = 0, int wide = Width, int tall = Height)
        {
            this.board = board;
            spot = new Vector3(-500 - 40 * place, 0, 500);
            root = new GameObject("Paperdoll stage");
            root.transform.SetParent(parent, false);
            root.transform.position = spot;

            Texture = new RenderTexture(wide, tall, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Paperdoll", antiAliasing = 4 };
            camera = new GameObject("Camera").AddComponent<Camera>();
            camera.transform.SetParent(root.transform, false);
            camera.orthographic = true;
            camera.orthographicSize = 1.42f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 24;
            camera.targetTexture = Texture;
            camera.depth = -10;
            camera.transform.localPosition = new Vector3(0, 1.9f, 9);
            camera.transform.LookAt(spot + new Vector3(0, 0.95f, 0));
            camera.enabled = false;     // rendered manually at 30 Hz while active
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.requiresDepthOption = CameraOverrideOption.Off;
            data.requiresColorOption = CameraOverrideOption.Off;

            var plinth = Object.Instantiate(board.Assets.catalog.Get("dng_column_base").prefab, root.transform);
            var bounds = board.Assets.catalog.Get("dng_column_base").bounds;
            var scale = 1.35f / Mathf.Max(bounds.size.x, bounds.size.z, 0.01f);
            var height = Mathf.Min(bounds.size.y * scale, 0.32f);
            plinth.transform.localScale = new Vector3(scale, height / Mathf.Max(bounds.size.y, 0.01f), scale);
            plinth.transform.localPosition = new Vector3(-bounds.center.x * plinth.transform.localScale.x, -bounds.max.y * plinth.transform.localScale.y, -bounds.center.z * plinth.transform.localScale.z);

            void Lamp(Color colour, float power, Vector3 at)
            {
                var light = new GameObject("Lamp").AddComponent<Light>();
                light.transform.SetParent(root.transform, false);
                light.transform.localPosition = at;
                light.type = LightType.Point;
                light.color = colour;
                light.intensity = power;
                light.range = 9;
            }
            Lamp(Coords.Hex(0xffdda5), 14, new Vector3(1.8f, 3, 2.4f));
            Lamp(Coords.Hex(0x7fdfff), 14, new Vector3(-2, 2.2f, -1.6f));
            Lamp(Coords.Hex(0xff984f), 9, new Vector3(1.8f, 1.2f, -1.8f));
            Lamp(Coords.Hex(0xfff1dd), 5, new Vector3(-1.2f, 1.2f, 2.6f));
            root.SetActive(false);
        }

        static Gear GearOf(Entity e) => e.gear ?? (e.equipped != null ? Aetherfall.Engine.Equipment.GearFor(e.equipped) : null);

        /// <summary>Put this hero on the plinth, rebuilding only when the hero or what they hold has changed.</summary>
        public void Show(Entity e)
        {
            var gear = GearOf(e);
            var worn = e.equipped == null ? "" : string.Join(",", e.equipped.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value));
            var key = $"{e.id}|{e.asset}|{e.classKit?.classId}|{e.look}|{e.tint}|{gear?.right}|{gear?.left}|{worn}";
            root.SetActive(true);
            if (key == Key) return;
            Key = key;
            token?.Dispose();
            var stand = e.Copy();
            stand.pos = new Tile(0, 0);
            stand.gear = gear?.Copy();
            stand.hidden = false;
            stand.disguised = false;
            stand.dead = false;
            stand.conditions = null;
            stand.facing = 4;
            stand.yaw = null;
            stand.scale = null;
            token = new TokenView(root.transform, board.Assets.catalog, board.Materials, stand);
            token.Root.localPosition = Vector3.zero;
            token.Root.localRotation = Quaternion.Euler(0, -16, 0);
            foreach (Transform child in token.Root)
                if (child.name == "Ring" || child.name == "Selection") child.gameObject.SetActive(false);
            cachedRig = token.Root.GetComponentInChildren<SocketRig>();
            cachedHead = cachedNeck = null;
            foreach (var t in token.Root.GetComponentsInChildren<Transform>())
            {
                if (cachedHead == null && (t.name.EndsWith("head", StringComparison.OrdinalIgnoreCase) || t.name.EndsWith("head_joint", StringComparison.OrdinalIgnoreCase))) cachedHead = t;
                if (cachedNeck == null && (t.name.EndsWith("neck", StringComparison.OrdinalIgnoreCase) || t.name.EndsWith("neck_joint", StringComparison.OrdinalIgnoreCase))) cachedNeck = t;
            }
            renderWait = 0f;
            camera.Render();
        }

        public void Hide() => root.SetActive(false);

        public void Tick()
        {
            if (!Active || token == null) return;
            float dt = Time.unscaledDeltaTime;
            clock += dt;
            token.Tick(0, clock);
            if ((renderWait -= dt) <= 0f)
            {
                renderWait = 1f / 30f;
                camera.Render();
            }
        }

        /// <summary>Where a part of the body appears in the picture: 0..1 from the left and from the top.</summary>
        public Vector2 Anchor(string part)
        {
            if (token == null) return new Vector2(0.5f, 0.5f);
            Vector3 At(float height, float side) => spot + new Vector3(side, height, 0);
            Vector3 world;
            switch (part)
            {
                // the hero faces the camera, so their right hand is on the left of the picture
                case "main": world = cachedRig?.Find(SocketRig.Right)?.position ?? At(0.85f, 0.45f); break;
                case "off": world = cachedRig?.Find(SocketRig.Left)?.position ?? At(0.85f, -0.45f); break;
                case "head": world = cachedHead != null ? cachedHead.position + new Vector3(0, 0.16f, 0) : At(1.7f, 0); break;
                case "neck": world = cachedNeck != null ? cachedNeck.position : At(1.45f, -0.04f); break;
                case "shoulder": world = At(1.36f, 0.24f); break;
                case "chest": world = At(1.18f, 0.08f); break;
                case "hand": world = At(1.02f, -0.34f); break;
                case "waist": world = At(0.9f, -0.1f); break;
                case "finger": world = At(0.72f, -0.36f); break;
                default: world = At(0.1f, 0.16f); break;   // feet
            }
            var view = camera.WorldToViewportPoint(world);
            return new Vector2(Mathf.Clamp(view.x, 0.08f, 0.92f), Mathf.Clamp(1 - view.y, 0.04f, 0.96f));
        }

        public void Dispose()
        {
            token?.Dispose();
            if (camera != null) camera.targetTexture = null;
            if (root != null) Object.Destroy(root);
            Texture.Release();
            Object.Destroy(Texture);
        }
    }
}
