using System.Collections.Generic;
using System.Linq;
using Aetherfall.View;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aetherfall.EditorTools
{
    /// <summary>Small meshes that are simpler to make here than in Blender: flame cards, and floor tiles with a hole for the stairwell.</summary>
    static class ExtraPieces
    {
        const string MeshFolder = ArtCatalog.Root + "/Meshes";

        public static IEnumerable<PrefabEntry> BuildAll(ArtCatalog catalog, Dictionary<string, Material> materials)
        {
            var cut = catalog["prop_cellar_stairwell"].floorCutout;
            yield return Flame(materials["M_fx_flame"]);
            yield return FloorHole(catalog["int_floor_4x4"], "int_floor_hole", cut);
            yield return FloorHole(catalog["dng_floor_4x4"], "dng_floor_hole", cut);
            // flat ground for the outdoor boards: a whole texture to a four metre slab, a quarter of one to a single tile
            yield return Ground("ground_grass_4x4", 4, 1, Shared(catalog, "env_ground_grass"));
            yield return Ground("ground_dirt_2x2", 2, 0.5f, Shared(catalog, "env_ground_dirt"));
            yield return Ground("water_2x2", 2, 1, Water(Shared(catalog, "env_stone_cliff_01")));
        }

        /// <summary>Creek water: grey rock's maps, which ripple the light, under a deep blue.</summary>
        static Material Water(Material rock)
        {
            var path = $"{MaterialBuilder.Folder}/Shared/M_water.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) AssetDatabase.CreateAsset(m = new Material(rock) { name = "M_water" }, path);
            m.CopyPropertiesFromMaterial(rock);
            m.SetColor("_BaseColor", new Color(0.35f, 0.85f, 1.15f));
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material Shared(ArtCatalog catalog, string id) => AssetDatabase.LoadAssetAtPath<Material>($"{MaterialBuilder.Folder}/Shared/M_{catalog[id].id}.mat")
            ?? throw new System.InvalidOperationException(id + " has no material");

        static PrefabEntry Ground(string id, float size, float span, Material material)
        {
            var h = size / 2;
            var m = Mesh(id, new[] { new Vector3(-h, 0, -h), new Vector3(h, 0, -h), new Vector3(h, 0, h), new Vector3(-h, 0, h) },
                new[] { Vector2.zero, new Vector2(span, 0), new Vector2(span, span), new Vector2(0, span) }, new[] { 0, 2, 1, 0, 3, 2 });
            return Prefab(id, "Architecture", m, material, AssetKind.Static, ShadowCastingMode.Off);
        }

        /// <summary>One metre tall, rooted at its base; scale it for torches, candles and hearths.</summary>
        static PrefabEntry Flame(Material material)
        {
            var m = Mesh("fx_flame", new[] { new Vector3(-0.35f, 0, 0), new Vector3(0.35f, 0, 0), new Vector3(0.35f, 1, 0), new Vector3(-0.35f, 1, 0) },
                new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up }, new[] { 0, 2, 1, 0, 3, 2 });
            m.bounds = new Bounds(Vector3.up * 0.5f, new Vector3(0.9f, 1.2f, 0.9f));     // the card turns, so the bounds must hold it at any angle
            return Prefab("fx_flame", "Fx", m, material, AssetKind.Fx, ShadowCastingMode.Off);
        }

        /// <summary>A 2 x 2 m tile with a square hole, textured exactly like the slab around it.</summary>
        static PrefabEntry FloorHole(ArtCatalog.Asset slab, string id, ArtCatalog.Box cut)
        {
            var filter = AssetDatabase.LoadAssetAtPath<GameObject>(slab.fbx).GetComponentInChildren<MeshFilter>();
            var source = filter.sharedMesh; var toRoot = filter.transform.localToWorldMatrix;
            var at = source.vertices.Select(v => toRoot.MultiplyPoint3x4(v)).ToArray(); var uv = source.uv;
            int Corner(float x, float z) => Enumerable.Range(0, at.Length).OrderBy(i => (at[i] - new Vector3(x, 0, z)).sqrMagnitude).First();
            int o = Corner(-2, -2), px = Corner(2, -2), pz = Corner(-2, 2);
            Vector2 Uv(Vector3 p) => uv[o] + (uv[px] - uv[o]) * ((p.x + 2) / 4) + (uv[pz] - uv[o]) * ((p.z + 2) / 4);

            var v = new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(1, 0, 1), new Vector3(-1, 0, 1),
                new Vector3(cut.min[0], 0, cut.min[1]), new Vector3(cut.max[0], 0, cut.min[1]), new Vector3(cut.max[0], 0, cut.max[1]), new Vector3(cut.min[0], 0, cut.max[1]) };
            var t = new List<int>();
            for (var i = 0; i < 4; i++) { var j = (i + 1) % 4; t.AddRange(new[] { i, i + 4, j, j, i + 4, j + 4 }); }
            return Prefab(id, "Architecture", Mesh(id, v, v.Select(Uv).ToArray(), t.ToArray()), AssetDatabase.LoadAssetAtPath<Material>($"{MaterialBuilder.Folder}/Shared/M_{slab.materials[0]}.mat"), AssetKind.Static, ShadowCastingMode.On);
        }

        static Mesh Mesh(string id, Vector3[] v, Vector2[] uv, int[] t)
        {
            var m = AssetFiles.LoadOrCreate($"{MeshFolder}/{id}.asset", () => new Mesh());
            m.Clear();
            m.vertices = v; m.uv = uv; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            EditorUtility.SetDirty(m);
            return m;
        }

        static PrefabEntry Prefab(string id, string folder, Mesh mesh, Material material, AssetKind kind, ShadowCastingMode shadows)
        {
            var path = $"{PrefabBuilder.Folder}/{folder}/{id}.prefab";
            AssetFiles.EnsureFolder(path);
            var go = new GameObject(id, typeof(MeshFilter), typeof(MeshRenderer));
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = material; r.shadowCastingMode = shadows;
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return new PrefabEntry { id = id, kind = kind, prefab = prefab, bounds = mesh.bounds, tags = System.Array.Empty<string>() };
        }
    }
}
