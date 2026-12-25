// Walking, one short stride at a time and always from where the hero really stands. A click names a destination; the hero
// sets off after a moment's grace, and every stride is an ordinary MOVE the rules can stop. Changing the destination only
// changes the goal, and stopping only stops asking for the next stride, so nothing is ever rewound or teleported.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    public sealed class StrideController
    {
        /// <summary>Seconds after the click during which cancelling costs nothing.</summary>
        public const float Grace = 0.18f;
        /// <summary>Length of one authoritative stride, in tiles (about six feet).</summary>
        public const double Stride = 1.25;

        sealed class Walk
        {
            public string id, mode;
            /// <summary>The conversation already open when the order was given, if any.</summary>
            public string talk;
            /// <summary>Waypoints still to pass; the last is the destination.</summary>
            public List<Tile> goals;
            public float delay;
            public bool run, started;
            public int strides;
            /// <summary>What he set out to do on arrival. Such a walk carries on through an opportunity attack.</summary>
            public Action then;
        }

        readonly Func<EngineState> state;
        readonly Func<bool> busy;
        readonly Func<Intent, List<EngineEvent>> dispatch;
        readonly Action<string> flash;
        /// <summary>The walk in progress, then other heroes' walks waiting their turn while exploring.</summary>
        readonly List<Walk> walks = new List<Walk>();

        public StrideController(Func<EngineState> state, Func<bool> busy, Func<Intent, List<EngineEvent>> dispatch, Action<string> flash = null)
        {
            this.state = state; this.busy = busy; this.dispatch = dispatch; this.flash = flash ?? (_ => { });
        }

        /// <summary>At a shared table the answer to a stride arrives later.</summary>
        public Func<bool> Remote = () => false;
        public Func<string, bool> MayDrive = _ => true;
        public Func<double> Length = () => Stride;
        Walk asked;
        float waited;
        Tile? cachedShownGoal;
        bool shownGoalDirty = true;

        public bool Walking => walks.Count > 0;
        public string Hero => walks.Count > 0 ? walks[0].id : null;
        public bool IsWalking(string id) => walks.Any(w => w.id == id);
        public IReadOnlyList<Tile> Goals => walks.Count > 0 ? walks[0].goals : null;
        /// <summary>Raised when a walk ends, however it ends.</summary>
        public event Action Ended;

        public bool CanWalk(string id)
        {
            var s = state();
            return id != null && s.E(id) != null && (s.mode != "tactical" || s.turn.active == id) && MayDrive(id);
        }

        double MoveLeft(string id)
        {
            var s = state();
            return s.mode == "tactical" ? s.turn.moveLeft.Get(id) : double.PositiveInfinity;
        }

        /// <summary>The spot where this turn's movement gives out on the way to somewhere further, or null.</summary>
        public Tile? PartialStop(string id, IEnumerable<Tile> corners, double left)
        {
            var s = state();
            var from = s.E(id).pos;
            var cut = Pathfinding.TrimPath(s, id, from, corners, left - 0.01);
            return cut.Count > 0 && Pathfinding.PathCost(s, from, cut) > 0.05 ? cut[cut.Count - 1] : (Tile?)null;
        }

        /// <summary>Where the current walk will end: the goal, or as far as this turn's movement goes.</summary>
        public Tile? ShownGoal
        {
            get
            {
                if (walks.Count == 0) return null;
                if (!shownGoalDirty) return cachedShownGoal;
                shownGoalDirty = false;
                var w = walks[0];
                var p = Stepper.Evaluate(state(), w.id, w.goals);
                var stop = p.fitsBudget ? null : PartialStop(w.id, p.legs.SelectMany(l => l.path), p.budget);
                return cachedShownGoal = stop ?? w.goals[w.goals.Count - 1];
            }
        }

        public void WalkTo(string id, Tile to, Action then = null)
        {
            var s = state();
            var p = CanWalk(id) ? Stepper.Evaluate(s, id, new List<Tile> { to }) : null;
            var left = MoveLeft(id);
            if (p != null && p.reachable && p.total == 0) { Stop(id); return; }
            // nowhere to go, no movement left, not this hero's turn: the rules say why
            if (p == null || !p.reachable || !p.fitsBudget && left <= 0.05) { dispatch(new In.Move { entity = id, to = to }); return; }
            var goals = new List<Tile> { to };
            var run = Math.Min(p.total, p.budget) > 3;
            shownGoalDirty = true;
            var now = walks.FirstOrDefault(w => w.id == id);
            if (now != null) { now.goals = goals; now.run |= run; now.then = then; now.talk = Talk(s); return; }      // already under way: only the destination changes
            if (s.mode == "tactical") walks.Clear();
            walks.Add(new Walk { id = id, goals = goals, delay = Grace, run = run, mode = s.mode, talk = Talk(s), then = then });
        }

        static string Talk(EngineState s) => s.parley == null ? null : s.parley.npcId + ":" + s.parley.startedAt;

        /// <summary>The host's events have arrived: was one of them the stride we asked for?</summary>
        public void Answered(IReadOnlyList<EngineEvent> events)
        {
            if (asked == null) return;
            var id = asked.id;
            if (!events.Any(e => e is Ev.Moved m && m.entity == id || e is Ev.MoveRejected r && r.entity == id || e is Ev.Rejected)) return;
            var w = asked;
            asked = null;
            shownGoalDirty = true;
            if (Halted(events, id, w.then != null)) End(w);
        }

        void End(Walk w)
        {
            if (asked == w) asked = null;
            shownGoalDirty = true;
            if (walks.Remove(w)) Ended?.Invoke();
        }

        /// <summary>Esc: a hero who has not set off yet spends nothing; one on the way stops at the end of this stride.</summary>
        public bool Stop(string only = null)
        {
            var mine = walks.Where(w => only == null || w.id == only).ToList();
            if (mine.Count == 0) return false;
            if (only == null) flash(mine[0].started ? "Halted — the rest of the movement is kept" : "Movement cancelled");
            foreach (var w in mine) End(w);
            return true;
        }

        /// <summary>Any other order for a hero replaces his walk; ending the turn or anything table-wide ends them all.</summary>
        public void Override(Intent intent)
        {
            if (walks.Count == 0 || intent is In.AdvanceWorldBeat || intent is In.Roll) return;
            var who = Intent.EntityIdOf(intent);
            foreach (var w in walks.Where(w => who == null || w.id == who || w.mode == "tactical").ToList()) End(w);
        }

        /// <summary>Did anything on that stride stop him?</summary>
        static bool Halted(IReadOnlyList<EngineEvent> events, string id, bool committed) =>
            !events.Any(e => e is Ev.Moved m && m.entity == id && m.path.Count > 0) || events.Any(e =>
                e is Ev.Rejected || e is Ev.MoveRejected r && r.entity == id || e is Ev.Moved m && m.entity == id && m.stoppedEarly != null
                || !committed && e is Ev.OpportunityAttack o && o.target == id || e is Ev.NpcChallenged || e is Ev.ParleyStarted || e is Ev.ModeChanged);

        public void Tick(float dt)
        {
            if (walks.Count == 0) return;
            if (asked != null)
            {
                if ((waited += dt) > 6) { flash("The host did not answer"); End(asked); }
                return;
            }
            var w = walks[0];
            var s = state();
            var e = s.E(w.id);
            // a conversation that opens stops the party; one already open must not stop a new order, or a hero out of earshot could never move
            if (e == null || Talk(s) != null && Talk(s) != w.talk || s.mode != w.mode || !CanWalk(w.id)) { End(w); return; }
            if (w.delay > 0 && (w.delay -= dt) > 0) return;
            if (busy()) return;
            bool Here(Tile t) => Math.Sqrt((t.x - e.pos.x) * (t.x - e.pos.x) + (t.y - e.pos.y) * (t.y - e.pos.y)) < 0.02;
            while (w.goals.Count > 1 && Here(w.goals[0])) w.goals.RemoveAt(0);
            var goal = Pathfinding.NearestStand(s, w.id, w.goals[0]) ?? w.goals[0];
            var p = Stepper.Evaluate(s, w.id, new List<Tile> { goal });
            var route = !p.reachable ? new List<Tile>() : p.fitsBudget ? p.legs[0].path : Pathfinding.TrimPath(s, w.id, e.pos, p.legs[0].path, p.budget - 0.01);
            var total = route.Count > 0 ? Pathfinding.PathCost(s, e.pos, route) : 0;
            if (total < 0.02 || !p.fitsBudget && total < 0.05)
            {
                var there = p.reachable && Here(goal);
                End(w);
                if (there) w.then?.Invoke();
                return;
            }
            var cut = Pathfinding.NextStride(s, w.id, route, Length());
            w.started = true;
            shownGoalDirty = true;
            if (Remote()) { asked = w; waited = 0; dispatch(new In.Move { entity = w.id, to = cut[cut.Count - 1], stride = w.strides++ }); return; }
            var events = dispatch(new In.Move { entity = w.id, to = cut[cut.Count - 1], stride = w.strides++ });
            if (Halted(events, w.id, w.then != null)) End(w);
        }
    }
}
