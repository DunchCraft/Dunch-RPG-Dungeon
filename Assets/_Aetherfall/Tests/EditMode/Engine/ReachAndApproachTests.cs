// Walls stop blows, a click from too far walks in first, and the free swings on the way are known beforehand.
using System.Linq;
using Aetherfall.Engine;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    public sealed class ReachAndApproachTests
    {
        static TemplateEdge Wall(int x, int y, string dir = "E") => new TemplateEdge { x = x, y = y, dir = dir, kind = "wall" };

        static In.Attack Strike => new In.Attack { entity = "fighter", target = "bones" };

        static EngineState Duel(double heroX, double foeX, TemplateEdge[] edges = null, int w = 14, int h = 3) =>
            InCombat(Arena(Open(w, h), new[] { Hero("fighter", heroX, 1), Skeleton("bones", foeX, 1, 6) }, edges: edges), "fighter", "bones");

        [Test]
        public void ABlowDoesNotPassThroughAWall()
        {
            Assert.That(Combat.PreviewAttack(Duel(1, 2), "fighter", "bones").ok, Is.True);
            var walled = Duel(1, 2, new[] { Wall(1, 1) });
            Assert.That(Combat.PreviewAttack(walled, "fighter", "bones").reason, Is.EqualTo("a wall is in the way"));
            Assert.That(Combat.PreviewAttack(walled, "bones", "fighter").ok, Is.False, "nor the other way");
            var st = new Store(walled);
            var hp = st.state.E("bones").hp;
            st.Dispatch(Strike);
            Assert.That(st.state.E("bones").hp, Is.EqualTo(hp));
            Assert.That(st.state.turn.res["fighter"].action, Is.EqualTo(1), "a refused blow costs nothing");
        }

        [Test]
        public void ADoorStopsABlowUntilItIsOpen([Values("closed", "open")] string door)
        {
            var edge = new TemplateEdge { x = 1, y = 1, dir = "E", kind = "door", door = new DoorInfo { state = door } };
            Assert.That(Combat.PreviewAttack(Duel(1, 2, new[] { edge }), "fighter", "bones").ok, Is.EqualTo(door == "open"));
        }

        [Test]
        public void TheDeadWalkRoundAWallInsteadOfStrikingThroughIt()
        {
            // a wall between the two, open only along the top row
            var s = Duel(3, 4, new[] { Wall(3, 1), Wall(3, 2), Wall(3, 3) }, 8, 4);
            s.turn.active = "bones";
            s.turn.moveLeft["bones"] = 6;
            var order = MonsterAi.Tactical(s, "bones");
            Assert.That(order, Is.TypeOf<In.Move>());
            var st = new Store(s);
            st.Dispatch(order);
            Assert.That(st.state.E("bones").pos.y, Is.LessThan(1), "headed for the gap");
        }

        [Test]
        public void SteppingAwayFromAFoeIsForecastAndThenHappens()
        {
            var s = Duel(2, 3);
            var route = new System.Collections.Generic.List<Tile> { new Tile(0, 1) };
            Assert.That(Stepper.Provocations(s, "fighter", route).Select(p => p.by), Is.EqualTo(new[] { "bones" }));
            Assert.That(new Store(s).Move("fighter", 0, 1).Of<Ev.OpportunityAttack>().Count, Is.EqualTo(1));
            s = Duel(2, 3, new[] { Wall(2, 1) });
            Assert.That(Stepper.Provocations(s, "fighter", route), Is.Empty, "no swing through a wall");
            s = Duel(2, 3);
            s.turn.res["fighter"].disengaged = true;
            Assert.That(Stepper.Provocations(s, "fighter", route), Is.Empty);
        }

        [Test]
        public void AFoeWithinAStrideAndASwingIsWalkedUpTo()
        {
            var s = Duel(1, 6);
            var plan = Approach.Find(s, Strike);
            Assert.That(plan, Is.Not.Null);
            Assert.That(plan.cost, Is.LessThanOrEqualTo(s.turn.moveLeft["fighter"]));
            var st = new Store(s);
            st.Move("fighter", plan.to.x, plan.to.y);
            Assert.That(Combat.PreviewAttack(st.state, "fighter", "bones").ok, Is.True);
        }

        [Test]
        public void NoWalkIsOfferedWhenItCouldNotEndInABlow()
        {
            Assert.That(Approach.Find(Duel(1, 12), Strike), Is.Null, "too far for one turn");
            var spent = Duel(1, 6);
            spent.turn.res["fighter"].action = 0;
            Assert.That(Approach.Find(spent, Strike), Is.Null, "no action left");
            Assert.That(Approach.Find(Duel(1, 2), Strike), Is.Null, "already there");
        }

        [Test]
        public void AWallShieldsFromABlast()
        {
            var s = Arena(Open(8, 3), new[] { Hero("wizard", 0, 1), Skeleton("near", 3, 1, 6), Skeleton("behind", 4, 1, 6) }, edges: new[] { Wall(3, 0), Wall(3, 1), Wall(3, 2) });
            var caught = AreaPreview.Hits(s, "wizard", new Tile(3, 1), "fireball").Select(h => h.id).ToList();
            Assert.That(caught, Does.Contain("near").And.Not.Contain("behind"));
        }
    }
}
