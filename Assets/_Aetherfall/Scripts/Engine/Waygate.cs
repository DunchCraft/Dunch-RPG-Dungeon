// The waygate behind the Warden: chained while Vaelen lives, unsealed the moment he falls, and stepped through by a
// hero when the looting is done. That last step is what completes the act.
namespace Aetherfall.Engine
{
    public static class Waygate
    {
        public const string Tag = "waygate", Sealed = "sealed", Unsealed = "unsealed", Entered = "entered";
        /// <summary>the one whose death breaks the chains</summary>
        public const string Warden = "vaelen_ashcrown";

        /// <summary>The floor's waygate, or null.</summary>
        public static Entity Of(EngineState s)
        {
            foreach (var e in s.entities.Values)
                if (e.kind == "prop" && e.tags.Contains(Tag)) return e;
            return null;
        }

        /// <summary>Break the chains once no Warden is left standing.</summary>
        public static void Sync(Sim sim)
        {
            var gate = Of(sim.s);
            if (gate == null || gate.state != Sealed) return;
            bool fallen = false;
            foreach (var e in sim.s.entities.Values)
            {
                if (e.archetype != Warden) continue;
                if (!e.dead) return;
                fallen = true;
            }
            if (fallen) sim.Emit(new Ev.PropState { prop = gate.id, state = Unsealed });
        }

        /// <summary>A hero beside the open gate steps through.</summary>
        public static void Enter(Sim sim, Entity hero, Entity gate)
        {
            if (gate.state == Sealed) { sim.Reject("INTERACT_PROP", "the chains hold while the Warden lives"); return; }
            if (gate.state == Entered) { sim.Reject("INTERACT_PROP", "the party has already gone through"); return; }
            if (hero.faction != "party") { sim.Reject("INTERACT_PROP", "only heroes may pass"); return; }
            if (sim.s.mode != "free_roam") { sim.Reject("INTERACT_PROP", "not while the fight goes on"); return; }
            sim.Emit(new Ev.PropState { prop = gate.id, state = Entered });
        }
    }
}
