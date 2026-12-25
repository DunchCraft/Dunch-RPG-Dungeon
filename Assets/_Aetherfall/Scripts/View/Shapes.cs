using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aetherfall.View
{
    /// <summary>A vertex-coloured mesh built up from flat shapes lying on the board.</summary>
    public sealed class Shapes
    {
        readonly List<Vector3> points = new List<Vector3>();
        readonly List<Color> colours = new List<Color>();
        readonly List<int> triangles = new List<int>();
        public readonly Mesh Mesh = new Mesh { name = "shapes", indexFormat = IndexFormat.UInt16 };
        public Func<float, float, float> Ground;
        public bool Drape = true;

        public int Vertices => points.Count;

        public void Clear() { points.Clear(); colours.Clear(); triangles.Clear(); }

        public void Apply()
        {
            Mesh.Clear();
            var wantedFormat = points.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            if (Mesh.indexFormat != wantedFormat) Mesh.indexFormat = wantedFormat;
            Mesh.SetVertices(points); Mesh.SetColors(colours); Mesh.SetTriangles(triangles, 0);
            if (points.Count > 0) Mesh.RecalculateBounds();
        }

        int Point(Vector3 p, Color c)
        {
            if (Drape && Ground != null) p.y += Ground(p.x, p.z) + 0.012f;
            points.Add(p);
            colours.Add(c);
            return points.Count - 1;
        }

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color colour) => Triangle(a, b, c, colour, colour, colour);

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
        {
            triangles.Add(Point(a, ca)); triangles.Add(Point(b, cb)); triangles.Add(Point(c, cc));
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour) => Quad(a, b, c, d, colour, colour, colour, colour);

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ca, Color cb, Color cc, Color cd)
        {
            var i = Point(a, ca); Point(b, cb); Point(c, cc); Point(d, cd);
            triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3);
        }

        /// <summary>A direction on the ground, 0 = north, clockwise, in radians.</summary>
        public static Vector3 Heading(float angle) => new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));

        public void Ring(Vector3 centre, float inner, float outer, Color colour, int segments = 48, float from = 0, float sweep = Mathf.PI * 2)
        {
            int rings = Drape && Ground != null ? Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(outer - inner) / 1.0f)) : 1;
            for (var r = 0; r < rings; r++)
            {
                float r0 = Mathf.Lerp(inner, outer, (float)r / rings), r1 = Mathf.Lerp(inner, outer, (float)(r + 1) / rings);
                for (var i = 0; i < segments; i++)
                {
                    Vector3 a = Heading(from + sweep * i / segments), b = Heading(from + sweep * (i + 1) / segments);
                    Quad(centre + a * r0, centre + a * r1, centre + b * r1, centre + b * r0, colour);
                }
            }
        }

        public void Disc(Vector3 centre, float radius, Color colour, int segments = 48)
        {
            int rings = Drape && Ground != null ? Mathf.Max(1, Mathf.CeilToInt(radius / 1.0f)) : 1;
            float first = radius / rings;
            for (var i = 0; i < segments; i++)
                Triangle(centre, centre + Heading(Mathf.PI * 2 * i / segments) * first, centre + Heading(Mathf.PI * 2 * (i + 1) / segments) * first, colour);
            if (rings > 1) Ring(centre, first, radius, colour, segments);
        }

        /// <summary>A flat band along a line.</summary>
        public void Line(Vector3 a, Vector3 b, float width, Color colour)
        {
            var along = b - a; along.y = 0;
            float flatLen = along.magnitude;
            if (flatLen < 1e-4f) return;
            var side = new Vector3(along.z, 0, -along.x) * (width / (2f * flatLen));
            int steps = Drape && Ground != null ? Mathf.Max(1, Mathf.CeilToInt(flatLen / 0.75f)) : 1;
            for (var k = 0; k < steps; k++)
            {
                Vector3 p0 = Vector3.Lerp(a, b, (float)k / steps), p1 = Vector3.Lerp(a, b, (float)(k + 1) / steps);
                Quad(p0 - side, p0 + side, p1 + side, p1 - side, colour);
            }
        }

        public void Path(IReadOnlyList<Vector3> path, float width, Color colour)
        {
            for (var i = 0; i + 1 < path.Count; i++)
            {
                Line(path[i], path[i + 1], width, colour);
                if (i > 0) Disc(path[i], width / 2, colour, 10);
            }
        }

        public void Square(Vector3 centre, float size, Color colour)
        {
            var h = size / 2;
            if (!Drape || Ground == null)
            {
                Quad(centre + new Vector3(-h, 0, -h), centre + new Vector3(-h, 0, h), centre + new Vector3(h, 0, h), centre + new Vector3(h, 0, -h), colour);
                return;
            }
            for (int iz = 0; iz < 2; iz++)
                for (int ix = 0; ix < 2; ix++)
                {
                    float x0 = -h + ix * h, x1 = x0 + h, z0 = -h + iz * h, z1 = z0 + h;
                    Quad(centre + new Vector3(x0, 0, z0), centre + new Vector3(x0, 0, z1), centre + new Vector3(x1, 0, z1), centre + new Vector3(x1, 0, z0), colour);
                }
        }

        /// <summary>A game object that draws this mesh.</summary>
        public GameObject Show(string name, Transform parent, Material material, int order = 0)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = Mesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.sortingOrder = order;
            return go;
        }

        public void Dispose() => Kill.Object(Mesh);
    }
}
