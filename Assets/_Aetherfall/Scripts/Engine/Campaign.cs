// What a party keeps between encounters, and levelling up.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class Carryover
    {
        public SMap<Build> heroes = new SMap<Build>();
        public SMap<int> stash = new SMap<int>();
        public SMap<int> inventory = new SMap<int>();
    }

    public static class Campaign
    {
        public static List<Entity> Members(EngineState s)
        {
            var list = new List<Entity>();
            foreach (var e in s.entities.Values)
                if (e.faction == "party" && (e.kind == "pc" || e.kind == "npc")) list.Add(e);
            return list;
        }

        public static int PartyLevel(EngineState s)
        {
            var pc = Members(s).Find(e => e.kind == "pc");
            return pc?.classKit?.level ?? 1;
        }

        public static Carryover Extract(EngineState s)
        {
            var heroes = s.reserveBuilds?.Copy(b => b.Copy()) ?? new SMap<Build>();
            foreach (var e in Members(s))
            {
                var cls = e.classKit?.classId;
                if (cls != null && cls != "monster")
                    heroes[cls] = new Build { equipped = e.equipped?.Copy() ?? new SMap<string>(), talents = e.talents == null ? new List<string>() : new List<string>(e.talents) };
            }
            return new Carryover { heroes = heroes, stash = s.stash.Copy(), inventory = s.inventory.Copy() };
        }

        private static void ApplyBuild(Entity e, Build build)
        {
            var kit = e.classKit;
            var cls = kit.classId;
            e.equipped = build.equipped.Copy();
            if (cls == "rogue" && kit.level >= 3)
            {
                if (e.equipped.Get("main_hand") == "shortsword") e.equipped["main_hand"] = "rapier";
                if (e.equipped.Get("armor") == "leather") e.equipped["armor"] = "studded";
            }
            e.gear = Equipment.GearFor(e.equipped);
            var learned = new List<string>();
            foreach (var id in build.talents)
            {
                var t = Talents.Get(id);
                if (t == null || t.classId != cls || learned.Contains(id) || kit.level < TalentRules.LevelForTier(t.tier)) continue;
                if (learned.Count >= Talents.PointsForLevel(kit.level)) break;
                if (t.tier == 1 || learned.Exists(k => Talents.Get(k)?.branch == t.branch && Talents.Get(k)?.tier == t.tier - 1)) learned.Add(id);
            }
            e.talents = learned;
            foreach (var (talent, key, n) in TalentRules.PoolTalents)
            {
                var pool = kit.pools.Get(key);
                if (pool != null && learned.Contains(talent)) { pool.max += n; pool.cur += n; }
            }
            e.maxHp = e.hp = e.maxHp.Value + Equipment.Bonus(e, i => i.hpBonus);
        }

        /// <summary>Apply only to a fresh encounter. Absent classes stay on the bench when the party size changes.</summary>
        public static EngineState Apply(EngineState s, Carryover carry)
        {
            s.inventory = carry.inventory.Copy();
            s.stash = carry.stash.Copy();
            if (s.grid.roomId == "t00_boar_and_bone")
                foreach (var kv in Props.StartingPouch())
                    s.inventory[kv.Key] = Math.Max(kv.Value, s.inventory.Get(kv.Key));
            var reserve = carry.heroes.Copy(b => b.Copy());
            foreach (var e in Members(s))
            {
                var cls = e.classKit?.classId;
                if (cls == null || cls == "monster" || reserve.Get(cls) == null) continue;
                ApplyBuild(e, reserve[cls]);
                reserve.Remove(cls);
            }
            s.reserveBuilds = reserve;
            return s;
        }

        /// <summary>
        /// Rebuild the level-dependent values from the class tables used at encounter start, keeping wounds, spent resources,
        /// status effects and the player's reaction settings.
        /// </summary>
        public static void Advance(EngineState s, int level)
        {
            foreach (var e in Members(s))
            {
                var old = e.classKit;
                if (old == null || e.dead || old.level >= level) continue;
                bool hire = old.classId == "monster";
                var cls = hire ? (e.asset == "pc_cleric" ? "cleric" : "fighter") : old.classId;
                var next = Creatures.Hero(cls, e.pos, level, e.id);
                if (hire) next.maxHp = Quantize.RoundHalfUp(next.maxHp.Value * .8);
                ApplyBuild(next, new Build { equipped = e.equipped ?? new SMap<string>(), talents = e.talents ?? new List<string>() });
                var kit = next.classKit;
                if (hire) kit.classId = "monster";
                foreach (var kv in kit.pools)
                {
                    var prev = old.pools.Get(kv.Key);
                    var p = kv.Value;
                    if (prev != null) p.cur = Math.Max(0, Math.Min(p.max, prev.cur + p.max - prev.max));
                }
                foreach (var kv in old.reactionsArmed) kit.reactionsArmed[kv.Key] = kv.Value;
                if (old.hdSpent) kit.hdSpent = true;
                var hp = e.hp > 0 ? e.hp + next.maxHp - e.maxHp : e.hp;
                e.hp = hp; e.maxHp = next.maxHp; e.classKit = kit; e.profBonus = next.profBonus; e.stats = next.stats;
                e.attack = next.attack; e.ac = next.ac; e.equipped = next.equipped; e.gear = next.gear;
            }
        }
    }
}
