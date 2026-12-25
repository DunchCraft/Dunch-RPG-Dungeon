// Builds the HUD's art: keys and slices the painted sheets (read only), bakes the portraits and weapon pictures from the
// board's own models, sets the 9-slice borders on the forged frames and writes the style kit and the UiAssets catalog.
// The frames, fonts and line glyphs are brought over first by Tools/UiForge/port_reference_art.py.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.UI;
using Aetherfall.View;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.EditorTools
{
    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public static class AetherfallUiAssetBuilder
    {
        /// <summary>PNG copies of the painted sheets, made by Tools/UiForge/port_reference_art.py (the originals are WebP).</summary>
        const string SheetFolder = "Tools/UiForge/sheets";
        public const string Root = "Assets/_Aetherfall/UI";
        const string Art = Root + "/Art";
        public const string AssetsPath = Root + "/UiAssets.asset";

        static readonly string[] Painted1 = "attack maneuver_trip second_wind riposte sneak_attack shadowstep caltrops smoke_bomb_rogue sacred_flame guiding_bolt healing_word spirit_guardians fire_bolt magic_missile fireball shield_spell".Split(' ');
        static readonly string[] Painted2 = "maneuver_push intercept action_surge ruthless_gouge cunning_dash cunning_disengage cunning_hide uncanny_dodge guidance cd_radiance cd_rebuke aid spiritual_weapon ray_of_frost shocking_grasp grease".Split(' ');
        static readonly string[] PaintedItems = "misty_step shatter counterspell jump oil_flask alchemist_fire bottled_lightning frost_vial smoke_bomb potion scroll_item helm armor amulet ring boots".Split(' ');
        static readonly (string name, string from)[] SamePainting =
        {
            ("dash", "cunning_dash"), ("disengage", "cunning_disengage"), ("dodge", "uncanny_dodge"), ("hide", "cunning_hide"), ("shove", "maneuver_push"),
            ("trip", "maneuver_trip"), ("throw", "alchemist_fire"), ("heal", "potion"), ("stabilize", "healing_word"), ("help", "guidance"),
            ("arcane_ward", "shield_spell"), ("cinder_bolt", "fire_bolt"), ("ignite_shroud", "fireball"), ("cult_fire_flask", "alchemist_fire"), ("extra_attack", "riposte"),
            ("feinting_strike", "sneak_attack"),
        };
        static readonly string[] DollSlots = "helm cloak armor gloves boots amulet ring main_hand off_hand belt".Split(' ');
        static readonly (string name, string mesh)[] ItemRenders =
        {
            ("sword", "w_longsword"), ("greatsword", "w_greatsword_bone"), ("dagger", "w_dagger"), ("mace", "w_mace"), ("staff", "w_staff_ornate"), ("shield", "w_kiteshield"),
        };

        [MenuItem("Aetherfall/Build UI Kit")]
        public static void BuildAll()
        {
            if (!Directory.Exists(Art + "/Frames")) throw new InvalidOperationException("Run Tools/UiForge/port_reference_art.py first");
            foreach (var folder in new[] { "Painted", "Sprites", "Portraits", "Items", "SlotBacks" }) Directory.CreateDirectory(Art + "/" + folder);
            var tabletop = AssetDatabase.LoadAssetAtPath<TabletopAssets>(TabletopBuilder.AssetsPath);
            if (tabletop == null) throw new InvalidOperationException("Build the tabletop scene first (Aetherfall/Build Tabletop Scene)");

            CutHardware();
            CutQuadrants("ui_codex_ornaments.png", new[] { "codex_eye_book", "ac_shield", "ascension_circle", "ascension_ribbon" }, new[] { 192, 176, 376, 190 });
            CutQuadrants("ui_class_crests.png", new[] { "crest_fighter", "crest_rogue", "crest_cleric", "crest_wizard" }, new[] { 224, 224, 224, 224 });
            var doll = CutDoll();
            CutPaintings(doll);
            Bake(tabletop);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ImportSprites();
            WriteCatalog();
            AssetDatabase.SaveAssets();
            Debug.Log("Aetherfall UI kit built");
        }

        // ---------------------------------------------------------------------------------------------------- pictures

        /// <summary>RGBA in 0..255, top row first.</summary>
        sealed class Picture
        {
            public readonly int W, H;
            public readonly float[] P;
            public Picture(int w, int h) { W = w; H = h; P = new float[w * h * 4]; }
            int I(int x, int y) => (y * W + x) * 4;
            public float this[int x, int y, int c] { get => P[I(x, y) + c]; set => P[I(x, y) + c] = value; }

            public static Picture Load(string path)
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(File.ReadAllBytes(path))) throw new InvalidDataException("not an image: " + path);
                var picture = From(texture);
                Object.DestroyImmediate(texture);
                return picture;
            }

            public static Picture From(Texture2D texture)
            {
                var pixels = texture.GetPixels32();
                var p = new Picture(texture.width, texture.height);
                for (var y = 0; y < p.H; y++)
                    for (var x = 0; x < p.W; x++)
                    {
                        var c = pixels[(p.H - 1 - y) * p.W + x];
                        var i = p.I(x, y);
                        p.P[i] = c.r; p.P[i + 1] = c.g; p.P[i + 2] = c.b; p.P[i + 3] = c.a;
                    }
                return p;
            }

            public void Save(string path)
            {
                var pixels = new Color32[W * H];
                for (var y = 0; y < H; y++)
                    for (var x = 0; x < W; x++)
                    {
                        var i = I(x, y);
                        pixels[(H - 1 - y) * W + x] = new Color32(B(P[i]), B(P[i + 1]), B(P[i + 2]), B(P[i + 3]));
                    }
                var texture = new Texture2D(W, H, TextureFormat.RGBA32, false);
                texture.SetPixels32(pixels);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
            }

            static byte B(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);

            public Picture Crop(int x0, int y0, int x1, int y1)
            {
                var p = new Picture(x1 - x0, y1 - y0);
                for (var y = 0; y < p.H; y++) Array.Copy(P, I(x0, y0 + y), p.P, y * p.W * 4, p.W * 4);
                return p;
            }

            public Picture Trim(float floor = 18)
            {
                int x0 = W, y0 = H, x1 = 0, y1 = 0;
                for (var y = 0; y < H; y++)
                    for (var x = 0; x < W; x++)
                        if (this[x, y, 3] > floor) { x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x + 1); y1 = Math.Max(y1, y + 1); }
                if (x1 <= x0) throw new InvalidDataException("nothing left after keying");
                return Crop(x0, y0, x1, y1);
            }

            /// <summary>Area average over premultiplied colour, so nothing bleeds in from clear pixels.</summary>
            public Picture Resize(int w, int h)
            {
                var p = new Picture(w, h);
                double sx = (double)W / w, sy = (double)H / h;
                for (var y = 0; y < h; y++)
                    for (var x = 0; x < w; x++)
                    {
                        double r = 0, g = 0, b = 0, a = 0, area = 0;
                        double fx0 = x * sx, fx1 = (x + 1) * sx, fy0 = y * sy, fy1 = (y + 1) * sy;
                        for (var v = (int)fy0; v < Math.Min(H, Math.Ceiling(fy1)); v++)
                            for (var u = (int)fx0; u < Math.Min(W, Math.Ceiling(fx1)); u++)
                            {
                                var k = (Math.Min(fx1, u + 1) - Math.Max(fx0, u)) * (Math.Min(fy1, v + 1) - Math.Max(fy0, v));
                                var i = I(u, v);
                                var alpha = P[i + 3] * k;
                                r += P[i] * alpha; g += P[i + 1] * alpha; b += P[i + 2] * alpha; a += alpha; area += k;
                            }
                        var o = p.I(x, y);
                        if (a > 0) { p.P[o] = (float)(r / a); p.P[o + 1] = (float)(g / a); p.P[o + 2] = (float)(b / a); }
                        p.P[o + 3] = (float)(a / Math.Max(area, 1e-9));
                    }
                return p;
            }

            public Picture ToHeight(int height) => Resize(Math.Max(1, (int)Math.Round((double)W * height / H)), height);

            public void Over(Picture top, int ox, int oy)
            {
                for (var y = 0; y < top.H; y++)
                    for (var x = 0; x < top.W; x++)
                    {
                        float a = top[x, y, 3] / 255f, under = this[x + ox, y + oy, 3] / 255f, result = a + under * (1 - a);
                        if (result <= 0) continue;
                        for (var c = 0; c < 3; c++) this[x + ox, y + oy, c] = (top[x, y, c] * a + this[x + ox, y + oy, c] * under * (1 - a)) / result;
                        this[x + ox, y + oy, 3] = result * 255;
                    }
            }
        }

        /// <summary>
        /// Keys a white backdrop out of a painted sheet; real transparency passes through. Hard-edged art floods the white in
        /// from the border and unpremultiplies the edge. Glow art treats every pixel as light over white.
        /// </summary>
        static Picture Cutout(Picture source, bool glow)
        {
            var a = source.Crop(0, 0, source.W, source.H);
            var opaque = true;
            for (var i = 3; i < a.P.Length && opaque; i += 4) opaque = a.P[i] >= 255;
            if (opaque)
            {
                int w = a.W, h = a.H;
                var alpha = new float[w * h];
                var near = new bool[w * h];
                for (var i = 0; i < w * h; i++)
                {
                    float r = a.P[i * 4], g = a.P[i * 4 + 1], b = a.P[i * 4 + 2];
                    float lo = Mathf.Min(r, Mathf.Min(g, b)), hi = Mathf.Max(r, Mathf.Max(g, b));
                    alpha[i] = Mathf.Clamp01(Mathf.Max(255 - lo, hi - lo * 1.15f) / 255f);
                    near[i] = lo > 236;
                }
                if (!glow)
                {
                    var outside = new bool[w * h];
                    var queue = new Queue<int>();
                    void Seed(int i) { if (near[i] && !outside[i]) { outside[i] = true; queue.Enqueue(i); } }
                    for (var x = 0; x < w; x++) { Seed(x); Seed((h - 1) * w + x); }
                    for (var y = 0; y < h; y++) { Seed(y * w); Seed(y * w + w - 1); }
                    while (queue.Count > 0)
                    {
                        var i = queue.Dequeue();
                        int x = i % w, y = i / w;
                        if (x > 0) Seed(i - 1);
                        if (x < w - 1) Seed(i + 1);
                        if (y > 0) Seed(i - w);
                        if (y < h - 1) Seed(i + w);
                    }
                    var keyed = new float[w * h];
                    for (var y = 0; y < h; y++)
                        for (var x = 0; x < w; x++)
                        {
                            var i = y * w + x;
                            if (outside[i]) continue;
                            var edge = false;
                            for (var v = Math.Max(0, y - 2); v <= Math.Min(h - 1, y + 2) && !edge; v++)
                                for (var u = Math.Max(0, x - 2); u <= Math.Min(w - 1, x + 2); u++)
                                    if (outside[v * w + u]) { edge = true; break; }
                            keyed[i] = edge ? Mathf.Clamp01(alpha[i] * 1.6f) : 1;
                        }
                    alpha = keyed;
                }
                for (var i = 0; i < w * h; i++)
                {
                    for (var c = 0; c < 3; c++) a.P[i * 4 + c] = Mathf.Clamp((a.P[i * 4 + c] - 255 * (1 - alpha[i])) / Mathf.Max(alpha[i], 0.004f), 0, 255);
                    a.P[i * 4 + 3] = alpha[i] * 255;
                }
            }
            for (var i = 3; i < a.P.Length; i += 4) if (a.P[i] < 6) a.P[i] = 0;
            return a;
        }

        /// <summary>Drops loose specks and pale fringe pixels around the bronze hardware.</summary>
        static void Despeckle(Picture a)
        {
            int w = a.W, h = a.H;
            for (var i = 0; i < w * h; i++)
            {
                float r = a.P[i * 4], g = a.P[i * 4 + 1], b = a.P[i * 4 + 2];
                float lo = Mathf.Min(r, Mathf.Min(g, b)), hi = Mathf.Max(r, Mathf.Max(g, b));
                if (lo > 118 && hi - lo < 46) a.P[i * 4 + 3] = 0;
            }
            var alpha = new float[w * h];
            for (var i = 0; i < w * h; i++) alpha[i] = a.P[i * 4 + 3];
            float At(float[] m, int x, int y) => m[Mathf.Clamp(y, 0, h - 1) * w + Mathf.Clamp(x, 0, w - 1)];
            var median = new float[w * h];
            var window = new float[25];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (alpha[y * w + x] <= 0) continue; // the minimum below leaves it clear whatever the median says
                    var n = 0;
                    for (var v = -2; v <= 2; v++) for (var u = -2; u <= 2; u++) window[n++] = At(alpha, x + u, y + v);
                    Array.Sort(window);
                    median[y * w + x] = window[12];
                }
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (alpha[y * w + x] <= 0) continue;
                    var most = 0f;
                    for (var v = -1; v <= 1; v++) for (var u = -1; u <= 1; u++) most = Mathf.Max(most, At(median, x + u, y + v));
                    a[x, y, 3] = Mathf.Min(alpha[y * w + x], most);
                }
        }

        /// <summary>Runs of more than 35 rows (or columns) that hold something.</summary>
        static List<(int from, int to)> Bands(Picture a, bool columns, int from, int to)
        {
            var result = new List<(int, int)>();
            int length = columns ? a.W : a.H, start = -1;
            for (var i = 0; i <= length; i++)
            {
                var count = 0;
                if (i < length)
                    for (var j = from; j < to; j++)
                        if ((columns ? a[i, j, 3] : a[j, i, 3]) > 100) count++;
                if (count > 6) { if (start < 0) start = i; }
                else { if (start >= 0 && i - start > 35) result.Add((start, i)); start = -1; }
            }
            return result;
        }

        static Picture Sheet(string file) => Picture.Load(Path.Combine(SheetFolder, file));

        static void CutHardware()
        {
            var hardware = Cutout(Sheet("ui_filigree_hardware.png"), false);
            Despeckle(hardware);
            var rows = Bands(hardware, false, 0, hardware.W);
            if (rows.Count != 5) throw new InvalidDataException($"expected brackets, crest and two dividers, found {rows.Count} rows");
            var names = new[] { new[] { "corner_tl", "corner_tr" }, new[] { "corner_bl", "corner_br" }, new[] { "crest_wing" }, new[] { "divider_sword" }, new[] { "divider_knot" } };
            var heights = new[] { 128, 128, 96, 34, 34 };
            for (var r = 0; r < rows.Count; r++)
                for (var i = 0; i < names[r].Length; i++)
                {
                    var w = hardware.W / names[r].Length;
                    hardware.Crop(i * w, rows[r].from, (i + 1) * w, rows[r].to).Trim(55).ToHeight(heights[r]).Save($"{Art}/Sprites/{names[r][i]}.png");
                }
        }

        static void CutQuadrants(string sheet, string[] names, int[] heights)
        {
            var image = Sheet(sheet);
            int w = image.W / 2, h = image.H / 2;
            for (var i = 0; i < names.Length; i++)
            {
                int x = i % 2 * w, y = i / 2 * h;
                var glow = names[i] == "codex_eye_book" || names[i] == "ascension_circle";
                var art = Cutout(image.Crop(x, y, x + w, y + h), glow).Trim();
                art.ToHeight(Math.Min(heights[i], art.H)).Save($"{Art}/Sprites/{names[i]}.png");
            }
        }

        static Dictionary<string, Picture> CutDoll()
        {
            var cards = Cutout(Sheet("ui_paperdoll_slots.png"), false);
            var rects = new List<(int x0, int y0, int x1, int y1)>();
            foreach (var row in Bands(cards, false, 0, cards.W))
                foreach (var column in Bands(cards, true, row.from, row.to))
                    rects.Add((column.from, row.from, column.to, row.to));
            if (rects.Count != 10) throw new InvalidDataException($"expected ten paperdoll cards, found {rects.Count}");
            var doll = new Dictionary<string, Picture>();
            for (var i = 0; i < 10; i++)
            {
                var (x0, y0, x1, y1) = rects[i];
                var inset = Mathf.RoundToInt((x1 - x0) * 0.095f);
                var card = cards.Crop(x0 + inset, y0 + inset, x1 - inset, y1 - inset);
                for (var p = 0; p < card.P.Length; p += 4)
                {
                    var lum = card.P[p] * 0.2126f + card.P[p + 1] * 0.7152f + card.P[p + 2] * 0.0722f;
                    // fades out both white paper and any dark backplate left on a transparent export
                    card.P[p + 3] *= Mathf.Clamp01((247 - lum) / 35) * Mathf.Clamp01((lum - 28) / 42);
                }
                doll[DollSlots[i]] = card;
                card.Resize(96, 96).Save($"{Art}/SlotBacks/{DollSlots[i]}.png");
            }
            return doll;
        }

        /// <summary>An item picture on the dark slate the painted item cards use.</summary>
        static Picture OnSlate(Picture art, int size = 96)
        {
            var back = new Picture(size, size);
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var r = Mathf.Sqrt((x - size / 2f) * (x - size / 2f) + (y - size * 0.45f) * (y - size * 0.45f)) / size;
                    var k = Mathf.Clamp(1.25f - r * 1.5f, 0.35f, 1.2f);
                    back[x, y, 0] = 40 * k; back[x, y, 1] = 48 * k; back[x, y, 2] = 58 * k; back[x, y, 3] = 255;
                }
            var trimmed = art.Trim();
            var s = (float)(size - 12) / Math.Max(trimmed.W, trimmed.H);
            var small = trimmed.Resize(Math.Max(1, Mathf.RoundToInt(trimmed.W * s)), Math.Max(1, Mathf.RoundToInt(trimmed.H * s)));
            back.Over(small, (size - small.W) / 2, (size - small.H) / 2);
            return back;
        }

        static void CutPaintings(Dictionary<string, Picture> doll)
        {
            var made = new Dictionary<string, Picture>();
            foreach (var (file, names, inset) in new[] { ("ui_painted_abilities_1.png", Painted1, 0.095), ("ui_painted_abilities_2.png", Painted2, 0.115), ("ui_painted_items_and_spells.png", PaintedItems, 0.135) })
            {
                var paint = Sheet(file);
                for (var i = 0; i < names.Length; i++)
                {
                    int row = i / 4, col = i % 4;
                    made[names[i]] = paint.Crop((int)Math.Round((col + inset) * paint.W / 4), (int)Math.Round((row + inset) * paint.H / 4),
                        (int)Math.Round((col + 1 - inset) * paint.W / 4), (int)Math.Round((row + 1 - inset) * paint.H / 4)).Resize(96, 96);
                }
            }
            foreach (var slot in new[] { "cloak", "gloves", "belt" }) made[slot] = OnSlate(doll[slot]);
            foreach (var (name, from) in SamePainting) made[name] = made[from];
            foreach (var pair in made) pair.Value.Save($"{Art}/Painted/{pair.Key}.png");
        }

        // ---------------------------------------------------------------------------------------------------- renders

        static void Bake(TabletopAssets assets)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var materials = new TabletopMaterials(assets);
            // drawn at twice the size and filtered down: a preview camera cannot resolve a multisampled target
            var target = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var srgb = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                var camera = new GameObject("portrait camera").AddComponent<Camera>();
                SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
                camera.scene = scene;
                camera.cameraType = CameraType.Preview;
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 60;

                Light Sun(Color colour, float power, Vector3 from)
                {
                    var light = new GameObject("sun").AddComponent<Light>();
                    SceneManager.MoveGameObjectToScene(light.gameObject, scene);
                    light.type = LightType.Directional;
                    light.color = colour;
                    light.intensity = power;
                    light.transform.rotation = Quaternion.LookRotation(-from);
                    return light;
                }
                var key = Sun(Coords.Hex(0xffdda5), 1.5f, new Vector3(-3, 4, 4));
                var cyan = Sun(Coords.Hex(0x7fdfff), 1.6f, new Vector3(3, 2.4f, -3.2f));
                var orange = Sun(Coords.Hex(0xff984f), 1.2f, new Vector3(-2.4f, 2, -4));
                var fill = Sun(Coords.Hex(0xfff1dd), 0.6f, new Vector3(0.5f, 1.2f, 5));

                Picture Shoot()
                {
                    camera.targetTexture = target;
                    camera.Render();
                    camera.Render();
                    camera.targetTexture = null;
                    Graphics.Blit(target, srgb);
                    var previous = RenderTexture.active;
                    RenderTexture.active = srgb;
                    var texture = new Texture2D(256, 256, TextureFormat.RGBA32, false);
                    texture.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                    texture.Apply();
                    RenderTexture.active = previous;
                    var picture = Picture.From(texture);
                    Object.DestroyImmediate(texture);
                    return picture;
                }

                foreach (var (name, entity) in Sitters())
                {
                    var token = new TokenView(null, assets.catalog, materials, entity);
                    SceneManager.MoveGameObjectToScene(token.Root.gameObject, scene);
                    token.Root.rotation = Quaternion.Euler(0, -18, 0);
                    foreach (Transform child in token.Root) if (child.name == "Ring" || child.name == "Selection") child.gameObject.SetActive(false);
                    Pose(token.Root);
                    var bounds = BoundsOf(token.Root);
                    var head = token.Root.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name.EndsWith("head", StringComparison.OrdinalIgnoreCase) || t.name.EndsWith("head_joint", StringComparison.OrdinalIgnoreCase));
                    var height = bounds.size.y;
                    var focus = head != null ? head.position : bounds.center;
                    var size = head != null ? height * 0.39f : Mathf.Max(height, bounds.size.x, bounds.size.z) * 1.12f;
                    if (head != null) focus.y += size * 0.04f;
                    camera.orthographicSize = size / 2;
                    camera.transform.position = focus + new Vector3(0, 0.6f, 10);
                    camera.transform.LookAt(focus);
                    Shoot().Resize(128, 128).Save($"{Art}/Portraits/{name}.png");
                    token.Dispose();
                }

                // weapons and shields have no painting: the bag shows the same meshes the board puts in a hero's hand
                key.intensity = 2; cyan.intensity = 1.2f; orange.intensity = 0.8f; fill.intensity = 1;
                foreach (var (name, mesh) in ItemRenders)
                {
                    var pivot = new GameObject("item");
                    SceneManager.MoveGameObjectToScene(pivot, scene);
                    var model = Object.Instantiate(assets.catalog.Get(mesh).prefab, pivot.transform);
                    model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    var bounds = BoundsOf(pivot.transform);
                    // the longest axis stands upright, the thinnest faces the camera
                    var sizes = bounds.size;
                    var axes = new[] { (sizes.x, Vector3.right), (sizes.y, Vector3.up), (sizes.z, Vector3.forward) }.OrderByDescending(a => a.Item1).ToArray();
                    model.transform.rotation = Quaternion.Inverse(Quaternion.LookRotation(axes[2].Item2, axes[0].Item2));
                    if (name != "shield") pivot.transform.rotation = Quaternion.Euler(0, 20, -45);
                    else pivot.transform.rotation = Quaternion.Euler(0, 160, 0);
                    if (name != "shield" && name != "dagger") model.transform.localScale = Vector3.Scale(model.transform.localScale, Thicken(axes[0].Item2));
                    bounds = BoundsOf(pivot.transform);
                    camera.orthographicSize = Mathf.Max(bounds.size.x, bounds.size.y) / 1.9f;
                    camera.transform.position = bounds.center + new Vector3(0, 0, 10);
                    camera.transform.LookAt(bounds.center);
                    OnSlate(Shoot()).Save($"{Art}/Painted/{name}.png");
                    Object.DestroyImmediate(pivot);
                }
                camera.targetTexture = null;
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = async;
                EditorSceneManager.ClosePreviewScene(scene);
                target.Release(); srgb.Release();
                materials.Dispose();
            }
        }

        /// <summary>Long arms read as hairlines in a small cell, so they are drawn thicker.</summary>
        static Vector3 Thicken(Vector3 along) => along == Vector3.right ? new Vector3(1, 1.7f, 1.7f) : along == Vector3.up ? new Vector3(1.7f, 1, 1.7f) : new Vector3(1.7f, 1.7f, 1);

        static IEnumerable<(string, Entity)> Sitters()
        {
            var at = new Tile(0, 0);
            Entity Armed(Entity e)
            {
                if (e.gear == null && e.equipped != null) e.gear = Aetherfall.Engine.Equipment.GearFor(e.equipped);
                e.faction = "neutral";
                return e;
            }
            foreach (var cls in new[] { "fighter", "rogue", "cleric", "wizard" }) yield return (cls, Armed(Creatures.Hero(cls, at, 1)));
            // saves from before the party builder may still hold a hired healer or blade
            foreach (var cls in new[] { "cleric", "fighter" })
            {
                var e = Armed(Creatures.Hero(cls, at, 1, "hireling"));
                if (cls == "fighter") e.light = null;
                yield return ("hire_" + e.asset, e);
            }
            foreach (var kind in new[] { "bone_thrall", "crypt_longbowman", "ossuary_shield_guard", "cult_initiate", "cult_cinder_priest", "cistern_ooze", "treasure_mimic", "poltergeist_blade_swarm", "gloom_wisp_lantern", "vaelen_ashcrown" })
            {
                var e = Armed(Creatures.Enemy(kind, kind, at));
                e.disguised = false;
                yield return (kind, e);
            }
        }

        static void Pose(Transform root)
        {
            var animator = root.GetComponentInChildren<Animator>();
            if (animator == null || animator.runtimeAnimatorController == null) return;
            var idle = animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c.name.IndexOf("idle", StringComparison.OrdinalIgnoreCase) >= 0);
            if (idle != null) idle.SampleAnimation(animator.gameObject, 0.12f);
        }

        static Bounds BoundsOf(Transform root)
        {
            var bounds = new Bounds();
            var first = true;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                var b = r.bounds;
                if (r is SkinnedMeshRenderer skin)
                {
                    var mesh = new Mesh();
                    skin.BakeMesh(mesh, true);
                    b = GeometryUtility.CalculateBounds(mesh.vertices, skin.transform.localToWorldMatrix);
                    Object.DestroyImmediate(mesh);
                }
                if (first) { bounds = b; first = false; }
                else bounds.Encapsulate(b);
            }
            return bounds;
        }

        // ---------------------------------------------------------------------------------------------------- import

        static Dictionary<string, Vector4> Borders()
        {
            var borders = new Dictionary<string, Vector4>(StringComparer.Ordinal);
            foreach (var line in File.ReadAllLines(Art + "/Frames/nine.txt"))
            {
                var p = line.Split(' ');
                if (p.Length != 5) continue;
                // the table is top right bottom left; a sprite border is left bottom right top
                borders[p[0]] = new Vector4(int.Parse(p[4]), int.Parse(p[3]), int.Parse(p[2]), int.Parse(p[1]));
            }
            return borders;
        }

        static readonly (string folder, string group)[] Groups =
        {
            ("Frames", "frame"), ("Sprites", "sprite"), ("Glyphs", "icon"), ("Painted", "icon"), ("Portraits", "portrait"), ("SlotBacks", "slot"),
        };

        static void ImportSprites()
        {
            var borders = Borders();
            foreach (var (folder, _) in Groups)
                foreach (var file in Directory.GetFiles($"{Art}/{folder}", "*.png"))
                {
                    var path = file.Replace('\\', '/');
                    var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                    var name = Path.GetFileNameWithoutExtension(path);
                    var settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    settings.textureType = TextureImporterType.Sprite;
                    settings.spriteMode = (int)SpriteImportMode.Single;
                    settings.spriteMeshType = SpriteMeshType.FullRect;
                    settings.spritePixelsPerUnit = 100;
                    settings.spriteBorder = folder == "Frames" && borders.TryGetValue(name, out var border) ? border : Vector4.zero;
                    settings.mipmapEnabled = false;
                    settings.alphaIsTransparency = true;
                    settings.npotScale = TextureImporterNPOTScale.None;
                    settings.wrapMode = name.StartsWith("tile_") ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                    settings.filterMode = FilterMode.Bilinear;
                    importer.SetTextureSettings(settings);
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.maxTextureSize = 2048;
                    importer.SaveAndReimport();
                }
        }

        static void WriteCatalog()
        {
            var kit = new StringBuilder("/* GENERATED by AetherfallUiAssetBuilder: one class per forged 9-slice. The art is drawn at twice its size. */\n");
            foreach (var name in Borders().Keys.OrderBy(n => n, StringComparer.Ordinal))
                if (File.Exists($"{Art}/Frames/{name}.png"))
                    kit.Append($".n-{name} {{ background-image: url(\"/{Art}/Frames/{name}.png\"); -unity-slice-scale: 0.5px; }}\n");
            File.WriteAllText(Root + "/Kit.uss", kit.ToString());
            var theme = Root + "/AetherfallTheme.tss";
            if (!File.Exists(theme)) File.WriteAllText(theme, "@import url(\"unity-theme://default\");\n");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(Root + "/HudPanel.asset");
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, Root + "/HudPanel.asset");
            }
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(theme);
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            panel.scale = 1;
            panel.sortingOrder = 10;
            var atlas = panel.dynamicAtlasSettings;
            atlas.maxSubTextureSize = 256;
            panel.dynamicAtlasSettings = atlas;
            EditorUtility.SetDirty(panel);

            var assets = AssetDatabase.LoadAssetAtPath<UiAssets>(AssetsPath);
            if (assets == null)
            {
                assets = ScriptableObject.CreateInstance<UiAssets>();
                AssetDatabase.CreateAsset(assets, AssetsPath);
            }
            assets.panel = panel;
            assets.root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "/HudRoot.uxml");
            assets.kit = AssetDatabase.LoadAssetAtPath<StyleSheet>(Root + "/Kit.uss");
            assets.styles = AssetDatabase.LoadAssetAtPath<StyleSheet>(Root + "/HudStyles.uss");
            if (assets.root == null || assets.kit == null || assets.styles == null) throw new InvalidOperationException("HudRoot.uxml, Kit.uss or HudStyles.uss is missing");
            assets.sprites.Clear();
            foreach (var (folder, group) in Groups)
                foreach (var file in Directory.GetFiles($"{Art}/{folder}", "*.png").OrderBy(f => f, StringComparer.Ordinal))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(file.Replace('\\', '/'));
                    assets.sprites.Add(new NamedSprite { key = group + "/" + name, sprite = sprite });
                    if (folder == "Painted") assets.sprites.Add(new NamedSprite { key = "painted/" + name, sprite = sprite });
                }
            EditorUtility.SetDirty(assets);
        }
    }
}
