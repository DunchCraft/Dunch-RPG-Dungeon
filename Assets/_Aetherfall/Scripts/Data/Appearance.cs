// How a hero looks under their gear: sex, build, hair and beard. It is kept as a short code on the party slot and the
// hero ("f-slender-2"), and left null when it is the class's own, so saves from before there was a choice load as before.
using System;

namespace Aetherfall.Data
{
    public struct Appearance : IEquatable<Appearance>
    {
        public const int HairStyles = 4;

        public bool female, slender, beard;
        /// <summary>0 .. HairStyles - 1</summary>
        public int hair;

        /// <summary>The fighter and wizard stay men and the cleric and rogue stay women, as their miniatures were.</summary>
        public static Appearance Of(string classId) => new Appearance
        {
            female = classId == "cleric" || classId == "rogue",
            slender = classId == "wizard" || classId == "rogue",
        };

        /// <summary>The look a code names; anything missing or damaged is the class's own.</summary>
        public static Appearance Read(string code, string classId)
        {
            var parts = code?.Split('-');
            if (parts == null || parts.Length < 3 || (parts[0] != "m" && parts[0] != "f") || (parts[1] != "muscular" && parts[1] != "slender")
                || !int.TryParse(parts[2], out var hair) || hair < 0 || hair >= HairStyles) return Of(classId);
            var female = parts[0] == "f";
            return new Appearance { female = female, slender = parts[1] == "slender", hair = hair, beard = !female && parts.Length == 4 && parts[3] == "beard" };
        }

        public string Code => $"{(female ? "f" : "m")}-{(slender ? "slender" : "muscular")}-{Engine.Str.Num(hair)}{(beard && !female ? "-beard" : "")}";

        /// <summary>What to store: null for the class's own look.</summary>
        public string Store(string classId) => Equals(Of(classId)) ? null : Code;

        /// <summary>The id of the body in the prefab catalog.</summary>
        public string Body => $"chr_hero_{(female ? "f" : "m")}_{(slender ? "slender" : "muscular")}";

        public bool Equals(Appearance o) => female == o.female && slender == o.slender && hair == o.hair && beard == o.beard;
        public override bool Equals(object o) => o is Appearance a && Equals(a);
        public override int GetHashCode() => (female ? 1 : 0) + (slender ? 2 : 0) + (beard ? 4 : 0) + hair * 8;
    }
}
