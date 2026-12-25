// Ways off a board: a road out of the wilds, the lane into a hamlet. A hero standing at one takes it for the whole company;
// which board that leads to is the campaign's business, not the engine's.
namespace Aetherfall.Engine
{
    public static class Exits
    {
        public const string Tag = "exit", Taken = "taken", ToPrefix = "to:";
        /// <summary>A way that is barred until the company has what it asks, or the one who keeps it says otherwise.</summary>
        public const string Gate = "gate", NeedsPrefix = "needs:";

        /// <summary>
        /// An open gate: a strongbox it names has been emptied, or its keeper (its links) has been talked round or is gone.
        /// </summary>
        public static bool Passable(EngineState s, Entity exit)
        {
            if (!exit.tags.Contains(Gate)) return true;
            foreach (var t in exit.tags)
                if (t.StartsWith(NeedsPrefix, System.StringComparison.Ordinal) && s.looted.Get(t.Substring(NeedsPrefix.Length))) return true;
            if (exit.links != null)
                foreach (var id in exit.links)
                    if (s.E(id) is Entity keeper && (keeper.dead || keeper.persona?.resolved != null)) return true;
            return false;
        }

        /// <summary>Where the company has just set out for, or null.</summary>
        public static string Destination(EngineState s)
        {
            foreach (var e in s.entities.Values)
                if (e.kind == "prop" && e.state == Taken && e.tags.Contains(Tag))
                    return e.tags.Find(t => t.StartsWith(ToPrefix, System.StringComparison.Ordinal))?.Substring(ToPrefix.Length);
            return null;
        }

        public static void Take(Sim sim, Entity hero, Entity exit)
        {
            void Reject(string reason) => sim.Reject("INTERACT_PROP", reason);
            if (hero.faction != "party") { Reject("only the company travels"); return; }
            if (sim.s.mode != "free_roam") { Reject("not in the middle of a fight"); return; }
            foreach (var x in sim.s.entities.Values)
                if (x.faction == "hostile" && !x.dead && x.awareness == "ALERT") { Reject("enemies are still hunting you"); return; }
            if (exit.state == Taken) { Reject("already setting out"); return; }
            if (!Passable(sim.s, exit)) { Reject("the gate is shut: show the warden a writ or a signet, or talk your way through"); return; }
            sim.Emit(new Ev.PropState { prop = exit.id, state = Taken });
        }
    }
}
