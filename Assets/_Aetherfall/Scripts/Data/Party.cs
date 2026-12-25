// The party roster: one to four heroes in numbered slots, any class in any slot, each with a name and a trim colour.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;

namespace Aetherfall.Data
{
    public sealed class HeroSlot
    {
        /// <summary>hero_1 .. hero_4. A draft keeps the id the hero came with, or null for a newcomer.</summary>
        public string id;
        public string name, classId;
        /// <summary>index into Party.Tints; 0 keeps the class's own colours</summary>
        public int tint;
        /// <summary>an Appearance code, or null for the class's own look</summary>
        public string look;
        public HeroSlot Copy() => (HeroSlot)MemberwiseClone();
    }

    [NoAutoStaticsCleanup]     // read-only tables
    public static class Party
    {
        public const int Max = 4, NameLength = 16;

        public static readonly IReadOnlyList<(string name, int colour)> Tints = new[]
        {
            ("Natural", 0), ("Crimson", 0xd2463c), ("Azure", 0x3f86e0), ("Verdant", 0x3fae62), ("Amber", 0xe09a2c), ("Violet", 0x9a5cd0), ("Ivory", 0xd9d4c4),
        };

        static readonly string[] Order = { "fighter", "rogue", "wizard", "cleric" };
        static readonly string[] Numerals = { "", " II", " III", " IV" };

        public static string SlotId(int index) => "hero_" + Str.Num(index + 1);

        public static List<HeroSlot> Default() => Of(Order);

        /// <summary>A fresh party of these classes, numbered, named and coloured apart.</summary>
        public static List<HeroSlot> Of(params string[] classes)
        {
            var party = new List<HeroSlot>();
            foreach (var cls in classes.Take(Max))
            {
                var slot = Newcomer(party, cls);
                slot.id = SlotId(party.Count);
                party.Add(slot);
            }
            return party;
        }

        /// <summary>A hero to add to this party: a name and a colour nobody there is using.</summary>
        public static HeroSlot Newcomer(IReadOnlyList<HeroSlot> party, string cls) =>
            new HeroSlot { classId = cls, name = FreeName(party, cls), tint = FreeTint(party, cls) };

        /// <summary>"Wizard", then "Wizard II" and so on.</summary>
        public static string FreeName(IReadOnlyList<HeroSlot> party, string cls)
        {
            foreach (var numeral in Numerals)
            {
                var name = Classes.Name(cls) + numeral;
                if (!party.Any(s => s.name == name)) return name;
            }
            return Classes.Name(cls);
        }

        /// <summary>The first of a class wears its own colours; the next of the same class takes a trim of its own.</summary>
        public static int FreeTint(IReadOnlyList<HeroSlot> party, string cls)
        {
            var taken = party.Where(s => s.classId == cls).Select(s => s.tint).ToList();
            for (var i = 0; i < Tints.Count; i++)
                if (!taken.Contains(i)) return i;
            return 0;
        }

        /// <summary>A name as typed, made fit to show: short, one line, letters and figures.</summary>
        public static string CleanName(string name, string fallback)
        {
            var s = Regex.Replace(name ?? "", @"[^\p{L}\p{N} '\-.]", "").Trim();
            if (s.Length > NameLength) s = s.Substring(0, NameLength).Trim();
            return s.Length > 0 ? s : fallback;
        }

        public static bool Valid(IReadOnlyList<HeroSlot> party) =>
            party != null && party.Count >= 1 && party.Count <= Max
            && party.All(s => s != null && Array.IndexOf(Classes.Ids, s.classId) >= 0 && s.tint >= 0 && s.tint < Tints.Count && !string.IsNullOrEmpty(s.name))
            && party.Select(s => s.id).Distinct().Count() == party.Count;

        public static Entity Hero(HeroSlot slot, Tile pos, int level)
        {
            var e = Creatures.Hero(slot.classId, pos, level, slot.id);
            e.name = slot.name;
            e.look = Appearance.Read(slot.look, slot.classId).Store(slot.classId);
            if (slot.tint > 0 && slot.tint < Tints.Count) e.tint = Tints[slot.tint].colour;
            return e;
        }

        /// <summary>The heroes standing on a board, in slot order. Old saves name them by class; those keep the old order.</summary>
        public static List<HeroSlot> On(EngineState s)
        {
            int Rank(Entity e) => e.id.StartsWith("hero_", StringComparison.Ordinal) ? 0 : 1 + Math.Max(0, Array.IndexOf(Order, e.classKit.classId));
            var heroes = s.entities.Values.Where(e => e.kind == "pc" && e.faction == "party" && e.classKit != null && Array.IndexOf(Classes.Ids, e.classKit.classId) >= 0).ToList();
            return Sorting.Stable(heroes, (a, b) =>
            {
                var c = Rank(a).CompareTo(Rank(b));
                return c != 0 ? c : string.CompareOrdinal(a.id, b.id);
            }).Take(Max).Select(e => new HeroSlot
            {
                id = e.id, name = e.name, classId = e.classKit.classId, look = e.look,
                tint = Math.Max(0, Tints.ToList().FindIndex(t => t.colour == (e.tint ?? 0))),
            }).ToList();
        }

        /// <summary>
        /// Seat a draft in numbered slots. Gear and talents follow each hero to their new number; whoever left, or
        /// changed class, puts what they had found back in the stash.
        /// </summary>
        public static (List<HeroSlot> party, Carryover carry) Muster(IReadOnlyList<HeroSlot> draft, Carryover carry)
        {
            var party = new List<HeroSlot>();
            var moves = new List<(string was, string id, string cls)>();
            foreach (var slot in draft.Take(Max))
            {
                var next = slot.Copy();
                next.id = SlotId(party.Count);
                next.name = CleanName(next.name, Classes.Name(next.classId));
                next.look = Appearance.Read(next.look, next.classId).Store(next.classId);
                party.Add(next);
                moves.Add((slot.id, next.id, next.classId));
            }
            return (party, carry == null ? new Carryover() : Campaign.Reassign(carry, moves));
        }
    }
}
