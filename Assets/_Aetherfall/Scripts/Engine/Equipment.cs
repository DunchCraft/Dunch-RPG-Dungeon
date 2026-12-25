// Worn gear, loot, and the gear intents (equip, unequip, use, loot).
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public static class Equipment
    {
        public static Gear GearFor(SMap<string> eq)
        {
            var main = Items.Get(eq?.Get("main_hand"))?.mesh;
            var off = Items.Get(eq?.Get("off_hand"))?.mesh;
            bool leftBow = main != null && (main.StartsWith("w_bow", StringComparison.Ordinal) || main.StartsWith("w_longbow", StringComparison.Ordinal));
            return leftBow ? new Gear { left = main, right = null } : new Gear { left = off, right = main };
        }

        public static List<Item> Worn(Entity e)
        {
            var list = new List<Item>();
            if (e.equipped == null) return list;
            foreach (var slot in Stunts.EquipSlots)
            {
                var item = Items.Get(e.equipped.Get(slot));
                if (item != null) list.Add(item);
            }
            return list;
        }

        public static int Bonus(Entity e, Func<Item, int> pick)
        {
            int sum = 0;
            foreach (var item in Worn(e)) sum += pick(item);
            return sum;
        }

        private static void AddTo(SMap<int> stash, string id) => stash[id] = stash.Get(id) + 1;

        public static void DropLoot(Sim sim, Entity source, bool container = false)
        {
            if (sim.s.looted.Get(source.id)) return;
            var stash = sim.s.stash.Copy();
            int roll = Rng.Int(sim.rng, 1, 100);
            var rarity = roll <= 10 ? "very_rare" : roll <= 40 ? "rare" : "uncommon";
            Item Pick(List<Item> ids) => ids[Rng.Int(sim.rng, 0, ids.Count - 1)];
            var drops = new List<Item> { Pick(Filter(i => i.slot != null && i.rarity == rarity)) };
            if (container) drops.Add(Pick(Filter(i => i.consumable != null)));
            var names = new List<string>();
            foreach (var item in drops) { AddTo(stash, item.id); names.Add(item.name); }
            sim.Emit(new Ev.StashChanged { stash = stash, lootedProp = source.id, note = string.Join(", ", names) });
        }

        private static List<Item> Filter(Func<Item, bool> test)
        {
            var list = new List<Item>();
            foreach (var i in Items.All)
                if (test(i)) list.Add(i);
            return list;
        }

        public static bool ContainerProp(Entity p) => p != null && p.kind == "prop" && (p.tags.Contains("loot") || p.tags.Contains("container"));

        public static void Manage(Sim sim, Intent intent)
        {
            var s = sim.s;
            var stash = s.stash.Copy();
            void Reject(string reason) => sim.Reject(intent.type, reason);
            if (intent is In.GrantSampleLoot)
            {
                foreach (var id in Items.SampleLoot) AddTo(stash, id);
                sim.Emit(new Ev.StashChanged { stash = stash, note = "Sample equipment" });
                return;
            }
            string entity = null, itemId = null;
            switch (intent)
            {
                case In.EquipItem i: entity = i.entity; itemId = i.item; break;
                case In.UnequipItem i: entity = i.entity; break;
                case In.UseItem i: entity = i.entity; itemId = i.item; break;
                case In.LootContainer i: entity = i.entity; break;
            }
            var e = s.E(entity);
            if (e == null || e.faction != "party" || Conditions.IsOut(e) || Conditions.Has(e, "stunned") || (e.kind != "pc" && e.kind != "npc")) { Reject("Choose a conscious party member"); return; }
            if (intent is In.LootContainer loot)
            {
                var p = s.E(loot.prop);
                if (p == null || !ContainerProp(p) || p.dead || s.looted.Get(p.id)) { Reject("No loot here"); return; }
                if (!Entities.Footprint(p).Exists(t => Grid.Span(t, e.pos) <= 1)) { Reject("Move next to the container first"); return; }
                if (s.mode == "tactical")
                {
                    if (s.turn.active != e.id) { Reject("Not your turn"); return; }
                    if ((s.turn.res.Get(e.id)?.freeInteract ?? 0) < 1) { Reject("No free interaction left"); return; }
                    sim.Emit(new Ev.ResourceSpent { entity = e.id, kind = "freeInteract", amount = 1 });
                }
                DropLoot(sim, p, true);
                return;
            }
            var kind = intent is In.UseItem ? "bonus" : "action";
            if (s.mode == "tactical")
            {
                var r = s.turn.res.Get(e.id);
                int left = r == null ? 0 : kind == "bonus" ? r.bonus : r.action;
                if (s.turn.active != e.id || left < 1) { Reject("Requires your turn and an available " + kind); return; }
            }
            void Pay()
            {
                if (s.mode == "tactical") sim.Emit(new Ev.ResourceSpent { entity = e.id, kind = kind, amount = 1 });
            }
            if (!(intent is In.UnequipItem))
            {
                if (Items.Get(itemId) == null || !(stash.Get(itemId) > 0)) { Reject("Item unavailable"); return; }
                stash[itemId] = stash[itemId] - 1;
                if (stash[itemId] == 0) stash.Remove(itemId);
            }
            if (intent is In.UseItem use)
            {
                var effect = Items.Get(use.item).consumable;
                var t = s.E(use.target ?? e.id);
                if (effect == null || t == null || t.faction != "party" || (t.kind != "pc" && t.kind != "npc") || t.dead || Conditions.Has(t, "shade")) { Reject("Invalid item or target"); return; }
                Pay();
                sim.Emit(new Ev.StashChanged { stash = stash, note = Items.Get(use.item).name });
                if (effect == "heal") Combat.Draught(sim, t.id, Stats.RollDice(sim.rng, new Dice(2, 4, 2)), use.item);
                if (effect == "clarity")
                    foreach (var c in new[] { "blinded", "frightened", "poisoned" }) Conditions.Remove(sim, t.id, c);
                if (effect == "mend") sim.Emit(new Ev.TempHp { entity = t.id, amount = 8, source = use.item });
                return;
            }
            var cls = e.classKit?.classId;
            if (e.kind != "pc" || cls == null || cls == "monster") { Reject("Only heroes can change gear"); return; }
            var equipped = e.equipped?.Copy() ?? new SMap<string>();
            void Take(string slot)
            {
                var cur = equipped.Get(slot);
                if (cur != null) AddTo(stash, cur);
                equipped.Remove(slot);
            }
            if (intent is In.UnequipItem off)
            {
                if (Array.IndexOf(Stunts.EquipSlots, off.slot) < 0 || equipped.Get(off.slot) == null) { Reject("Empty slot"); return; }
                Take(off.slot);
            }
            else
            {
                var item = Items.Get(itemId);
                if (item.slot == null || (item.allowedClasses != null && Array.IndexOf(item.allowedClasses, cls) < 0)) { Reject("Incompatible equipment"); return; }
                Take(item.slot);
                if (item.twoHanded) Take("off_hand");
                if (item.slot == "off_hand" && Items.Get(equipped.Get("main_hand")) is Item main && main.twoHanded) Take("main_hand");
                equipped[item.slot] = item.id;
            }
            Pay();
            var after = e.Copy();
            after.equipped = equipped;
            int maxHpDelta = Bonus(after, i => i.hpBonus) - Bonus(e, i => i.hpBonus);
            sim.Emit(new Ev.EquipmentChanged { entity = e.id, equipped = equipped, stash = stash, gear = GearFor(equipped), maxHpDelta = maxHpDelta });
        }
    }
}
