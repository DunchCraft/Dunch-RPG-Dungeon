// Puts a hero together from a wardrobe prefab: the chosen parts become one skinned mesh on the shared skeleton, so a hero
// is one draw whatever they wear. The part renderers stay on the object, switched off, so the look can change again.
using System;
using System.Collections.Generic;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aetherfall.View
{
    /// <summary>
    /// What a hero shows. A part is named for the item that wears it; "plain" is clothing without armour and "bare" the
    /// body itself. Armour sets the torso, legs and footwear, gloves the hands, boots the footwear.
    /// </summary>
    public sealed class HeroLook
    {
        public string torso = "plain", hands = "bare", legs = "plain", feet = "plain";
        /// <summary>items worn on the head and back, or null</summary>
        public string helm, cloak;
        public int hair;
        public bool beard;

        public static HeroLook Of(string armor) => new HeroLook { torso = armor, legs = armor, feet = armor };

        /// <summary>The look of someone with these things equipped. Rings, amulets and belts show nothing.</summary>
        public static HeroLook Wearing(SMap<string> equipped, int hair = 0, bool beard = false)
        {
            string Worn(string slot) => equipped?.Get(slot) is string id && Items.Get(id) is Item it && it.slot == slot ? (it.wardrobe ?? id) : null;
            var look = Of(Worn("armor") ?? "plain");
            look.hands = Worn("gloves") ?? "bare";
            look.feet = Worn("boots") ?? look.feet;
            look.helm = Worn("helm");
            look.cloak = Worn("cloak");
            look.hair = hair;
            look.beard = beard;
            return look;
        }
    }

    [NoAutoStaticsCleanup]     // thread-local / main-thread reusable mesh assembly scratch lists
    public sealed class ModularHeroAssembler : MonoBehaviour
    {
        static readonly List<Vector3> ScratchVerts = new List<Vector3>(2048);
        static readonly List<Vector3> ScratchNorms = new List<Vector3>(2048);
        static readonly List<Vector4> ScratchTangs = new List<Vector4>(2048);
        static readonly List<Vector2> ScratchUvs = new List<Vector2>(2048);
        static readonly List<BoneWeight> ScratchWeights = new List<BoneWeight>(2048);
        static readonly List<int> ScratchTris = new List<int>(6144);

        [SerializeField] SkinnedMeshRenderer[] parts;
        [SerializeField] Material material;
        /// <summary>the space any pose can reach: the merged mesh is culled by it</summary>
        [SerializeField] Bounds reach;
        /// <summary>headwear that closes over the whole head, so no hair shows under it</summary>
        [SerializeField] string[] closed = Array.Empty<string>();
        SkinnedMeshRenderer body;
        Mesh made;

        /// <summary>The one renderer that is seen; null until something is worn.</summary>
        public SkinnedMeshRenderer Body => body;
        public IReadOnlyList<SkinnedMeshRenderer> Wardrobe => parts;
        public int HairStyles
        {
            get
            {
                var n = 0;
                while (Part("hair" + n) != null) n++;
                return n;
            }
        }

        public void Fill(SkinnedMeshRenderer[] wardrobe, Material worn, Bounds anyPose, string[] coversHair)
        {
            parts = wardrobe; material = worn; reach = anyPose; closed = coversHair;
        }

        public SkinnedMeshRenderer Part(string name) => Array.Find(parts, p => p.name == name);

        /// <summary>The names of the parts that make up a look on this body.</summary>
        public List<string> PartsOf(HeroLook look)
        {
            var list = new List<string> { look.torso + "_torso", look.hands + "_hands", look.legs + "_legs", look.feet + "_feet", "head" };
            if (look.helm != null) list.Add(look.helm);
            if (look.cloak != null) list.Add(look.cloak);
            if (look.helm == null || Array.IndexOf(closed, look.helm) < 0) list.Add("hair" + Mathf.Clamp(look.hair, 0, HairStyles - 1));
            if (look.beard && Part("beard") != null) list.Add("beard");
            return list;
        }

        public void Wear(HeroLook look)
        {
            var bones = new List<Transform>();
            var binds = new List<Matrix4x4>();
            var at = new Dictionary<Transform, int>();
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var uv = new List<Vector2>();
            var weights = new List<BoneWeight>();
            var triangles = new List<int>();

            foreach (var name in PartsOf(look))
            {
                var part = Part(name);
                if (part == null) throw new ArgumentException($"{gameObject.name} has no part '{name}'");
                var mesh = part.sharedMesh;
                var own = part.bones;
                var ownBinds = mesh.bindposes;
                var map = new int[own.Length];
                for (var i = 0; i < own.Length; i++)
                {
                    // the same bone bound another way needs its own entry
                    if (at.TryGetValue(own[i], out var j) && binds[j] == ownBinds[i]) { map[i] = j; continue; }
                    map[i] = at[own[i]] = bones.Count;
                    bones.Add(own[i]);
                    binds.Add(ownBinds[i]);
                }
                var start = vertices.Count;
                ScratchVerts.Clear(); mesh.GetVertices(ScratchVerts); vertices.AddRange(ScratchVerts);
                ScratchNorms.Clear(); mesh.GetNormals(ScratchNorms); normals.AddRange(ScratchNorms);
                ScratchTangs.Clear(); mesh.GetTangents(ScratchTangs); tangents.AddRange(ScratchTangs);
                ScratchUvs.Clear(); mesh.GetUVs(0, ScratchUvs); uv.AddRange(ScratchUvs);
                ScratchWeights.Clear(); mesh.GetBoneWeights(ScratchWeights);
                for (int wi = 0; wi < ScratchWeights.Count; wi++)
                {
                    var w = ScratchWeights[wi];
                    weights.Add(new BoneWeight
                    {
                        boneIndex0 = map[w.boneIndex0], weight0 = w.weight0, boneIndex1 = map[w.boneIndex1], weight1 = w.weight1,
                        boneIndex2 = map[w.boneIndex2], weight2 = w.weight2, boneIndex3 = map[w.boneIndex3], weight3 = w.weight3,
                    });
                }
                ScratchTris.Clear(); mesh.GetTriangles(ScratchTris, 0);
                for (int ti = 0; ti < ScratchTris.Count; ti++) triangles.Add(start + ScratchTris[ti]);
            }

            var whole = new Mesh { name = "hero", indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            whole.SetVertices(vertices);
            whole.SetNormals(normals);
            whole.SetTangents(tangents);
            whole.SetUVs(0, uv);
            whole.boneWeights = weights.ToArray();
            whole.bindposes = binds.ToArray();
            whole.SetTriangles(triangles, 0, false);
            whole.RecalculateBounds();

            if (body == null) body = Renderer();
            body.sharedMesh = whole;
            body.bones = bones.ToArray();
            if (made != null) Kill.Object(made);
            made = whole;
        }

        SkinnedMeshRenderer Renderer()
        {
            var renderer = new GameObject("Mesh_Body").AddComponent<SkinnedMeshRenderer>();
            renderer.gameObject.layer = gameObject.layer;
            renderer.transform.SetParent(transform, false);
            renderer.sharedMaterial = material;
            renderer.rootBone = transform;
            renderer.localBounds = reach;
            renderer.updateWhenOffscreen = false;
            return renderer;
        }

        void OnDestroy()
        {
            if (made != null) Kill.Object(made);
        }
    }
}
