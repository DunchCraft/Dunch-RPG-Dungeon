using UnityEngine;

namespace Aetherfall.View
{
    /// <summary>
    /// Starts an animator in a chosen state and moment. It also applies in edit mode, so placed characters stand in their pose
    /// in the Scene view instead of the T-pose.
    /// </summary>
    [ExecuteAlways, RequireComponent(typeof(Animator))]
    public sealed class PoseOnLoad : MonoBehaviour
    {
        public string state = "IdleCombat";
        [Range(0, 1)] public float moment;

        void OnEnable() => Apply();

        public void Apply()
        {
            var animator = GetComponent<Animator>();
            if (animator.runtimeAnimatorController == null || !animator.isActiveAndEnabled) return;
            var culling = animator.cullingMode;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.Play(state, 0, moment);
            animator.Update(0);
            animator.cullingMode = culling;
        }
    }
}
