// Everything drawn on the floor to explain a move before it is made: the tape-measure ruler and its distance pill, the
// reach outline, spell rings, vision cones, target reticles, and the short-lived numbers over heads.
using System;
using System.Collections.Generic;
using Aetherfall.Engine;
using UnityEngine;
using UnityEngine.Rendering;
using Resources = UnityEngine.Resources;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    public sealed class TabletopOverlays : MonoBehaviour
    {
        public const int Ink = 0x120c08, Gold = 0xf5d284, Crimson = 0xe05a4a, Amber = 0xffa020;
        const int ReachBlue = 0x6fb0ff, BrightRed = 0xe63b24, HalfOrange = 0xf09224;
        const int MaxGpuCones = 32, ConeRadialBins = 64, ConeAngularBins = 72;

        static readonly int OverlayOnId = Shader.PropertyToID("_AetherOverlayOn");
        static readonly int ConeMapId = Shader.PropertyToID("_AetherConeMap");
        static readonly int ConeCountId = Shader.PropertyToID("_AetherConeCount");
        static readonly int ConeTimeId = Shader.PropertyToID("_AetherConeTime");
        static readonly int ConePosId = Shader.PropertyToID("_AetherConePos");
        static readonly int ConeMetaId = Shader.PropertyToID("_AetherConeMeta");
        static readonly int HoverRingId = Shader.PropertyToID("_AetherHoverRing");
        static readonly int GoalRingId = Shader.PropertyToID("_AetherGoalRing");
        static readonly int BlastRingId = Shader.PropertyToID("_AetherBlastRing");
        static readonly int BlastColorId = Shader.PropertyToID("_AetherBlastColor");

        Texture2D coneTex;
        byte[] conePixels;
        readonly Vector4[] gpuConePos = new Vector4[MaxGpuCones];
        readonly Vector4[] gpuConeMeta = new Vector4[MaxGpuCones];

        /// <summary>One watcher's sight, from where its miniature stands right now.</summary>
        public struct Cone { public Vector3 at; public SightFan fan; public bool wary; public float emphasis; }

        sealed class Label
        {
            public GameObject root;
            public TextMesh text;
            public Shapes back;
            public float age, life;
            public Vector3 from;
        }

        TabletopMaterials materials;
        Font font;
        Material glyphs;
        Material labelBack;
        readonly Dictionary<string, Shapes> layers = new Dictionary<string, Shapes>(StringComparer.Ordinal);
        readonly List<Label> floaters = new List<Label>();
        readonly Stack<Label> labelPool = new Stack<Label>();
        readonly List<Vector3> pathPoints = new List<Vector3>(64);
        readonly List<Vector3> trimmedPoints = new List<Vector3>(64);
        readonly List<Vector3> liftedPoints = new List<Vector3>(64);
        Func<float, float, float> groundAt;
        Label pill, warn;
        public string WarningText => warn != null && warn.root.activeSelf ? warn.text.text : null;

        public int ConeCount { get; private set; }
        public int TargetCount { get; private set; }
        public string PillText => pill != null && pill.root.activeSelf ? pill.text.text : null;
        public Tile? Goal { get; private set; }
        public Tile? Stop { get; private set; }
        public bool ReachShown => layers["reach"].Vertices > 0;
        public bool PathShown => layers["path"].Vertices > 0;
        public int AreaCells { get; private set; }

        public void Setup(TabletopMaterials value)
        {
            materials = value;
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            glyphs = new Material(materials.OnTop) { name = "Glyphs", renderQueue = 3110 };
            labelBack = new Material(materials.OnTop) { name = "LabelBack", renderQueue = 3105 };
            var order = 0;
            foreach (var name in new[] { "surfaces", "cones", "coneRims", "hazard", "area", "blast", "reach", "path", "parley", "hover", "goal", "targets", "threats", "ghost", "ping" })
            {
                var shapes = new Shapes();
                layers[name] = shapes;
                shapes.Show(name, transform, name == "area" ? materials.Additive : materials.Overlay, order++);
            }
            pill = NewLabel("Pill", 1);
            pill.root.SetActive(false);
            warn = NewLabel("Warning", 1.15f);
            warn.root.SetActive(false);

            coneTex = new Texture2D(ConeRadialBins, MaxGpuCones * ConeAngularBins, TextureFormat.RGBA32, false, true)
            {
                name = "Vision cone polar shadowmap",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            conePixels = new byte[ConeRadialBins * MaxGpuCones * ConeAngularBins * 4];
            Shader.SetGlobalTexture(ConeMapId, coneTex);
            ResetGpuOverlays();
            Shader.SetGlobalFloat(OverlayOnId, 1f);
        }

        static void ResetGpuOverlays()
        {
            Shader.SetGlobalFloat(ConeCountId, 0f);
            Shader.SetGlobalVector(HoverRingId, Vector4.zero);
            Shader.SetGlobalVector(GoalRingId, Vector4.zero);
            Shader.SetGlobalVector(BlastRingId, Vector4.zero);
            Shader.SetGlobalVector(BlastColorId, Vector4.zero);
        }

        public void SetGround(Func<float, float, float> ground)
        {
            groundAt = ground;
            foreach (var s in layers.Values) s.Ground = ground;
        }

        Vector3 Grounded(Vector3 p) => groundAt != null ? new Vector3(p.x, groundAt(p.x, p.z) + p.y, p.z) : p;

        Shapes Layer(string name)
        {
            var s = layers[name];
            s.Drape = true;
            s.Clear();
            return s;
        }

        static Vector3 At(Tile p, float height = 0.04f) => Coords.World(p, height);

        // ---------------------------------------------------------------- reach, rings, areas

        /// <summary>The edge of the ground this turn's movement can reach, as segments [x0, y0, x1, y1, ...].</summary>
        public void ShowReach(IReadOnlyList<double> segments)
        {
            var s = Layer("reach");
            if (segments != null)
                for (var i = 0; i + 3 < segments.Count; i += 4)
                {
                    Vector3 a = At(new Tile(segments[i], segments[i + 1]), 0.035f), b = At(new Tile(segments[i + 2], segments[i + 3]), 0.035f);
                    s.Line(a, b, 0.26f, Coords.Hex(ReachBlue, 0.16f));
                    s.Line(a + Vector3.up * 0.005f, b + Vector3.up * 0.005f, 0.07f, Coords.Hex(ReachBlue, 0.85f));
                }
            s.Apply();
        }

        /// <summary>The ring under the pointer (projected on the GPU depth buffer).</summary>
        public void ShowHover(Vector3? at, bool hostile = false)
        {
            Layer("hover").Apply();
            Shader.SetGlobalVector(HoverRingId, at != null ? new Vector4(at.Value.x, at.Value.z, 0.6f, hostile ? 1f : 0f) : Vector4.zero);
        }

        public int ThreatCount { get; private set; }

        /// <summary>Who would get a free swing on the walk being considered, and where the hero slips out of each one's reach.</summary>
        public void ShowThreats(IEnumerable<(Vector3 foe, Vector3 at)> threats)
        {
            var s = Layer("threats");
            var n = 0;
            if (threats != null)
                foreach (var (foe, at) in threats)
                {
                    n++;
                    var red = Coords.Hex(BrightRed, 0.95f);
                    var f = new Vector3(foe.x, 0.085f, foe.z);
                    var p = new Vector3(at.x, 0.09f, at.z);
                    s.Ring(f, 1.04f, 1.2f, red);
                    s.Line(f + (p - f).normalized * 1.2f, p, 0.07f, red);
                    var a = new Vector3(0.24f, 0, 0.24f);
                    var b = new Vector3(0.24f, 0, -0.24f);
                    s.Ring(p, 0.36f, 0.47f, red);
                    s.Line(p - a, p + a, 0.11f, red);
                    s.Line(p - b, p + b, 0.11f, red);
                }
            ThreatCount = n;
            s.Apply();
            // the words sit on top of the distance, where the player is looking
            var shown = n > 0 && pill.root.activeSelf;
            if (shown)
            {
                Write(warn, "Opportunity attack!", Coords.Hex(0xff6a52));
                warn.from = pill.from + Vector3.up * 0.8f;
                warn.root.transform.position = warn.from;
            }
            warn.root.SetActive(shown);
        }

        /// <summary>Where the walk in progress will end (projected on the GPU depth buffer).</summary>
        public void ShowGoal(Tile? goal)
        {
            Goal = goal;
            Layer("goal").Apply();
            if (goal != null)
            {
                var at = At(goal.Value, 0.06f);
                Shader.SetGlobalVector(GoalRingId, new Vector4(at.x, at.z, 0.52f, 0f));
            }
            else Shader.SetGlobalVector(GoalRingId, Vector4.zero);
        }

        public void ShowTargets(IEnumerable<(Vector3 at, Tone tone)> targets)
        {
            var s = Layer("targets");
            var n = 0;
            foreach (var (at, tone) in targets)
            {
                n++;
                var c = TabletopMaterials.Colour(tone); c.a = 0.95f;
                var p = new Vector3(at.x, 0.07f, at.z);
                s.Ring(p, 0.9f, 1.0f, c);
                for (var i = 0; i < 4; i++) { var d = Shapes.Heading(i * Mathf.PI / 2 + Mathf.PI / 4); s.Line(p + d * 1.05f, p + d * 1.32f, 0.12f, c); }
            }
            TargetCount = n;
            s.Apply();
        }

        /// <summary>A round blast exactly as big as its rule: a crisp ring and a soft disc (projected on the GPU depth buffer).</summary>
        public void ShowBlast(Tile? at, double radiusTiles = 0, int colour = 0xb68cff)
        {
            Layer("blast").Apply();
            if (at != null && radiusTiles > 0)
            {
                var p = At(at.Value, 0.05f);
                var r = (float)radiusTiles * Coords.Tile;
                var lin = Coords.Hex(colour, 1f).linear;
                Shader.SetGlobalVector(BlastRingId, new Vector4(p.x, p.z, r, 0f));
                Shader.SetGlobalVector(BlastColorId, new Vector4(lin.r, lin.g, lin.b, 1f));
            }
            else
            {
                Shader.SetGlobalVector(BlastRingId, Vector4.zero);
                Shader.SetGlobalVector(BlastColorId, Vector4.zero);
            }
        }

        public void ShowArea(IEnumerable<Tile> cells, int colour = 0xb68cff)
        {
            var s = Layer("area");
            var n = 0;
            if (cells != null) foreach (var t in cells) { s.Square(At(t, 0.03f), 1.86f, Coords.Hex(colour, 0.22f)); n++; }
            AreaCells = n;
            s.Apply();
        }

        /// <summary>Stripes over the tiles of traps the party has found.</summary>
        public void ShowHazards(IEnumerable<Tile> tiles)
        {
            var s = Layer("hazard");
            foreach (var t in tiles)
            {
                var p = At(t, 0.03f);
                for (var i = -2; i <= 2; i++)
                {
                    var off = i * 0.36f;
                    var a = p + new Vector3(Mathf.Max(-0.9f, off - 0.9f), 0, Mathf.Max(-0.9f, -off - 0.9f));
                    var b = p + new Vector3(Mathf.Min(0.9f, off + 0.9f), 0, Mathf.Min(0.9f, -off + 0.9f));
                    s.Line(a, b, 0.09f, Coords.Hex(Amber, 0.55f));
                }
                for (var side = 0; side < 4; side++)
                {
                    Vector3 u = Shapes.Heading(side * Mathf.PI / 2), v = Shapes.Heading((side + 1) * Mathf.PI / 2);
                    s.Line(p + (u - v) * 0.92f, p + (u + v) * 0.92f, 0.06f, Coords.Hex(Amber, 0.8f));
                }
            }
            s.Apply();
        }

        public void ShowParley(Vector3? at)
        {
            var s = Layer("parley");
            if (at != null)
            {
                var flat = new Vector3(at.Value.x, 0.045f, at.Value.z);
                for (var i = 0; i < 12; i++) s.Ring(flat, 1.05f, 1.15f, Coords.Hex(Gold, 0.8f), 4, i * Mathf.PI / 6, Mathf.PI / 9);
            }
            s.Apply();
        }

        /// <summary>Water, grease, ice, oil and smoke lying on the floor. Fire is drawn by the lighting.</summary>
        public void ShowSurfaces(EngineState state, Func<double, double, bool> explored)
        {
            var s = Layer("surfaces");
            // out of doors a creek is modelled as water, so it needs no marker of its own
            var modelled = Aetherfall.Data.Zones.IsOutdoor(state);
            foreach (var kv in state.surfaces)
            {
                var t = Str.ParseKey(kv.Key);
                if (!explored(t.x, t.y)) continue;
                if (modelled && kv.Value.kind == "water" && Aetherfall.Engine.Grid.CellAt(state.grid, t) == CellKind.Water) continue;
                int colour; float alpha;
                switch (kv.Value.kind)
                {
                    case "water": colour = 0x3a78a8; alpha = 0.34f; break;
                    case "ice": colour = 0xbfe8ff; alpha = 0.4f; break;
                    case "grease": colour = 0x8a7a30; alpha = 0.42f; break;
                    case "oil": colour = 0x281c30; alpha = 0.6f; break;
                    case "electrified": colour = 0x6fe0ff; alpha = 0.45f; break;
                    case "fire": colour = 0xff6a2a; alpha = 0.25f; break;
                    default: colour = 0x807468; alpha = 0.3f; break;
                }
                s.Disc(At(t, 0.02f), 1.05f, Coords.Hex(colour, alpha), 20);
            }
            foreach (var kv in state.clouds)
            {
                var t = Str.ParseKey(kv.Key);
                if (explored(t.x, t.y)) for (var h = 0; h < 3; h++) s.Disc(At(t, 0.5f + h * 0.45f), 1.1f - h * 0.15f, Coords.Hex(0x9aa0aa, 0.2f), 20);
            }
            s.Apply();
        }

        // ---------------------------------------------------------------- vision

        public void ShowCones(IReadOnlyList<Cone> cones, float time)
        {
            ConeCount = cones.Count;
            Shader.SetGlobalFloat(ConeTimeId, time);
            int count = Mathf.Min(cones.Count, MaxGpuCones);
            if (count == 0 || coneTex == null)
            {
                Shader.SetGlobalFloat(ConeCountId, 0f);
                return;
            }

            int activeBytes = count * ConeAngularBins * ConeRadialBins * 4;
            Array.Clear(conePixels, 0, activeBytes);

            for (int c = 0; c < count; c++)
            {
                var cone = cones[c];
                var fan = cone.fan;
                var rays = fan.rays;
                var runs = fan.runs;
                float reachTiles = Mathf.Max(0.5f, (float)fan.reach);
                float reachMetres = reachTiles * Coords.Tile;
                int rayCount = rays.Count;
                float firstAng = rayCount > 0 ? (float)rays[0] : 0f;
                float lastAng = rayCount > 0 ? (float)rays[rayCount - 1] : 0f;
                float midAng = 0.5f * (firstAng + lastAng);
                float halfAng = Mathf.Max(0.01f, 0.5f * Mathf.Abs(lastAng - firstAng));

                gpuConePos[c] = new Vector4(cone.at.x, cone.at.y, cone.at.z, reachMetres);
                gpuConeMeta[c] = new Vector4(midAng, halfAng, cone.wary ? 1f : 0f, cone.emphasis);

                if (rayCount == 0) continue;
                int baseRow = c * ConeAngularBins;
                for (int a = 0; a < ConeAngularBins; a++)
                {
                    float uA = ConeAngularBins > 1 ? (float)a / (ConeAngularBins - 1) : 0f;
                    int rayIdx = Mathf.Clamp(Mathf.RoundToInt(uA * (rayCount - 1)), 0, rayCount - 1);
                    var segs = runs[rayIdx];
                    if (segs.Count == 0) continue;
                    int rowOffset = (baseRow + a) * ConeRadialBins * 4;
                    for (int s = 0; s < segs.Count; s++)
                    {
                        var run = segs[s];
                        int r0 = Mathf.Clamp(Mathf.FloorToInt((float)(run.from / reachTiles) * (ConeRadialBins - 1)), 0, ConeRadialBins - 1);
                        int r1 = Mathf.Clamp(Mathf.CeilToInt((float)(run.to / reachTiles) * (ConeRadialBins - 1)), 0, ConeRadialBins - 1);
                        byte brightVal = run.kind == "bright" ? (byte)255 : (byte)0;
                        for (int r = r0; r <= r1; r++)
                        {
                            double dist = (double)r / (ConeRadialBins - 1) * reachTiles;
                            if (dist + 0.08 < run.from || dist - 0.08 > run.to) continue;
                            int px = rowOffset + r * 4;
                            if (brightVal > conePixels[px]) conePixels[px] = brightVal;
                            conePixels[px + 1] = 255;
                        }
                    }
                }
            }

            coneTex.SetPixelData(conePixels, 0);
            coneTex.Apply(false, false);
            Shader.SetGlobalTexture(ConeMapId, coneTex);
            Shader.SetGlobalVectorArray(ConePosId, gpuConePos);
            Shader.SetGlobalVectorArray(ConeMetaId, gpuConeMeta);
            Shader.SetGlobalFloat(ConeCountId, count);
        }

        public void TickConePulse(float time) => Shader.SetGlobalFloat(ConeTimeId, time);

        // ---------------------------------------------------------------- the ruler

        /// <summary>
        /// The tape measure from the hero's feet to the spot pointed at, notched every five feet. route: engine positions after
        /// the start. stop: where this turn's movement gives out. danger: where the party would first be noticed.
        /// </summary>
        public void ShowPath(Tile from, IReadOnlyList<Tile> route, double feet, double? leftFeet, Tile? stop = null, Tile? danger = null, string dangerKind = null)
        {
            var s = Layer("path");
            Stop = null;
            if (route == null || route.Count == 0) { s.Apply(); HidePill(); return; }
            var tooFar = leftFeet != null && feet > leftFeet.Value + 0.01;
            var colour = Coords.Hex(tooFar ? Crimson : Gold, 0.95f);
            pathPoints.Clear();
            pathPoints.Add(At(from));
            for (int i = 0; i < route.Count; i++) pathPoints.Add(At(route[i]));
            Skip(pathPoints, 0.8f, trimmedPoints);
            s.Path(trimmedPoints, 0.3f, Coords.Hex(Ink, 0.75f));
            liftedPoints.Clear();
            for (int i = 0; i < trimmedPoints.Count; i++) liftedPoints.Add(trimmedPoints[i] + Vector3.up * 0.008f);
            s.Path(liftedPoints, 0.15f, colour);
            // a notch every five feet (one tile, two metres), counted from the hero
            float walked = 0, next = Coords.Tile;
            for (var i = 0; i + 1 < pathPoints.Count; i++)
            {
                Vector3 a = pathPoints[i], b = pathPoints[i + 1];
                var length = Vector3.Distance(a, b);
                while (length > 1e-4f && next <= walked + length + 1e-4f)
                {
                    var p = Vector3.Lerp(a, b, (next - walked) / length) + Vector3.up * 0.012f;
                    var side = Vector3.Cross(Vector3.up, (b - a).normalized) * 0.24f;
                    s.Line(p - side, p + side, 0.14f, Coords.Hex(Ink, 0.9f));
                    s.Line(p - side * 0.8f, p + side * 0.8f, 0.06f, colour);
                    next += Coords.Tile;
                }
                walked += length;
            }
            if (stop != null)
            {
                Stop = stop;
                var p = At(stop.Value, 0.065f);
                s.Ring(p, 0.34f, 0.5f, Coords.Hex(Ink, 0.85f));
                s.Ring(p + Vector3.up * 0.005f, 0.37f, 0.46f, Coords.Hex(Gold, 1));
            }
            if (danger != null)
            {
                var p = At(danger.Value, 0.08f);
                s.Disc(p, 0.34f, Coords.Hex(Ink, 0.9f));
                s.Ring(p + Vector3.up * 0.004f, 0.3f, 0.4f, Coords.Hex(dangerKind == "spotted" ? Crimson : Amber, 1));
            }
            s.Apply();

            var text = leftFeet != null ? $"{feet:0} / {leftFeet.Value:0} ft" : $"{feet:0} ft";
            if (danger != null) text += dangerKind == "spotted" ? "  (seen)" : dangerKind == "heard" ? "  (heard)" : "  (?)";
            Write(pill, text, tooFar ? Coords.Hex(0xff9a8a) : Coords.Hex(0xfbe9c0));
            pill.from = Grounded(pathPoints[pathPoints.Count - 1]) + Vector3.up * 1.1f;
            pill.root.transform.position = pill.from;
            pill.root.SetActive(true);
        }

        /// <summary>The arc a jump would fly and the ring it would land in, with its length.</summary>
        public void ShowArc(Tile from, Tile to, bool ok, string text)
        {
            var s = Layer("path");
            Stop = null;
            var colour = Coords.Hex(ok ? Gold : Crimson, 0.95f);
            Vector3 a = Grounded(At(from)), b = Grounded(At(to));
            var flat = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
            var height = 0.65f + flat * 0.22f + Mathf.Max(0f, b.y - a.y) * 0.25f;
            pathPoints.Clear();
            for (var i = 0; i <= 24; i++)
            {
                var k = i / 24f;
                pathPoints.Add(Vector3.Lerp(a, b, k) + Vector3.up * (height * 4 * k * (1 - k)));
            }
            s.Drape = false;
            s.Path(pathPoints, 0.14f, colour);
            s.Drape = true;
            s.Ring(At(to, 0.065f), 0.34f, 0.5f, Coords.Hex(Ink, 0.85f));
            s.Ring(At(to, 0.07f), 0.37f, 0.46f, colour);
            s.Apply();
            Write(pill, text, ok ? Coords.Hex(0xfbe9c0) : Coords.Hex(0xff9a8a));
            pill.from = b + Vector3.up * 1.1f;
            pill.root.transform.position = pill.from;
            pill.root.SetActive(true);
        }

        public void HidePath()
        {
            Layer("path").Apply();
            Stop = null;
            HidePill();
        }

        void HidePill() => pill.root.SetActive(false);

        /// <summary>The path with its first stretch left off, so the tape does not start under the hero's feet.</summary>
        static void Skip(List<Vector3> points, float distance, List<Vector3> output)
        {
            output.Clear();
            var left = distance;
            for (var i = 0; i + 1 < points.Count; i++)
            {
                var length = Vector3.Distance(points[i], points[i + 1]);
                if (output.Count == 0)
                {
                    if (length <= left) { left -= length; continue; }
                    output.Add(Vector3.Lerp(points[i], points[i + 1], left / length));
                }
                output.Add(points[i + 1]);
            }
        }

        // ---------------------------------------------------------------- words

        Label NewLabel(string name, float size)
        {
            var root = new GameObject(name);
            root.transform.SetParent(transform, false);
            var back = new Shapes();
            back.Show("back", root.transform, labelBack);
            var go = new GameObject("text", typeof(MeshRenderer), typeof(TextMesh));
            go.transform.SetParent(root.transform, false);
            var text = go.GetComponent<TextMesh>();
            text.font = font; text.fontSize = 56; text.characterSize = 0.05f * size;
            text.anchor = TextAnchor.MiddleCenter; text.alignment = TextAlignment.Center;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = glyphs; renderer.shadowCastingMode = ShadowCastingMode.Off;
            return new Label { root = root, text = text, back = back };
        }

        Label AcquireLabel(string name, float size)
        {
            if (labelPool.Count > 0)
            {
                var l = labelPool.Pop();
                l.root.name = name;
                l.text.characterSize = 0.05f * size;
                l.age = 0f;
                l.life = 0f;
                l.root.SetActive(true);
                return l;
            }
            return NewLabel(name, size);
        }

        void RecycleLabel(Label l)
        {
            if (l == null) return;
            l.root.SetActive(false);
            labelPool.Push(l);
        }

        void Write(Label label, string value, Color colour)
        {
            label.text.text = value;
            label.text.color = colour;
            font.RequestCharactersInTexture(value, label.text.fontSize);
            glyphs.mainTexture = font.material.mainTexture;
            var width = value.Length * label.text.characterSize * 2.75f + 0.16f;
            var height = label.text.characterSize * 6.6f;
            label.back.Clear();
            var w = width / 2; var h = height / 2;
            label.back.Quad(new Vector3(-w, -h, 0.001f), new Vector3(-w, h, 0.001f), new Vector3(w, h, 0.001f), new Vector3(w, -h, 0.001f), Coords.Hex(Ink, 0.82f));
            label.back.Apply();
        }

        /// <summary>A few words that rise and fade: damage, a condition, the name of a spell.</summary>
        public void Float(string value, Vector3 at, Color colour, float size = 1.1f)
        {
            var label = AcquireLabel("Floater", size);
            Write(label, value, colour);
            label.from = at + Vector3.up * 2.1f;
            label.root.transform.position = label.from;
            label.life = 1.6f;
            floaters.Add(label);
        }

        // ---------------------------------------------------------------- the rest of the table

        sealed class PingMark { public Vector3 at; public Color colour; public float age; }
        readonly List<PingMark> pings = new List<PingMark>();
        readonly List<Label> ghostNames = new List<Label>();
        public const float PingSeconds = 4;
        public int PingCount => pings.Count;
        public int GhostCount { get; private set; }

        /// <summary>What the other players are thinking of doing: dashed routes, the areas under their spells, their names.</summary>
        public void ShowGhosts(IReadOnlyList<Ghost> ghosts)
        {
            var s = Layer("ghost");
            foreach (var label in ghostNames) RecycleLabel(label);
            ghostNames.Clear();
            GhostCount = ghosts?.Count ?? 0;
            if (ghosts != null)
                foreach (var g in ghosts)
                {
                    var c = g.colour; c.a = 0.7f;
                    Vector3? end = null;
                    if (g.tiles != null)
                        foreach (var t in g.tiles) { s.Square(At(t, 0.045f), 1.7f, new Color(c.r, c.g, c.b, 0.16f)); end = At(t, 0.06f); }
                    if (g.path != null && g.path.Count > 1)
                    {
                        for (var i = 0; i + 1 < g.path.Count; i++)
                        {
                            Vector3 a = At(g.path[i], 0.05f), b = At(g.path[i + 1], 0.05f);
                            var length = Vector3.Distance(a, b);
                            for (var d = 0f; d < length; d += 0.7f) s.Line(Vector3.Lerp(a, b, d / length), Vector3.Lerp(a, b, Mathf.Min(length, d + 0.4f) / length), 0.09f, c);
                        }
                        end = At(g.path[g.path.Count - 1], 0.06f);
                        s.Ring(end.Value, 0.36f, 0.46f, c);
                    }
                    if (end == null || string.IsNullOrEmpty(g.name)) continue;
                    var label = AcquireLabel("Ghost name", 0.7f);
                    Write(label, g.name, g.colour);
                    label.from = Grounded(end.Value) + Vector3.up * 0.8f;
                    label.root.transform.position = label.from;
                    ghostNames.Add(label);
                }
            s.Apply();
        }

        /// <summary>A mark everyone can see for a few seconds.</summary>
        public void Ping(Vector3 at, Color colour, string words)
        {
            pings.Add(new PingMark { at = at, colour = colour });
            Float(words, at, colour);
        }

        void TickPings(float dt)
        {
            if (pings.Count == 0) return;
            var s = Layer("ping");
            for (var i = pings.Count - 1; i >= 0; i--)
            {
                var p = pings[i];
                p.age += dt;
                if (p.age >= PingSeconds) { pings.RemoveAt(i); continue; }
                var wave = p.age % 1;
                var fade = p.colour; fade.a = 1 - wave;
                var at = new Vector3(p.at.x, 0.08f, p.at.z);
                s.Ring(at, 0.3f, 0.45f, p.colour);
                s.Ring(at, 0.45f + wave * 1.5f, 0.6f + wave * 1.5f, fade);
                s.Line(at - Vector3.right * 0.22f, at + Vector3.right * 0.22f, 0.1f, p.colour);
                s.Line(at - Vector3.forward * 0.22f, at + Vector3.forward * 0.22f, 0.1f, p.colour);
            }
            s.Apply();
        }

        public void Tick(float dt, Camera view)
        {
            TickPings(dt);
            for (var i = floaters.Count - 1; i >= 0; i--)
            {
                var f = floaters[i];
                f.age += dt;
                if (f.age >= f.life) { RecycleLabel(f); floaters.RemoveAt(i); continue; }
                f.root.transform.position = f.from + Vector3.up * (f.age * 0.7f);
            }
            if (view == null) return;
            if (font.material.mainTexture != glyphs.mainTexture) glyphs.mainTexture = font.material.mainTexture;
            foreach (var f in floaters) Turn(f, view);
            foreach (var f in ghostNames) Turn(f, view);
            if (pill.root.activeSelf) Turn(pill, view);
            if (warn.root.activeSelf) Turn(warn, view);
        }

        static void Turn(Label label, Camera view)
        {
            var t = label.root.transform;
            t.rotation = view.transform.rotation;
            t.localScale = Vector3.one * (Vector3.Distance(view.transform.position, t.position) / 18);
        }

        static void DestroyLabel(Label l)
        {
            if (l == null) return;
            l.back.Dispose();
            Kill.Object(l.root);
        }

        void OnDestroy()
        {
            Shader.SetGlobalFloat(OverlayOnId, 0f);
            ResetGpuOverlays();
            foreach (var f in floaters) DestroyLabel(f);
            floaters.Clear();
            foreach (var g in ghostNames) DestroyLabel(g);
            ghostNames.Clear();
            while (labelPool.Count > 0) DestroyLabel(labelPool.Pop());
            if (pill != null) DestroyLabel(pill);
            if (warn != null) DestroyLabel(warn);
            foreach (var s in layers.Values) s.Dispose();
            Kill.Object(glyphs);
            Kill.Object(labelBack);
            Kill.Object(coneTex);
        }
    }
}
