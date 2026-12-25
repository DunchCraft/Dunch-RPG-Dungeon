using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aetherfall.View
{
    /// <summary>Why something is lit: it will be harmed, caught by accident, helped, or can be used.</summary>
    public enum Tone { None, Hostile, Warn, Ally, Interact, Locked, Secret }

    /// <summary>The materials the board draws its own shapes with. One set per board, destroyed with it.</summary>
    public sealed class TabletopMaterials : IDisposable
    {
        /// <summary>Flat shapes, hidden behind whatever stands in front of them.</summary>
        public readonly Material Overlay;
        /// <summary>Markers that must be read through walls and bodies.</summary>
        public readonly Material OnTop;
        /// <summary>Glowing areas.</summary>
        public readonly Material Additive;
        public readonly Material Rim;
        public readonly Shader TerrainShader;

        public TabletopMaterials(TabletopAssets assets)
        {
            Overlay = new Material(assets.overlay) { name = "Overlay" };
            OnTop = new Material(assets.overlay) { name = "Overlay (on top)", renderQueue = 3100 };
            OnTop.SetFloat("_ZTest", (float)CompareFunction.Always);
            Additive = new Material(assets.overlay) { name = "Overlay (additive)" };
            Additive.SetFloat("_DstBlend", (float)BlendMode.One);
            Rim = new Material(assets.rim) { name = "Rim" };
            TerrainShader = assets.terrain != null ? assets.terrain : Shader.Find("Aetherfall/OutdoorTerrain");
        }

        public static Color Colour(Tone tone)
        {
            switch (tone)
            {
                case Tone.Hostile: return Coords.Hex(0xff4a32);
                case Tone.Warn: return Coords.Hex(0xffae24);
                case Tone.Ally: return Coords.Hex(0x4ce896);
                case Tone.Interact: return Coords.Hex(0xf5c869);
                case Tone.Locked: return Coords.Hex(0x8a1608);
                case Tone.Secret: return Coords.Hex(0x8a38ff);
                default: return Color.black;
            }
        }

        public void Dispose()
        {
            foreach (var m in new[] { Overlay, OnTop, Additive, Rim }) Kill.Object(m);
        }
    }

    public static class Kill
    {
        public static void Object(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }
    }

    /// <summary>
    /// A rim light on one object only: its renderers are drawn a second time with the rim shader, coloured through a
    /// MaterialPropertyBlock, so no shared material changes and no neighbour lights up with it.
    /// </summary>
    public sealed class Glow
    {
        readonly GameObject source;
        readonly Material material;
        readonly List<Renderer> ghosts = new List<Renderer>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        bool built;
        float strength = 1;
        /// <summary>What the object shows when nothing points at it, such as the red of a locked door.</summary>
        public Tone Resting { get; private set; }
        public Tone Pointed { get; private set; }
        public Tone Current => Pointed != Tone.None ? Pointed : Resting;
        public bool Lit => ghosts.Count > 0 && Current != Tone.None;

        public Glow(GameObject source, Material material) { this.source = source; this.material = material; }

        public void Set(Tone tone) { if (tone == Pointed) return; Pointed = tone; Refresh(); }
        public void Rest(Tone tone, float level = 1) { strength = level; if (tone == Resting) return; Resting = tone; Refresh(); }

        /// <summary>Rebuild after the object gained or lost renderers.</summary>
        public void Reset()
        {
            foreach (var g in ghosts) if (g != null) Kill.Object(g.gameObject);
            ghosts.Clear(); built = false; Refresh();
        }

        void Build()
        {
            built = true;
            var assembler = source.GetComponentInChildren<ModularHeroAssembler>(true);
            var wardrobe = assembler?.Wardrobe;
            foreach (var r in source.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "rim") continue;
                if (wardrobe != null && r is SkinnedMeshRenderer smr)
                {
                    bool inactiveWardrobePart = false;
                    for (int i = 0; i < wardrobe.Count; i++)
                        if (wardrobe[i] == smr) { inactiveWardrobePart = true; break; }
                    if (inactiveWardrobePart) continue;
                }
                Mesh mesh;
                Renderer ghost;
                if (r is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
                {
                    var go = Child(r.transform);
                    var copy = go.AddComponent<SkinnedMeshRenderer>();
                    copy.sharedMesh = mesh = skinned.sharedMesh; copy.bones = skinned.bones; copy.rootBone = skinned.rootBone; copy.localBounds = skinned.localBounds;
                    ghost = copy;
                }
                else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
                {
                    var go = Child(r.transform);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh = filter.sharedMesh;
                    ghost = go.AddComponent<MeshRenderer>();
                }
                else continue;
                var mats = new Material[mesh.subMeshCount];
                for (var i = 0; i < mats.Length; i++) mats[i] = material;
                ghost.sharedMaterials = mats;
                ghost.shadowCastingMode = ShadowCastingMode.Off; ghost.receiveShadows = false; ghost.lightProbeUsage = LightProbeUsage.Off;
                ghost.enabled = false;
                ghosts.Add(ghost);
            }
        }

        static GameObject Child(Transform parent)
        {
            var go = new GameObject("rim");
            go.transform.SetParent(parent, false);
            return go;
        }

        void Refresh()
        {
            var tone = Current;
            if (tone != Tone.None && !built) Build();
            foreach (var g in ghosts) if (g != null) g.enabled = tone != Tone.None;
            Paint(1);
        }

        void Paint(float pulse)
        {
            if (Current == Tone.None) return;
            block.SetColor("_RimColor", TabletopMaterials.Colour(Current));
            block.SetFloat("_RimStrength", (Pointed != Tone.None ? 1 : strength) * pulse);
            foreach (var g in ghosts) if (g != null) g.SetPropertyBlock(block);
        }

        public void Tick(float time)
        {
            if (Current != Tone.None) Paint(Pointed != Tone.None ? 0.85f + 0.15f * Mathf.Sin(time * 5) : 0.7f + 0.3f * Mathf.Sin(time * 3));
        }
    }
}
