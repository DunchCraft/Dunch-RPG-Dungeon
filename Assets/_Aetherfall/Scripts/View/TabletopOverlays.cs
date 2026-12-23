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
        readonly Dictionary<string, Shapes> layers = new Dictionary<string, Shapes>(StringComparer.Ordinal);
        readonly List<Label> floaters = new List<Label>();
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
        }

        Shapes Layer(string name)
        {
            var s = layers[name];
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

        /// <summary>The ring under the pointer.</summary>
        public void ShowHover(Vector3? at, bool hostile = false)
        {
            var s = Layer("hover");
            if (at != null)
            {
                var c = Coords.Hex(hostile ? Crimson : Gold, 0.9f);
                s.Ring(at.Value + Vector3.up * 0.05f, 0.5f, 0.6f, c);
            }
            s.Apply();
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

        /// <summary>Where the walk in progress will end.</summary>
        public void ShowGoal(Tile? goal)
        {
            Goal = goal;
            var s = Layer("goal");
            if (goal != null)
            {
                var at = At(goal.Value, 0.06f);
                s.Ring(at, 0.42f, 0.52f, Coords.Hex(Gold, 0.95f));
                s.Disc(at, 0.14f, Coords.Hex(Gold, 0.8f));
            }
            s.Apply();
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

        /// <summary>A round blast exactly as big as its rule: a crisp ring and a soft disc.</summary>
        public void ShowBlast(Tile? at, double radiusTiles = 0, int colour = 0xb68cff)
        {
            var s = Layer("blast");
            if (at != null)
            {
                var p = At(at.Value, 0.05f);
                var r = (float)radiusTiles * Coords.Tile;
                s.Disc(p, r, Coords.Hex(colour, 0.18f));
                s.Ring(p, r - 0.05f, r + 0.05f, Coords.Hex(colour, 1));
                s.Ring(p, r - 0.34f, r - 0.14f, Coords.Hex(colour, 0.25f));
            }
            s.Apply();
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
                for (var i = 0; i < 12; i++) s.Ring(at.Value + Vector3.up * 0.045f, 1.05f, 1.15f, Coords.Hex(Gold, 0.8f), 4, i * Mathf.PI / 6, Mathf.PI / 9);
            s.Apply();
        }

        /// <summary>Water, grease, ice, oil and smoke lying on the floor. Fire is drawn by the lighting.</summary>
        public void ShowSurfaces(EngineState state, Func<double, double, bool> explored)
        {
            var s = Layer("surfaces");
            foreach (var kv in state.surfaces)
            {
                var t = Str.ParseKey(kv.Key);
                if (!explored(t.x, t.y)) continue;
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
            var fill = Layer("cones");
            var rims = Layer("coneRims");
            ConeCount = cones.Count;
            foreach (var cone in cones)
            {
                var k = Mathf.Min(1.5f, cone.emphasis);
                var pulse = cone.wary ? 0.8f + 0.35f * Mathf.Sin(time * 5) : 1;
                var rays = cone.fan.rays;
                var runs = cone.fan.runs;
                var reach = Mathf.Max(1, (float)cone.fan.reach);
                Vector3 Point(int i, double r, float height = 0.025f)
                {
                    var a = (float)rays[i];
                    return new Vector3(cone.at.x + Mathf.Sin(a) * (float)r * Coords.Tile, height, cone.at.z + Mathf.Cos(a) * (float)r * Coords.Tile);
                }
                for (var i = 0; i + 1 < rays.Count; i++)
                {
                    List<SightRun> a = runs[i], b = runs[i + 1];
                    var same = a.Count == b.Count;
                    for (var n = 0; same && n < a.Count; n++) same = a[n].kind == b[n].kind;
                    for (var n = 0; n < a.Count; n++)
                    {
                        var r = a[n];
                        var m = same ? b[n] : r;
                        var bright = r.kind == "bright";
                        var colour = bright ? BrightRed : cone.wary ? Amber : HalfOrange;
                        var strength = (bright ? 0.34f : 0.22f) * k * pulse;
                        Color Fade(double d) => Coords.Hex(colour, strength * (0.55f + 0.45f * Mathf.Min(1, (float)d / reach)));
                        fill.Quad(Point(i, r.from), Point(i, r.to), Point(i + 1, m.to), Point(i + 1, m.from), Fade(r.from), Fade(r.to), Fade(m.to), Fade(m.from));
                        if (!same || Math.Abs(m.to - r.to) > 0.7) continue;
                        if (bright) rims.Line(Point(i, r.to, 0.035f), Point(i + 1, m.to, 0.035f), 0.09f, Coords.Hex(BrightRed, 0.95f * k));
                        else if (n == a.Count - 1) rims.Line(Point(i, r.to, 0.035f), Point(i + 1, m.to, 0.035f), 0.075f, Coords.Hex(cone.wary ? Amber : HalfOrange, 0.85f * k));
                    }
                }
            }
            fill.Apply();
            rims.Apply();
        }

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
            var points = new List<Vector3> { At(from) };
            foreach (var t in route) points.Add(At(t));
            var trimmed = Skip(points, 0.8f);
            s.Path(trimmed, 0.3f, Coords.Hex(Ink, 0.75f));
            var lifted = trimmed.ConvertAll(p => p + Vector3.up * 0.008f);
            s.Path(lifted, 0.15f, colour);
            // a notch every five feet (one tile, two metres), counted from the hero
            float walked = 0, next = Coords.Tile;
            for (var i = 0; i + 1 < points.Count; i++)
            {
                Vector3 a = points[i], b = points[i + 1];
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
            pill.from = points[points.Count - 1] + Vector3.up * 1.1f;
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
        static List<Vector3> Skip(List<Vector3> points, float distance)
        {
            var output = new List<Vector3>();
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
            return output;
        }

        // ---------------------------------------------------------------- words

        Label NewLabel(string name, float size)
        {
            var root = new GameObject(name);
            root.transform.SetParent(transform, false);
            var back = new Shapes();
            back.Show("back", root.transform, new Material(materials.OnTop) { renderQueue = 3105 });
            var go = new GameObject("text", typeof(MeshRenderer), typeof(TextMesh));
            go.transform.SetParent(root.transform, false);
            var text = go.GetComponent<TextMesh>();
            text.font = font; text.fontSize = 56; text.characterSize = 0.05f * size;
            text.anchor = TextAnchor.MiddleCenter; text.alignment = TextAlignment.Center;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = glyphs; renderer.shadowCastingMode = ShadowCastingMode.Off;
            return new Label { root = root, text = text, back = back };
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
            var label = NewLabel("Floater", size);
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
            foreach (var label in ghostNames) Release(label);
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
                    var label = NewLabel("Ghost name", 0.7f);
                    Write(label, g.name, g.colour);
                    label.from = end.Value + Vector3.up * 0.8f;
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
                var at = p.at + Vector3.up * 0.08f;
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
                if (f.age >= f.life) { Release(f); floaters.RemoveAt(i); continue; }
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

        static void Release(Label l)
        {
            var back = l.root.transform.Find("back");
            if (back != null) Kill.Object(back.GetComponent<MeshRenderer>().sharedMaterial);
            l.back.Dispose();
            Kill.Object(l.root);
        }

        void OnDestroy()
        {
            foreach (var f in floaters) Release(f);
            floaters.Clear();
            if (pill != null) Release(pill);
            if (warn != null) Release(warn);
            foreach (var s in layers.Values) s.Dispose();
            Kill.Object(glyphs);
        }
    }
}
