// A closed hand. The clips leave the fingers relaxed or spread, which leaves a staff or sword hovering beside them, so a
// hand that holds something has its fingers kept in a fist, on a layer of the hero controller of its own.
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Aetherfall.EditorTools
{
    public static class HandGripBuilder
    {
        public const string ClipPath = ControllerBuilder.Folder + "/anim_grip.anim";
        static readonly string[] Fingers = { "Thumb", "Index", "Middle", "Ring", "Little" };

        public static string MaskPath(bool left) => $"{ControllerBuilder.Folder}/Grip{(left ? "Left" : "Right")}.mask";

        /// <summary>
        /// How far each finger muscle is drawn in (humanoid muscles run -1 curled to 1 straight). The thumb closes less, to lie
        /// over the handle rather than through it.
        /// </summary>
        static float Curl(string finger, string joint) => joint == "Spread" ? (finger == "Thumb" ? -0.3f : -0.5f) : finger == "Thumb" ? -0.35f : -0.85f;

        /// <summary>Both fists, as finger muscle curves only.</summary>
        public static AnimationClip Build()
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
            var fresh = clip == null;
            if (fresh) clip = new AnimationClip();
            else clip.ClearCurves();
            clip.name = "grip";
            for (var i = 0; i < HumanTrait.MuscleCount; i++)
            {
                var words = HumanTrait.MuscleName[i].Split(' ');
                if (words.Length < 3 || Array.IndexOf(Fingers, words[1]) < 0) continue;
                var property = $"{words[0]}Hand.{words[1]}.{string.Join(" ", words.Skip(2))}";
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), property),
                    AnimationCurve.Constant(0, 1, Curl(words[1], words[words.Length - 1])));
            }
            if (fresh) { AssetFiles.EnsureFolder(ClipPath); AssetDatabase.CreateAsset(clip, ClipPath); }
            else EditorUtility.SetDirty(clip);
            return clip;
        }

        /// <summary>A mask that lets a layer move one hand's fingers and nothing else.</summary>
        public static AvatarMask Mask(bool left)
        {
            var path = MaskPath(left);
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(path);
            var fresh = mask == null;
            if (fresh) mask = new AvatarMask();
            for (var part = AvatarMaskBodyPart.Root; part < AvatarMaskBodyPart.LastBodyPart; part++)
                mask.SetHumanoidBodyPartActive(part, part == (left ? AvatarMaskBodyPart.LeftFingers : AvatarMaskBodyPart.RightFingers));
            if (fresh) { AssetFiles.EnsureFolder(path); AssetDatabase.CreateAsset(mask, path); }
            else EditorUtility.SetDirty(mask);
            return mask;
        }
    }
}
