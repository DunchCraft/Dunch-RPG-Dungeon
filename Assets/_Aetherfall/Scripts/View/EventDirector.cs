// The event -> view contract. The board is fed the ordered event stream and turns each event into commands the 3D view
// animates. The director keeps a mirror of the engine state, advanced with the same pure Apply the host uses, which tests
// compare with the host. No UnityEngine here.
using System;
using System.Collections.Generic;
using Aetherfall.Engine;

namespace Aetherfall.View
{
    public sealed class BoardCmd
    {
        /// <summary>walk, door, edgeBreak, edgeReveal, roll, faction, gear, spawn, despawn, turn, reject, vision, interrupt, check, awareness, hidden, noise,
        /// trapReveal, trapFire, oa, condition, mode, initiative, round, budget, attack, damage, heal, conditionOff, downed, deathSave, shade, died, surfaces,
        /// prop, trapDisarm, shoved, throw, ability, reactionUsed, face, rested, blink, concentration, countered, revealed</summary>
        public string op;
        public string id, target, key, state, from, reason, item, by, tag, ability, faction;
        public List<Tile> path;
        public Tile? at;
        public double facing;
        public int sides, value, amount, hp, pass, fail, level;
        public bool run, ambient, hit, crit, ranged, hidden, calmed, big;
        public CheckResult check;
        public Entity entity;
        public Gear gear;
        /// <summary>everything worn, for a change of gear</summary>
        public SMap<string> equipped;
        public List<string> targets;

        public BoardCmd() { }
        public BoardCmd(string op, string id = null) { this.op = op; this.id = id; }
        public override string ToString() => op + (id != null ? " " + id : "");
    }

    public sealed class EventDirector
    {
        /// <summary>A full copy of the engine state, advanced event by event.</summary>
        public EngineState Mirror { get; private set; }
        public int Dropped { get; private set; }
        /// <summary>Events that arrived ahead of a gap, released once it fills.</summary>
        readonly SortedDictionary<int, EngineEvent> pending = new SortedDictionary<int, EngineEvent>();
        public int Waiting => pending.Count;

        public EventDirector(EngineState initial) => Mirror = initial.Copy();

        /// <summary>Feed one event, in any order. Returns the commands of every event that became playable.</summary>
        public List<BoardCmd> Push(EngineEvent ev)
        {
            var output = new List<BoardCmd>();
            if (ev.seq <= Mirror.seq || pending.ContainsKey(ev.seq)) { Dropped++; return output; }
            pending[ev.seq] = ev;
            while (pending.TryGetValue(Mirror.seq + 1, out var next))
            {
                pending.Remove(next.seq);
                Translate(next, output);
                Reducer.Apply(Mirror, next);
            }
            return output;
        }

        static BoardCmd Vision() => new BoardCmd("vision");

        Entity Token(string id)
        {
            var e = id == null ? null : Mirror.E(id);
            return e != null && e.kind != "prop" ? e : null;
        }

        /// <summary>Reads the mirror as it was before the event.</summary>
        void Translate(EngineEvent ev, List<BoardCmd> o)
        {
            var m = Mirror;
            switch (ev)
            {
                case Ev.FactionChanged x:
                    o.Add(new BoardCmd("faction", x.entity) { faction = x.faction, calmed = x.calmedBy != null }); o.Add(Vision()); break;
                case Ev.Moved x:
                {
                    var t = Token(x.entity) ?? throw new InvalidOperationException("MOVED for unknown token " + x.entity);
                    if (x.path.Count == 0)
                    {
                        if (x.stoppedEarly != null) o.Add(new BoardCmd("interrupt", x.entity) { reason = x.stoppedEarly });
                        break;
                    }
                    Tile from = t.pos, end = x.path[x.path.Count - 1], prev = x.path.Count > 1 ? x.path[x.path.Count - 2] : from;
                    double facing = Entities.HeadingOf(end.x - prev.x, end.y - prev.y, t.facing), length = 0;
                    var last = from;
                    foreach (var p in x.path) { length += Math.Sqrt((p.x - last.x) * (p.x - last.x) + (p.y - last.y) * (p.y - last.y)); last = p; }
                    var ambient = m.mode == "free_roam" && t.faction != "party" && x.stoppedEarly == null;
                    o.Add(new BoardCmd("walk", x.entity) { path = new List<Tile>(x.path), facing = facing, run = length > 3, ambient = ambient });
                    if (t.faction == "party" || (t.light != null && !t.lightOff)) o.Add(Vision());
                    if (x.stoppedEarly != null) o.Add(new BoardCmd("interrupt", x.entity) { reason = x.stoppedEarly });
                    break;
                }
                case Ev.Door x:
                {
                    var key = Str.EdgeKey(x.x, x.y, x.dir);
                    if (!m.grid.edges.TryGetValue(key, out var edge) || edge.door == null) throw new InvalidOperationException("DOOR event for unknown door " + key);
                    o.Add(new BoardCmd("door") { key = key, state = x.state, from = edge.door.state }); o.Add(Vision()); break;
                }
                case Ev.EdgeBroken x: o.Add(new BoardCmd("edgeBreak") { key = Str.EdgeKey(x.x, x.y, x.dir) }); o.Add(Vision()); break;
                case Ev.EdgeRevealed x: o.Add(new BoardCmd("edgeReveal") { key = Str.EdgeKey(x.x, x.y, x.dir) }); break;
                case Ev.Rolled x: o.Add(new BoardCmd("roll") { sides = x.sides, value = x.value, by = m.turn.active, tag = x.tag }); break;
                case Ev.EquipmentChanged x: o.Add(new BoardCmd("gear", x.entity) { gear = x.gear?.Copy(), equipped = x.equipped?.Copy() }); o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.Spawned x: o.Add(new BoardCmd("spawn", x.entity.id) { entity = x.entity }); o.Add(Vision()); break;
                case Ev.Despawned x: o.Add(new BoardCmd("despawn", x.entity)); o.Add(Vision()); break;
                case Ev.TurnStarted x: o.Add(new BoardCmd("turn", x.entity)); break;
                case Ev.TurnEnded _: o.Add(new BoardCmd("turn")); break;
                case Ev.MoveRejected x: o.Add(new BoardCmd("reject", x.entity) { reason = x.reason }); break;
                case Ev.Rejected x: o.Add(new BoardCmd("reject") { reason = x.reason }); break;
                case Ev.CheckRolled x:
                    o.Add(new BoardCmd("check", x.check.actor)
                    {
                        check = x.check,
                        big = x.check.kind == "save" || x.check.kind == "attack" || (x.check.kind == "skill" && (x.check.ruleTag ?? "").Contains("Hide")),
                    });
                    break;
                case Ev.AwarenessChanged x: o.Add(new BoardCmd("awareness", x.entity) { state = x.awareness, at = x.investigateTile, reason = x.cause }); break;
                case Ev.HiddenChanged x: o.Add(new BoardCmd("hidden", x.entity) { hidden = x.hidden }); break;
                case Ev.Noise x: o.Add(new BoardCmd("noise") { at = x.at, level = x.level, reason = x.label, targets = x.heardBy }); break;
                case Ev.TrapRevealed x: o.Add(new BoardCmd("trapReveal", x.trap) { by = x.by }); break;
                case Ev.TrapTriggered x: o.Add(new BoardCmd("trapFire", x.trap) { target = x.entity }); break;
                case Ev.OpportunityAttack x: o.Add(new BoardCmd("oa", x.attacker) { target = x.target, hit = x.hit, amount = x.damage }); break;
                case Ev.Damaged x:
                {
                    var t = Token(x.entity);
                    o.Add(new BoardCmd("damage", x.entity) { amount = x.amount, hp = t?.hp != null ? Math.Max(0, t.hp.Value - x.amount) : 0 });
                    break;
                }
                case Ev.ConditionAdded x: o.Add(new BoardCmd("condition", x.entity) { state = x.condition }); break;
                case Ev.ModeChanged x: o.Add(new BoardCmd("mode") { state = x.mode }); break;
                case Ev.InitiativeRolled _: o.Add(new BoardCmd("initiative")); break;
                case Ev.InitiativeDelayed _: o.Add(new BoardCmd("initiative")); break;
                case Ev.RoundStarted x: o.Add(new BoardCmd("round") { value = x.round }); break;
                case Ev.BasicAction x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.LightToggled _: o.Add(Vision()); break;
                case Ev.Attacked x: o.Add(new BoardCmd("attack", x.attacker) { target = x.target, hit = x.hit, crit = x.crit, ranged = x.ranged }); break;
                case Ev.Healed x: o.Add(new BoardCmd("heal", x.entity) { amount = x.amount }); o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.ConditionRemoved x: o.Add(new BoardCmd("conditionOff", x.entity) { state = x.condition }); break;
                case Ev.ConditionTick x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.ResourceSpent x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.Downed x: o.Add(new BoardCmd("downed", x.entity)); break;
                case Ev.DeathSave x: o.Add(new BoardCmd("deathSave", x.entity) { pass = x.pass, fail = x.fail }); break;
                case Ev.BecameShade x: o.Add(new BoardCmd("shade", x.entity)); break;
                case Ev.Died x: o.Add(new BoardCmd("died", x.entity) { reason = x.cause }); o.Add(Vision()); break;
                case Ev.SurfaceChanged _: o.Add(new BoardCmd("surfaces")); o.Add(Vision()); break;
                case Ev.SurfacesTicked _: o.Add(new BoardCmd("surfaces")); o.Add(Vision()); break;
                case Ev.PropState x: o.Add(new BoardCmd("prop", x.prop) { state = x.state, at = x.pos, facing = x.facing ?? 0 }); o.Add(Vision()); break;
                case Ev.TrapDisarmed x: o.Add(new BoardCmd("trapDisarm", x.trap)); break;
                case Ev.Shoved x: o.Add(new BoardCmd("shoved", x.target) { at = x.to }); o.Add(Vision()); break;
                case Ev.ItemUsed x: o.Add(new BoardCmd("throw", x.entity) { item = x.item, at = x.at }); break;
                case Ev.AbilityUsed x: o.Add(new BoardCmd("ability", x.entity) { ability = x.ability, target = x.target, at = x.tile, targets = x.targets }); break;
                case Ev.ReactionUsed x: o.Add(new BoardCmd("reactionUsed", x.entity) { ability = x.reaction, target = x.target }); break;
                case Ev.Faced x: o.Add(new BoardCmd("face", x.entity) { facing = x.facing }); break;
                case Ev.Rested _: o.Add(new BoardCmd("rested")); break;
                case Ev.PoolSet x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.ReactionArmed x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.TurnFlag x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.Jumped x:
                {
                    var t = Token(x.entity);
                    o.Add(new BoardCmd("leap", x.entity) { at = x.to, facing = t == null ? 0 : Entities.HeadingOf(x.to.x - t.pos.x, x.to.y - t.pos.y, t.facing) });
                    o.Add(Vision());
                    break;
                }
                case Ev.Teleported x: o.Add(new BoardCmd("blink", x.entity) { at = x.to, ability = x.ability }); o.Add(Vision()); break;
                case Ev.TempHp x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.StrikesLeft x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.SummonTick x: o.Add(new BoardCmd("budget", x.entity)); break;
                case Ev.SpellCountered x: o.Add(new BoardCmd("countered", x.caster) { by = x.by, ability = x.ability }); break;
                case Ev.Revealed x: o.Add(new BoardCmd("revealed", x.entity)); break;
                case Ev.Concentration x: o.Add(new BoardCmd("concentration", x.entity) { ability = x.ability }); break;
                // parley, inventory, patrol bookkeeping and the like change no model on the board
            }
        }
    }
}
