using UnityEngine;

namespace Aetherfall.View
{
    /// <summary>Parameter names shared by the generated animator controllers and the code that drives them.</summary>
    public static class AnimParams
    {
        // floats and flags
        public const string Speed = "Speed";      // 0 standing, 1 walking, 2 running
        public const string Combat = "Combat", Sneak = "Sneak", Downed = "Downed", Dead = "Dead";
        public const string LeapRate = "LeapRate";   // how fast the jump clip plays, to fit the leap

        // one-shot triggers: heroes
        public const string Slash = "Slash", SlashHeavy = "SlashHeavy", SlashTwoHanded = "SlashTwoHanded", Shoot = "Shoot";
        public const string CastOneHanded = "CastOneHanded", CastTwoHanded = "CastTwoHanded", CastBuff = "CastBuff", Dodge = "Dodge";
        public const string Jump = "Jump";

        // one-shot triggers: heroes and creatures
        public const string Hit = "Hit";
        public const string Attack = "Attack";    // creatures only

        // hero layers that close a hand around what it holds
        public const string GripRight = "GripRight", GripLeft = "GripLeft";

        public static readonly int SpeedId = Animator.StringToHash(Speed);
        public static readonly int CombatId = Animator.StringToHash(Combat);
        public static readonly int SneakId = Animator.StringToHash(Sneak);
        public static readonly int DownedId = Animator.StringToHash(Downed);
        public static readonly int DeadId = Animator.StringToHash(Dead);
        public static readonly int LeapRateId = Animator.StringToHash(LeapRate);
    }
}
