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
        static Vector3 Spot => new Vector3(-500, 0, 500);

        readonly TabletopBoard board;
        readonly GameObject root;
        readonly Camera camera;
        TokenView token;
        float clock;

        public RenderTexture Texture { get; }
        /// <summary>Which hero and arms the picture shows; changes when either does.</summary>
        public string Key { get; private set; }
        public bool Active => root.activeSelf;

        public PaperdollStage(TabletopBoard board, Transform parent)
        {
            this.board = board;
            root = new GameObject("Paperdoll stage");
            root.transform.SetParent(parent, false);
            root.transform.position = Spot;

            Texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Paperdoll", antiAliasing = 4 };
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
            camera.transform.LookAt(Spot + new Vector3(0, 0.95f, 0));
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;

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
            var key = $"{e.id}|{e.asset}|{gear?.right}|{gear?.left}";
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
        }

        public void Hide() => root.SetActive(false);

        public void Tick()
        {
            if (!Active || token == null) return;
            clock += Time.unscaledDeltaTime;
            token.Tick(0, clock);
        }

        /// <summary>Where a part of the body appears in the picture: 0..1 from the left and from the top.</summary>
        public Vector2 Anchor(string part)
        {
            if (token == null) return new Vector2(0.5f, 0.5f);
            var rig = token.Root.GetComponentInChildren<SocketRig>();
            Transform Bone(params string[] names) => token.Root.GetComponentsInChildren<Transform>()
                .FirstOrDefault(t => names.Any(n => t.name.EndsWith(n, StringComparison.OrdinalIgnoreCase)));
            Vector3 At(float height, float side) => Spot + new Vector3(side, height, 0);
            Vector3 world;
            switch (part)
            {
                // the hero faces the camera, so their right hand is on the left of the picture
                case "main": world = rig?.Find(SocketRig.Right)?.position ?? At(0.85f, 0.45f); break;
                case "off": world = rig?.Find(SocketRig.Left)?.position ?? At(0.85f, -0.45f); break;
                case "head": world = Bone("head", "head_joint") is Transform head ? head.position + new Vector3(0, 0.16f, 0) : At(1.7f, 0); break;
                case "neck": world = Bone("neck", "neck_joint") is Transform neck ? neck.position : At(1.45f, -0.04f); break;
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
