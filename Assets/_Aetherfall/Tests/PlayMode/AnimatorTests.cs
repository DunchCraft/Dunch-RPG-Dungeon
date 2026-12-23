#if UNITY_EDITOR      // the prefabs are loaded through the asset database
using System.Collections;
using System.Linq;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Aetherfall.Tests.PlayMode
{
    /// <summary>Drives the generated state machines the way the game will: set a parameter, wait, see where the animator went.</summary>
    public sealed class AnimatorTests
    {
        Animator animator;

        void Spawn(string id)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<PrefabCatalog>("Assets/_Aetherfall/Prefabs/PrefabCatalog.asset");
            animator = Object.Instantiate(catalog.Get(id).prefab).GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;      // there is no camera in this scene
        }

        [TearDown] public void Remove() { if (animator != null) Object.Destroy(animator.gameObject); Time.timeScale = 1; }
        [SetUp] public void Fast() => Time.timeScale = 4;

        IEnumerator Until(string state, float limit = 8)
        {
            var end = Time.time + limit; var stuck = Time.realtimeSinceStartup + 20;      // game time may not be running at all
            while (Time.time < end && Time.realtimeSinceStartup < stuck && (animator.IsInTransition(0) || !animator.GetCurrentAnimatorStateInfo(0).IsName(state))) yield return null;
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName(state), $"never settled in {state}");
        }

        [UnityTest]
        public IEnumerator HeroWalksRunsSneaksAndFights()
        {
            Spawn("chr_pc_fighter");
            yield return Until("Idle");
            animator.SetBool(AnimParams.Combat, true); yield return Until("IdleCombat");
            animator.SetFloat(AnimParams.Speed, 1); yield return Until("Move");
            Assert.That(animator.GetCurrentAnimatorClipInfo(0).Single(c => c.weight > 0.5f).clip.name, Is.EqualTo("walk"));
            animator.SetFloat(AnimParams.Speed, 2); yield return null; yield return null;
            Assert.That(animator.GetCurrentAnimatorClipInfo(0).Single(c => c.weight > 0.5f).clip.name, Is.EqualTo("run"));
            animator.SetBool(AnimParams.Sneak, true); yield return Until("Sneak");
            animator.SetFloat(AnimParams.Speed, 0); yield return Until("Hide");
            animator.SetBool(AnimParams.Sneak, false); yield return Until("IdleCombat");
        }

        [UnityTest]
        public IEnumerator HeroActionPlaysOnceAndReturns([Values(AnimParams.Slash, AnimParams.SlashHeavy, AnimParams.SlashTwoHanded, AnimParams.Shoot, AnimParams.CastOneHanded, AnimParams.CastTwoHanded, AnimParams.CastBuff, AnimParams.Dodge, AnimParams.Hit)] string trigger)
        {
            Spawn("chr_pc_fighter");
            animator.SetBool(AnimParams.Combat, true); yield return Until("IdleCombat");
            animator.SetTrigger(trigger); yield return Until(trigger); yield return Until("IdleCombat");
        }

        [UnityTest]
        public IEnumerator DeathHoldsUntilRevived()
        {
            Spawn("chr_pc_cleric");
            yield return Until("Idle");
            animator.SetBool(AnimParams.Dead, true); yield return Until("Death");
            animator.SetTrigger(AnimParams.Hit);
            yield return new WaitForSeconds(5);
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName("Death") && !animator.IsInTransition(0), "a dead hero reacted to a blow");
            Assert.That(animator.GetBoneTransform(HumanBodyBones.Hips).position.y, Is.LessThan(0.4f), "the body is not on the floor");
            animator.ResetTrigger(AnimParams.Hit); animator.SetBool(AnimParams.Dead, false); yield return Until("IdleCombat");
        }

        [UnityTest]
        public IEnumerator DownedHeroWhoDiesStaysDown()
        {
            Spawn("chr_pc_rogue");
            yield return Until("Idle");
            animator.SetBool(AnimParams.Downed, true); yield return Until("Downed");
            animator.SetBool(AnimParams.Dead, true); yield return new WaitForSeconds(1);
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName("Downed") && !animator.IsInTransition(0));
        }

        [UnityTest]
        public IEnumerator CreatureAttacksAndGoesDarkInDeath([Values("chr_en_treasure_mimic", "chr_en_cistern_ooze", "chr_en_blade_swarm", "chr_en_gloom_wisp", "chr_sum_spectral_mace")] string id)
        {
            Spawn(id);
            yield return Until("Idle");
            animator.SetTrigger(AnimParams.Attack); yield return Until("Attack"); yield return Until("Idle");
            Assert.That(Glow(), Is.GreaterThan(1.4f));
            animator.SetBool(AnimParams.Dead, true); yield return Until("Death"); yield return new WaitForSeconds(5);
            Assert.That(Glow(), Is.LessThan(0.01f), "it still glows after death");
            animator.SetBool(AnimParams.Dead, false); yield return Until("Idle"); yield return null;
            Assert.That(Glow(), Is.GreaterThan(1.4f), "the glow did not come back");
        }

        /// <summary>Brightest emission on show, counting per-renderer overrides.</summary>
        float Glow()
        {
            var block = new MaterialPropertyBlock(); var best = 0f;
            foreach (var r in animator.GetComponentsInChildren<Renderer>())
                for (var i = 0; i < r.sharedMaterials.Length; i++)
                {
                    r.GetPropertyBlock(block, i);
                    var c = block.HasColor("_EmissionColor") ? block.GetColor("_EmissionColor") : r.sharedMaterials[i].GetColor("_EmissionColor");
                    best = Mathf.Max(best, c.maxColorComponent);
                }
            return best;
        }
    }
}
#endif
