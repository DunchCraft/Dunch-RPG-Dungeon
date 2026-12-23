using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Aetherfall.EditorTools
{
    /// <summary>Makes the one humanoid avatar every Polysplit body and clip shares, and sets up clips on all rigs.</summary>
    [NoAutoStaticsCleanup]
    public static class RigBuilder
    {
        public const string AvatarPath = ArtCatalog.Root + "/Animation/PolysplitHumanoidAvatar.asset";
        public const string MaskPath = ArtCatalog.Root + "/Animation/PolysplitExtraBones.mask";
        const string ReferenceBody = "chr_pc_fighter";

        /// <summary>Cloth and hair bones that the humanoid rig has no slot for. Without them robes stay rigid while the legs move.</summary>
        static readonly string[] ExtraBones = { "coatTail", "oatTail", "cape_joint", "hair_joint", "Ponytail", "Pigtail", "bosom" };

        static readonly Dictionary<string, string> HumanBones = BoneMap();

        static Dictionary<string, string> BoneMap()
        {
            var m = new Dictionary<string, string> { ["Hips"] = "pelvis_joint", ["Spine"] = "waist_joint", ["Chest"] = "chest_joint", ["Neck"] = "neck_joint", ["Head"] = "head_joint" };
            foreach (var (side, p) in new[] { ("Left", "L_"), ("Right", "R_") })
            {
                m[side + "Shoulder"] = p + "clavicle_joint"; m[side + "UpperArm"] = p + "shoulder_joint"; m[side + "LowerArm"] = p + "elbow_joint"; m[side + "Hand"] = p + "wrist_joint";
                m[side + "UpperLeg"] = p + "thigh_joint"; m[side + "LowerLeg"] = p + "knee_joint"; m[side + "Foot"] = p + "ankle_joint"; m[side + "Toes"] = p + "ball_joint";
                foreach (var (finger, joint) in new[] { ("Thumb", "thumb"), ("Index", "index"), ("Middle", "mid"), ("Ring", "ring"), ("Little", "pinky") })
                    foreach (var (part, n) in new[] { ("Proximal", 1), ("Intermediate", 2), ("Distal", 3) })
                        m[$"{side} {finger} {part}"] = $"{p}{joint}Finger_joint{n}";
            }
            return m;
        }

        public static Avatar BuildAll(ArtCatalog catalog)
        {
            var avatar = BuildAvatar(catalog);
            var mask = BuildMask(catalog);
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var a in catalog.assets.Values)
                {
                    if (a.IsHumanoid) SetupHumanoid(a, avatar, mask);
                    else if (a.rig == "generic") SetupCreature(a);
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            return avatar;
        }

        /// <summary>Any body gives the same skeleton, so the fighter stands in for all of them. Its bind pose is the T-pose.</summary>
        static Avatar BuildAvatar(ArtCatalog catalog)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Avatar>(AvatarPath);
            if (existing != null && existing.isValid && existing.isHuman) return existing;

            var path = catalog[ReferenceBody].fbx;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.optimizeGameObjects = false;
            importer.humanDescription = new HumanDescription
            {
                human = HumanBones.Select(p => new HumanBone { humanName = p.Key, boneName = p.Value, limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                skeleton = model.GetComponentsInChildren<Transform>(true).Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray(),
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0, hasTranslationDoF = false
            };
            importer.SaveAndReimport();

            var made = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
            if (made == null || !made.isValid || !made.isHuman) throw new InvalidOperationException($"{path} did not give a valid humanoid avatar");
            var copy = UnityEngine.Object.Instantiate(made);
            copy.name = "PolysplitHumanoidAvatar";
            AssetFiles.EnsureFolder(AvatarPath);
            AssetDatabase.CreateAsset(copy, AvatarPath);
            return AssetDatabase.LoadAssetAtPath<Avatar>(AvatarPath);
        }

        static AvatarMask BuildMask(ArtCatalog catalog)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(catalog[ReferenceBody].fbx).transform;
            var paths = root.GetComponentsInChildren<Transform>(true).Where(t => t != root).Select(t => AnimationUtility.CalculateTransformPath(t, root)).Where(p => p.StartsWith("rootSkeleton")).ToArray();
            var mask = AssetFiles.LoadOrCreate(MaskPath, () => new AvatarMask());
            for (var p = AvatarMaskBodyPart.Root; p < AvatarMaskBodyPart.LastBodyPart; p++) mask.SetHumanoidBodyPartActive(p, true);
            mask.transformCount = paths.Length + 1;
            mask.SetTransformPath(0, ""); mask.SetTransformActive(0, false);
            for (var i = 0; i < paths.Length; i++) { mask.SetTransformPath(i + 1, paths[i]); mask.SetTransformActive(i + 1, IsExtra(paths[i])); }
            EditorUtility.SetDirty(mask);
            AssetDatabase.SaveAssetIfDirty(mask);
            return mask;
        }

        public static bool IsExtra(string path) => ExtraBones.Any(path.Substring(path.LastIndexOf('/') + 1).Contains);

        static void SetupHumanoid(ArtCatalog.Asset a, Avatar avatar, AvatarMask mask)
        {
            var mi = (ModelImporter)AssetImporter.GetAtPath(a.fbx);
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
            mi.sourceAvatar = avatar;
            mi.optimizeGameObjects = false;
            if (a.kind == "animation")
            {
                mi.animationCompression = ModelImporterAnimationCompression.Optimal;
                mi.clipAnimations = new[] { Clip(Takes(mi).Single(), a.clip, a.loop, mask) };
            }
            Reimport(mi, a.fbx);
        }

        static void SetupCreature(ArtCatalog.Asset a)
        {
            var mi = (ModelImporter)AssetImporter.GetAtPath(a.fbx);
            mi.animationType = ModelImporterAnimationType.Generic;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.optimizeGameObjects = false;
            var takes = Takes(mi);
            mi.clipAnimations = a.clips.Select(c => Clip(takes.Single(t => t.name == c.name || t.name.EndsWith("|" + c.name)), c.name, c.loop, null)).ToArray();
            Reimport(mi, a.fbx);
        }

        static ModelImporterClipAnimation[] Takes(ModelImporter mi)
        {
            var takes = mi.defaultClipAnimations;
            return takes.Length > 0 ? takes : throw new InvalidOperationException($"{mi.assetPath} holds no animation");
        }

        static ModelImporterClipAnimation Clip(ModelImporterClipAnimation take, string name, bool loop, AvatarMask mask)
        {
            var c = new ModelImporterClipAnimation
            {
                name = name, takeName = take.takeName, firstFrame = take.firstFrame, lastFrame = take.lastFrame,
                loopTime = loop, loopPose = false, wrapMode = loop ? WrapMode.Loop : WrapMode.ClampForever,
                // the clips are authored in place and the engine moves the token, so all root motion stays in the pose
                lockRootRotation = true, lockRootHeightY = true, lockRootPositionXZ = true,
                keepOriginalOrientation = true, keepOriginalPositionY = true, keepOriginalPositionXZ = true,
                heightFromFeet = false
            };
            if (mask != null) { c.maskType = ClipAnimationMaskType.CopyFromOther; c.maskSource = mask; }
            return c;
        }

        static void Reimport(ModelImporter mi, string path)
        {
            EditorUtility.SetDirty(mi);
            AssetDatabase.WriteImportSettingsIfDirty(path);     // unchanged settings write the same .meta, and then nothing reimports
            AssetDatabase.ImportAsset(path);
        }
    }
}
