// The authoritative engine: intents in, ordered events out. Clients only ever apply events.
//   Decide(state, intent) -> events      (host only; may consume randomness; never changes the state it is given)
//   Apply(state, event)                  (everyone; pure data transition, no randomness)
// Snapshots are taken every SnapshotEvery events; a late joiner takes the nearest snapshot and replays the tail.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    /// <summary>
    /// Host-side working copy used while deciding one intent. Each event is applied to the copy at once, so later rules in
    /// the same intent (the next step of a walk, a detection after a trap's noise) see the new state.
    /// </summary>
    public class Sim
    {
        public virtual EngineState s { get; }
        public virtual RngState rng { get; }
        public virtual List<EngineEvent> events { get; }

        public Sim(EngineState state)
        {
            s = state.Copy();
            rng = state.rng.Copy();
            events = new List<EngineEvent>();
        }
        protected Sim() { }

        public virtual void Emit(EngineEvent e)
        {
            events.Add(e);
            Reducer.Apply(s, e.Sealed(s.seq + 1));
        }
        public void Reject(string intent, string reason) => Emit(new Ev.Rejected { intent = intent, reason = reason });
    }

    /// <summary>The same working copy, seen with one creature standing somewhere it has not been moved to yet.</summary>
    internal sealed class SimView : Sim
    {
        private readonly Sim owner;
        private readonly EngineState view;
        public SimView(Sim owner, EngineState view) { this.owner = owner; this.view = view; }
        public override EngineState s => view;
        public override RngState rng => owner.rng;
        public override List<EngineEvent> events => owner.events;
        public override void Emit(EngineEvent e) => owner.Emit(e);
    }

    public sealed class Decision
    {
        public List<EngineEvent> events;
        public RngState rng;
    }

    public sealed class Store
    {
        public const int SnapshotEvery = 50;
        private const int SnapshotsKept = 16;
        private const int MaxLogEntries = 8192;

        public EngineState state;
        public readonly List<EngineEvent> log = new List<EngineEvent>();
        public readonly SortedDictionary<int, EngineState> snapshots = new SortedDictionary<int, EngineState>();

        public Store(EngineState initial)
        {
            state = initial.Copy();
            snapshots[initial.seq] = initial.Copy();
        }

        public static EngineState CreateState(long seed, GridState grid, IEnumerable<Entity> entities, string ambient = "dark")
        {
            var s = new EngineState { seed = seed, rng = Rng.Seed(seed), grid = grid.Copy(), ambient = ambient ?? "dark", surfaces = Surfaces.Terrain(grid) };
            foreach (var e in entities) s.entities[e.id] = e.Copy();
            return s;
        }

        private static bool Reaches(string via) => via == "magic" || via == "ranged";

        /// <summary>Host-side rules. Reads the state, works on a private copy, returns the events to append and the new RNG.</summary>
        public static Decision Decide(EngineState state, Intent intent)
        {
            var sim = new Sim(state);
            var s = sim.s;
            void Reject(string reason) => sim.Reject(intent.type, reason);
            void MoveRejected(string id, string reason) => sim.Emit(new Ev.MoveRejected { entity = id, reason = reason });

            switch (intent)
            {
                case In.LevelUpParty _:
                {
                    int level = Campaign.PartyLevel(s);
                    if (level >= 5) Reject("Party is already level 5");
                    else sim.Emit(new Ev.PartyLeveled { level = level + 1 });
                    break;
                }
                case In.SpendTalent i: TalentRules.Learn(sim, i.entity, i.talent, false, i.type); break;
                case In.ResetTalents i: TalentRules.Learn(sim, i.entity, null, true, i.type); break;
                case In.EquipItem _:
                case In.UnequipItem _:
                case In.UseItem _:
                case In.LootContainer _:
                case In.GrantSampleLoot _: Equipment.Manage(sim, intent); break;
                case In.StartParley i: Parley.Start(sim, i.entity, i.target); break;
                case In.ParleyAction i: Parley.Action(sim, i); break;
                case In.RequestParley _: Reject("requires host arbitration"); break;
                case In.ResolveStunt i: StuntRules.Resolve(sim, i); break;
                case In.RequestStunt _: Reject("requires host arbitration"); break;
                case In.Move i:
                    DecideMove(sim, i.entity, new List<Tile> { i.to }, "strict", i.stride, Reject, MoveRejected);
                    break;
                case In.CommitPlan i:
                    DecideMove(sim, i.entity, i.waypoints, i.mode, null, Reject, MoveRejected);
                    break;
                case In.UnlockDoor i: UnlockDoor(sim, i, Reject); break;
                case In.ToggleDoor i: WorkDoor(sim, intent, i.entity, i.x, i.y, i.dir, i.via, null, Reject); break;
                case In.SetDoor i: WorkDoor(sim, intent, null, i.x, i.y, i.dir, null, i.state, Reject); break;
                case In.DamageEdge i:
                {
                    var ed = s.grid.edges.Get(Str.EdgeKey(i.x, i.y, i.dir));
                    if (ed?.breakable == null) { Reject("not breakable"); break; }
                    if (ed.breakable.hp - i.amount <= 0)
                    {
                        sim.Emit(new Ev.EdgeBroken { x = i.x, y = i.y, dir = i.dir });
                        var al = Awareness.ProcessNoise(sim, new Tile(i.x, i.y), 10, "a wall collapsing");
                        if (al.Count > 0) Turns.StartCombat(sim, "crash of masonry");
                    }
                    break;
                }
                case In.RevealEdge i:
                {
                    var ed = s.grid.edges.Get(Str.EdgeKey(i.x, i.y, i.dir));
                    if (ed?.secret == null || ed.secret.found) { Reject("nothing hidden there"); break; }
                    sim.Emit(new Ev.EdgeRevealed { x = i.x, y = i.y, dir = i.dir });
                    break;
                }
                case In.Roll i: sim.Emit(new Ev.Rolled { sides = i.sides, value = Rng.RollDie(sim.rng, i.sides), tag = i.tag }); break;
                case In.Spawn i:
                {
                    if (s.E(i.entity.id) != null) { Reject("id in use"); break; }
                    if (Entities.Footprint(i.entity).Exists(t => !Grid.InBounds(s.grid, t.x, t.y))) { Reject("outside grid"); break; }
                    sim.Emit(new Ev.Spawned { entity = i.entity });
                    break;
                }
                case In.Despawn i:
                    if (s.E(i.entity) != null) sim.Emit(new Ev.Despawned { entity = i.entity });
                    else Reject("no such entity");
                    break;
                case In.StartTurn i:
                {
                    if (s.mode == "tactical") { Reject("combat turns follow initiative"); break; }
                    var e = s.E(i.entity);
                    if (e == null) { Reject("no such entity"); break; }
                    if (s.turn.active != null) sim.Emit(new Ev.TurnEnded { entity = s.turn.active });
                    sim.Emit(new Ev.TurnStarted { entity = e.id, move = Stats.EffectiveMove(e) });
                    break;
                }
                case In.EndTurn _: Turns.EndTurn(sim); break;
                case In.EnterTactical i:
                {
                    if (s.mode == "tactical") { Reject("already in combat"); break; }
                    bool ambush = (i.surprisedIds != null && i.surprisedIds.Count > 0)
                        || AnyEntity(s, e => Awareness.IsWatcher(e) && (e.awareness ?? "UNAWARE") == "UNAWARE");
                    Turns.StartCombat(sim, "the party attacks", ambush);
                    break;
                }
                case In.EndCombat i: Turns.EndCombat(sim, i.force); break;
                case In.DelayTurn _: Turns.DelayTurn(sim); break;
                case In.UseBasicAction i: Turns.BasicAction(sim, i.entity, i.action); break;
                case In.AdvanceWorldBeat _: WorldBeat.Run(sim); break;
                case In.Attack i: Combat.ResolveAttack(sim, i.entity, i.target); break;
                case In.StandUp i:
                {
                    var e = s.E(i.entity);
                    if (e == null || !Conditions.Has(e, "prone") || Conditions.IsOut(e)) { Reject("not lying down"); break; }
                    int half = (int)Math.Ceiling(Stats.EffectiveMove(e) / 2.0);
                    if (s.mode == "tactical")
                    {
                        if (s.turn.active != e.id) { Reject("not your turn"); break; }
                        if (s.turn.moveLeft.Get(e.id) < half) { Reject($"needs {half} move"); break; }
                        sim.Emit(new Ev.ResourceSpent { entity = e.id, kind = "move", amount = half });
                    }
                    sim.Emit(new Ev.ConditionRemoved { entity = e.id, condition = "prone" });
                    break;
                }
                case In.Stabilize i: Aid(sim, i.entity, i.target, true, Reject); break;
                case In.Heal i: Aid(sim, i.entity, i.target, false, Reject); break;
                case In.SpectralHelp i:
                {
                    Entity a = s.E(i.entity), t = s.E(i.target);
                    if (a == null || !Conditions.Has(a, "shade")) { Reject("only a Shade can lend spectral help"); break; }
                    if (t == null || t.id == a.id || t.faction != a.faction || Conditions.IsOut(t)) { Reject("choose a living ally"); break; }
                    if (Grid.Span(a.pos, t.pos) > 6) { Reject("too far (6 tiles)"); break; }
                    if (s.mode == "tactical")
                    {
                        if (s.turn.active != a.id) { Reject("not your turn"); break; }
                        if ((s.turn.res.Get(a.id)?.action ?? 0) < 1) { Reject("already helped this turn"); break; }
                        sim.Emit(new Ev.ResourceSpent { entity = a.id, kind = "action", amount = 1 });
                    }
                    Conditions.Add(sim, t.id, "inspired_help", null, a.id);
                    break;
                }
                case In.InteractProp i:
                    if (Equipment.ContainerProp(s.E(i.prop)) && !s.looted.Get(i.prop)) Equipment.Manage(sim, new In.LootContainer { entity = i.entity, prop = i.prop });
                    else Props.Interact(sim, i.entity, i.prop, i.action);
                    break;
                case In.Shove i: Props.Shove(sim, i.entity, i.target, i.mode); break;
                case In.ThrowItem i: Props.Throw(sim, i.entity, i.item, i.at); break;
                case In.UseAbility i: Abils.Use(sim, i.entity, i.ability, i.target, i.tile, i.targets); break;
                case In.ToggleReaction i: Abils.ToggleReaction(sim, i.entity, i.reaction, i.armed); break;
                case In.ShortRest _: Abils.ShortRest(sim); break;
                case In.Jump i: Jump.Use(sim, i.entity, i.to); break;
                case In.Face i: Abils.Face(sim, i.entity, i.facing); break;
                case In.MakeNoise i:
                {
                    var al = Awareness.ProcessNoise(sim, i.at, i.level, i.label ?? "a noise");
                    if (al.Count > 0 && s.mode == "free_roam") Turns.StartCombat(sim, "noise");
                    break;
                }
            }
            if (sim.events.Find(e => e is Ev.ParleyEnded p && p.outcome == "interrupted") is Ev.ParleyEnded brokenParley)
            {
                var speaker = s.E(brokenParley.npcId);
                if (speaker != null && !speaker.dead && speaker.faction == "neutral" && s.grid.roomId != "t00_boar_and_bone")
                {
                    sim.Emit(new Ev.FactionChanged { entity = brokenParley.npcId, faction = "hostile" });
                    sim.Emit(new Ev.AwarenessChanged { entity = brokenParley.npcId, awareness = "ALERT", cause = "parley interrupted" });
                }
                if (s.mode == "free_roam") Turns.StartCombat(sim, "parley interrupted");
                else Turns.JoinLateComers(sim);
            }
            Parley.BreakTruce(sim);
            Waygate.Sync(sim);
            if (s.parley != null) Parley.Sync(sim);
            return new Decision { events = sim.events, rng = sim.rng };
        }

        private static bool AnyEntity(EngineState s, Func<Entity, bool> test)
        {
            foreach (var e in s.entities.Values)
                if (test(e)) return true;
            return false;
        }

        private static void DecideMove(Sim sim, string entity, List<Tile> to, string mode, int? stride, Action<string> reject, Action<string, string> moveRejected)
        {
            var s = sim.s;
            var e = s.E(entity);
            if (e == null) { reject("no such entity"); return; }
            if (s.mode == "tactical" && s.turn.active != e.id) { moveRejected(e.id, "not your turn"); return; }
            if ((e.hp ?? 1) <= 0 || Conditions.IsOut(e)) { moveRejected(e.id, e.dead ? "dead" : "down"); return; }
            if (Conditions.Has(e, "restrained") || Conditions.Has(e, "stunned")) { moveRejected(e.id, Conditions.Has(e, "stunned") ? "stunned" : "restrained"); return; }
            if (Conditions.Has(e, "prone"))
            {
                // standing up costs half your speed (spent automatically before moving)
                if (s.mode == "tactical")
                {
                    int half = (int)Math.Ceiling(Stats.EffectiveMove(e) / 2.0);
                    if (s.turn.moveLeft.Get(e.id) < half) { moveRejected(e.id, $"standing up needs {half} move"); return; }
                    sim.Emit(new Ev.ResourceSpent { entity = e.id, kind = "move", amount = half });
                }
                sim.Emit(new Ev.ConditionRemoved { entity = e.id, condition = "prone" });
            }
            var waypoints = new List<Tile>();
            if (to != null)
                foreach (var w in to) waypoints.Add(new Tile(Quantize.Round2(w.x), Quantize.Round2(w.y)));
            if (waypoints.Count == 0 || waypoints.Exists(w => !Grid.InBounds(s.grid, w.x, w.y))) { moveRejected(e.id, "out of bounds"); return; }
            var plan = Stepper.Evaluate(s, e.id, waypoints);
            if (!plan.reachable) { moveRejected(e.id, "no path"); return; }
            var path = new List<Tile>();
            foreach (var l in plan.legs) path.AddRange(l.path);
            if (!plan.fitsBudget)
            {
                if (mode == "strict") { moveRejected(e.id, $"needs {Stepper.Feet(plan.total)}, {Stepper.Feet(plan.budget)} left"); return; }
                path = mode == "auto_trim" ? plan.autoTrimmedSteps : plan.partialCommitSteps;
                if (path.Count == 0) { moveRejected(e.id, $"not enough move left ({Stepper.Feet(plan.budget)})"); return; }
            }
            if (path.Count > 0) Stepper.ExecuteMove(sim, e.id, path, stride);
        }

        private static void UnlockDoor(Sim sim, In.UnlockDoor i, Action<string> reject)
        {
            var s = sim.s;
            var actor = s.E(i.entity);
            var ed = s.grid.edges.Get(Str.EdgeKey(i.x, i.y, i.dir));
            if (actor == null || actor.faction != "party" || Conditions.IsOut(actor) || Conditions.Has(actor, "stunned")) { reject("This hero cannot work the lock"); return; }
            if (ed == null || ed.kind != "door" || ed.door?.state != "locked") { reject("No locked door there"); return; }
            if (!Reaches(i.via) && !Grid.AtDoorway(s.grid, actor.pos, i.x, i.y, i.dir)) { reject("Move to the doorway first"); return; }
            var method = i.method ?? (Stats.SkillBonus(actor, "sleight_of_hand") >= Stats.SkillBonus(actor, "athletics") ? "pick" : "force");
            if (method != "pick" && method != "force") { reject("Unknown unlocking method"); return; }
            if (s.mode == "tactical")
            {
                if (s.turn.active != i.entity) { reject("Not your turn"); return; }
                if ((s.turn.res.Get(i.entity)?.action ?? 0) < 1) { reject("No action left"); return; }
                sim.Emit(new Ev.ResourceSpent { entity = i.entity, kind = "action", amount = 1 });
            }
            bool pick = method == "pick";
            int dc = ed.door.lockDC ?? 14;
            var adv = Conditions.SelfAdv(actor, "skill");
            var tags = new List<string> { pick ? "Pick the lock quietly" : "Force the door open", "DC " + Str.Num(dc) };
            tags.AddRange(adv.adv);
            tags.AddRange(adv.dis);
            var check = Stats.D20Check(sim.rng, new CheckSpec
            {
                actor = i.entity, kind = "skill", what = pick ? "Sleight of Hand" : "Athletics",
                mods = Stats.SkillMods(actor, pick ? "sleight_of_hand" : "athletics"), dc = dc, adv = adv.Resolve(), ruleTag = string.Join(" · ", tags),
            });
            Conditions.OfferGuidance(sim, i.entity, check);
            sim.Emit(new Ev.CheckRolled { check = check });
            if (Conditions.Has(actor, "inspired_help")) Conditions.Remove(sim, i.entity, "inspired_help");
            bool ok = check.Passed;
            if (ok) sim.Emit(new Ev.Door { x = i.x, y = i.y, dir = i.dir, state = pick ? "closed" : "open", picked = pick });
            if (!ok || !pick)
            {
                var label = pick ? "lockpicks clicking" : ok ? "a locked door forced open" : "slamming a locked door";
                var alerted = Awareness.ProcessNoise(sim, new Tile(i.x, i.y), pick ? 2 : ok ? 8 : 6, label);
                if (alerted.Count > 0 && s.mode == "free_roam") Turns.StartCombat(sim, pick ? "lockpick noise" : label);
            }
        }

        /// <summary>Toggle (setState null) or set a door.</summary>
        private static void WorkDoor(Sim sim, Intent intent, string entity, int x, int y, string dir, string via, string setState, Action<string> reject)
        {
            var s = sim.s;
            var ed = s.grid.edges.Get(Str.EdgeKey(x, y, dir));
            if (ed == null || ed.kind != "door") { reject("no door there"); return; }
            bool toggle = intent is In.ToggleDoor;
            if (toggle && !Reaches(via))
            {
                // Doors are worked by hand from the threshold. Without a named hero, whoever is standing there does it.
                bool Able(string key)
                {
                    var e = s.E(key);
                    return e != null && e.kind != "prop" && !e.dead && !Conditions.IsOut(e) && !Conditions.Has(e, "stunned");
                }
                bool tactical = s.mode == "tactical";
                var id = entity;
                if (id == null)
                {
                    if (tactical) id = s.turn.active;
                    else
                        foreach (var k in s.entities.Keys)
                            if (s.entities[k].faction == "party" && Able(k) && Grid.AtDoorway(s.grid, s.entities[k].pos, x, y, dir)) { id = k; break; }
                }
                if (tactical && id != s.turn.active) { reject("Not your turn"); return; }
                if (id != null && !Able(id)) { reject("This hero cannot work the door"); return; }
                if (id == null || !Grid.AtDoorway(s.grid, s.entities[id].pos, x, y, dir)) { reject("Move to the doorway first"); return; }
            }
            var cur = ed.door.state;
            var next = !toggle ? setState : cur == "open" ? "closed" : cur == "closed" ? "open" : cur;
            if (toggle && cur == "locked") { reject("door is locked"); return; }
            if (cur == "broken") { reject("door is broken"); return; }
            if (next != cur)
            {
                sim.Emit(new Ev.Door { x = x, y = y, dir = dir, state = next });
                if (next == "open" || cur == "open")
                {
                    var al = Awareness.ProcessNoise(sim, new Tile(x, y), 4, next == "open" ? "a door opening" : "a door closing");
                    if (al.Count > 0) Turns.StartCombat(sim, "door noise");
                }
            }
        }

        private static void Aid(Sim sim, string actor, string target, bool stabilize, Action<string> reject)
        {
            var s = sim.s;
            Entity a = s.E(actor), t = s.E(target);
            if (a == null || t == null || Conditions.IsOut(a) || Conditions.Has(a, "stunned")) { reject("cannot help now"); return; }
            if (!Combat.Adjacent(s, a.pos, t.pos)) { reject("get next to them first"); return; }
            if (stabilize && (!Conditions.Has(t, "downed") || Conditions.Has(t, "stabilized"))) { reject($"{t.name} doesn't need stabilizing"); return; }
            if (!stabilize && (t.dead || Conditions.Has(t, "shade"))) { reject("cannot heal now"); return; }
            if (!stabilize && s.stash.Get("healing_draught_item") < 1) { reject("no Healing Draught left"); return; }
            if (s.mode == "tactical")
            {
                if (s.turn.active != a.id) { reject("not your turn"); return; }
                if ((s.turn.res.Get(a.id)?.action ?? 0) < 1) { reject("no action left this turn"); return; }
                sim.Emit(new Ev.ResourceSpent { entity = a.id, kind = "action", amount = 1 });
            }
            if (stabilize)
            {
                var c = Stats.D20Check(sim.rng, new CheckSpec
                {
                    actor = a.id, kind = "skill", what = "Medicine", mods = Stats.SkillMods(a, "medicine"), dc = 10, targetId = t.id,
                    adv = Conditions.SelfAdv(a, "skill").Resolve(), ruleTag = "Stabilize a downed ally: Medicine (WIS) DC 10",
                });
                Conditions.OfferGuidance(sim, a.id, c);
                sim.Emit(new Ev.CheckRolled { check = c });
                if (Conditions.Has(a, "inspired_help")) Conditions.Remove(sim, a.id, "inspired_help");
                if (c.Passed) Conditions.Add(sim, t.id, "stabilized");
            }
            else
            {
                var stash = s.stash.Copy();
                stash["healing_draught_item"] = stash.Get("healing_draught_item") - 1;
                if (stash["healing_draught_item"] <= 0) stash.Remove("healing_draught_item");
                sim.Emit(new Ev.StashChanged { stash = stash, note = "Healing Draught" });
                Combat.Draught(sim, t.id, Stats.RollDice(sim.rng, new Dice(2, 4, 2)), $"{a.name}'s healing draught");
            }
        }

        /// <summary>Host: validate an intent, append its events, apply them. Returns the events produced.</summary>
        public List<EngineEvent> Dispatch(Intent intent)
        {
            var d = Decide(state, intent);
            bool rngChanged = d.rng.s != state.rng.s;
            var list = new List<EngineEvent>(d.events.Count);
            for (int i = 0; i < d.events.Count; i++)
            {
                var ev = d.events[i].Sealed(state.seq + 1);
                if (rngChanged && i == d.events.Count - 1) ev.rng = d.rng.Copy();
                Reducer.Apply(state, ev);
                log.Add(ev);
                list.Add(ev);
                if (ev.seq % SnapshotEvery == 0)
                {
                    snapshots[ev.seq] = state.Copy();
                    if (snapshots.Count > SnapshotsKept)
                    {
                        if (log.Count > MaxLogEntries)
                        {
                            int first = -1, next = -1;
                            foreach (var k in snapshots.Keys)
                            {
                                if (first < 0) first = k;
                                else { next = k; break; }
                            }
                            if (first >= 0 && next >= 0)
                            {
                                snapshots.Remove(first);
                                int cut = 0;
                                while (cut < log.Count && log[cut].seq <= next) cut++;
                                if (cut > 0) log.RemoveRange(0, cut);
                            }
                        }
                        else
                        {
                            // live patrols never stop: keep the first and the recent ones
                            int n = 0, second = 0;
                            foreach (var k in snapshots.Keys)
                                if (n++ == 1) { second = k; break; }
                            snapshots.Remove(second);
                        }
                    }
                }
            }
            return list;
        }

        /// <summary>Apply events decided elsewhere, in order: a seat at someone else's table. Anything out of order is ignored.</summary>
        public void Ingest(IEnumerable<EngineEvent> events)
        {
            foreach (var ev in events)
            {
                if (ev.seq != state.seq + 1) continue;
                Reducer.Apply(state, ev);
                log.Add(ev);
            }
        }

        public string Hash() => Canon.Hash(state);

        public EngineState SnapshotAt(int seq)
        {
            if (!snapshots.TryGetValue(seq, out var s)) throw new InvalidOperationException("no snapshot at " + seq);
            return s.Copy();
        }

        /// <summary>Rebuild state from a snapshot plus the logged events after it.</summary>
        public static EngineState Replay(EngineState from, IEnumerable<EngineEvent> events)
        {
            var s = from.Copy();
            foreach (var ev in events)
                if (ev.seq > s.seq) Reducer.Apply(s, ev);
            return s;
        }
    }
}
