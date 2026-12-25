// One to four heroes in numbered slots: duplicates, budgets, gear following its owner, and old saves by class name.
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.Net;
using NUnit.Framework;
using static Aetherfall.Tests.EditMode.TestKit;

namespace Aetherfall.Tests.EditMode
{
    public sealed class PartyBuilderTests
    {
        static List<Entity> Pcs(EngineState s) => s.entities.Values.Where(e => e.kind == "pc" && e.faction == "party").OrderBy(e => e.id, System.StringComparer.Ordinal).ToList();
        static int Foes(EngineState s) => s.entities.Values.Count(e => e.faction == "hostile" && Entities.IsCreature(e));

        [Test]
        public void DuplicatesGetTheirOwnSlotNameAndTrim()
        {
            var party = Party.Of("wizard", "wizard", "wizard", "wizard");
            Assert.That(party.Select(p => p.id), Is.EqualTo(new[] { "hero_1", "hero_2", "hero_3", "hero_4" }));
            Assert.That(party.Select(p => p.name), Is.EqualTo(new[] { "Wizard", "Wizard II", "Wizard III", "Wizard IV" }));
            Assert.That(party.Select(p => p.tint).Distinct().Count(), Is.EqualTo(4));
            var pcs = Pcs(Encounters.BuildTavernState(1, new EncounterOpts { party = party }));
            Assert.That(pcs.Select(p => p.id), Is.EqualTo(party.Select(p => p.id)));
            Assert.That(pcs.Select(p => p.classKit).Distinct().Count(), Is.EqualTo(4), "each has a kit of their own");
            Assert.That(pcs.Select(p => p.equipped).Distinct().Count(), Is.EqualTo(4), "and gear of their own");
            Assert.That(pcs[0].tint, Is.Null, "the first wears the class colours");
            Assert.That(pcs.Skip(1).Select(p => p.tint).Distinct().Count(), Is.EqualTo(3));
        }

        [Test]
        public void OneWizardsCooldownsAreNotAnothers()
        {
            var party = Party.Of("wizard", "wizard");
            var foe = Skeleton("bones", 8, 1, 6, e => e.hp = e.maxHp = 400);
            var st = new Store(InCombat(Arena(Open(14), new[] { Party.Hero(party[0], new Tile(1, 1), 3), Party.Hero(party[1], new Tile(1, 2), 3), foe }), "hero_1", "hero_2", "bones"));
            st.Dispatch(new In.UseAbility { entity = "hero_1", ability = "magic_missile", target = "bones" });
            Assert.That(st.state.E("hero_1").classKit.cooldowns, Is.Not.Empty);
            Assert.That(st.state.E("hero_2").classKit.cooldowns, Is.Empty);
            AssertReplays(st);
        }

        [Test]
        public void ALoneRogueSetsOutAloneAgainstASmallerGarrison()
        {
            var room = RoomCatalog.Get("t04_guardhouse_barracks");
            var seen = new List<int>();
            for (var size = 1; size <= 4; size++)
            {
                var party = Party.Of(Classes.Ids.Take(size).ToArray());
                var s = Encounters.BuildEncounter(room, 3, new EncounterOpts { party = party });
                Assert.That(Pcs(s), Has.Count.EqualTo(size));
                Assert.That(s.entities.Values.Count(e => e.faction == "party"), Is.EqualTo(size), "nobody is hired");
                seen.Add(Foes(s));
                var floor = Encounters.BuildFloorEncounter(FloorBuilder.Build(42), new FloorOptions { seed = 42, party = party });
                Assert.That(floor.entities.Values.Count(e => e.faction == "party"), Is.EqualTo(size));
            }
            Assert.That(seen, Is.Ordered);
            Assert.That(seen[0], Is.LessThan(seen[3]));
            Assert.That(Encounters.BuildEncounter(room, 3, new EncounterOpts { party = Party.Of("rogue") }).entities.Keys.Count(k => k.StartsWith("hero_")), Is.EqualTo(1));
        }

        [Test]
        public void FoesAndFloorsGrowWithEveryHero()
        {
            var layout = FloorBuilder.Build(7);
            var last = (foes: 0, hp: 0);
            for (var size = 1; size <= 4; size++)
            {
                var s = Encounters.BuildFloorEncounter(layout, new FloorOptions { seed = 7, party = Party.Of(Classes.Ids.Take(size).ToArray()) });
                var now = (foes: Foes(s), hp: s.entities.Values.Where(e => e.faction == "hostile" && Entities.IsCreature(e)).Sum(e => e.maxHp.Value));
                Assert.That(now.foes, Is.GreaterThanOrEqualTo(last.foes), size + " heroes");
                Assert.That(now.hp, Is.GreaterThan(last.hp), size + " heroes");
                last = now;
            }
        }

        [Test]
        public void GearFollowsItsHeroAndComesHomeWhenTheyLeave()
        {
            var carry = new Carryover();
            var fighter = Items.Starter("fighter");
            fighter["main_hand"] = "ashcrown_bone_greatsword";
            carry.heroes["hero_1"] = new Build { classId = "fighter", equipped = fighter };
            carry.heroes["hero_2"] = new Build { classId = "rogue", equipped = Items.Starter("rogue") };

            // the rogue is dismissed and the fighter moves nowhere
            var draft = Party.Of("fighter");
            var (party, kept) = Party.Muster(draft, carry);
            Assert.That(kept.heroes.Keys, Is.EqualTo(new[] { "hero_1" }));
            Assert.That(kept.heroes["hero_1"].equipped["main_hand"], Is.EqualTo("ashcrown_bone_greatsword"));
            Assert.That(kept.stash, Is.Empty, "starting kit is not loot");

            // the fighter moves to the second slot and keeps the sword
            draft = new List<HeroSlot> { Party.Newcomer(party, "cleric"), party[0] };
            (party, kept) = Party.Muster(draft, kept);
            Assert.That(party.Select(p => p.id), Is.EqualTo(new[] { "hero_1", "hero_2" }));
            Assert.That(kept.heroes.Keys, Is.EqualTo(new[] { "hero_2" }));
            Assert.That(kept.heroes["hero_2"].equipped["main_hand"], Is.EqualTo("ashcrown_bone_greatsword"));

            // a change of class hands the sword back
            party[1].classId = "wizard";
            (_, kept) = Party.Muster(party, kept);
            Assert.That(kept.heroes, Is.Empty);
            Assert.That(kept.stash["ashcrown_bone_greatsword"], Is.EqualTo(1));
        }

        [Test]
        public void NamesAreTidiedAndBadRostersRefused()
        {
            Assert.That(Party.CleanName("  <b>Mira</b>\n", "Rogue"), Is.EqualTo("bMirab"));
            Assert.That(Party.CleanName("   ", "Rogue"), Is.EqualTo("Rogue"));
            Assert.That(Party.CleanName(new string('a', 40), "x").Length, Is.EqualTo(Party.NameLength));
            Assert.That(Party.Valid(Party.Default()), Is.True);
            Assert.That(Party.Valid(new List<HeroSlot>()), Is.False);
            var five = Party.Default();
            five.Add(new HeroSlot { id = "hero_5", name = "Five", classId = "rogue" });
            Assert.That(Party.Valid(five), Is.False);
            var bard = Party.Default();
            bard[0].classId = "bard";
            Assert.That(Party.Valid(bard), Is.False);
        }

        [Test]
        public void ASaveKeptByClassNameMovesToNumberedSlots()
        {
            var carry = new Carryover();
            var rogue = Items.Starter("rogue");
            rogue["main_hand"] = "rapier";
            carry.heroes["rogue"] = new Build { equipped = rogue };
            carry.heroes["fighter"] = new Build { equipped = Items.Starter("fighter") };
            carry.heroes["wizard"] = new Build { equipped = Items.Starter("wizard") };
            carry.heroes["cleric"] = new Build { equipped = Items.Starter("cleric") };
            var old = SaveCodec.Write(new SoloSave { savedAt = 1, carryover = carry, partyLevel = 1, scenario = new SaveScenario { roomKey = "tavern", seed = 1, encounterTier = "room" } });
            Assert.That(old, Does.Not.Contain("\"roster\":["));
            var back = SaveCodec.Read(old);
            Assert.That(back.roster.Select(p => p.id + " " + p.classId), Is.EqualTo(new[] { "hero_1 fighter", "hero_2 rogue", "hero_3 wizard", "hero_4 cleric" }));
            Assert.That(back.carryover.heroes.Keys, Is.EqualTo(new[] { "hero_1", "hero_2", "hero_3", "hero_4" }));
            Assert.That(back.carryover.heroes["hero_2"].equipped["main_hand"], Is.EqualTo("rapier"));
            Assert.That(SaveCodec.Read(SaveCodec.Write(back)).roster.Select(p => p.name), Is.EqualTo(back.roster.Select(p => p.name)));
        }

        [Test]
        public void ARosterIsSavedWithItsNamesAndTrims()
        {
            var roster = Party.Of("rogue", "rogue");
            roster[1].name = "Mira";
            roster[1].tint = 5;
            var text = SaveCodec.Write(new SoloSave { savedAt = 1, roster = roster, partyLevel = 2, scenario = new SaveScenario { roomKey = "tavern", seed = 1, encounterTier = "room" } });
            var back = SaveCodec.Read(text);
            Assert.That(back.roster.Select(p => $"{p.id} {p.name} {p.classId} {p.tint}"), Is.EqualTo(new[] { "hero_1 Rogue rogue 0", "hero_2 Mira rogue 5" }));
            roster[1].classId = "bard";
            Assert.That(SaveCodec.Read(text.Replace("\"rogue\"", "\"bard\"")), Is.Null);
        }

        [Test]
        public void EveryHeroOnABoardReadsBackAsTheirSlot()
        {
            var roster = Party.Of("cleric", "fighter", "fighter");
            roster[0].name = "Odo";
            var read = Party.On(Encounters.BuildTavernState(2, new EncounterOpts { party = roster }));
            Assert.That(read.Select(p => $"{p.id} {p.name} {p.classId} {p.tint}"), Is.EqualTo(roster.Select(p => $"{p.id} {p.name} {p.classId} {p.tint}")));
        }

        [TestCase(1), TestCase(4)]
        public void SeatsFollowTheSlotsWhateverTheClasses(int size)
        {
            var heroes = Party.Of(Enumerable.Repeat("wizard", size).ToArray()).Select(p => p.id).ToList();
            var seats = Protocol.DefaultSeats(heroes, new[] { "a", "b", "c", "d" }, "a");
            Assert.That(seats.Keys, Is.EqualTo(heroes));
            Assert.That(seats.Values.Distinct().Count(), Is.EqualTo(size));
        }
    }
}
