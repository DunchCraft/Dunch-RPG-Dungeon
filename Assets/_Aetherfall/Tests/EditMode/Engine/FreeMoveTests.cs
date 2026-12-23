// Creatures stand anywhere, walk in straight lines, collide as circles and are stopped at the exact spot.
using System;
using System.Linq;
using Aetherfall.Engine;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    public sealed class FreeMoveTests
    {
        static double Far(Tile a, double x, double y) => Math.Sqrt((a.x - x) * (a.x - x) + (a.y - y) * (a.y - y));

        [Test]
        public void AHeroStopsExactlyWhereToldToAHundredth()
        {
            var s = Arena(Open(8, 8), new[] { Hero("fighter", 1, 1) });
            s.surfaces["4,3"] = new Surface("water", -1);
            var st = new Store(s);
            st.Move("fighter", 4.12345, 2.71);
            Assert.That(st.state.E("fighter").pos, Is.EqualTo(new Tile(4.12, 2.71)));
            Assert.That(st.state.surfaces[Str.Key(4.12, 2.71)].kind, Is.EqualTo("water"));
            AssertReplays(st);
        }

        [Test]
        public void NonsenseCoordinatesAreRefused([Values(double.NaN, 99.0, -3.0)] double x)
        {
            var st = new Store(Arena(Open(4, 4), new[] { Hero("fighter", 1, 1) }));
            Assert.That(st.Move("fighter", x, 1)[0], Is.TypeOf<Ev.MoveRejected>());
        }

        [Test]
        public void TwoHeroesStandSideBySideInADoorwayButNotInsideEachOther()
        {
            var s = Arena(Open(6, 4), new[] { Hero("fighter", 2, 1), Hero("rogue", 5, 3) });
            Assert.That(Pathfinding.CanStand(s, "rogue", new Tile(2.62, 1)), Is.True, "0.62 apart");
            Assert.That(Pathfinding.CanStand(s, "rogue", new Tile(2.5, 1)), Is.False, "overlapping circles");
            var st = new Store(s);
            st.Move("rogue", 2.62, 1);
            Assert.That(st.state.E("rogue").pos, Is.EqualTo(new Tile(2.62, 1)));
            Assert.That(Grid.Span(new Tile(2, 1), new Tile(2.62, 1)), Is.EqualTo(1));
        }

        [Test]
        public void KeepsClearOfWallsRockAndFurniture()
        {
            var edges = new[] { new TemplateEdge { x = 0, y = 0, dir = "S", kind = "wall" } };
            var s = Arena(new[] { "....", "..#.", "...." }, new[] { Hero("fighter", 3, 0), Prop("box", "crate_dng", 3, 2) }, "dark", edges, 1);
            Assert.That(Pathfinding.CanStand(s, "fighter", new Tile(0, 0.19)), Is.True);
            Assert.That(Pathfinding.CanStand(s, "fighter", new Tile(0, 0.3)), Is.False, "wall under cell (0,0)");
            Assert.That(Pathfinding.CanStand(s, "fighter", new Tile(1.3, 1)), Is.False, "rock");
            Assert.That(Pathfinding.CanStand(s, "fighter", new Tile(2.3, 2)), Is.False, "crate");
            var near = Pathfinding.NearestStand(s, "fighter", new Tile(1.4, 1)).Value;
            Assert.That(Pathfinding.CanStand(s, "fighter", near), Is.True);
            Assert.That(Far(near, 1.4, 1), Is.LessThan(0.35));
        }

        [Test]
        public void AlliesAreWalkedPastEnemiesWalkedAroundAndTheFallenSteppedOver()
        {
            EngineState At(Action<Entity> change) => Arena(Open(7), new[] { Hero("fighter", 0, 1), Hero("rogue", 3, 1, change) });
            var goal = new Tile(6, 1);
            Assert.That(Pathfinding.FindPath(At(null), "fighter", goal).path, Has.Count.EqualTo(1));
            var round = Pathfinding.FindPath(At(e => e.faction = "hostile"), "fighter", goal);
            Assert.That(round.path.Count, Is.GreaterThan(1));
            Assert.That(round.cost, Is.LessThan(6.5));
            Assert.That(Pathfinding.FindPath(At(e => { e.faction = "hostile"; e.dead = true; e.blocks = false; }), "fighter", goal).cost, Is.EqualTo(6));
        }

        [Test]
        public void OpenGroundIsOneStraightLegAtAnyAngle()
        {
            var s = Arena(Open(12, 9), new[] { Hero("fighter", 0.3, 0.4) });
            var r = Pathfinding.FindPath(s, "fighter", new Tile(9.37, 6.81));
            Assert.That(r.path, Is.EqualTo(new[] { new Tile(9.37, 6.81) }));
            Assert.That(r.cost, Is.EqualTo(Math.Sqrt(9.07 * 9.07 + 6.41 * 6.41)).Within(0.005));
        }

        [Test]
        public void AnEnemyStrikesAsYouPassOutOfReachNotATileLater()
        {
            var st = new Store(InCombat(Arena(Open(10), new[]
            {
                Hero("fighter", 3, 1, e => { e.hp = 200; e.maxHp = 200; }), Skeleton("sk", 2, 1, 2),
            }), "fighter", "sk"));
            var events = st.Move("fighter", 8, 1.4);
            Assert.That(events.Of<Ev.OpportunityAttack>(), Has.Count.EqualTo(1));
            var first = events.Of<Ev.Moved>()[0].path.Last();
            Assert.That(Far(first, 2, 1), Is.GreaterThan(1.2).And.LessThanOrEqualTo(1.45));

            var near = new Store(InCombat(Arena(Open(10), new[] { Hero("fighter", 3, 1), Skeleton("sk", 2, 1, 2) }), "fighter", "sk"));
            Assert.That(near.Move("fighter", 2.9, 1.8).Of<Ev.OpportunityAttack>(), Is.Empty, "shuffling around inside its reach is free");
        }

        [TestCase(2.44, true), TestCase(2.5, false)]
        public void MeleeReachesOnePointFourFive(double x, bool reaches) =>
            Assert.That(Combat.PreviewAttack(Arena(Open(6), new[] { Hero("fighter", x, 1), Skeleton("sk", 1, 1, 2) }), "fighter", "sk").ok, Is.EqualTo(reaches));

        [Test]
        public void ATrapGoesOffOnceAtTheFirstStepOverItsEdge()
        {
            var st = new Store(Arena(Open(10), new[] { Hero("fighter", 0, 1), Plate("plate", 4, 1, 40, 1) }));
            var events = st.Move("fighter", 8, 1);
            Assert.That(events.Of<Ev.TrapTriggered>(), Has.Count.EqualTo(1));
            Assert.That(st.state.E("fighter").pos.x, Is.GreaterThanOrEqualTo(3.5).And.LessThan(3.75));
            AssertReplays(st);
        }

        [Test]
        public void FireBurnsOncePerTileEnteredNotOncePerFootstep()
        {
            var s = Arena(Open(8, 1), new[] { Hero("fighter", 0, 0, e => { e.hp = 100; e.maxHp = 100; }) });
            s.surfaces["3,0"] = new Surface("fire", 9);
            var events = new Store(s).Move("fighter", 6, 0);
            Assert.That(events.Of<Ev.Damaged>().Count(d => d.entity == "fighter"), Is.EqualTo(1));
        }

        [Test]
        public void ADoorIsReachedFromItsThresholdNotThroughTheWallBesideIt()
        {
            var g = Grid.FromPlan(new[] { "....", "...." }, new[]
            {
                new TemplateEdge { x = 1, y = 0, dir = "S", kind = "door", door = new DoorInfo { state = "closed" } },
                new TemplateEdge { x = 0, y = 0, dir = "S", kind = "wall" },
                new TemplateEdge { x = 0, y = 0, dir = "E", kind = "wall" },
            });
            bool At(double x, double y) => Grid.AtDoorway(g, new Tile(x, y), 1, 0, "S");
            Assert.That(new[] { At(1, 0), At(1.3, 0.1), At(1.6, 0.3), At(1, 1.2) }, Is.All.True);
            Assert.That(new[] { At(1, -0.3), At(2, 0), At(0.45, 0.19) }, Is.All.False);
        }
    }
}
