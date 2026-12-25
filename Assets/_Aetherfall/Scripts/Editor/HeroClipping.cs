// Looks for skin showing through clothing, on the meshes the game draws, in whatever pose the hero is in.
//
// The forge deletes skin that clothing covers and marks what is left (white vertex colour). A spot of skin has come
// through when cloth of the same limb lies just underneath it, facing the same way, and nothing at all lies over it.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aetherfall.EditorTools
{
    public static class HeroClipping
    {
        /// <summary>How far under a spot of skin cloth counts as cloth it has come through, and how far over it anything covers it.</summary>
        const float Beneath = 0.025f, Over = 0.12f;

        public enum Region { Head, Hand, Trunk, LeftArm, RightArm, LeftForearm, RightForearm, LeftLeg, RightLeg }

        static Region Of(Transform bone)
        {
            for (var b = bone; b != null; b = b.parent)
                switch (b.name)
                {
                    case "L_elbow_joint": return Region.LeftForearm;
                    case "R_elbow_joint": return Region.RightForearm;
                    case "L_shoulder_joint": return Region.LeftArm;
                    case "R_shoulder_joint": return Region.RightArm;
                    case "L_thigh_joint": return Region.LeftLeg;
                    case "R_thigh_joint": return Region.RightLeg;
                    case "head_joint": case "neck_joint": return Region.Head;
                    case "L_wrist_joint": case "R_wrist_joint": return Region.Hand;
                    case "pelvis_joint": return Region.Trunk;
                }
            return Region.Trunk;
        }

        /// <summary>
        /// Which cloth a region of skin can come through. A forearm or hand resting against a coat is not coming through
        /// it, so those are held to their own arm's cloth only.
        /// </summary>
        static bool Wears(Region skin, Region cloth) => skin == cloth || skin switch
        {
            Region.LeftArm => cloth == Region.Trunk || cloth == Region.LeftForearm,
            Region.RightArm => cloth == Region.Trunk || cloth == Region.RightForearm,
            Region.LeftForearm => cloth == Region.LeftArm || cloth == Region.Hand,
            Region.RightForearm => cloth == Region.RightArm || cloth == Region.Hand,
            Region.LeftLeg or Region.RightLeg => cloth == Region.Trunk,       // skirts and coat tails hang from the pelvis
            _ => false,
        };

        public struct Tri
        {
            public Vector3 a, b, c, normal;
            public Region region;
        }

        /// <summary>One part of a hero, read once: which triangles are skin, and which limb each belongs to.</summary>
        public sealed class Piece
        {
            /// <summary>metres the piece is pushed out along its own normals: only the tests' control uses it</summary>
            public float swell;
            public SkinnedMeshRenderer renderer;
            public int[] triangles;
            public bool[] skin;
            public Region[] region;
            public bool hair;
        }

        public static Piece Read(SkinnedMeshRenderer part)
        {
            var mesh = part.sharedMesh;
            var triangles = mesh.triangles;
            var colours = mesh.colors32;
            var weights = mesh.boneWeights;
            var bones = part.bones.Select(Of).ToArray();
            var piece = new Piece
            {
                renderer = part, triangles = triangles, skin = new bool[triangles.Length / 3], region = new Region[triangles.Length / 3],
                hair = part.name.StartsWith("hair") || part.name == "beard",
            };
            for (var t = 0; t < piece.skin.Length; t++)
            {
                var v = triangles[t * 3];
                piece.skin[t] = colours.Length > 0 && colours[v].r > 128;
                piece.region[t] = bones[weights[v].boneIndex0];
            }
            return piece;
        }

        /// <summary>Cloth triangles filed by the 6 cm cells they pass through.</summary>
        sealed class Grid
        {
            const float Cell = 0.06f;
            readonly Dictionary<Vector3Int, List<int>> cells = new Dictionary<Vector3Int, List<int>>();
            public readonly List<Tri> all = new List<Tri>();

            static Vector3Int At(Vector3 p) => new Vector3Int(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell));

            public void Add(Tri t)
            {
                var lo = At(Vector3.Min(t.a, Vector3.Min(t.b, t.c)));
                var hi = At(Vector3.Max(t.a, Vector3.Max(t.b, t.c)));
                for (var x = lo.x; x <= hi.x; x++)
                for (var y = lo.y; y <= hi.y; y++)
                for (var z = lo.z; z <= hi.z; z++)
                {
                    var key = new Vector3Int(x, y, z);
                    if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>(8);
                    list.Add(all.Count);
                }
                all.Add(t);
            }

            /// <summary>Whether a short ray meets cloth that `counts`.</summary>
            public bool Hits(Vector3 from, Vector3 dir, float reach, Region skin, bool facingSameWay)
            {
                var lo = At(Vector3.Min(from, from + dir * reach));
                var hi = At(Vector3.Max(from, from + dir * reach));
                for (var x = lo.x; x <= hi.x; x++)
                for (var y = lo.y; y <= hi.y; y++)
                for (var z = lo.z; z <= hi.z; z++)
                {
                    if (!cells.TryGetValue(new Vector3Int(x, y, z), out var list)) continue;
                    foreach (var i in list)
                    {
                        var t = all[i];
                        if (facingSameWay && (Vector3.Dot(t.normal, -dir) < 0.5f || !Wears(skin, t.region))) continue;
                        if (Cross(from, dir, reach, t)) return true;
                    }
                }
                return false;
            }

            static bool Cross(Vector3 o, Vector3 d, float reach, in Tri t)
            {
                Vector3 e1 = t.b - t.a, e2 = t.c - t.a, p = Vector3.Cross(d, e2);
                var det = Vector3.Dot(e1, p);
                if (Mathf.Abs(det) < 1e-9f) return false;
                var inv = 1f / det;
                var s = o - t.a;
                var u = Vector3.Dot(s, p) * inv;
                if (u < -0.001f || u > 1.001f) return false;
                var q = Vector3.Cross(s, e1);
                var v = Vector3.Dot(d, q) * inv;
                if (v < -0.001f || u + v > 1.001f) return false;
                var at = Vector3.Dot(e2, q) * inv;
                return at >= 0 && at <= reach;
            }
        }

        /// <summary>Where each triangle is sampled: its middle and near each corner.</summary>
        static readonly Vector3[] Samples = { new Vector3(1, 1, 1) / 3f, new Vector3(0.7f, 0.15f, 0.15f), new Vector3(0.15f, 0.7f, 0.15f), new Vector3(0.15f, 0.15f, 0.7f) };

        /// <summary>
        /// Square centimetres of skin showing through, in the pose the hero is in. The corners of each triangle that shows
        /// through go into `found`, to be drawn.
        /// </summary>
        public static float ShowingThrough(IReadOnlyList<Piece> pieces, Mesh baked, List<Vector3> found = null)
        {
            var cloth = new Grid();
            var posed = new Vector3[pieces.Count][];
            for (var p = 0; p < pieces.Count; p++)
            {
                var piece = pieces[p];
                piece.renderer.BakeMesh(baked, true);
                var place = piece.renderer.transform.localToWorldMatrix;
                var vertices = baked.vertices;
                if (piece.swell != 0)
                {
                    var normals = baked.normals;
                    for (var i = 0; i < vertices.Length; i++) vertices[i] += normals[i].normalized * piece.swell;
                }
                for (var i = 0; i < vertices.Length; i++) vertices[i] = place.MultiplyPoint3x4(vertices[i]);
                posed[p] = vertices;
                if (piece.hair) continue;
                for (var t = 0; t < piece.skin.Length; t++)
                {
                    if (piece.skin[t]) continue;
                    var tri = new Tri { a = vertices[piece.triangles[t * 3]], b = vertices[piece.triangles[t * 3 + 1]], c = vertices[piece.triangles[t * 3 + 2]], region = piece.region[t] };
                    tri.normal = Vector3.Cross(tri.b - tri.a, tri.c - tri.a).normalized;
                    cloth.Add(tri);
                }
            }

            var area = 0f;
            for (var p = 0; p < pieces.Count; p++)
            {
                var piece = pieces[p];
                for (var t = 0; t < piece.skin.Length; t++)
                {
                    // faces, necks and hands are bare by design: over a collar or a fingerless glove is where they belong
                    if (!piece.skin[t] || piece.region[t] == Region.Head || piece.region[t] == Region.Hand) continue;
                    Vector3 a = posed[p][piece.triangles[t * 3]], b = posed[p][piece.triangles[t * 3 + 1]], c = posed[p][piece.triangles[t * 3 + 2]];
                    var cross = Vector3.Cross(b - a, c - a);
                    var normal = cross.normalized;
                    var share = cross.magnitude * 0.5f * 10000f / Samples.Length;
                    var seen = false;
                    foreach (var w in Samples)
                    {
                        var spot = a * w.x + b * w.y + c * w.z + normal * 0.001f;
                        if (!cloth.Hits(spot, -normal, Beneath, piece.region[t], true) || cloth.Hits(spot, normal, Over, piece.region[t], false)) continue;
                        area += share;
                        seen = true;
                    }
                    if (seen && found != null) { found.Add(a); found.Add(b); found.Add(c); }
                }
            }
            return area;
        }
    }
}
