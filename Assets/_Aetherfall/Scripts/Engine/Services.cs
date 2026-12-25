// What a town offers for the asking: a healer's cot and a provisioner's stall. Neither rests anyone: cooldowns, lasting
// wounds and the fallen wait for the tavern.
using System;

namespace Aetherfall.Engine
{
    public static class Services
    {
        public const string Tag = "service", Mend = "service:mend", Supply = "service:supply";

        public static void Use(Sim sim, Entity hero, Entity prop)
        {
            void Reject(string reason) => sim.Reject("INTERACT_PROP", reason);
            if (hero.faction != "party") { Reject("only the company is served here"); return; }
            if (sim.s.mode != "free_roam") { Reject("not in the middle of a fight"); return; }
            if (prop.tags.Contains(Mend))
            {
                int mended = 0;
                foreach (var id in sim.s.entities.KeyList())
                {
                    var e = sim.s.entities[id];
                    if (e.faction != "party" || e.kind == "prop" || e.dead || e.maxHp == null) continue;
                    mended += Combat.Heal(sim, id, e.maxHp.Value, prop.id);
                }
                if (mended == 0) Reject("nobody has a wound that needs tending");
                return;
            }
            int handed = 0;
            foreach (var kv in Props.StartingPouch())
            {
                if (sim.s.inventory.Get(kv.Key) >= kv.Value) continue;
                sim.Emit(new Ev.InventoryChanged { item = kv.Key, count = kv.Value });
                handed++;
            }
            var stash = sim.s.stash.Copy();
            var issued = new System.Collections.Generic.List<string>();
            foreach (var arm in new[] { "shortbow", "light_crossbow" })
            {
                bool have = stash.Get(arm) > 0;
                if (!have)
                    foreach (var e in sim.s.entities.Values)
                        if (e.faction == "party" && e.equipped?.Get("main_hand") == arm) { have = true; break; }
                if (!have) { stash[arm] = 1; issued.Add(Items.Get(arm).name); handed++; }
            }
            if (issued.Count > 0) sim.Emit(new Ev.StashChanged { stash = stash, note = string.Join(", ", issued) });
            if (handed == 0) Reject("the pouch is already full");
        }
    }
}
