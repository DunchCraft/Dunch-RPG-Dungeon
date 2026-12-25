// Eases a hero's elbows out of their deepest folds. Some of the pack's clips (the overhead cast, the flinch) shut an arm
// further than these clothed arms have room for: the forearm passed into the sleeve and its skin showed on top of it.
using System.Linq;
using UnityEngine;

namespace Aetherfall.View
{
    public sealed class ElbowEase : MonoBehaviour
    {
        /// <summary>Degrees of bend. Up to `From` a clip is left alone; beyond it the bend slows, and never reaches `Most`.</summary>
        public const float From = 80f, Most = 105f;

        public static float Eased(float bend) => bend <= From ? bend : From + (Most - From) * (1 - Mathf.Exp((From - bend) / (Most - From)));

        sealed class Arm
        {
            public Transform shoulder, elbow, wrist;
            /// <summary>what was last written, so that a pose the animator has not rewritten is not eased twice</summary>
            public Quaternion written;
        }

        Arm[] arms;

        Arm[] Find()
        {
            var all = GetComponentsInChildren<Transform>(true);
            Transform Joint(string name) => all.First(t => t.name == name);
            return new[] { "L", "R" }.Select(s => new Arm { shoulder = Joint(s + "_shoulder_joint"), elbow = Joint(s + "_elbow_joint"), wrist = Joint(s + "_wrist_joint") }).ToArray();
        }

        /// <summary>How far an elbow is bent now, in degrees, 0 being straight.</summary>
        public float Bend(bool left)
        {
            var arm = (arms ??= Find())[left ? 0 : 1];
            return Vector3.Angle(arm.elbow.position - arm.shoulder.position, arm.wrist.position - arm.elbow.position);
        }

        /// <summary>Eases the pose the hero is in. The game does this after every animation step; whoever poses a hero by hand calls it.</summary>
        public void Apply()
        {
            foreach (var arm in arms ??= Find())
            {
                if (arm.elbow.localRotation.Equals(arm.written)) continue;
                Vector3 upper = arm.elbow.position - arm.shoulder.position, fore = arm.wrist.position - arm.elbow.position;
                var bend = Vector3.Angle(upper, fore);
                if (bend <= From) continue;
                var held = arm.wrist.rotation;
                arm.elbow.rotation = Quaternion.AngleAxis(bend - Eased(bend), Vector3.Cross(fore, upper).normalized) * arm.elbow.rotation;
                arm.wrist.rotation = held;       // the hand keeps its angle, so a staff or blade points where the clip aimed it
                arm.written = arm.elbow.localRotation;
            }
        }

        void LateUpdate() => Apply();
    }
}
