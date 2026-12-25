// Turn cooldowns in place of spell slots, the 20% Trauma cap, the Strength-scaled Jump, and no hero ever flying.
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    public sealed class CooldownTests
    {
        static Entity Wizard(double x, int level = 3) => Hero("wizard", x, 1, e => e.classKit = Classes.KitFor("wizard", level));
        static Entity Tough(double x) => Skeleton("bones", x, 1, 6, e => e.hp = e.maxHp = 400);
        static In.UseAbility Missile => new In.UseAbility { entity = "wizard", ability = "magic_missile", target = "bones" };

        static Store Duel() => new Store(InCombat(Arena(Open(14), new[] { Wizard(1), Tough(8) }), "wizard", "bones"));

        /// <summary>The foe passes, so the wizard's next turn begins.</summary>
        static void Around(Store st)
        {
            st.Dispatch(new In.EndTurn());
            st.Dispatch(new In.EndTurn());
            Assert.That(st.state.turn.active, Is.EqualTo("wizard"));
        }

        [Test]
        public void NoKitCarriesSpellSlotsOrPerRestCharges()
        {
            foreach (var cls in Classes.Ids)
                for (int level = 1; level <= 5; level++)
                    Assert.That(Classes.KitFor(cls, level).pools.Keys, Is.SubsetOf(new[] { "guile", "arcane_ward" }), cls + " " + level);
        }

        [Test]
        public void ASpellCoolsAndTicksDownAsItsCasterTurnsBegin()
        {
            var st = Duel();
            st.Dispatch(Missile);
            Assert.That(Abils.CooldownLeft(st.state.E("wizard"), "magic_missile"), Is.EqualTo(2));
            Around(st);
            Assert.That(Abils.CooldownLeft(st.state.E("wizard"), "magic_missile"), Is.EqualTo(1));
            Assert.That(st.Dispatch(Missile).Of<Ev.Rejected>().Single().reason, Does.Contain("cooling down (1T)"));
            Around(st);
            Assert.That(Abils.CooldownLeft(st.state.E("wizard"), "magic_missile"), Is.Zero);
            Assert.That(st.Dispatch(Missile).Of<Ev.Rejected>(), Is.Empty);
            AssertReplays(st);
        }

        [Test]
        public void TheCompanionUsesAnAreaSpellOnAKnotOfFoes()
        {
            var s = InCombat(Arena(Open(14), new[] { Wizard(1), Tough(7), Skeleton("more", 7, 2, 6) }), "wizard", "bones", "more");
            var order = HeroBot.Next(s, "wizard") as In.UseAbility;
            Assert.That(order?.ability, Is.EqualTo("shatter").Or.EqualTo("grease"));
        }

        [Test]
        public void CantripsNeverCool()
        {
            var st = Duel();
            st.Dispatch(new In.UseAbility { entity = "wizard", ability = "fire_bolt", target = "bones" });
            Assert.That(Abils.CooldownLeft(st.state.E("wizard"), "fire_bolt"), Is.Zero);
        }

        [Test]
        public void TheEndOfAFightReadiesEverything()
        {
            var st = Duel();
            st.Dispatch(Missile);
            Reducer.Apply(st.state, new Ev.ModeChanged { mode = "free_roam", seq = st.state.seq + 1 });
            Assert.That(st.state.E("wizard").classKit.cooldowns, Is.Empty);
        }

        [Test]
        public void ASaveFromBeforeCooldownsLosesItsSlots()
        {
            var kit = Classes.KitFor("wizard", 3);
            kit.pools["slots_1"] = new Pool(2, 2, "long_rest");
            kit.cooldowns = null;
            Classes.DropRetiredPools(kit);
            Assert.That(kit.pools.Keys, Is.EqualTo(new[] { "arcane_ward" }));
            Assert.That(kit.cooldowns, Is.Empty);
        }
    }

    public sealed class TraumaTests
    {
        static EngineState Alone(int hp = 40) => Arena(Open(6), new[] { Hero("fighter", 1, 1, e => e.hp = e.maxHp = hp) });
        static void Lose(EngineState s, int amount) => Reducer.Apply(s, new Ev.Damaged { entity = "fighter", amount = amount, seq = s.seq + 1 });
        /// <summary>A rules working copy: the state after healing.</summary>
        static EngineState Mend(EngineState s, int amount)
        {
            var sim = new Sim(s);
            Combat.Heal(sim, "fighter", amount, "test");
            return sim.s;
        }

        [TestCase(1, 0), TestCase(2, 0), TestCase(3, 1), TestCase(7, 1), TestCase(8, 2), TestCase(12, 2), TestCase(13, 3), TestCase(20, 4)]
        public void AFifthOfTheLossRoundedHalfUp(int lost, int wound) => Assert.That(Trauma.From(lost), Is.EqualTo(wound));

        [Test]
        public void HealingStopsBelowTheWound()
        {
            var s = Alone();
            Lose(s, 20);
            var hero = s.E("fighter");
            Assert.That((hero.hp, Trauma.Of(hero)), Is.EqualTo(((int?)20, 4)));
            var sim = new Sim(s);
            Assert.That(Combat.Heal(sim, "fighter", 100, "test"), Is.EqualTo(16));
            Assert.That(sim.s.E("fighter").hp, Is.EqualTo(36));
        }

        [Test]
        public void TemporaryHitPointsTakeNoWound()
        {
            var s = Alone();
            s.E("fighter").tempHp = 10;
            Reducer.Apply(s, new Ev.Damaged { entity = "fighter", amount = 0, temp = 10, seq = s.seq + 1 });
            Assert.That(Trauma.Of(s.E("fighter")), Is.Zero);
        }

        [Test]
        public void TheWoundNeverReachesTheWholeOfAHerosHealth()
        {
            var s = Alone(10);
            for (int i = 0; i < 8; i++) { Lose(s, 10); s = Mend(s, 10); }
            Assert.That(Trauma.Of(s.E("fighter")), Is.LessThanOrEqualTo(9));
            Assert.That(Trauma.Ceiling(s.E("fighter")), Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void ADraughtMendsTheWoundBeforeItHeals()
        {
            var s = Alone();
            Lose(s, 30);                                    // 10 hit points left, 6 Trauma
            var sim = new Sim(s);
            Combat.Draught(sim, "fighter", 2, "healing draught");
            Assert.That(Trauma.Of(sim.s.E("fighter")), Is.EqualTo(3), "half the wound, being more than the roll");
            Assert.That(sim.s.E("fighter").hp, Is.EqualTo(12));
            Combat.Draught(sim, "fighter", 30, "healing draught");
            Assert.That((sim.s.E("fighter").hp, Trauma.Of(sim.s.E("fighter"))), Is.EqualTo(((int?)40, 0)));
        }

        [Test]
        public void AShortRestClearsEveryWound()
        {
            var st = new Store(Alone());
            Lose(st.state, 20);
            st.Dispatch(new In.ShortRest());
            Assert.That(Trauma.Of(st.state.E("fighter")), Is.Zero);
        }
    }

    public sealed class JumpTests
    {
        static In.Jump Leap(double x, double y = 1) => new In.Jump { entity = "fighter", to = new Tile(x, y) };

        static EngineState Lone(string[] plan, double x, params TemplateEdge[] edges) => Arena(plan, new[] { Hero("fighter", x, 1) }, edges: edges);

        [TestCase(8, 2.0), TestCase(10, 2.5), TestCase(16, 4.0), TestCase(20, 5.0)]
        public void StrengthSetsTheRange(int strength, double units)
        {
            var hero = Hero("fighter", 1, 1, e => e.stats.STR = strength);
            Assert.That(Jump.Range(hero), Is.EqualTo(units));
        }

        [Test]
        public void AChasmIsLeaptNotWalked()
        {
            var plan = new[] { "..XX....", "..XX....", "..XX...." };
            var st = new Store(Lone(plan, 1));
            Assert.That(Pathfinding.CanStand(st.state, "fighter", new Tile(2, 1)), Is.False, "the plan has a chasm there");
            Assert.That(st.Dispatch(Leap(4)).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(st.state.E("fighter").pos, Is.EqualTo(new Tile(4, 1)));
            AssertReplays(st);
        }

        [TestCase("wall", null), TestCase("door", "closed")]
        public void AWallOrAShutDoorStopsIt(string kind, string door)
        {
            var edges = Enumerable.Range(0, 3).Select(y => new TemplateEdge { x = 2, y = y, dir = "E", kind = kind, door = door == null ? null : new DoorInfo { state = door } }).ToArray();
            Assert.That(Jump.Check(Lone(Open(8), 1, edges), "fighter", new Tile(4, 1)), Is.EqualTo("something is in the way"));
        }

        [Test]
        public void NoFurtherThanStrengthCarries() =>
            Assert.That(Jump.Check(Lone(Open(12), 1), "fighter", new Tile(9, 1)), Does.StartWith("too far"));

        [Test]
        public void InAFightItCostsABonusActionAndTenFeet()
        {
            var st = new Store(InCombat(Arena(Open(14), new[] { Hero("fighter", 1, 1), Skeleton("bones", 10, 1, 6) }), "fighter", "bones"));
            var before = st.state.turn.moveLeft["fighter"];
            st.Dispatch(Leap(3));
            Assert.That(st.state.turn.res["fighter"].bonus, Is.Zero);
            Assert.That(st.state.turn.moveLeft["fighter"], Is.EqualTo(before - Jump.MoveCost));
            Assert.That(Jump.Blocked(st.state, "fighter"), Is.EqualTo("no bonus action left"));
            AssertReplays(st);
        }

        [Test]
        public void LeapingOutOfReachStillDrawsAFreeSwing()
        {
            var s = InCombat(Arena(Open(14), new[] { Hero("fighter", 2, 1), Skeleton("bones", 3, 1, 6) }), "fighter", "bones");
            Assert.That(Stepper.LeapProvocations(s, "fighter", new Tile(0, 1)).Select(p => p.by), Is.EqualTo(new[] { "bones" }));
            Assert.That(new Store(s).Dispatch(Leap(0)).Of<Ev.OpportunityAttack>().Count, Is.EqualTo(1));
        }
    }

    public sealed class NoFlightTests
    {
        static readonly string[] Words = { "fly", "flies", "flying", "flight", "hover", "levitat", "airborne", "wings" };

        static IEnumerable<string> Texts(object o) =>
            o.GetType().GetFields().Where(f => f.FieldType == typeof(string)).Select(f => (string)f.GetValue(o)).Where(t => t != null)
                .Concat(o.GetType().GetFields().Where(f => f.FieldType == typeof(string[])).SelectMany(f => (string[])f.GetValue(o) ?? new string[0]));

        static void Grounded(string what, object o)
        {
            foreach (var text in Texts(o))
                foreach (var word in text.ToLowerInvariant().Split(' ', '_', '-', ',', '.', ';', ':', '(', ')'))
                    Assert.That(Words.Any(w => w == word || w == "levitat" && word.StartsWith(w)), Is.False, $"{what}: \"{text}\"");
        }

        [Test]
        public void NoAbilityTalentOrItemGivesFlight()
        {
            foreach (var cls in Classes.Ids)
                foreach (var id in Classes.KitFor(cls, 5).abilities) Grounded(id, AbilityDefs.Get(id));
            foreach (var t in Talents.All) Grounded(t.id, t);
            foreach (var i in Items.All) Grounded(i.id, i);
        }

        [Test]
        public void NoHeroFliesAtAnyLevel()
        {
            foreach (var cls in Classes.Ids)
            {
                var hero = Creatures.Pc(cls, new Tile(0, 0));
                hero.classKit = Classes.KitFor(cls, 5);
                Assert.That(hero.flying, Is.Not.EqualTo(true), cls);
            }
        }
    }

    public sealed class BugFixRegressionTests
    {
        [Test]
        public void MagicMissileAcceptsTargetsListWithoutSingleTargetAndTriggersShield()
        {
            var wiz = Hero("wizard", 1, 1, e => e.classKit = Classes.KitFor("wizard", 3));
            var foe = Hero("wizard", 4, 1, e => { e.id = "rival"; e.faction = "hostile"; e.hp = e.maxHp = 30; e.classKit = Classes.KitFor("wizard", 3); });
            var st = new Store(InCombat(Arena(Open(10), new[] { wiz, foe }), "wizard", "rival"));
            var evs = st.Dispatch(new In.UseAbility { entity = "wizard", ability = "magic_missile", target = null, targets = new List<string> { "rival" } });
            Assert.That(evs.Of<Ev.Rejected>(), Is.Empty);
            Assert.That(evs.Of<Ev.ReactionUsed>().Any(r => r.entity == "rival" && r.reaction == "shield_spell"), Is.True);
            Assert.That(st.state.E("rival").hp, Is.EqualTo(30), "armed Shield blocks incoming Magic Missile darts");
        }

        [Test]
        public void SmashingPropWithZeroHostilesStaysInFreeRoam()
        {
            var s = Arena(Open(6), new[]
            {
                Hero("fighter", 1, 1),
                new Entity { id = "cask", kind = "prop", name = "Cask", pos = new Tile(2, 1), size = new Size(1, 1), hp = 5, maxHp = 5, tags = new List<string> { "breakable" } },
            });
            var st = new Store(s);
            st.Dispatch(new In.Attack { entity = "fighter", target = "cask" });
            Assert.That(st.state.mode, Is.EqualTo("free_roam"));
        }

        [Test]
        public void HealDraughtConsumesStashAndShortRestCapsAtTwoPerExcursion()
        {
            var st = new Store(Arena(Open(6), new[] { Hero("fighter", 1, 1, e => { e.hp = 4; e.maxHp = 20; e.trauma = 4; }) }));
            Assert.That(st.Dispatch(new In.Heal { entity = "fighter", target = "fighter" }).Of<Ev.Rejected>(), Has.Count.EqualTo(1));
            st.state.stash["healing_draught_item"] = 1;
            Assert.That(st.Dispatch(new In.Heal { entity = "fighter", target = "fighter" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(st.state.stash.Get("healing_draught_item"), Is.Zero);
            Assert.That(Abils.ShortRestsLeft(st.state), Is.EqualTo(2));
            Assert.That(st.Dispatch(new In.ShortRest()).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Abils.ShortRestsLeft(st.state), Is.EqualTo(1));
            Assert.That(st.Dispatch(new In.ShortRest()).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Abils.ShortRestsLeft(st.state), Is.Zero);
            Assert.That(st.Dispatch(new In.ShortRest()).Of<Ev.Rejected>(), Has.Count.EqualTo(1));
            AssertReplays(st);
        }

        [Test]
        public void FullCoverRejectsSpellAttackBeforeSpendingActionOrCooldown()
        {
            var clr = Hero("cleric", 1, 1, e => e.classKit = Classes.KitFor("cleric", 3));
            var cart = new Entity { id = "cart", kind = "prop", name = "Cart", pos = new Tile(3, 1), size = new Size(1, 1), tags = new List<string> { "cover_full" }, blocks = true, opaque = false };
            var foe = Skeleton("bones", 5, 1, 6);
            var st = new Store(InCombat(Arena(Open(10), new[] { clr, cart, foe }), "cleric", "bones"));
            var evs = st.Dispatch(new In.UseAbility { entity = "cleric", ability = "guiding_bolt", target = "bones" });
            Assert.That(evs.Of<Ev.Rejected>(), Has.Count.EqualTo(1));
            Assert.That(st.state.turn.res["cleric"].action, Is.EqualTo(1));
            Assert.That(Abils.CooldownLeft(st.state.E("cleric"), "guiding_bolt"), Is.Zero);
        }

        [Test]
        public void TimedStunPersistsBeyondFirstTurnEnd()
        {
            var s = Arena(Open(6), new[] { Hero("fighter", 1, 1) });
            var hero = s.E("fighter");
            hero.conditions = new List<ConditionState> { new ConditionState { id = "stunned", turnsLeft = 2 } };
            Reducer.Apply(s, new Ev.ConditionTick { entity = "fighter", seq = s.seq + 1 });
            Assert.That(Conditions.Has(hero, "stunned"), Is.True);
            Reducer.Apply(s, new Ev.ConditionTick { entity = "fighter", seq = s.seq + 1 });
            Assert.That(Conditions.Has(hero, "stunned"), Is.False);
        }
    }

    public sealed class ElevationAndTerrainTests
    {
        static EngineState HillArena(int w, int h, System.Func<int, int, int> heightCm, params Entity[] entities)
        {
            var s = Arena(Open(w, h), entities);
            s.grid.heights = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) s.grid.heights[y * w + x] = heightCm(x, y);
            return s;
        }

        static readonly Weapon TestBow = new Weapon { label = "Shortbow", bonus = 5, damage = new Dice(1, 6, 3), type = "piercing", range = 12, longRange = 24 };

        [Test]
        public void GradedRangedElevationModifiersCapAtPlusMinusTwoAndSkipMelee()
        {
            var wizard = Hero("wizard", 1, 1);
            var fighter = Hero("fighter", 3, 1);
            var lowFoe = Skeleton("low", 5, 1, 6);
            var nearFoe = Skeleton("near", 4, 1, 6);
            var s = InCombat(HillArena(8, 3, (x, _) => x == 0 ? 350 : x == 1 ? 200 : x == 2 ? 120 : x == 3 ? 75 : x == 4 ? 40 : 0, wizard, fighter, lowFoe, nearFoe), "wizard", "fighter", "low", "near");

            Assert.That(Grid.ElevationBonus(s.grid, new Tile(0, 1), new Tile(5, 1)), Is.EqualTo(2), "capped at +2 beyond 2.0m");
            Assert.That(Grid.ElevationBonus(s.grid, new Tile(1, 1), new Tile(5, 1)), Is.EqualTo(2), "+2 at 2.0m");
            Assert.That(Grid.ElevationBonus(s.grid, new Tile(2, 1), new Tile(5, 1)), Is.EqualTo(1), "+1 in middle band");
            Assert.That(Grid.ElevationBonus(s.grid, new Tile(3, 1), new Tile(5, 1)), Is.EqualTo(1), "+1 at 0.75m threshold");
            Assert.That(Grid.ElevationBonus(s.grid, new Tile(4, 1), new Tile(5, 1)), Is.EqualTo(0), "0 below 0.75m");
            Assert.That(Grid.ElevationBonus(s.grid, new Tile(5, 1), new Tile(2, 1)), Is.EqualTo(-1), "-1 uphill");
            Assert.That(Grid.ElevationBonus(s.grid, new Tile(5, 1), new Tile(0, 1)), Is.EqualTo(-2), "capped at -2 uphill");

            var down2 = Combat.PreviewAttack(s, "wizard", "low", TestBow);
            Assert.That(down2.ok, Is.True);
            Assert.That(down2.elevation, Is.EqualTo(2));
            Assert.That(down2.hitMods.Any(m => m.value == 2 && m.label.Contains("High ground (+2)")), Is.True);

            s.E("low").attack = TestBow;
            var up2 = Combat.PreviewAttack(s, "low", "wizard");
            Assert.That(up2.ok, Is.True);
            Assert.That(up2.elevation, Is.EqualTo(-2));
            Assert.That(up2.hitMods.Any(m => m.value == -2 && m.label.Contains("Low ground (-2)")), Is.True);

            var melee = Combat.PreviewAttack(s, "fighter", "near");
            Assert.That(melee.ok, Is.True);
            Assert.That(melee.elevation, Is.EqualTo(0), "melee attacks receive no ranged elevation bonus");

            // Ranged spell attacks (Fire Bolt) also record the graded elevation modifier in CheckRolled
            var st = new Store(s);
            var evs = st.Dispatch(new In.UseAbility { entity = "wizard", ability = "fire_bolt", target = "low" });
            var check = evs.Of<Ev.CheckRolled>().Single().check;
            Assert.That(check.modifiers.Any(m => m.value == 2 && m.label.Contains("High ground (+2)")), Is.True);
            AssertReplays(st);
        }

        [Test]
        public void RidgeCrestOccludesValleyBehindItButAllowsSightToHigherPeakAndMatchesFan()
        {
            var watcher = Skeleton("watcher", 1, 2, 2);
            var s = HillArena(10, 5, (x, _) => x == 4 ? 195 : x == 8 ? 290 : 0, watcher);
            s.ambient = "bright";

            Assert.That(Los.HasLineOfSight(s, new Tile(1, 2), new Tile(6, 2)), Is.False, "valley behind +1.95m ridge is hidden");
            Assert.That(Los.HasLineOfSight(s, new Tile(6, 2), new Tile(1, 2)), Is.False, "ridge occlusion is symmetric");
            Assert.That(Los.HasLineOfSight(s, new Tile(1, 2), new Tile(8, 2)), Is.True, "+2.90m peak behind valley rises back into sight");

            var fan = Awareness.Fan(s, s.E("watcher"), Awareness.Context(s), new FanView { rays = 2, step = 0.25 });
            var eastRuns = fan.runs[1]; // middle ray points straight east (facing 2)
            Assert.That(eastRuns.Any(r => r.from <= 5.0 && r.to >= 5.0), Is.False, "vision cone carves blind valley at d=5");
            Assert.That(eastRuns.Any(r => r.from <= 7.0 && r.to >= 7.0), Is.True, "vision cone resumes on higher peak at d=7");
        }

        [Test]
        public void SheerCliffBlocksWalkingAndMeleeWhileAllowingJumpRangedAndLedgeShoveFall()
        {
            var fighter = Hero("fighter", 2, 2, e => { e.stats.STR = 18; e.skills["athletics"] = "expert"; });
            var archer = Hero("rogue", 2, 1);
            var edgeFoe = Skeleton("edge_foe", 3, 2, 6);
            edgeFoe.hp = edgeFoe.maxHp = 25;
            var s = InCombat(HillArena(8, 5, (x, _) => x <= 3 ? 220 : 0, fighter, archer, edgeFoe), "fighter", "rogue", "edge_foe");

            Assert.That(Grid.CanStep(s.grid, new Tile(3, 2), new Tile(4, 2)), Is.False);
            Assert.That(Pathfinding.FindPath(s, "fighter", new Tile(4, 2)), Is.Null);
            Assert.That(Jump.Check(s, "fighter", new Tile(4, 1)), Is.Null, "heroes can jump down off a 2.2m ledge");

            var store = new Store(s);
            for (int seed = 1; seed <= 40; seed++)
            {
                var copy = s.Copy();
                copy.rng = Rng.Seed(seed);
                var tryStore = new Store(copy);
                tryStore.Dispatch(new In.Shove { entity = "fighter", target = "edge_foe", mode = "push" });
                if (tryStore.state.E("edge_foe").pos == new Tile(4, 2)) { store = tryStore; break; }
            }
            var pushed = store.state.E("edge_foe");
            Assert.That(pushed.pos, Is.EqualTo(new Tile(4, 2)), "shoved off the cliff onto the lower tile");
            Assert.That(pushed.hp, Is.LessThan(25), "took ledge fall damage");
            Assert.That(Conditions.Has(pushed, "prone"), Is.True, "landed prone at base of cliff");
            Assert.That(Combat.PreviewAttack(store.state, "fighter", "edge_foe").ok, Is.False, "cannot melee across 2.2m cliff");
            AssertReplays(store);

            // Archer on the plateau can shoot down into the pit with +2 High Ground, while jumping back UP 2.2m is blocked
            store.state.turn.active = "rogue";
            store.state.turn.res["rogue"] = Resources.Fresh();
            var shot = Combat.PreviewAttack(store.state, "rogue", "edge_foe", TestBow);
            Assert.That(shot.ok, Is.True);
            Assert.That(shot.elevation, Is.EqualTo(2));
            store.state.E("rogue").pos = new Tile(4, 1);
            store.state.turn.moveLeft["rogue"] = 6;
            Assert.That(Jump.Check(store.state, "rogue", new Tile(2, 1)), Is.EqualTo("too high to jump up"));
        }

        [Test]
        public void OutdoorHeightmapsProvideTacticalElevationAndRoundTripThroughSaves()
        {
            foreach (var id in Aetherfall.Data.Wildlands.Ids)
            {
                var tmpl = Aetherfall.Data.Wildlands.Get(id);
                Assert.That(tmpl.heights, Is.Not.Null, id);
                Assert.That(tmpl.heights.Length, Is.EqualTo(tmpl.plan[0].Length * tmpl.plan.Count), id);
            }
            var road = Aetherfall.Data.Encounters.BuildEncounter(Aetherfall.Data.Wildlands.Get(Aetherfall.Data.Wildlands.Road), 42);
            // Crowwatch archer ridge (+2) over south valley floor
            Assert.That(Grid.ElevationBonus(road.grid, new Tile(47, 8), new Tile(43, 18)), Is.EqualTo(2));
            // Greystone Quarry north rim (+2 & sheer cliff) over excavated pit floor
            Assert.That(Grid.ElevationBonus(road.grid, new Tile(56, 12), new Tile(56, 16)), Is.EqualTo(2));
            Assert.That(Grid.IsCliff(road.grid, new Tile(56, 13), new Tile(56, 14)), Is.True);
            // River channel recessed below banks
            Assert.That(Grid.HeightCm(road.grid, 30, 20), Is.LessThan(Grid.HeightCm(road.grid, 28, 20)));

            var world = new Aetherfall.Data.WorldCampaignState { zone = Aetherfall.Data.Zones.Overworld };
            world.Keep(road);
            var save = new Aetherfall.Data.SoloSave { world = world, scenario = new Aetherfall.Data.SaveScenario { roomKey = "tavern", level = 1, encounterTier = "room" } };
            var read = Aetherfall.Data.SaveCodec.Read(Aetherfall.Data.SaveCodec.Write(save));
            Assert.That(read, Is.Not.Null);
            Assert.That(Canon.Hash(read.world.zones[Aetherfall.Data.Zones.Overworld].grid.heights), Is.EqualTo(Canon.Hash(road.grid.heights)));
        }
    }

    public sealed class CampaignProgressionAndExitTests
    {
        [Test]
        public void CellarExitStairRequiresPhysicalRetreatOutOfCombatAndResetsOnReentry()
        {
            var layout = Aetherfall.Data.FloorBuilder.Build(42);
            var floor = Aetherfall.Data.Encounters.BuildFloorEncounter(layout, new Aetherfall.Data.FloorOptions { seed = 42, level = 3 });
            var stair = floor.entities.Values.SingleOrDefault(e => e.tags.Contains(Aetherfall.Data.FloorBuilder.ExitStairTag));
            Assert.That(stair, Is.Not.Null, "every cellar floor has an exit stair in the entry room");
            Assert.That(layout.RoomAt(stair.pos), Is.SameAs(layout.rooms[0]));

            // Deep in another chamber: cannot reach the exit stair from afar
            var hero = floor.E("hero_1");
            var deepRoom = layout.rooms[2];
            var deepSpot = Aetherfall.Data.RoomCatalog.Get(deepRoom.id).spawns.party[0];
            hero.pos = new Tile(deepRoom.x + deepSpot.x, deepRoom.y + deepSpot.y);
            var st = new Store(floor);
            Assert.That(st.Dispatch(new In.InteractProp { entity = "hero_1", prop = stair.id }).Of<Ev.Rejected>(), Has.Count.EqualTo(1));
            Assert.That(Exits.Destination(st.state), Is.Null);

            // Adjacent to the stairs, but an ALERT enemy is chasing or combat is active -> blocked
            st.state.E("hero_1").pos = new Tile(stair.pos.x, stair.pos.y + 1);
            var foe = st.state.entities.Values.First(e => e.faction == "hostile" && !e.dead);
            foe.awareness = "ALERT";
            Assert.That(st.Dispatch(new In.InteractProp { entity = "hero_1", prop = stair.id }).Of<Ev.Rejected>(), Has.Count.EqualTo(1));
            foe.awareness = "UNAWARE";

            var inFight = InCombat(st.state.Copy(), "hero_1", foe.id);
            var fightStore = new Store(inFight);
            Assert.That(fightStore.Dispatch(new In.InteractProp { entity = "hero_1", prop = stair.id }).Of<Ev.Rejected>(), Has.Count.EqualTo(1));

            // Out of combat and clear of pursuers, adjacent to the entry stairs -> climbs out cleanly
            var atStair = st.state.Copy();
            atStair.seq = 0;
            var climbStore = new Store(atStair);
            climbStore.Dispatch(new In.ShortRest());
            Assert.That(climbStore.state.shortRestsUsed, Is.EqualTo(1));
            Assert.That(climbStore.Dispatch(new In.InteractProp { entity = "hero_1", prop = stair.id }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Exits.Destination(climbStore.state), Is.EqualTo(Aetherfall.Data.Zones.Tavern));
            AssertReplays(climbStore);

            // Re-entering the locked floor after a Tavern Long Rest resets the exit stair and restores 2 Short Rests
            var carry = Campaign.Extract(climbStore.state);
            var reentered = Aetherfall.Data.Encounters.ReenterFloor(climbStore.state, Aetherfall.Data.Party.Default(), carry, 3);
            Assert.That(Exits.Destination(reentered), Is.Null, "exit stair resets so re-entry does not bounce back out");
            Assert.That(Abils.ShortRestsLeft(reentered), Is.EqualTo(2), "long rest restores full 2 short rests");
        }

        [Test]
        public void OverlandMilestonesAdvancePartyFromLevel1To3AndCellarAdvancesFrom3To5()
        {
            var road = Aetherfall.Data.Encounters.BuildEncounter(Aetherfall.Data.Wildlands.Get(Aetherfall.Data.Wildlands.Road), 42);
            var roadStore = new Store(road);
            Assert.That(Campaign.PartyLevel(roadStore.state), Is.EqualTo(1));

            // Resolve the opening wagon ambush (1 pt) + Rattlefen strongbox (2 pts = 3 pts) -> Level 2!
            foreach (var g in roadStore.state.entities.Values.Where(e => Bands.Of(e) == Aetherfall.Data.Wildlands.Hook).ToList())
            {
                g.hp = 0; g.dead = true;
            }
            roadStore.state.looted["cache_goblin"] = true;
            var evs = new List<EngineEvent>();
            Aetherfall.Data.Act1.CollectOverlandMilestones(roadStore, evs);
            Assert.That(Campaign.PartyLevel(roadStore.state), Is.EqualTo(2));

            // Earn passage through Highcairn's Gate (either a seal or winning over Gate Warden Hale) -> Level 3!
            roadStore.state.E(Aetherfall.Data.Wildlands.Warden).persona.resolved = "stood_down";
            Aetherfall.Data.Act1.CollectOverlandMilestones(roadStore, evs);
            Assert.That(Campaign.PartyLevel(roadStore.state), Is.EqualTo(3));

            // Even clearing every remaining camp on the road caps overland progression at Level 3
            foreach (var camp in Aetherfall.Data.Act1StoryConfig.Camps) roadStore.state.looted[camp.strongbox] = true;
            Aetherfall.Data.Act1.CollectOverlandMilestones(roadStore, evs);
            Assert.That(Campaign.PartyLevel(roadStore.state), Is.EqualTo(3));

            // Descending into the Cellar at Level 3 scales chambers progressively and tunes Vaelen to his Level 5 climax stats
            var layout = Aetherfall.Data.FloorBuilder.Build(42);
            var floor = Aetherfall.Data.Encounters.BuildFloorEncounter(layout, new Aetherfall.Data.FloorOptions { seed = 42, level = 3 });
            var vaelen = floor.entities.Values.Single(e => e.archetype == "vaelen_ashcrown");
            Assert.That(vaelen.maxHp, Is.EqualTo(85), "Vaelen is tuned to Level 5 climax stats for an L3->L5 campaign floor");
            Assert.That(vaelen.ac, Is.EqualTo(17));
            Assert.That(vaelen.classKit.abilities, Does.Contain("extra_attack"));

            var floorStore = new Store(floor);
            var milestones = new Aetherfall.Data.Milestones(layout);
            foreach (var r in layout.rooms.Where(r => r.step >= 0).OrderBy(r => r.step))
            {
                var spawn = Aetherfall.Data.RoomCatalog.Get(r.id).spawns.party[0];
                var stepEvs = new List<EngineEvent> { new Ev.Teleported { entity = "hero_1", to = new Tile(spawn.x + r.x, spawn.y + r.y) } };
                milestones.Collect(floorStore, stepEvs);
            }
            Assert.That(Campaign.PartyLevel(floorStore.state), Is.EqualTo(5), "party reaches Level 5 before facing Vaelen");
        }
    }

    public sealed class PartCClassBalanceTests
    {
        [Test]
        public void RangedWeaponsScaleWithDexForfeitMeleeReactionsAndUnlockElevationSneakAttacks()
        {
            var ftr = Hero("fighter", 1, 1);
            var rog = Hero("rogue", 2, 1);
            var foe = Skeleton("bones", 7, 1, 6, e => { e.hp = e.maxHp = 60; e.ac = 5; });
            var s = Arena(Open(10, 4), new[] { ftr, rog, foe });
            s.stash["shortbow"] = 1;
            s.stash["light_crossbow"] = 1;
            s.grid.heights = new int[10 * 4];
            s.grid.heights[1 * 10 + 1] = 220;
            s.grid.heights[1 * 10 + 2] = 220;

            var st = new Store(s);
            // Fighter equips Light Crossbow: 2H removes Kite Shield (17 AC -> 15 AC), scales with DEX (+1) + Prof (+2) = +3
            Assert.That(st.Dispatch(new In.EquipItem { entity = "fighter", item = "light_crossbow" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Stats.Ac(st.state.E("fighter")), Is.EqualTo(15), "2H crossbow returns shield to stash");
            Assert.That(st.state.stash.Get("kite"), Is.EqualTo(1));
            Assert.That(Combat.WeaponOf(st.state.E("fighter")).bonus, Is.EqualTo(3), "Fighter DEX 12 (+1) + Prof (+2)");
            Assert.That(Abils.Blocked(st.state, "fighter", AbilityDefs.Get("maneuver_trip")), Is.EqualTo("requires a melee weapon"));
            Assert.That(Abils.Blocked(st.state, "fighter", AbilityDefs.Get("maneuver_push")), Is.EqualTo("requires a melee weapon"));

            // Rogue equips Shortbow: drawn bow attaches to Gear.left, scales with DEX (+3) + Prof (+2) = +5, +2 high ground
            Assert.That(st.Dispatch(new In.EquipItem { entity = "rogue", item = "shortbow" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(st.state.E("rogue").gear.left, Is.EqualTo("w_bow"));
            Assert.That(st.state.E("rogue").gear.right, Is.Null);
            Assert.That(Combat.WeaponOf(st.state.E("rogue")).bonus, Is.EqualTo(5), "Rogue DEX 16 (+3) + Prof (+2)");
            Assert.That(Abils.Range(st.state.E("rogue"), "feinting_strike"), Is.EqualTo(10));
            Assert.That(Abils.Blocked(st.state, "rogue", AbilityDefs.Get("ruthless_gouge")), Is.EqualTo("requires a melee weapon"));
            Assert.That(Combat.PreviewAttack(st.state, "rogue", "bones").elevation, Is.EqualTo(2));

            // Holding a bow forfeits melee Opportunity Attacks, Riposte, and Intercept
            var adjacentFoe = st.state.Copy();
            adjacentFoe.E("bones").pos = new Tile(1, 2);
            adjacentFoe.E("bones").attack = new Weapon { label = "Rusted blade", bonus = -10, damage = new Dice(1, 6), type = "slashing" };
            var combat = InCombat(adjacentFoe, "bones", "rogue", "fighter");
            combat.seq = 0;
            Assert.That(Stepper.Provocations(combat, "bones", new List<Tile> { new Tile(5, 2) }), Is.Empty, "ranged weapons do not threaten melee OAs");
            var missEvs = new Store(combat).Dispatch(new In.Attack { entity = "bones", target = "fighter" });
            Assert.That(missEvs.Of<Ev.ReactionUsed>(), Is.Empty, "Fighter holding a bow cannot melee-Riposte");

            // Feinting Strike at range (1 Guile): grants Advantage, triggers Sneak Attack, and refunds +1 Guile on hit
            var rangedFight = InCombat(st.state.Copy(), "rogue", "fighter", "bones");
            rangedFight.seq = 0;
            var fightStore = new Store(rangedFight);
            Assert.That(fightStore.state.E("rogue").classKit.pools["guile"].cur, Is.EqualTo(1));
            var strikeEvs = fightStore.Dispatch(new In.UseAbility { entity = "rogue", ability = "feinting_strike", target = "bones" });
            Assert.That(strikeEvs.Of<Ev.Rejected>(), Is.Empty);
            Assert.That(fightStore.state.turn.res["rogue"].sneakUsed, Is.True, "Feinting Strike triggered ranged Sneak Attack");
            Assert.That(fightStore.state.E("rogue").classKit.pools["guile"].cur, Is.EqualTo(1), "Advantage hit refunded 1 Guile");
            Assert.That(Abils.CooldownLeft(fightStore.state.E("rogue"), "feinting_strike"), Is.EqualTo(2));
            AssertReplays(st);
            AssertReplays(fightStore);
        }

        [Test]
        public void OutdoorThicketsAllowDaylightCunningHideAndShadowstep()
        {
            var rog = Hero("rogue", 1, 2, e => { e.classKit = Classes.KitFor("rogue", 3); e.equipped["main_hand"] = "shortbow"; e.gear = Equipment.GearFor(e.equipped); });
            var bush = Prop("bush", "wld_bush_a", 4, 2, "foliage", "cover_half");
            bush.blocks = false;
            var foe = Skeleton("bandit", 8, 2, 6, e => e.hp = e.maxHp = 40);
            var s = Arena(Open(10, 5), new[] { rog, bush, foe });
            s.ambient = "bright";
            var fight = InCombat(s, "rogue", "bandit");
            var st = new Store(fight);

            // Open sunlit grass rejects Shadowstep; thicket cover accepts it and grants shadow_poise for ranged or melee
            Assert.That(st.Dispatch(new In.UseAbility { entity = "rogue", ability = "shadowstep", tile = new Tile(3, 2) }).Of<Ev.Rejected>(), Has.Count.EqualTo(1));
            Assert.That(st.Dispatch(new In.UseAbility { entity = "rogue", ability = "shadowstep", tile = new Tile(4, 2) }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(st.state.E("rogue").pos, Is.EqualTo(new Tile(4, 2)));
            Assert.That(Conditions.Has(st.state.E("rogue"), "shadow_poise"), Is.True);
            Assert.That(Combat.PreviewAttack(st.state, "rogue", "bandit").adv, Is.EqualTo("adv"));
            Assert.That(st.Dispatch(new In.Attack { entity = "rogue", target = "bandit" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Conditions.Has(st.state.E("rogue"), "shadow_poise"), Is.False);
            AssertReplays(st);
        }

        [Test]
        public void ClericStartsAtSixteenAcGuidingBoltCoolsThreeTurnsAndArcaneRecoveryTrimsOneTurn()
        {
            var clr = Creatures.Hero("cleric", new Tile(1, 1), 1);
            Assert.That(Stats.Ac(clr), Is.EqualTo(16), "L1 Cleric starts in Sanctum Mail (16 AC)");
            clr.equipped["armor"] = "reliquary_plate";
            Assert.That(Stats.Ac(clr), Is.EqualTo(18), "Rare Reliquary Plate upgrades Cleric to 18 AC");
            Assert.That(Aetherfall.View.HeroLook.Wearing(clr.equipped).torso, Is.EqualTo("vestments"), "Reliquary Plate maps to baked vestments wardrobe");

            var wiz = Hero("wizard", 2, 1, e => e.classKit = Classes.KitFor("wizard", 5));
            var foe = Skeleton("bones", 7, 1, 6, e => e.hp = e.maxHp = 200);
            var fight = InCombat(Arena(Open(10, 3), new[] { clr, wiz, foe }), "cleric", "wizard", "bones");
            var st = new Store(fight);
            Assert.That(st.Dispatch(new In.UseAbility { entity = "cleric", ability = "guiding_bolt", target = "bones" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Abils.CooldownLeft(st.state.E("cleric"), "guiding_bolt"), Is.EqualTo(3));
            st.Dispatch(new In.EndTurn());

            Assert.That(st.Dispatch(new In.UseAbility { entity = "wizard", ability = "fireball", tile = new Tile(7, 1) }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Abils.CooldownLeft(st.state.E("wizard"), "fireball"), Is.EqualTo(5));
            Assert.That(st.Dispatch(new In.UseAbility { entity = "wizard", ability = "arcane_recovery" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Abils.CooldownLeft(st.state.E("wizard"), "fireball"), Is.EqualTo(4), "Arcane Recovery trims 1 turn off cooling spells");
            AssertReplays(st);

            // Strength 8 Wizard clears a 1-tile chasm (2.0u) but not a 2-tile chasm (3.0u) or a +1.60m sheer cliff
            var twoTileChasm = Arena(new[] { "..XX...." }, new[] { Hero("wizard", 1, 0) });
            Assert.That(Jump.Check(twoTileChasm, "wizard", new Tile(4, 0)), Does.StartWith("too far"));
            var tallCliff = Arena(Open(5, 2), new[] { Hero("wizard", 1, 0), Hero("fighter", 1, 1) });
            tallCliff.grid.heights = new int[5 * 2];
            tallCliff.grid.heights[0 * 5 + 2] = 165;
            tallCliff.grid.heights[1 * 5 + 2] = 165;
            Assert.That(Jump.Check(tallCliff, "wizard", new Tile(2, 0)), Is.EqualTo("too high to jump up"));
            Assert.That(Jump.Check(tallCliff, "fighter", new Tile(2, 1)), Is.Null);
        }
    }

    public sealed class PartBOverlandAndTacticsTests
    {
        [Test]
        public void EveryWeaponAndShieldUsesAUnique3DModel()
        {
            var weaponsAndShields = Items.All.Where(i => i.slot == "main_hand" || i.slot == "off_hand").ToList();
            var meshes = weaponsAndShields.Select(i => i.mesh).ToList();
            Assert.That(meshes, Has.None.Null.Or.Empty);
            Assert.That(meshes.Distinct().Count(), Is.EqualTo(weaponsAndShields.Count), "every weapon and shield in Items.All has its own distinct 3D mesh");
        }

        [Test]
        public void HillTrollRegeneratesFiveHpUnlessScorchedByFireOrAcid()
        {
            var troll = Creatures.Enemy("hill_troll", "troll", new Tile(3, 1), 6);
            troll.hp = 30;
            troll.ac = 5;
            var wiz = Hero("wizard", 1, 1);
            var fight = InCombat(Arena(Open(8, 3), new[] { troll, wiz }, seed: 3), "troll", "wizard");
            var st = new Store(fight);

            // Turn 1 -> Wizard hits with Ray of Frost (cold): does NOT suppress Troll Regeneration
            st.Dispatch(new In.EndTurn());
            Assert.That(st.Dispatch(new In.UseAbility { entity = "wizard", ability = "ray_of_frost", target = "troll" }).Of<Ev.Rejected>(), Is.Empty);
            int afterCold = st.state.E("troll").hp.Value;
            st.Dispatch(new In.EndTurn()); // Troll's turn starts -> heals +5 HP!
            Assert.That(st.state.E("troll").hp, Is.EqualTo(System.Math.Min(52, afterCold + 5)));

            // Wizard hits with Fire Bolt (fire): applies regen_suppressed -> blocks next Troll Regeneration!
            st.Dispatch(new In.EndTurn());
            Assert.That(st.Dispatch(new In.UseAbility { entity = "wizard", ability = "fire_bolt", target = "troll" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(Conditions.Has(st.state.E("troll"), "regen_suppressed"), Is.True);
            int afterFire = st.state.E("troll").hp.Value;
            st.Dispatch(new In.EndTurn()); // Troll's turn starts -> 0 regeneration, suppression consumed
            Assert.That(st.state.E("troll").hp, Is.EqualTo(afterFire), "fire stops Troll Regeneration for the turn");
            Assert.That(Conditions.Has(st.state.E("troll"), "regen_suppressed"), Is.False);
            AssertReplays(st);
        }

        [Test]
        public void OverlandEnemiesCarryTacticalKitsCampsHoldStuntPropsAndLegacySkeletonsUpgrade()
        {
            foreach (var kind in Creatures.Overland)
                Assert.That(Creatures.Enemy(kind, "foe", new Tile(1, 1)).classKit.abilities, Is.Not.Empty, kind + " should carry a signature kit");

            // Ogre Sweeping Club knocks a hero back; Goblin Nimble Escape disengages as a bonus action without drawing an OA
            var ogre = Creatures.Enemy("ogre_brute", "ogre", new Tile(2, 1), 2);
            ogre.attack.bonus = 25;
            var goblin = Creatures.Enemy("goblin_skirmisher", "gob", new Tile(2, 2), 2);
            var ftr = Hero("fighter", 3, 1, e => e.hp = e.maxHp = 60);
            var fight = InCombat(Arena(Open(8, 4), new[] { ogre, goblin, ftr }, seed: 3), "ogre", "gob", "fighter");
            var st = new Store(fight);
            Assert.That(st.Dispatch(new In.UseAbility { entity = "ogre", ability = "sweeping_club", target = "fighter" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(st.state.E("fighter").pos.x, Is.GreaterThan(3), "Sweeping Club hurls target backward");
            AssertReplays(st);

            // Goblin tests Nimble Escape + OA-free retreat on a clean store
            var gobFight = InCombat(Arena(Open(8, 4), new[] { Creatures.Enemy("goblin_skirmisher", "gob", new Tile(2, 2), 2), Hero("fighter", 3, 2) }, seed: 3), "gob", "fighter");
            var gobStore = new Store(gobFight);
            Assert.That(gobStore.Dispatch(new In.UseAbility { entity = "gob", ability = "nimble_escape" }).Of<Ev.Rejected>(), Is.Empty);
            Assert.That(gobStore.state.turn.res["gob"].disengaged, Is.True);
            Assert.That(Stepper.Provocations(gobStore.state, "gob", new List<Tile> { new Tile(0, 2) }), Is.Empty);
            AssertReplays(gobStore);

            // Wounded Bandit Archer next to an armed Fighter prefers firing/staying alive over suiciding into an OA
            var lowArcher = Creatures.Enemy("bandit_archer", "arch", new Tile(2, 1), 2);
            lowArcher.hp = 4;
            var guardFtr = Hero("fighter", 3, 1);
            var oaState = InCombat(Arena(Open(8, 3), new[] { lowArcher, guardFtr }), "arch", "fighter");
            var aiChoice = MonsterAi.Next(oaState, "arch");
            Assert.That(aiChoice is In.Move, Is.False, "4 HP archer does not walk into a lethal Opportunity Attack");

            // All 5 Frontier Road camps now contain interactive stunt props, and legacy dungeon rooms upgrade skeletons
            var road = Aetherfall.Data.Encounters.BuildEncounter(Aetherfall.Data.Wildlands.Get(Aetherfall.Data.Wildlands.Road), 42);
            foreach (var camp in Aetherfall.Data.Act1StoryConfig.Camps)
            {
                bool hasStuntProp = road.entities.Values.Any(p => p.kind == "prop"
                    && Grid.RoomKeyAt(road.grid, p.pos) == camp.chamber
                    && (StuntRules.PropKind(p) != null || p.tags.Contains("flippable") || p.tags.Contains("movable")));
                Assert.That(hasStuntProp, Is.True, camp.name + " should have interactive stunt props");
            }
            var crypt = Aetherfall.Data.Encounters.BuildEncounter(Aetherfall.Data.RoomCatalog.Get("t06_pillared_crypt"), 42);
            Assert.That(crypt.E("skel_0").archetype, Is.EqualTo("bone_thrall"));
            Assert.That(crypt.E("skel_2").archetype, Is.EqualTo("crypt_longbowman"));
        }
    }
}
