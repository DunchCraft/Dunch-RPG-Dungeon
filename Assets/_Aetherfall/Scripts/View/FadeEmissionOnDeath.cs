using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Aetherfall.View
{
    /// <summary>Sits on the creature Death state: dims every glowing material to dark as the clip plays, and restores it on the way out.</summary>
    [NoAutoStaticsCleanup]
    public sealed class FadeEmissionOnDeath : StateMachineBehaviour
    {
        [Range(0, 1)] public float from = 0.25f, to = 0.95f;

        static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        static MaterialPropertyBlock block;
        static readonly List<Renderer> renderers = new List<Renderer>();

        public override void OnStateUpdate(Animator animator, AnimatorStateInfo state, int layer) =>
            Apply(animator, 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, state.normalizedTime)));

        public override void OnStateExit(Animator animator, AnimatorStateInfo state, int layer) => Apply(animator, 1);

        public static void Apply(Animator animator, float glow)
        {
            block ??= new MaterialPropertyBlock();
            animator.GetComponentsInChildren(true, renderers);
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                for (var i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].HasProperty(EmissionColor)) continue;
                    // no block at all while fully lit, so living creatures stay in the SRP batch
                    if (glow >= 1) { r.SetPropertyBlock(null, i); continue; }
                    r.GetPropertyBlock(block, i);
                    block.SetColor(EmissionColor, mats[i].GetColor(EmissionColor) * glow);
                    r.SetPropertyBlock(block, i);
                }
            }
            renderers.Clear();
        }
    }
}
