// The one hero clip the packs do not have. It is posed in Unity's humanoid muscle space on top of the idle stance, so it
// retargets like any other clip. The coat tails and tabard bones borrow their swing from the crouched sneak clip, whose
// bent thighs they were fitted to. The board moves the hero along the arc; the clip only bends the body.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Aetherfall.EditorTools
{
    public static class JumpClipBuilder
    {
        public const string Path = ControllerBuilder.Folder + "/anim_jump.anim";
        /// <summary>Seconds; the board plays it faster or slower to fit the length of the leap.</summary>
        public const float Length = 1f;

        /// <summary>One held shape. Legs: thigh, knee and foot muscles. Arms: up, forward and elbow. Spine: forward lean.</summary>
        struct Shape
        {
            public float time, thigh, knee, foot, armUp, armForward, elbow, lean, drop, swing;
            public bool stance;
        }

        static readonly Shape[] Shapes =
        {
            new Shape { time = 0.00f, stance = true },
            new Shape { time = 0.14f, thigh = -0.08f, knee = -0.12f, foot = 0.30f, armUp = -0.65f, armForward = -0.15f, elbow = 0.55f, lean = 0.35f, drop = 0.20f, swing = 0.8f },
            new Shape { time = 0.32f, thigh = 0.45f, knee = 0.95f, foot = -0.55f, armUp = 0.15f, armForward = 0.55f, elbow = 0.60f, lean = -0.10f, drop = 0f, swing = 0f },
            new Shape { time = 0.55f, thigh = -0.25f, knee = -0.45f, foot = 0.00f, armUp = 0.00f, armForward = 0.50f, elbow = 0.35f, lean = 0.15f, drop = 0f, swing = 0.9f },
            new Shape { time = 0.80f, thigh = -0.05f, knee = -0.05f, foot = 0.28f, armUp = -0.55f, armForward = 0.20f, elbow = 0.55f, lean = 0.40f, drop = 0.12f, swing = 0.7f },
            new Shape { time = 1.00f, stance = true },
        };

        public static AnimationClip Build(ArtCatalog catalog, AnimationClip idle, AnimationClip sneak)
        {
            var body = AssetDatabase.LoadAssetAtPath<GameObject>(catalog["chr_pc_fighter"].fbx);
            var go = UnityEngine.Object.Instantiate(body);
            try
            {
                var animator = go.TryGetComponent<Animator>(out var a) ? a : go.AddComponent<Animator>();
                animator.avatar = AssetDatabase.LoadAssetAtPath<Avatar>(RigBuilder.AvatarPath);
                var handler = new HumanPoseHandler(animator.avatar, go.transform);
                var extras = go.GetComponentsInChildren<Transform>().Where(t => t != go.transform && RigBuilder.IsExtra(AnimationUtility.CalculateTransformPath(t, go.transform))).ToArray();

                idle.SampleAnimation(go, 0);
                var stance = new HumanPose();
                handler.GetHumanPose(ref stance);
                var hanging = extras.Select(t => t.localRotation).ToArray();
                sneak.SampleAnimation(go, sneak.length * 0.33f);
                var swung = extras.Select(t => t.localRotation).ToArray();

                var muscles = Enumerable.Range(0, HumanTrait.MuscleCount).Select(_ => new AnimationCurve()).ToArray();
                var root = Enumerable.Range(0, 7).Select(_ => new AnimationCurve()).ToArray();
                var tails = extras.Select(_ => Enumerable.Range(0, 4).Select(__ => new AnimationCurve()).ToArray()).ToArray();
                foreach (var shape in Shapes)
                {
                    var m = (float[])stance.muscles.Clone();
                    if (!shape.stance)
                        foreach (var side in new[] { "Left", "Right" })
                        {
                            void Set(string muscle, float value) => m[Muscle(muscle)] = value;
                            Set($"{side} Upper Leg Front-Back", shape.thigh);
                            Set($"{side} Lower Leg Stretch", shape.knee);
                            Set($"{side} Foot Up-Down", shape.foot);
                            Set($"{side} Arm Down-Up", shape.armUp);
                            Set($"{side} Arm Front-Back", shape.armForward);
                            Set($"{side} Forearm Stretch", shape.elbow);
                            Set("Spine Front-Back", -shape.lean * 0.6f);
                            Set("Chest Front-Back", -shape.lean * 0.4f);
                        }
                    for (var i = 0; i < m.Length; i++) muscles[i].AddKey(shape.time, m[i]);
                    var at = stance.bodyPosition - new Vector3(0, shape.drop, 0);
                    var turn = stance.bodyRotation;
                    var values = new[] { at.x, at.y, at.z, turn.x, turn.y, turn.z, turn.w };
                    for (var i = 0; i < values.Length; i++) root[i].AddKey(shape.time, values[i]);
                    for (var i = 0; i < extras.Length; i++)
                    {
                        var q = Quaternion.Slerp(hanging[i], swung[i], shape.swing);
                        tails[i][0].AddKey(shape.time, q.x); tails[i][1].AddKey(shape.time, q.y); tails[i][2].AddKey(shape.time, q.z); tails[i][3].AddKey(shape.time, q.w);
                    }
                }

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(Path);
                var fresh = clip == null;
                if (fresh) clip = new AnimationClip();
                else clip.ClearCurves();
                clip.name = "jump";
                clip.frameRate = 30;
                void Put(string path, Type type, string property, AnimationCurve curve)
                {
                    for (var k = 0; k < curve.length; k++) curve.SmoothTangents(k, 0);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, property), curve);
                }
                for (var i = 0; i < muscles.Length; i++) Put("", typeof(Animator), Property(HumanTrait.MuscleName[i]), muscles[i]);
                var names = new[] { "RootT.x", "RootT.y", "RootT.z", "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
                for (var i = 0; i < names.Length; i++) Put("", typeof(Animator), names[i], root[i]);
                var axes = new[] { "x", "y", "z", "w" };
                for (var i = 0; i < extras.Length; i++)
                    for (var k = 0; k < 4; k++)
                        Put(AnimationUtility.CalculateTransformPath(extras[i], go.transform), typeof(Transform), "m_LocalRotation." + axes[k], tails[i][k]);
                if (fresh) { AssetFiles.EnsureFolder(Path); AssetDatabase.CreateAsset(clip, Path); }
                else EditorUtility.SetDirty(clip);
                handler.Dispose();
                return clip;
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        static int Muscle(string name)
        {
            var i = Array.IndexOf(HumanTrait.MuscleName, name);
            return i >= 0 ? i : throw new ArgumentException("no muscle called " + name);
        }

        /// <summary>Finger muscles are written to clips under other names than HumanTrait gives them.</summary>
        static string Property(string muscle)
        {
            var words = muscle.Split(' ');
            if (words.Length < 3 || (words[1] != "Thumb" && words[1] != "Index" && words[1] != "Middle" && words[1] != "Ring" && words[1] != "Little")) return muscle;
            return $"{words[0]}Hand.{words[1]}.{string.Join(" ", words.Skip(2))}";
        }
    }
}
