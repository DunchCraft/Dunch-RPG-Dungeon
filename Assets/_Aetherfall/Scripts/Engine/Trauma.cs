// Lasting wounds. A hero who loses hit points also takes a fifth of the loss as Trauma, and nothing but a healing
// draught or a rest can heal above the ceiling it leaves. This keeps cooldown healing from undoing a whole fight.
using System;

namespace Aetherfall.Engine
{
    public static class Trauma
    {
        /// <summary>Only the party carries wounds: heroes and their hirelings.</summary>
        public static bool Applies(Entity e) => e.faction == "party" && e.classKit != null;
        /// <summary>20% of the hit points lost, rounded half up: a blow of 1 or 2 leaves nothing, 3 to 7 leave 1, 8 leaves 2.</summary>
        public static int From(int lost) => (lost * 20 + 50) / 100;
        public static int Of(Entity e) => e.trauma ?? 0;
        /// <summary>The most hit points healing can reach right now.</summary>
        public static int Ceiling(Entity e) => (e.maxHp ?? int.MaxValue) - Of(e);

        /// <summary>Store a new value, kept within 0 .. maxHp - 1.</summary>
        public static void Set(Entity e, int trauma)
        {
            int v = Math.Max(0, Math.Min(trauma, (e.maxHp ?? 1) - 1));
            e.trauma = v > 0 ? v : (int?)null;
        }
    }
}
