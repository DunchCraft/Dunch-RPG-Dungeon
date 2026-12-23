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
        public readonly Mesh Mesh = new Mesh { name = "shapes", indexFormat = IndexFormat.UInt32 };

        public int Vertices => points.Count;

        public void Clear() { points.Clear(); colours.Clear(); triangles.Clear(); }

        public void Apply()
        {
            Mesh.Clear();
            Mesh.SetVertices(points); Mesh.SetColors(colours); Mesh.SetTriangles(triangles, 0);
            if (points.Count > 0) Mesh.RecalculateBounds();
        }

        int Point(Vector3 p, Color c) { points.Add(p); colours.Add(c); return points.Count - 1; }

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
            for (var i = 0; i < segments; i++)
            {
                Vector3 a = Heading(from + sweep * i / segments), b = Heading(from + sweep * (i + 1) / segments);
                Quad(centre + a * inner, centre + a * outer, centre + b * outer, centre + b * inner, colour);
            }
        }

        public void Disc(Vector3 centre, float radius, Color colour, int segments = 48)
        {
            for (var i = 0; i < segments; i++)
                Triangle(centre, centre + Heading(Mathf.PI * 2 * i / segments) * radius, centre + Heading(Mathf.PI * 2 * (i + 1) / segments) * radius, colour);
        }

        /// <summary>A flat band along a line.</summary>
        public void Line(Vector3 a, Vector3 b, float width, Color colour)
        {
            var along = b - a; along.y = 0;
            if (along.sqrMagnitude < 1e-8f) return;
            var side = new Vector3(along.z, 0, -along.x).normalized * (width / 2);
            Quad(a - side, a + side, b + side, b - side, colour);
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
            Quad(centre + new Vector3(-h, 0, -h), centre + new Vector3(-h, 0, h), centre + new Vector3(h, 0, h), centre + new Vector3(h, 0, -h), colour);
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
