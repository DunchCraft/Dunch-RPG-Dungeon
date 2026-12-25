// The skin-through-cloth regression check: every body, every armour and mix, every clip at the poses that bend it hardest.
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.IO;
using System.Text;
using Aetherfall.EditorTools;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aetherfall.Tests.EditMode
{
    public class HeroClippingTests
    {
        static readonly string[] Bodies = { "chr_hero_f_muscular", "chr_hero_f_slender", "chr_hero_m_muscular", "chr_hero_m_slender" };

        /// <summary>
        /// Skin showing through, in square centimetres. No look may pass the ceiling in any pose. Standing, none may pass
        /// what the barest outfit shows by design (the sorceress: a band of forearm between sleeve and glove). And none may
        /// show more than it did when its pictures were reviewed, beyond a small slack: those figures are in the baseline
        /// file, one "body look worst standing" per line.
        /// </summary>
        const float Ceiling = 140f, StandingCeiling = 125f, Slack = 15f;
        const string Baseline = "Assets/_Aetherfall/Tests/EditMode/HeroClippingBaseline.txt";

        static Dictionary<string, (float worst, float standing)> Reviewed() => File.ReadAllLines(Baseline)
            .Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(p => p[0] + " " + p[1], p => (float.Parse(p[2], CultureInfo.InvariantCulture), float.Parse(p[3], CultureInfo.InvariantCulture)));

        static ModularHeroAssembler Hero(string body)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<PrefabCatalog>(PrefabBuilder.CatalogPath);
            return Object.Instantiate(catalog.Get(body).prefab).GetComponent<ModularHeroAssembler>();
        }

        /// <summary>Every armour as it comes, and the mixes that put other gloves, boots, helms and cloaks against them.</summary>
        static IEnumerable<(string name, HeroLook look)> Looks() =>
            HeroWardrobeBuilder.Armours.Select(a => (a, HeroLook.Of(a))).Concat(HeroWardrobeBuilder.Mixes().Select(m => (m.name, m.look)));

        [TestCaseSource(nameof(Bodies))]
        public void NoSkinShowsThroughClothingAtTheExtremesOfAnyClip(string body)
        {
            var hero = Hero(body);
            var baked = new Mesh();
            var report = new StringBuilder($"{body}: square cm of skin through cloth, worst pose of each look\n");
            var failures = new List<string>();
            var reviewed = Reviewed();
            var measured = new StringBuilder();
            try
            {
                var clips = HeroWardrobeBuilder.AllClips();
                var poses = 0;
                foreach (var (name, look) in Looks())
                {
                    var pieces = hero.PartsOf(look).Select(p => HeroClipping.Read(hero.Part(p))).ToList();
                    hero.Wear(look);
                    var standing = HeroClipping.ShowingThrough(pieces, baked);
                    var worst = (area: standing, clip: "rest", at: 0f);
                    foreach (var clip in clips)
                    {
                        foreach (var moment in HeroWardrobeBuilder.Extremes(hero.gameObject, clip))
                        {
                            HeroWardrobeBuilder.Pose(hero.gameObject, clip, moment);
                            var area = HeroClipping.ShowingThrough(pieces, baked);
                            poses++;
                            if (area > worst.area) worst = (area, clip.name, moment);
                        }
                    }
                    report.AppendLine($"  {name,-14} {worst.area,6:F1}   {worst.clip} at {worst.at:F2}   standing {standing:F1}");
                    measured.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2:F1} {3:F1}", body, name, worst.area, standing));
                    if (worst.area > Ceiling) failures.Add($"{name}: {worst.area:F0} cm2 in {worst.clip} at {worst.at:F2}, over the ceiling");
                    if (standing > StandingCeiling) failures.Add($"{name}: {standing:F0} cm2 standing");
                    if (!reviewed.TryGetValue($"{body} {name}", out var was)) failures.Add($"{name}: no reviewed figure in the baseline");
                    else if (worst.area > was.worst + Slack || standing > was.standing + Slack)
                        failures.Add($"{name}: {worst.area:F0} cm2 in {worst.clip} at {worst.at:F2} and {standing:F0} standing, reviewed at {was.worst:F0} and {was.standing:F0}");
                }
                report.AppendLine($"  {poses} poses");
            }
            finally
            {
                Object.DestroyImmediate(baked);
                Object.DestroyImmediate(hero.gameObject);
                Directory.CreateDirectory("Builds/Screenshots");
                File.WriteAllText($"Builds/Screenshots/18b_clipping_{body}.txt", report.ToString());
                // the same figures in the baseline's form, to be copied over once new pictures have been looked at
                File.WriteAllText($"Builds/Screenshots/18b_clipping_{body}.measured.txt", measured.ToString());
                TestContext.WriteLine(report.ToString());
            }
            Assert.That(failures, Is.Empty);
        }

        /// <summary>
        /// The control: armour's own surface posing as skin. Lying just inside the armour it is not seen; pushed 5 mm out
        /// through it, it is, in every region of the body and in a bent pose as much as a standing one.
        /// </summary>
        [TestCaseSource(nameof(Bodies))]
        public void TheCheckSeesSkinPushedOutThroughArmour(string body)
        {
            var hero = Hero(body);
            var baked = new Mesh();
            try
            {
                foreach (var name in new[] { "idle", "slash_2h", "sneak" })
                {
                    var clip = HeroWardrobeBuilder.AllClips().Single(c => c.name == name);
                    HeroWardrobeBuilder.Pose(hero.gameObject, clip, 0.4f);
                    float Through(float swell)
                    {
                        var armour = HeroClipping.Read(hero.Part("mail_torso"));
                        var skin = HeroClipping.Read(hero.Part("mail_torso"));
                        for (var t = 0; t < skin.skin.Length; t++) skin.skin[t] = true;
                        skin.swell = swell;
                        return HeroClipping.ShowingThrough(new[] { armour, skin }, baked);
                    }
                    var inside = Through(-0.005f);
                    var outside = Through(0.005f);
                    TestContext.WriteLine($"{body} {name}: inside the armour {inside:F0} cm2, pushed through it {outside:F0} cm2");
                    Assert.That(outside, Is.GreaterThan(2000f), name);
                    Assert.That(outside, Is.GreaterThan(inside * 4), name);
                }
            }
            finally
            {
                Object.DestroyImmediate(baked);
                Object.DestroyImmediate(hero.gameObject);
            }
        }
    }
}
