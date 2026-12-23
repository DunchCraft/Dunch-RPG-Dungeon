// The drawn cone is the truth: a hero is noticed exactly where the fan reaches, and posts cast thin shadows.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    public sealed class SightTests
    {
        static Entity Post(string id, double x, double y, string asset = "int_column") => Prop(id, asset, x, y, "blocks_los");

        [Test]
        public void SightFanMatchesSightDetailAtOverThreeHundredPoints()
        {
            var guard = Skeleton("g", 1, 4, 2, e => e.vision = new Vision(120, 6, 9));
            var lamp = Entities.MakeProp(new PropDef
            {
                id = "lamp", pos = new Tile(6, 6), light = new LightSpec(2, 5), tags = new List<string> { "light", "deco" }, blocks = false,
            });
            var w = Arena(Open(12, 9), new[] { Post("beam", 4, 4), Post("beam2", 5, 2, "dng_column"), guard, Hero("rogue", 9, 8), lamp }, "dim");
            var context = Awareness.Context(w);
            var fan = Awareness.Fan(w, w.E("g"), context, new FanView { rays = 240, step = 0.05 });
            var kinds = new SortedSet<string>(StringComparer.Ordinal);
            var wrong = new List<string>();
            int checkedPoints = 0;
            for (int i = 0; i <= 240; i += 5)
                for (double d = 0.65; d < 9; d += 0.31)
                {
                    var p = new Tile(1 + Math.Sin(fan.rays[i]) * d, 4 - Math.Cos(fan.rays[i]) * d);
                    var key = Str.Key(p);
                    if (p.x < 0 || p.y < 0 || p.x > 11 || p.y > 8 || key == "4,4" || key == "5,2") continue;
                    var runs = fan.runs[i];
                    // points within a whisker of a boundary could honestly fall either side
                    if (runs.Count == 0 || runs.Any(r => Math.Abs(r.from - d) < 0.08 || Math.Abs(r.to - d) < 0.08)) continue;
                    var drawn = runs.FirstOrDefault(r => d >= r.from && d <= r.to)?.kind ?? "none";
                    var seen = Awareness.Detail(w, w.E("g"), p, context).sight;
                    if (seen != drawn) wrong.Add($"ray {i} at {d:F2}: drawn {drawn}, seen {seen}");
                    kinds.Add(drawn);
                    checkedPoints++;
                }
            Assert.That(wrong, Is.Empty);
            Assert.That(checkedPoints, Is.GreaterThan(300));
            Assert.That(kinds, Is.EqualTo(new[] { "bright", "dim", "none" }));
        }

        [Test]
        public void APostHidesWhatIsBehindItAndNothingBesideIt()
        {
            var s = Arena(Open(12, 9), new[] { Post("beam", 4, 4) });
            Assert.That(Los.SightLine(s, new Tile(1, 4), new Tile(8, 4)), Is.False);
            Assert.That(Los.SightLine(s, new Tile(1, 4), new Tile(8, 5)), Is.True);
            Assert.That(Los.HasLineOfSight(s, new Tile(1, 4), new Tile(4, 4)), Is.True, "you can see the post itself");
            Assert.That(Los.HasLineOfSight(s, new Tile(3, 3), new Tile(5, 4)), Is.True, "a whole blocked tile would have hidden this");
            Assert.That(Los.CastRay(s, new Tile(1, 4), 1, 0, 20), Is.EqualTo(2.72).Within(1e-5), "post radius 0.28");
            var crate = Arena(Open(12, 9), new[] { Prop("c", "crate_dng", 4, 4, "blocks_los") });
            Assert.That(Los.CastRay(crate, new Tile(1, 4), 1, 0, 20), Is.EqualTo(2.5).Within(1e-5));
        }

        [Test]
        public void EveryColumnInEveryRoomBlocksSight()
        {
            var states = RoomCatalog.Ids.Select(id => Encounters.BuildEncounter(RoomCatalog.Get(id), 1)).Concat(new[] { Encounters.BuildTavernState(1) });
            var columns = states.SelectMany(s => s.entities.Values).Where(e => e.kind == "prop" && (e.asset ?? "").Contains("_column")).ToList();
            Assert.That(columns.Count, Is.GreaterThan(8));
            Assert.That(columns.Where(e => !e.opaque).Select(e => e.id), Is.Empty);
        }
    }
}
