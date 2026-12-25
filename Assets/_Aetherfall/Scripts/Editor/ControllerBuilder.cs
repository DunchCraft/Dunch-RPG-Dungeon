using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.View;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using P = Aetherfall.View.AnimParams;

namespace Aetherfall.EditorTools
{
    /// <summary>Builds the two animator state machines from code, plus one clip-override controller per creature.</summary>
    [NoAutoStaticsCleanup]
    public static class ControllerBuilder
    {
        public const string Folder = ArtCatalog.Root + "/Animation";
        public const string HeroPath = Folder + "/HeroHumanoid.controller", CreaturePath = Folder + "/GenericCreature.controller";

        /// <summary>Creature clips by role. A creature without its own clip for a role keeps its idle there.</summary>
        static readonly (string state, string[] clips)[] CreatureRoles =
        {
            ("Idle", new[] { "idle", "idle_disguised", "idle_orbit", "idle_hover", "idle_float" }),
            ("Move", new[] { "move" }),
            ("Attack", new[] { "attack_slam", "ambush_bite", "slash_flurry", "zap_cast", "strike" }),
            ("Hit", new[] { "hit" }),
            ("Death", new[] { "death", "death_burst" })
        };

        public static string OverridePath(string creature) => $"{Folder}/Creatures/{creature}.overrideController";

        public static AnimationClip[] ClipsIn(string fbx) => AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview")).ToArray();

        // ---------------------------------------------------------------- heroes

        public static AnimatorController BuildHero(ArtCatalog catalog)
        {
            var clips = catalog.assets.Values.Where(a => a.kind == "animation").ToDictionary(a => a.clip, a => ClipsIn(a.fbx).Single(c => c.name == a.clip));
            var jump = JumpClipBuilder.Build(catalog, clips["idle"], clips["sneak"]);
            var grip = HandGripBuilder.Build();
            var c = Fresh(HeroPath);
            Param(c, AnimatorControllerParameterType.Float, P.Speed, P.LeapRate);
            Param(c, AnimatorControllerParameterType.Trigger, P.Jump);
            Param(c, AnimatorControllerParameterType.Bool, P.Combat, P.Sneak, P.Downed, P.Dead);
            Param(c, AnimatorControllerParameterType.Trigger, P.Slash, P.SlashHeavy, P.SlashTwoHanded, P.Shoot, P.CastOneHanded, P.CastTwoHanded, P.CastBuff, P.Dodge, P.Hit);
            var sm = c.layers[0].stateMachine;

            var idle = State(sm, "Idle", clips["idle"], 0, 0);
            var ready = State(sm, "IdleCombat", clips["idle_combat"], 0, 1);
            var move = State(sm, "Move", MoveTree(c, clips["walk"], clips["run"]), 1, 0);
            var sneak = State(sm, "Sneak", clips["sneak"], 1, 1);
            // the sneak clip doubles as the hidden stance: held still a third of the way in
            var hide = State(sm, "Hide", clips["sneak"], 1, 2); hide.speed = 0; hide.cycleOffset = 0.33f;
            sm.defaultState = idle;

            Go(idle, ready, 0.2f, (P.Combat, true)); Go(ready, idle, 0.2f, (P.Combat, false));
            foreach (var s in new[] { idle, ready })
            {
                Go(s, move, 0.12f, (P.Sneak, false)).AddCondition(AnimatorConditionMode.Greater, 0.1f, P.Speed);
                Go(s, sneak, 0.15f, (P.Sneak, true)).AddCondition(AnimatorConditionMode.Greater, 0.1f, P.Speed);
                Go(s, hide, 0.2f, (P.Sneak, true)).AddCondition(AnimatorConditionMode.Less, 0.1f, P.Speed);
            }
            Go(move, ready, 0.15f, (P.Combat, true)).AddCondition(AnimatorConditionMode.Less, 0.1f, P.Speed);
            Go(move, idle, 0.15f, (P.Combat, false)).AddCondition(AnimatorConditionMode.Less, 0.1f, P.Speed);
            Go(move, sneak, 0.15f, (P.Sneak, true)).AddCondition(AnimatorConditionMode.Greater, 0.1f, P.Speed);
            Go(sneak, hide, 0.2f, (P.Sneak, true)).AddCondition(AnimatorConditionMode.Less, 0.1f, P.Speed);
            Go(hide, sneak, 0.15f, (P.Sneak, true)).AddCondition(AnimatorConditionMode.Greater, 0.1f, P.Speed);
            Go(sneak, move, 0.15f, (P.Sneak, false)).AddCondition(AnimatorConditionMode.Greater, 0.1f, P.Speed);
            foreach (var s in new[] { sneak, hide }) Settle(s, idle, ready, 0.2f, false, P.Sneak);

            // falling comes first, so a killing blow never plays out as a flinch
            var down = State(sm, "Downed", clips["downed"], 3, 0); var dead = State(sm, "Death", clips["death"], 3, 1);
            Any(sm, dead, 0.1f, (P.Dead, true), (P.Downed, false));      // someone who dies while down stays down
            Any(sm, down, 0.1f, (P.Downed, true), (P.Dead, false));
            Go(down, ready, 0.35f, (P.Downed, false), (P.Dead, false)); Go(dead, ready, 0.35f, (P.Downed, false), (P.Dead, false));

            var row = 0;
            foreach (var (trigger, clip) in new[] { (P.Hit, "hit"), (P.Dodge, "dodge"), (P.Slash, "slash"), (P.SlashHeavy, "slash_heavy"), (P.SlashTwoHanded, "slash_2h"),
                (P.Shoot, "bow_shot"), (P.CastOneHanded, "cast_1h"), (P.CastTwoHanded, "cast_2h"), (P.CastBuff, "cast_buff") })
            {
                var s = State(sm, trigger, clips[clip], 2, row++);
                Any(sm, s, 0.08f, (trigger, null), (P.Dead, false), (P.Downed, false));
                Settle(s, idle, ready, 0.2f, true, null);
            }
            var leap = State(sm, P.Jump, jump, 2, row++);
            leap.speedParameterActive = true; leap.speedParameter = P.LeapRate;
            Any(sm, leap, 0.06f, (P.Jump, null), (P.Dead, false), (P.Downed, false));
            Settle(leap, idle, ready, 0.12f, true, null);
            var rates = c.parameters;
            foreach (var p in rates) if (p.name == P.LeapRate) p.defaultFloat = 1;
            c.parameters = rates;
            foreach (var left in new[] { false, true })
            {
                var layer = new AnimatorControllerLayer
                {
                    name = left ? P.GripLeft : P.GripRight, avatarMask = HandGripBuilder.Mask(left), defaultWeight = 0,
                    stateMachine = new AnimatorStateMachine { name = left ? P.GripLeft : P.GripRight, hideFlags = HideFlags.HideInHierarchy },
                };
                AssetDatabase.AddObjectToAsset(layer.stateMachine, c);
                layer.stateMachine.defaultState = State(layer.stateMachine, "Fist", grip, 0, 0);
                c.AddLayer(layer);
            }
            EditorUtility.SetDirty(c);
            return c;
        }

        static BlendTree MoveTree(AnimatorController c, AnimationClip walk, AnimationClip run)
        {
            var tree = new BlendTree { name = "Move", blendType = BlendTreeType.Simple1D, blendParameter = P.Speed, useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(tree, c);
            tree.AddChild(walk, 1); tree.AddChild(run, 2);
            return tree;
        }

        // ---------------------------------------------------------------- creatures

        public static AnimatorController BuildCreature()
        {
            var c = Fresh(CreaturePath);
            var slots = AssetDatabase.LoadAllAssetsAtPath(CreaturePath).OfType<AnimationClip>().ToDictionary(s => s.name);
            Param(c, AnimatorControllerParameterType.Float, P.Speed);
            Param(c, AnimatorControllerParameterType.Bool, P.Dead);
            Param(c, AnimatorControllerParameterType.Trigger, P.Attack, P.Hit);
            var sm = c.layers[0].stateMachine;
            var states = new Dictionary<string, AnimatorState>();
            var row = 0;
            foreach (var (name, _) in CreatureRoles)
            {
                // empty stand-ins: each creature's override controller supplies the real clip
                var id = "slot_" + name.ToLowerInvariant();
                if (!slots.TryGetValue(id, out var slot)) AssetDatabase.AddObjectToAsset(slot = new AnimationClip { name = id, frameRate = 30 }, c);
                states[name] = State(sm, name, slot, row / 3, row++ % 3);
            }
            sm.defaultState = states["Idle"];
            Go(states["Idle"], states["Move"], 0.15f).AddCondition(AnimatorConditionMode.Greater, 0.1f, P.Speed);
            Go(states["Move"], states["Idle"], 0.15f).AddCondition(AnimatorConditionMode.Less, 0.1f, P.Speed);
            Any(sm, states["Death"], 0.08f, (P.Dead, true));
            Go(states["Death"], states["Idle"], 0.3f, (P.Dead, false));
            states["Death"].AddStateMachineBehaviour<FadeEmissionOnDeath>();
            foreach (var (state, trigger) in new[] { ("Hit", P.Hit), ("Attack", P.Attack) })
            {
                Any(sm, states[state], 0.06f, (trigger, null), (P.Dead, false));
                var back = Go(states[state], states["Idle"], 0.15f); back.hasExitTime = true; back.exitTime = 0.95f;
            }
            EditorUtility.SetDirty(c);
            return c;
        }

        public static AnimatorOverrideController BuildOverride(AnimatorController creature, ArtCatalog.Asset a)
        {
            var clips = ClipsIn(a.fbx).ToDictionary(c => c.name);
            AnimationClip Role(string[] names) => names.Where(clips.ContainsKey).Select(n => clips[n]).FirstOrDefault();
            var idle = Role(CreatureRoles[0].clips) ?? throw new InvalidOperationException($"{a.id} has no idle clip");
            var o = AssetFiles.LoadOrCreate(OverridePath(a.id), () => new AnimatorOverrideController(creature));
            var list = new SerializedObject(o); list.FindProperty("m_Clips").ClearArray(); list.ApplyModifiedPropertiesWithoutUndo();     // or pairs from an older build linger
            o.runtimeAnimatorController = creature;
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            foreach (var slot in creature.animationClips)
                pairs.Add(new KeyValuePair<AnimationClip, AnimationClip>(slot, Role(CreatureRoles.Single(r => slot.name == "slot_" + r.state.ToLowerInvariant()).clips) ?? idle));
            o.ApplyOverrides(pairs);
            EditorUtility.SetDirty(o);
            return o;
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Empties an existing controller rather than replacing the file, which would break every prefab that points at it.</summary>
        static AnimatorController Fresh(string path)
        {
            AssetFiles.EnsureFolder(path);
            var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (c == null) return AnimatorController.CreateAnimatorControllerAtPath(path);
            // the stand-in clips stay: every override controller refers to them by id
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path)) if (o != null && o != c && !(o is AnimationClip)) UnityEngine.Object.DestroyImmediate(o, true);
            c.parameters = Array.Empty<AnimatorControllerParameter>();
            c.layers = Array.Empty<AnimatorControllerLayer>();
            c.AddLayer("Base Layer");
            return c;
        }

        static void Param(AnimatorController c, AnimatorControllerParameterType type, params string[] names) { foreach (var n in names) c.AddParameter(n, type); }

        static AnimatorState State(AnimatorStateMachine sm, string name, Motion motion, int column, int row)
        {
            var s = sm.AddState(name, new Vector3(320 + column * 260, row * 70));
            s.motion = motion;
            return s;
        }

        static AnimatorStateTransition Go(AnimatorState from, AnimatorState to, float fade, params (string name, bool? on)[] when) => Set(from.AddTransition(to), fade, when);

        static void Any(AnimatorStateMachine sm, AnimatorState to, float fade, params (string name, bool? on)[] when)
        {
            var t = Set(sm.AddAnyStateTransition(to), fade, when);
            t.canTransitionToSelf = when[0].on == null;      // a second blow restarts the flinch; a held flag must not restart the fall
        }

        static AnimatorStateTransition Set(AnimatorStateTransition t, float fade, (string name, bool? on)[] when)
        {
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = fade;
            foreach (var (name, on) in when) t.AddCondition(on == false ? AnimatorConditionMode.IfNot : AnimatorConditionMode.If, 0, name);
            return t;
        }

        /// <summary>Returns to whichever standing pose fits: when the clip ends, or as soon as a flag drops.</summary>
        static void Settle(AnimatorState from, AnimatorState idle, AnimatorState ready, float fade, bool atEnd, string flag)
        {
            foreach (var (to, combat) in new[] { (ready, true), (idle, false) })
            {
                var t = Go(from, to, fade, (P.Combat, combat));
                if (atEnd) { t.hasExitTime = true; t.exitTime = 0.92f; }
                if (flag != null) { t.AddCondition(AnimatorConditionMode.IfNot, 0, flag); t.AddCondition(AnimatorConditionMode.Less, 0.1f, P.Speed); }
            }
        }
    }
}
