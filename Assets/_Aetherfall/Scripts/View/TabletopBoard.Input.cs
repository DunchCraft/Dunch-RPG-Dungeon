// The pointer: what it is over, what that would cost or catch, and what a click does. Everything shown here is a forecast
// read from the engine; only a click sends an intent.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Engine;
using UnityEngine;
using Grid = Aetherfall.Engine.Grid;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    /// <summary>An order waiting for its target.</summary>
    public sealed class PendingAction
    {
        /// <summary>attack, ability, throw, jump or a common action</summary>
        public string kind;
        public string ability, item;
        public readonly List<string> picks = new List<string>();
    }

    public sealed partial class TabletopBoard
    {
        public const float CreatureRadius = 0.55f;

        /// <summary>The quest board was clicked.</summary>
        public event Action ContractRequested;
        /// <summary>The cellar stair in the tavern was clicked.</summary>
        public event Action CellarRequested;

        public PendingAction Pending { get; private set; }
        /// <summary>One line about what the pointer is on.</summary>
        public string Hint { get; private set; } = "";
        public string HoveredFoe { get; private set; }
        public string HoveredEdge { get; private set; }
        public Tile? HoverCell { get; private set; }
        /// <summary>The exact board position under the pointer.</summary>
        public Tile? HoverAim { get; private set; }
        /// <summary>Everything a click would harm, help or use, by entity id (or door key).</summary>
        public IReadOnlyDictionary<string, Tone> Highlights => highlights;

        readonly SortedDictionary<string, Tone> highlights = new SortedDictionary<string, Tone>(StringComparer.Ordinal);
        readonly List<(string id, Tone tone)> rings = new List<(string, Tone)>();
        Vector3? hoverRing;
        bool hoverRingBad, overlaysStale, hoverDirty;
        float hoverWait;

        public void SetPending(PendingAction value)
        {
            Pending = value;
            Overlays?.ShowArea(null);
            Overlays?.ShowBlast(null);
            Hint = value == null ? "" : PendingHint();
            hoverDirty = true;
        }

        /// <summary>One of the common actions by name, as the action bar and the hot keys ask for it.</summary>
        public void CommonAction(string action)
        {
            if (Selected == null) return;
            switch (action)
            {
                case "attack": case "shove": case "trip": case "interact": case "stabilize": case "heal": case "help":
                    SetPending(new PendingAction { kind = action });
                    break;
                case "jump":
                    var why = Jump.Blocked(State, Selected);
                    if (why != null) Say(char.ToUpperInvariant(why[0]) + why.Substring(1));
                    else SetPending(new PendingAction { kind = "jump" });
                    break;
                case "dash": case "disengage": case "dodge": case "hide":
                    Dispatch(new In.UseBasicAction { entity = Selected, action = action });
                    break;
                case "group_hide": GroupHide(); break;
                case "torch":
                    var sel = State.E(Selected);
                    var bearer = sel?.light != null && sel.faction == "party" ? sel : State.entities.Values.FirstOrDefault(x => x.light != null && x.faction == "party");
                    if (bearer != null) Dispatch(new In.UseBasicAction { entity = bearer.id, action = "torch" });
                    break;
                case "delay": Dispatch(new In.DelayTurn()); break;
                case "short_rest": Dispatch(new In.ShortRest()); break;
                case "parley":
                    var speaker = Parley.Nearby(State, Selected).FirstOrDefault();
                    if (speaker != null) { SetPending(null); Dispatch(new In.StartParley { entity = Selected, target = speaker.id }); }
                    break;
            }
        }

        static string WaygateHint(Entity hero, Entity gate) =>
            gate.state == Waygate.Sealed ? $"{gate.name} · The chains hold while the Warden lives"
            : gate.state == Waygate.Entered ? "The Waygate · The company has passed through"
            : "The Unsealed Waygate · " + (Combat.DistTo(hero, gate) <= 1 ? "Click to complete Act I" : "Move next to it to pass through");

        static string ServiceHint(Entity hero, Entity prop) =>
            $"{prop.name} · " + (Combat.DistTo(hero, prop) > 1 ? "Move next to it" : prop.tags.Contains(Services.Mend) ? "Click to have wounds tended" : "Click to stock up");

        static string ExitHint(EngineState s, Entity hero, Entity exit)
        {
            bool hunted = s.mode != "free_roam" || s.entities.Values.Any(x => x.faction == "hostile" && !x.dead && x.awareness == "ALERT");
            if (hunted) return $"{exit.name} · Clear or lose your pursuers first";
            if (exit.tags.Contains(Aetherfall.Data.FloorBuilder.ExitStairTag))
                return $"{exit.name} · " + (Combat.DistTo(hero, exit) <= 1 ? "Click to climb out & long rest" : "Walk back to the stairs to leave the cellar");
            return $"{exit.name} · " + (Combat.DistTo(hero, exit) <= 1 ? "Click to set out" : "Move next to it to set out");
        }

        /// <summary>While exploring: douse any lit party torch, then every hero not in plain sight tries to hide.</summary>
        void GroupHide()
        {
            if (State.mode != "free_roam") { Say("Group Hide is for exploring. In combat each hero hides on their own turn."); return; }
            var party = State.entities.Values.Where(x => x.faction == "party" && (x.hp ?? 1) > 0).Select(x => x.id).ToList();
            foreach (var id in party)
            {
                var e = State.E(id);
                if (e.light == null || e.lightOff) continue;
                Dispatch(new In.UseBasicAction { entity = id, action = "torch" });
                Say(e.name + "'s torch doused so the party can hide");
            }
            foreach (var id in party)
                if (!State.E(id).hidden && State.mode == "free_roam") Dispatch(new In.UseBasicAction { entity = id, action = "hide" });
        }

        /// <summary>Start using an ability: self-targeted ones go at once.</summary>
        public void StartAbility(string id)
        {
            if (id == Jump.Id) { CommonAction(id); return; }
            var def = AbilityDefs.Get(id);
            if (def == null || Selected == null) return;
            var blocked = Abils.Blocked(State, Selected, def);
            if (blocked != null) { Say(blocked); return; }
            if (def.target == "self") { Dispatch(new In.UseAbility { entity = Selected, ability = id }); return; }
            SetPending(new PendingAction { kind = "ability", ability = id });
        }

        void ClearPointer()
        {
            HoverCell = null; HoverAim = null; HoveredEdge = null; HoveredFoe = null; Pending = null; Hint = "";
            hoverRing = null; hoverDirty = false;
            hasLastHoverRay = false; lastPreviewCell = null; lastPreviewAim = null; lastPreviewEdge = null; lastPreviewCreature = null;
            ClearMarks();
            if (Overlays == null) return;
            Overlays.HidePath(); Overlays.ShowHover(null); Overlays.ShowArea(null); Overlays.ShowBlast(null); Overlays.ShowParley(null);
        }

        void RefreshOverlays()
        {
            overlaysStale = false;
            hasLastHoverRay = false;
            if (Overlays == null) return;
            var s = State;
            var e = s.E(Selected);
            double left = e != null ? s.turn.moveLeft.Get(Selected) : 0;
            var show = e != null && e.faction == "party" && s.mode == "tactical" && s.turn.active == Selected && !Busy && !Strides.Walking && left > 0.05;
            Overlays.ShowReach(show ? Pathfinding.ReachOutline(Pathfinding.Field(s, Selected, left), left) : null);
            Overlays.ShowGoal(Strides.ShownGoal);
            if (s.parley != null && s.E(s.parley.npcId) is Entity speaker) Overlays.ShowParley(Spot(speaker.id));
            hoverDirty = true;
        }

        void OnWalkEnded()
        {
            Overlays.ShowGoal(Strides.ShownGoal);
            overlaysStale = true;
        }

        // ---------------------------------------------------------------- hover

        Ray lastHoverRay;
        bool hasLastHoverRay;
        int lastHoverSeq = -1;
        Tile? lastPreviewCell, lastPreviewAim;
        string lastPreviewEdge, lastPreviewCreature;

        /// <summary>Point at the board with a world-space ray.</summary>
        public void Hover(Ray ray)
        {
            if (Room == null) return;
            int seq = State.seq;
            if (hasLastHoverRay && seq == lastHoverSeq
                && (ray.origin - lastHoverRay.origin).sqrMagnitude < 1e-6f
                && (ray.direction - lastHoverRay.direction).sqrMagnitude < 1e-8f)
                return;
            lastHoverRay = ray;
            hasLastHoverRay = true;
            lastHoverSeq = seq;

            var edge = Room.PickEdge(ray, out _);
            var door = edge != null && State.grid.edges.TryGetValue(edge, out var found)
                && (found.door != null || found.breakable != null && (found.secret == null || found.secret.found)) ? edge : null;
            Tile? cell = CellUnder(ray, out var aim);
            HoveredEdge = door; HoverCell = cell; HoverAim = aim;

            string creatureId = aim != null ? CreatureAt(aim.Value)?.id : null;
            double threshold = Pending?.kind == "ability" || Pending?.kind == "jump" ? 0.04 : 0.22;
            var moved = door != lastPreviewEdge || cell != lastPreviewCell || creatureId != lastPreviewCreature || aim != null != (lastPreviewAim != null)
                || aim != null && lastPreviewAim != null && Math.Abs(aim.Value.x - lastPreviewAim.Value.x) + Math.Abs(aim.Value.y - lastPreviewAim.Value.y) > threshold;
            if (!moved) return;
            lastPreviewEdge = door; lastPreviewCell = cell; lastPreviewAim = aim; lastPreviewCreature = creatureId;
            hoverDirty = true;
        }

        public void Unhover()
        {
            hasLastHoverRay = false;
            if (HoverCell == null && HoveredEdge == null && HoverAim == null) return;
            HoverCell = null; HoverAim = null; HoveredEdge = null;
            lastPreviewCell = null; lastPreviewAim = null; lastPreviewEdge = null; lastPreviewCreature = null;
            hoverDirty = true;
        }

        readonly List<string> interactivePropIds = new List<string>();
        int interactivePropsSeq = -1;

        static bool IsInteractiveProp(Entity e) =>
            e.kind == "prop" && (e.tags.Contains("quest_board") || e.tags.Contains("cellar_hatch") || e.tags.Contains(Waygate.Tag)
            || e.tags.Contains(Exits.Tag) || e.tags.Contains(Services.Tag) || Equipment.ContainerProp(e));

        /// <summary>The cell under a ray, and the exact spot; tall things to click on count as their own tile.</summary>
        Tile? CellUnder(Ray ray, out Tile? aim)
        {
            aim = null;
            var s = State;
            if (Pending == null)
            {
                if (interactivePropsSeq != s.seq)
                {
                    interactivePropsSeq = s.seq;
                    interactivePropIds.Clear();
                    foreach (var e in s.entities.Values)
                        if (!e.dead && IsInteractiveProp(e)) interactivePropIds.Add(e.id);
                }
                for (int i = 0; i < interactivePropIds.Count; i++)
                {
                    var e = s.E(interactivePropIds[i]);
                    if (e == null || e.dead || !Seen(e)) continue;
                    if (Equipment.ContainerProp(e) && (s.looted?.Get(e.id) ?? false)
                        && !(e.tags.Contains("quest_board") || e.tags.Contains("cellar_hatch") || e.tags.Contains(Waygate.Tag) || e.tags.Contains(Exits.Tag) || e.tags.Contains(Services.Tag)))
                        continue;
                    if (Room.PropBounds(e.id) is Bounds b && b.IntersectRay(ray)) { aim = e.pos; return e.pos.Cell; }
                }
            }
            if (!Room.RaycastGround(ray, out var p)) return null;
            var at = Coords.Position(p);
            var cell = at.Cell;
            if (cell.x < 0 || cell.y < 0 || cell.x >= s.grid.w || cell.y >= s.grid.h || Grid.CellAt(s.grid, cell) == CellKind.Void) return null;
            aim = at;
            // the walks between marker stones were judged stone to stone, so a click on one goes to the stone itself
            if (Pending == null && MarkerAt(cell) is Entity mark) aim = mark.pos;
            return cell;
        }

        Entity MarkerAt(Tile cell) => State.entities.Values.FirstOrDefault(o => o.kind == "prop" && o.tags.Contains(Trails.Tag) && o.pos.Cell == cell && Seen(o));

        void TickPointer(float dt)
        {
            if ((hoverWait -= dt) > 0 || !hoverDirty) return;
            hoverWait = 0.03f;
            hoverDirty = false;
            Preview();
        }

        /// <summary>Redraw the forecast for what is under the pointer now.</summary>
        public void Preview()
        {
            hoverDirty = false;
            hoverRing = null; hoverRingBad = false;
            DescribeHover();
            Overlays.ShowHover(hoverRing, hoverRingBad);
            FindTargets();
        }

        bool Seen(Entity o) => o.faction == "party" || Fog.IsVisible(o.pos.x, o.pos.y);

        /// <summary>Enemies who would get a free swing on the walk under the pointer (only ones the party can see).</summary>
        public IReadOnlyList<string> Threats { get; private set; } = new List<string>();

        /// <summary>A foe out of range that a click would walk up to first.</summary>
        string reachable;

        /// <summary>Mark who would strike along the way, and say so.</summary>
        string Threaten(List<Provocation> provokes)
        {
            var seen = provokes.Where(p => State.E(p.by) is Entity o && Seen(o)).ToList();
            Threats = seen.Select(p => p.by).ToList();
            Overlays.ShowThreats(seen.Select(p => (Spot(p.by), WorldAt(p.at))));
            return seen.Count == 0 ? "" : "OPPORTUNITY ATTACK from " + string.Join(", ", seen.Select(p => Name(p.by))) + "\n";
        }

        static string Noticed(StealthForecast f) =>
            f?.kind == "spotted" ? $" · SPOTTED after {Feet(f.dist ?? 0)} by {f.watcherName}"
            : f?.kind == "suspicious" ? $" · {f.watcherName} grows suspicious after {Feet(f.dist ?? 0)}"
            : f?.kind == "heard" ? $" · {f.watcherName} will hear you after {Feet(f.dist ?? 0)}"
            : f != null && f.hidden && !f.watched ? " · Safe — out of every vision cone" : "";

        /// <summary>The walk an order would start with, when its target is out of range: null when none is needed or possible.</summary>
        ApproachPlan PlanFor(Intent order) => Strides.CanWalk(Selected) ? Approach.Find(State, order) : null;

        /// <summary>Draw that walk and return the warning and the words that go in front of the order.</summary>
        (string warning, string move) ShowApproach(Entity e, ApproachPlan plan)
        {
            var s = State;
            var forecast = e.faction == "party" ? StealthPreview.AlongPath(s, Selected, plan.path) : null;
            var danger = forecast?.kind != null ? forecast.at : null;
            var budget = s.mode == "tactical" ? Math.Round(s.turn.moveLeft.Get(Selected) * 5) : (double?)null;
            Overlays.ShowPath(e.pos, plan.path, Math.Round(plan.cost * 5), budget, null, danger, forecast?.kind);
            return (Threaten(plan.provokes), $"Move {Feet(plan.cost)}{Noticed(forecast)}, then ");
        }

        /// <summary>Carry out an order against a foe, walking into range first when this turn's movement allows.</summary>
        void Engage(Intent order)
        {
            var hero = Selected;
            var plan = PlanFor(order);
            if (plan == null) { Dispatch(order); return; }
            awake = true;
            Strides.WalkTo(hero, plan.to, () => Dispatch(order));
            ClearPointer();
            RefreshOverlays();
        }

        /// <summary>The creature whose base is under this spot.</summary>
        Entity CreatureAt(Tile p)
        {
            Entity best = null;
            double nearest = CreatureRadius;
            foreach (var o in State.entities.Values)
            {
                if (o.kind == "prop" || o.dead || !Seen(o)) continue;
                var d = Math.Sqrt((o.pos.x - p.x) * (o.pos.x - p.x) + (o.pos.y - p.y) * (o.pos.y - p.y));
                if (d < nearest) { best = o; nearest = d; }
            }
            return best;
        }

        Entity PropAt(Tile cell) => State.entities.Values.FirstOrDefault(o => o.kind == "prop" && !o.dead && !string.IsNullOrEmpty(o.asset) && o.state != "broken" && Seen(o) && Entities.Footprint(o).Contains(cell));

        static bool Breakable(Entity o) => o != null && (o.tags.Contains("breakable") || o.tags.Contains("powder_keg")) && !o.tags.Contains("lever");

        bool InDoorway(string key)
        {
            var e = State.E(Selected);
            var parts = key.Split(',');
            return e != null && Grid.AtDoorway(State.grid, e.pos, int.Parse(parts[0]), int.Parse(parts[1]), parts[2]);
        }

        static string Feet(double units) => $"{Math.Round(units * 5)} ft";

        void DescribeHover()
        {
            var s = State;
            var e = s.E(Selected);
            Hint = Pending != null ? PendingHint() : "";
            Overlays.HidePath(); Overlays.ShowArea(null); Overlays.ShowBlast(null); Overlays.ShowParley(null);
            if (s.parley != null && s.E(s.parley.npcId) != null) Overlays.ShowParley(Spot(s.parley.npcId));
            var foeBefore = HoveredFoe;
            HoveredFoe = null;
            reachable = null;
            Threats = new List<string>();
            Overlays.ShowThreats(null);
            if (HoveredEdge != null && Pending == null && s.grid.edges.TryGetValue(HoveredEdge, out var edge))
            {
                if (edge.door != null)
                {
                    var door = edge.door;
                    Hint = door.state == "broken" ? "Broken door" : !InDoorway(HoveredEdge) ? "Door · Move to the doorway first"
                        : door.state == "locked" ? "Locked door · Click to unlock · Shift-click to force" : door.state == "open" ? "Door · Click to close" : "Door · Click to open";
                    return;
                }
                if (edge.breakable != null)
                {
                    Hint = !InDoorway(HoveredEdge) ? "Cracked wall · Move next to it first" : "Cracked wall · Click to break through";
                    return;
                }
            }
            if (HoverCell == null || HoverAim == null || e == null) return;
            Tile cell = HoverCell.Value, aim = HoverAim.Value;
            var near = CreatureAt(aim);
            var spot = near != null ? Spot(near.id) : WorldAt(cell);
            var prop = PropAt(cell);
            var interest = Pending == null && near == null && prop != null && (Equipment.ContainerProp(prop) && !(s.looted?.Get(prop.id) ?? false) || prop.tags.Contains("quest_board") || prop.tags.Contains("cellar_hatch") || prop.tags.Contains(Waygate.Tag) || prop.tags.Contains(Exits.Tag) || prop.tags.Contains(Services.Tag));
            if (interest)
            {
                hoverRing = spot;
                if (prop.tags.Contains(Waygate.Tag)) { Hint = WaygateHint(e, prop); return; }
                if (prop.tags.Contains(Exits.Tag)) { Hint = ExitHint(s, e, prop); return; }
                if (prop.tags.Contains(Services.Tag)) { Hint = ServiceHint(e, prop); return; }
                Hint = $"{prop.name} · " + (prop.tags.Contains("quest_board") ? "View contract & custom skirmish" : prop.tags.Contains("cellar_hatch") ? "Descend into the cellar" : Combat.DistTo(e, prop) <= 1 ? "Click to loot" : "Move next to it to loot");
                return;
            }
            var foe = near != null ? (near.faction == "hostile" || Parley.CanTalk(near) ? near : null) : Breakable(prop) ? prop : null;
            if (foe != null && Parley.CanTalk(foe) && Pending == null) Overlays.ShowParley(Spot(foe.id));
            if (Pending == null && foe != null && Parley.CanTalk(foe) && foe.kind == "npc" && foe.faction == "neutral")
            {
                hoverRing = spot;
                Hint = $"{foe.name} · {foe.persona?.role ?? "Traveler"} (Friendly) — " + (Parley.Nearby(s, Selected).Any(n => n.id == foe.id) ? "Click to talk" : "Shift-click to walk over and talk");
                return;
            }
            if (Pending == null && foe != null && Parley.CanTalk(foe) && foe.awareness != "ALERT" && s.mode == "free_roam" && Parley.Nearby(s, Selected).Any(n => n.id == foe.id))
            {
                hoverRing = spot;
                Hint = $"{foe.name} · Click to parley · Shift-click to attack";
                return;
            }
            if (foe != null && foe.kind != "prop") HoveredFoe = foe.id;
            if (foeBefore != HoveredFoe) coneWait = 0;
            if (foe != null && (Pending == null || Pending.kind == "attack") && !Busy && !Strides.Walking)
            {
                var clickAttacks = Pending != null || foe.faction == "hostile" || foe.kind == "prop";
                var plan = clickAttacks ? PlanFor(new In.Attack { entity = Selected, target = foe.id }) : null;
                var p = Combat.PreviewAttack(plan != null ? s.With(e.At(plan.to)) : s, Selected, foe.id);
                hoverRing = Spot(foe.id); hoverRingBad = true;
                var watch = foe.kind != "prop" ? $"{foe.name} · Passive Perception {Stats.Passive(foe, "perception")} · {foe.vision?.coneDeg ?? 360}° cone — " : "";
                var warning = ""; var move = "";
                if (plan != null) { reachable = foe.id; (warning, move) = ShowApproach(e, plan); }
                var verb = move.Length > 0 ? "attack" : "Attack";
                var tooFar = s.mode == "tactical" && Strides.CanWalk(Selected) && clickAttacks && !p.ok ? " · no way into range this turn" : "";
                var elevTag = p.elevation > 0 ? $" · High ground (+{p.elevation})" : p.elevation < 0 ? $" · Low ground ({p.elevation})" : "";
                Hint = warning + watch + (p.ok ? $"{move}{verb} with {p.weapon.label}: {Math.Round(p.chance * 100)}% to hit{(p.adv == "adv" ? " · Advantage" : p.adv == "dis" ? " · Disadvantage" : "")}{elevTag}{(p.cover != "none" ? $" · {p.cover} cover" : "")} — click to attack" : $"can't attack: {p.reason}{tooFar}");
                return;
            }
            if (Pending?.kind == "jump") { PreviewJump(e, aim); return; }
            if (Pending?.kind == "ability") { PreviewAbility(AbilityDefs.Get(Pending.ability), cell, aim); return; }
            if (Pending?.kind == "throw")
            {
                var ok = Grid.Span(e.pos, cell) <= Props.ThrowRange(e) && Los.HasLineOfSight(s, e.pos, cell);
                var names = ok ? SeenHits(null, Pending.item, cell).Select(h => Name(h.id)).ToList() : new List<string>();
                hoverRing = WorldAt(cell); hoverRingBad = !ok;
                Overlays.ShowArea(AreaPreview.ThrowTiles(s, Pending.item, cell), 0xff8a3a);
                Hint = $"Throw {Props.ItemLabel(Pending.item)}{(ok ? names.Count > 0 ? " · catches " + string.Join(", ", names) : "" : " · out of range or sight")} · Esc to cancel";
                return;
            }
            if (Pending != null)
            {
                hoverRing = spot;
                if ((Pending.kind == "shove" || Pending.kind == "trip") && near != null && near.faction != "party")
                {
                    var plan = PlanFor(new In.Shove { entity = Selected, target = near.id, mode = Pending.kind == "trip" ? "prone" : "push" });
                    if (plan != null)
                    {
                        reachable = near.id;
                        var (warning, move) = ShowApproach(e, plan);
                        Hint = warning + move + (Pending.kind == "trip" ? "trip " : "shove ") + near.name + " · Esc to cancel";
                    }
                }
                return;
            }
            if (Busy || Strides.Walking) { hoverRing = WorldAt(aim); return; }
            PreviewMove(e, aim);
        }

        /// <summary>The ruler from the hero to the spot pointed at, what it costs, and where it would be noticed.</summary>
        void PreviewMove(Entity e, Tile aim)
        {
            var s = State;
            var goal = Pathfinding.NearestStand(s, Selected, aim) ?? aim;
            var mine = s.mode == "tactical" && s.turn.active == Selected;
            var tactical = s.mode == "tactical";
            var budget = mine ? s.turn.moveLeft.Get(Selected) : double.PositiveInfinity;
            var p = Stepper.Evaluate(s, Selected, new List<Tile> { goal });
            if (!p.reachable || p.legs.Count == 0 || p.total == 0)
            {
                hoverRing = WorldAt(aim); hoverRingBad = !p.reachable;
                Hint = p.reachable ? "" : "No way there (blocked, or a body in the way)";
                return;
            }
            var corners = p.legs.SelectMany(l => l.path).ToList();
            // only the part that will really be walked can be struck at
            var walked = p.total <= budget ? corners : budget > 0.05 ? Pathfinding.TrimPath(s, Selected, e.pos, corners, budget - 0.01) : new List<Tile>();
            var forecast = e.faction == "party" ? StealthPreview.AlongPath(s, Selected, corners) : null;
            var ok = p.total <= budget;
            var stop = !ok && budget > 0.05 ? Strides.PartialStop(Selected, corners, budget) : null;
            var danger = forecast?.kind != null ? forecast.at : null;
            Overlays.ShowPath(e.pos, corners, Math.Round(p.total * 5), mine ? Math.Round(budget * 5) : (double?)null, stop, danger, forecast?.kind);
            var warns = tactical && mine ? Threaten(Stepper.Provocations(s, Selected, walked)) : "";
            var label = mine ? $"{Math.Round(p.total * 5)} / {Math.Round(budget * 5)} ft" : Feet(p.total);
            var text = tactical && !mine ? $"Not {e.name}'s turn" : mine ? $"Move {label}" + (ok ? "" : " — too far" + (stop != null ? $", walks {Feet(budget)} toward it (Esc cancels)" : "")) : $"Move {label} (exploring)";
            Hint = warns + text + Noticed(forecast);
            if (MarkerAt(aim.Cell) is Entity mark) Hint = mark.name + " · " + Hint;
        }

        /// <summary>Where a jump aimed here would come down; the preview and the click agree on it.</summary>
        Tile Landing(Tile aim) => Pathfinding.NearestStand(State, Selected, aim) ?? aim;

        void PreviewJump(Entity e, Tile aim)
        {
            var to = Landing(aim);
            var why = Jump.Check(State, Selected, to);
            var far = Feet(e.pos.Dist(to));
            Overlays.ShowArc(e.pos, to, why == null, $"{far} / {Feet(Jump.Range(e))}");
            var warns = why == null ? Threaten(Stepper.LeapProvocations(State, Selected, to)) : "";
            var cost = State.mode == "tactical" ? " · Bonus Action and 10 ft of movement" : "";
            Hint = warns + (why == null ? $"Jump {far}{cost}" : "Can't jump there: " + why) + " · Esc to cancel";
        }

        List<AreaHit> SeenHits(string ability, string item, Tile at) =>
            AreaPreview.Hits(State, Selected, at, ability, item).Where(h => State.E(h.id) is Entity o && Seen(o) && !o.disguised).ToList();

        void PreviewAbility(AbilityDef def, Tile cell, Tile exact)
        {
            var s = State;
            var e = s.E(Selected);
            if (def == null) return;
            var round = def.shape == "radius" ? def.size : 0;
            var at = round > 0 ? exact : cell;
            var who = CreatureAt(exact);
            var range = Abils.Range(e, def.id);
            var dist = Grid.Span(e.pos, who != null && def.target != "tile" ? who.pos : at);
            var inRange = dist <= range;
            if (who != null && who.faction == "hostile" && (def.target == "enemy" || def.target == "enemy_or_tile"))
            {
                var plan = PlanFor(new In.UseAbility { entity = Selected, ability = def.id, target = who.id });
                if (plan != null)
                {
                    reachable = who.id;
                    var (warning, move) = ShowApproach(e, plan);
                    hoverRing = Spot(who.id); hoverRingBad = false;
                    Hint = warning + move + $"{def.name} on {who.name} · Esc to cancel";
                    return;
                }
            }
            var line = def.name + ": ";
            if (def.shape != null && def.shape != "self_radius")
            {
                if (round > 0) Overlays.ShowBlast(at, round + 0.45);
                else Overlays.ShowArea(AbilityDefs.AreaTiles(def, at));
                var caught = SeenHits(def.id, null, at).Select(h => Name(h.id)).ToList();
                line += (round > 0 ? $"{Math.Round((round + 0.45) * 5)} ft radius area" : $"{def.size}×{def.size} area") + (caught.Count > 0 ? " · catches " + string.Join(", ", caught) : "");
            }
            else if (who != null && who.faction == "hostile") line += who.name;
            else if (who != null && who.faction == "party" && def.target == "ally") line += $"{who.name} ({who.hp}/{who.maxHp} HP)";
            else line += def.target == "tile" || def.target == "enemy_or_tile" ? "pick a tile" : def.target == "ally" ? "pick an ally" : "pick an enemy";
            line += inRange ? $" · range {dist * 5}/{range * 5} ft" : $" · OUT OF RANGE ({dist * 5}/{range * 5} ft)";
            hoverRing = who != null && round == 0 ? Spot(who.id) : WorldAt(at);
            hoverRingBad = !inRange;
            Hint = line + " · Esc to cancel";
        }

        // ---------------------------------------------------------------- what a click would touch

        void ClearMarks()
        {
            if (highlights.Count == 0 && rings.Count == 0) return;
            highlights.Clear(); rings.Clear();
            ShowMarks();
        }

        void Mark(string id, Tone tone, bool glow = true)
        {
            if (rings.Any(r => r.id == id)) return;
            rings.Add((id, tone));
            if (glow) highlights[id] = tone;
        }

        void ShowMarks()
        {
            foreach (var t in tokens.Values) t.Glow.Set(highlights.TryGetValue(t.Id, out var tone) ? tone : Tone.None);
            if (Room != null)
            {
                foreach (var id in Room.PropIds) Room.PropGlow(id).Set(highlights.TryGetValue(id, out var tone) ? tone : Tone.None);
                foreach (var key in State.grid.edges.Keys) Room.DoorGlow(key)?.Set(highlights.TryGetValue(key, out var tone) ? tone : Tone.None);
            }
            Overlays?.ShowTargets(rings.Where(r => State.E(r.id) != null).Select(r => (Spot(r.id), r.tone)));
        }

        void FindTargets()
        {
            var had = highlights.Count + rings.Count;
            highlights.Clear(); rings.Clear();
            if (!Busy && !Strides.Walking) Collect();
            if (had + highlights.Count + rings.Count > 0) ShowMarks();
        }

        void Collect()
        {
            var s = State;
            var e = s.E(Selected);
            if (e == null) return;
            if (Pending?.kind == "ability") foreach (var id in Pending.picks) Mark(id, Tone.Hostile);
            if (HoveredEdge != null && Pending == null)
            {
                if (s.grid.edges.TryGetValue(HoveredEdge, out var edge) && InDoorway(HoveredEdge) && (edge.door != null && edge.door.state != "broken" || edge.breakable != null))
                    highlights[HoveredEdge] = Tone.Interact;
                return;
            }
            if (HoverAim == null || HoverCell == null) return;
            Tile cell = HoverCell.Value, aim = HoverAim.Value;
            var who = CreatureAt(aim);
            var prop = PropAt(cell);
            bool Near(Entity o, int n = 1) => Combat.DistTo(e, o) <= n;
            bool Sees(Entity o) => o.id == e.id || Los.HasLineOfSight(s, e.pos, o.pos);
            void Strike(Entity o) => Mark(o.id, Tone.Hostile, o.id == reachable || Combat.PreviewAttack(s, Selected, o.id).ok);
            var smash = Breakable(prop) ? prop : null;
            void Area(string ability, string item, Tile at)
            {
                foreach (var h in SeenHits(ability, item, at))
                {
                    var o = s.E(h.id);
                    Mark(o.id, h.friend || !h.prop && o.faction != "hostile" ? Tone.Warn : Tone.Hostile);
                }
            }
            if (Pending == null)
            {
                if (who != null)
                {
                    if (Parley.CanTalk(who) && s.mode == "free_roam" && who.awareness != "ALERT")
                    {
                        if (Parley.Nearby(s, Selected).Any(n => n.id == who.id)) Mark(who.id, Tone.Ally);
                        else if (who.faction == "hostile") Strike(who);
                    }
                    else if (who.faction == "hostile") Strike(who);
                }
                else if (prop != null && (prop.tags.Contains("quest_board") || prop.tags.Contains("cellar_hatch") || prop.tags.Contains(Waygate.Tag) && prop.state == Waygate.Unsealed || prop.tags.Contains(Exits.Tag) || prop.tags.Contains(Services.Tag) || Equipment.ContainerProp(prop) && !(s.looted?.Get(prop.id) ?? false) && Near(prop) || prop.tags.Contains("lever") && Near(prop))) Mark(prop.id, Tone.Interact);
                else if (smash != null && !Equipment.ContainerProp(smash)) Strike(smash);
                return;
            }
            switch (Pending.kind)
            {
                case "attack":
                {
                    var o = who != null && who.faction != "party" ? who : who == null ? smash : null;
                    if (o != null) Strike(o);
                    break;
                }
                case "throw":
                    if (Grid.Span(e.pos, cell) <= Props.ThrowRange(e)) Area(null, Pending.item, cell);
                    break;
                case "ability":
                {
                    var def = AbilityDefs.Get(Pending.ability);
                    var range = Abils.Range(e, def.id);
                    if (def.target == "ally")
                    {
                        if (who != null && who.faction == "party" && !Conditions.Has(who, "shade")) Mark(who.id, Tone.Ally, Near(who, range) && Sees(who));
                        break;
                    }
                    if (def.shape == "radius" || def.shape == "square")
                    {
                        var at = def.shape == "square" ? cell : aim;
                        if (Grid.Span(e.pos, at) <= range) Area(def.id, null, at);
                        break;
                    }
                    if (def.target != "tile" && who != null && who.faction != "party") Mark(who.id, Tone.Hostile, who.id == reachable || Near(who, range) && Sees(who));
                    break;
                }
            }
        }

        string PendingHint()
        {
            if (Pending == null) return "";
            if (Pending.kind == "jump") return $"Jump: pick where to land, up to {Feet(Jump.Range(State.E(Selected)))} · Esc to cancel";
            if (Pending.kind == "attack") return "Weapon Attack: click an enemy (or a barrel) · Esc to cancel";
            if (Pending.kind == "throw") return $"Throw {Props.ItemLabel(Pending.item)}: click a tile · Esc to cancel";
            if (Pending.kind == "shove") return "Shove: click an adjacent creature to push it 1 tile · Esc to cancel";
            if (Pending.kind == "trip") return "Trip: click an adjacent creature to knock it prone · Esc to cancel";
            if (Pending.kind == "interact") return "Interact: click an adjacent container, table, lever or barrel · Esc to cancel";
            if (Pending.kind == "stabilize") return "Stabilize: click an adjacent downed ally · Esc to cancel";
            if (Pending.kind == "heal") return "Heal Draught: click yourself or an adjacent ally · Esc to cancel";
            if (Pending.kind == "help") return "Help: click the ally you want to guide · Esc to cancel";
            var d = AbilityDefs.Get(Pending.ability);
            return d.target == "multi_enemy" ? $"{d.name}: click up to 3 enemies ({Pending.picks.Count} picked){(Pending.picks.Count > 0 ? " · Enter to fire" : "")} · Esc to cancel" : $"{d.name}: pick a target · Esc to cancel";
        }

        // ---------------------------------------------------------------- clicking

        /// <summary>Left click at whatever <see cref="Hover"/> last pointed at.</summary>
        public void Click(bool shift = false)
        {
            if (Room == null) return;
            var s = State;
            if (HoveredEdge != null && Pending == null) { UseEdge(HoveredEdge, shift); return; }
            if (HoverAim == null || HoverCell == null || Selected == null) return;
            Tile aim = HoverAim.Value, cell = HoverCell.Value;
            var who = CreatureAt(aim);
            var prop = PropAt(cell);
            if (Pending != null)
            {
                var def = Pending.kind == "ability" ? AbilityDefs.Get(Pending.ability) : null;
                UsePending(Pending.kind == "jump" ? Landing(aim) : def?.shape == "radius" ? aim : cell, who?.id ?? prop?.id);
                return;
            }
            var actor = s.E(Selected);
            if (prop != null && !shift)
            {
                if (prop.tags.Contains("cellar_hatch")) { (CellarRequested ?? ContractRequested)?.Invoke(); return; }
                if (prop.tags.Contains("quest_board")) { ContractRequested?.Invoke(); return; }
                if (prop.tags.Contains(Exits.Tag))
                {
                    if (State.mode == "free_roam" && Combat.DistTo(actor, prop) <= 1) Dispatch(new In.InteractProp { entity = Selected, prop = prop.id });
                    else Say(ExitHint(s, actor, prop));
                    return;
                }
                if (prop.tags.Contains(Services.Tag))
                {
                    if (State.mode == "free_roam" && Combat.DistTo(actor, prop) <= 1) Dispatch(new In.InteractProp { entity = Selected, prop = prop.id });
                    else Say(ServiceHint(actor, prop));
                    return;
                }
                if (prop.tags.Contains(Waygate.Tag))
                {
                    if (prop.state == Waygate.Unsealed && Combat.DistTo(actor, prop) <= 1) Dispatch(new In.InteractProp { entity = Selected, prop = prop.id });
                    else Say(WaygateHint(actor, prop));
                    return;
                }
                if (Equipment.ContainerProp(prop) && !(s.looted?.Get(prop.id) ?? false))
                {
                    if (Combat.DistTo(actor, prop) <= 1) Dispatch(new In.LootContainer { entity = Selected, prop = prop.id });
                    else Say("Move next to it to loot");
                    return;
                }
                if (prop.tags.Contains("lever") && Combat.DistTo(actor, prop) <= 1) { Dispatch(new In.InteractProp { entity = Selected, prop = prop.id }); return; }
            }
            if (who != null && Parley.CanTalk(who) && s.mode == "free_roam" && who.awareness != "ALERT" && !shift && Parley.Nearby(s, Selected).Any(n => n.id == who.id))
            {
                if (s.parley?.npcId != who.id) Dispatch(new In.StartParley { entity = Selected, target = who.id });
                return;
            }
            if (who != null && who.faction == "party" && !shift) { Sound.Play(SoundId.ui_click); Select(who.id); return; }
            // Shift queues the walk and the deed together: an enemy is attacked, a friendly face is talked to
            if (who != null && shift && who.faction == "neutral" && Parley.CanTalk(who)) { Engage(new In.StartParley { entity = Selected, target = who.id }); return; }
            if (who != null && who.faction == "hostile") { Engage(new In.Attack { entity = Selected, target = who.id }); return; }
            if (who == null && !shift && Breakable(prop)) { Engage(new In.Attack { entity = Selected, target = prop.id }); return; }
            WalkTo(Pathfinding.NearestStand(s, Selected, aim) ?? aim);
        }

        void UseEdge(string key, bool shift)
        {
            var parts = key.Split(',');
            int x = int.Parse(parts[0]), y = int.Parse(parts[1]);
            var dir = parts[2];
            if (!State.grid.edges.TryGetValue(key, out var edge) || Selected == null) return;
            if (!InDoorway(key)) { Say(edge.kind == "door" ? "Door · Move to the doorway first" : "Move next to the cracked wall first"); return; }
            if (edge.kind == "door" && edge.door.state == "locked")
            {
                Sound.Play(SoundId.door_locked);
                Dispatch(new In.UnlockDoor { entity = Selected, x = x, y = y, dir = dir, method = shift ? "force" : null });
            }
            else if (edge.kind == "door") Dispatch(new In.ToggleDoor { entity = Selected, x = x, y = y, dir = dir });
            else if (edge.breakable != null) Dispatch(new In.DamageEdge { x = x, y = y, dir = dir, amount = 30 });
        }

        void UsePending(Tile at, string target)
        {
            var p = Pending;
            SetPending(null);
            var id = Selected;
            var creature = target != null && State.E(target)?.kind != "prop" ? target : null;
            if (p.kind == "attack")
            {
                if (target != null) Engage(new In.Attack { entity = id, target = target });
                else Say("Pick an enemy");
            }
            else if (p.kind == "jump") Dispatch(new In.Jump { entity = id, to = at });
            else if (p.kind == "throw") Dispatch(new In.ThrowItem { entity = id, item = p.item, at = at });
            else if (p.kind != "ability")
            {
                if (target == null) Say("Nothing there");
                else if (p.kind == "shove" || p.kind == "trip") Engage(new In.Shove { entity = id, target = target, mode = p.kind == "trip" ? "prone" : "push" });
                else if (p.kind == "interact") Dispatch(new In.InteractProp { entity = id, prop = target });
                else if (p.kind == "stabilize") Dispatch(new In.Stabilize { entity = id, target = target });
                else if (p.kind == "heal") Dispatch(new In.Heal { entity = id, target = target });
                else if (p.kind == "help") Dispatch(new In.SpectralHelp { entity = id, target = target });
            }
            else
            {
                var def = AbilityDefs.Get(p.ability);
                if (def.target == "multi_enemy")
                {
                    if (creature == null) { SetPending(p); Say("Pick an enemy"); return; }
                    p.picks.Add(creature);
                    if (p.picks.Count < 3) { SetPending(p); return; }
                    Dispatch(new In.UseAbility { entity = id, ability = def.id, target = p.picks[0], targets = new List<string>(p.picks) });
                }
                else if (def.target == "tile") Dispatch(new In.UseAbility { entity = id, ability = def.id, tile = at });
                else if (def.target == "enemy_or_tile") Engage(new In.UseAbility { entity = id, ability = def.id, target = creature, tile = creature == null ? at : (Tile?)null });
                else if (creature == null) { SetPending(p); Say("Pick a creature"); }
                else Engage(new In.UseAbility { entity = id, ability = def.id, target = creature });
            }
        }

        /// <summary>Fire a multi-target ability with the targets picked so far.</summary>
        public void FirePicks()
        {
            var p = Pending;
            if (p?.kind != "ability" || p.picks.Count == 0) return;
            SetPending(null);
            Dispatch(new In.UseAbility { entity = Selected, ability = p.ability, target = p.picks[0], targets = new List<string>(p.picks) });
        }
    }
}
