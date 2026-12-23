// Learning and forgetting talents.
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class TalentRules
    {
        public static bool Has(Entity e, string id) => e?.talents != null && e.talents.Contains(id);

        /// <summary>Talents that enlarge a pool.</summary>
        public static readonly (string talent, string pool, int amount)[] PoolTalents =
        {
            ("ftr_ay_3", "maneuver_dice", 1), ("rog_ay_3", "guile", 1), ("clr_ay_3", "faith", 1), ("wiz_ay_1", "arcane_ward", 4),
        };

        /// <summary>The points a level needs before a tier opens: tier 1 at level 2, tier 2 at 3, tier 3 at 5.</summary>
        public static int LevelForTier(int tier) => tier == 1 ? 2 : tier == 2 ? 3 : 5;

        public static void Learn(Sim sim, string entity, string talent, bool reset, string intentType)
        {
            var e = sim.s.E(entity);
            void Reject(string reason) => sim.Reject(intentType, reason);
            if (e == null || e.kind != "pc" || e.faction != "party" || e.classKit == null || e.dead) { Reject("Choose a living hero"); return; }
            var talents = e.talents == null ? new List<string>() : new List<string>(e.talents);
            if (reset)
            {
                if (sim.s.mode == "tactical") { Reject("Resetting talents requires calm (out of combat)"); return; }
                talents.Clear();
            }
            else
            {
                var t = Talents.Get(talent);
                int level = e.classKit.level;
                if (t == null || t.classId != e.classKit.classId || talents.Contains(t.id)) { Reject("Invalid talent for this hero"); return; }
                if (level < LevelForTier(t.tier) || talents.Count >= Talents.PointsForLevel(level)) { Reject("Insufficient level or talent points"); return; }
                if (t.tier > 1 && !talents.Exists(id =>
                {
                    var prev = Talents.Get(id);
                    return prev != null && prev.classId == t.classId && prev.branch == t.branch && prev.tier == t.tier - 1;
                })) { Reject("Learn the previous talent in this branch first"); return; }
                talents.Add(t.id);
            }
            talents.Sort(string.CompareOrdinal);
            sim.Emit(new Ev.TalentsChanged { entity = e.id, talents = talents });
        }
    }
}
