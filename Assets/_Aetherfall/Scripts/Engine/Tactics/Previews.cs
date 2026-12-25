// Read-only forecasts for the board. Nothing here changes state or rolls dice.
//   Stealth: "if this hero walks this path, where would someone notice?" and "what are my odds of hiding right here?",
//            using exactly the rules the stepper and the Hide action use.
//   Area:    who a blast would really touch, by the same rules the spell uses, asked before it is cast.
using System;
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public sealed class ClosestContest
    {
        public string watcherName;
        public int pp, stealth;
    }

    public sealed class StealthForecast
    {
        /// <summary>the leg of the path (0 = first) where the first problem happens</summary>
        public int? index;
        public Tile? at;
        public double? dist;
        /// <summary>spotted, suspicious or heard; null when safe</summary>
        public string kind;
        public string watcher, watcherName;
        public int? pp, stealth;
        public string reason;
        /// <summary>when safe and hidden: the tightest contest along the way</summary>
        public ClosestContest closest;
        public bool watched, hidden;
        public StealthForecast Copy() => (StealthForecast)MemberwiseClone();
    }

    public static class StealthPreview
    {
        private const int Footstep = 3; // same as the stepper's footstep noise

        public static StealthForecast AlongPath(EngineState s, string heroId, IList<Tile> path)
        {
            var hero = s.E(heroId);
            var result = new StealthForecast { hidden = hero != null && hero.hidden };
            if (hero == null || path.Count == 0) return result;
            var watchers = new List<Entity>();
            foreach (var o in s.entities.Values) if (Awareness.IsWatcher(o) && o.awareness != "ALERT") watchers.Add(o);
            if (watchers.Count == 0) return result;
            bool carriesLight = hero.light != null && !hero.lightOff && (s.ambient ?? "dark") != "bright";
            var sharedOpaque = Los.OpaqueTiles(s);
            var sharedFoliage = SightCtx.CollectFoliage(s);
            var fixedContext = carriesLight ? null : Awareness.Context(s, sharedOpaque, sharedFoliage);
            double walked = 0;
            var prev = hero.pos;
            for (int i = 0; i < path.Count; i++)
                foreach (var t in Stepper.Samples(i > 0 ? path[i - 1] : hero.pos, path[i]))
                {
                    bool entered = prev.Cell != t.Cell;
                    walked += Math.Sqrt((t.x - prev.x) * (t.x - prev.x) + (t.y - prev.y) * (t.y - prev.y));
                    prev = t;
                    var view = carriesLight ? s.With(hero.At(t)) : s;
                    var context = fixedContext ?? Awareness.Context(view, sharedOpaque, sharedFoliage); // a carried torch moves the light with the hero
                    StealthForecast worst = null;
                    foreach (var o in watchers)
                    {
                        var v = o.vision;
                        double maxR = Conditions.Has(o, "blinded") ? 1 : v != null ? Math.Max(v.brightRange, v.dimRange) : 24;
                        double dx = t.x - o.pos.x, dy = t.y - o.pos.y;
                        if (dx * dx + dy * dy > maxR * maxR + 1e-9) continue;
                        var d = Awareness.Detail(view, o, t, context);
                        if (d.sight == "none") continue;
                        result.watched = true;
                        int pp = Stats.Passive(o, "perception") - d.penalty;
                        StealthForecast r = null;
                        StealthForecast Hit(string kind, string reason)
                        {
                            var f = result.Copy();
                            f.index = i; f.kind = kind; f.watcher = o.id; f.watcherName = o.name; f.pp = pp; f.reason = reason;
                            return f;
                        }
                        if (d.sight == "bright") r = Hit("spotted", "enters clear bright light — auto-detected");
                        else if (!hero.hidden)
                        {
                            bool unawareFar = (o.awareness ?? "UNAWARE") == "UNAWARE" && d.dist > 4;
                            r = Hit(unawareFar ? "suspicious" : "spotted", unawareFar ? "glimpsed at a distance in dim light" : "seen in dim light, not hidden");
                        }
                        else
                        {
                            int st = hero.stealthRoll ?? 0;
                            if (pp >= st)
                            {
                                bool narrow = pp - st <= 3 && (o.awareness ?? "UNAWARE") == "UNAWARE";
                                r = Hit(narrow ? "suspicious" : "spotted", d.reason);
                                r.stealth = st;
                            }
                            else if (result.closest == null || st - pp < result.closest.stealth - result.closest.pp)
                                result.closest = new ClosestContest { watcherName = o.name, pp = pp, stealth = st };
                        }
                        if (r != null && (worst == null || (worst.kind != "spotted" && r.kind == "spotted"))) worst = r;
                    }
                    if (worst != null)
                    {
                        worst.at = t; worst.dist = walked; worst.closest = result.closest; worst.watched = true;
                        return worst;
                    }
                    // footsteps: unhidden heroes exploring can be heard within 3 (walls cost extra)
                    if (entered && !hero.hidden && s.mode == "free_roam"
                        && watchers.Exists(o => (o.awareness ?? "UNAWARE") == "UNAWARE" && Math.Abs(o.pos.x - t.x) + Math.Abs(o.pos.y - t.y) <= Footstep + 2))
                    {
                        var field = Awareness.SoundField(view, t, Footstep);
                        var ear = watchers.Find(o => (o.awareness ?? "UNAWARE") == "UNAWARE" && field.ContainsKey(Str.Key(o.pos)));
                        if (ear != null)
                        {
                            var f = result.Copy();
                            f.index = i; f.at = t; f.dist = walked; f.kind = "heard"; f.watcher = ear.id; f.watcherName = ear.name; f.reason = "footsteps within 3 tiles";
                            return f;
                        }
                    }
                }
            return result;
        }

        /// <summary>Odds that the Hide action succeeds right where the hero stands.</summary>
        public static (int pct, string reason) HideOdds(EngineState s, string heroId)
        {
            var e = s.E(heroId);
            if (e == null) return (0, "no such hero");
            if (e.light != null && !e.lightOff) return (0, "douse the torch first");
            var context = Awareness.Context(s);
            Entity worst = null;
            int worstPp = 0;
            foreach (var o in s.entities.Values)
            {
                if (!Awareness.IsWatcher(o)) continue;
                var d = Awareness.Detail(s, o, e.pos, context);
                if (d.sight == "none") continue;
                if (d.sight == "bright") return (0, "Clear Sight! " + o.name + " sees you in bright light");
                int pp = Stats.Passive(o, "perception") - d.penalty;
                if (worst == null || pp > worstPp) { worst = o; worstPp = pp; }
            }
            if (worst == null) return (100, "no one is watching this tile");
            int b = Stats.SkillBonus(e, "stealth");
            int faces = 0;
            for (int d = 1; d <= 20; d++) if (d + b > worstPp) faces++;
            return (faces * 5, "Stealth d20" + (b >= 0 ? "+" : "") + Str.Num(b) + " must beat " + worst.name + "'s Passive Perception " + Str.Num(worstPp));
        }
    }

    public sealed class AreaHit
    {
        public string id;
        /// <summary>friend of the caster</summary>
        public bool friend;
        public bool prop;
    }

    public static class AreaPreview
    {
        /// <summary>The cells a thrown flask covers.</summary>
        public static List<Tile> ThrowTiles(EngineState s, string item, Tile at)
        {
            var c = at.Cell;
            if (item == "alchemist_fire") return new List<Tile> { c };
            var ring = Combat.RadiusTiles(s, c, 1);
            return item == "oil_flask" ? ring.FindAll(t => t.x == c.x || t.y == c.y) : ring;
        }

        /// <summary>Spells that harm everyone in the area, friend and foe.</summary>
        private static bool Harms(string a) => a == "fireball" || a == "shatter" || a == "grease" || a == "caltrops";
        private static bool Blasts(string a) => a == "fireball" || a == "shatter";
        private static bool Thrown(string i) => i == "alchemist_fire" || i == "bottled_lightning" || i == "frost_vial";

        /// <summary>Pass either a spell (`ability`) or a thrown item.</summary>
        public static List<AreaHit> Hits(EngineState s, string casterId, Tile aim, string ability = null, string item = null)
        {
            var result = new List<AreaHit>();
            var a = s.E(casterId);
            if (a == null) return result;
            var def = ability != null ? AbilityDefs.Get(ability) : null;
            if (ability != null ? !Harms(ability) || def?.shape == null : !Thrown(item)) return result;
            int round = def?.shape == "radius" ? def.size : 0;
            var at = round > 0 ? new Tile(Quantize.Round2(aim.x), Quantize.Round2(aim.y)) : aim.Cell;
            if (!Grid.InBounds(s.grid, at.x, at.y) || Grid.CellAt(s.grid, at) == CellKind.Void || !Los.HasLineOfSight(s, a.pos, at)) return result;
            var tiles = def != null ? AbilityDefs.AreaTiles(def, at) : ThrowTiles(s, item, at);
            var keys = TacticsCommon.Keys(tiles.FindAll(t => Grid.InBounds(s.grid, t.x, t.y)));
            bool Under(Entity e) => Entities.Footprint(e).Exists(t => keys.Contains(Str.Key(t)));
            var all = new List<Entity>(s.entities.Values);
            var hit = all.FindAll(e => Entities.IsCreature(e) && !e.dead && !Conditions.Has(e, "shade") && !(ability == "caltrops" && e.flying)
                && (round > 0 ? Grid.Span(e.pos, at) <= round : Under(e)) && Los.CanReach(s, def?.shape == "cone" || def?.shape == "line" ? a.pos : at, e.pos));
            if (ability == "fireball" && a.classKit?.classId == "wizard")
            {
                // Sculpt Spell: the ally nearest the middle walks away untouched
                var spared = Sorting.Stable(all.FindAll(e => e.faction == a.faction && Entities.IsCreature(e) && !e.dead && Under(e)), (p, q) =>
                {
                    int n = Grid.Span(p.pos, at).CompareTo(Grid.Span(q.pos, at));
                    return n != 0 ? n : TacticsCommon.Compare(p.id, q.id);
                });
                if (spared.Count > 0) hit = hit.FindAll(e => e.id != spared[0].id);
            }
            var props = ability != null && !Blasts(ability)
                ? new List<Entity>()
                : all.FindAll(e => Combat.IsProp(e) && !e.dead && e.state != "broken" && Under(e) && Entities.Footprint(e).Exists(t => Los.CanReach(s, at, t))
                    && (e.hp != null || e.tags.Exists(t => t == "breakable" || t == "flammable" || t == "powder_keg")));
            foreach (var e in hit) result.Add(new AreaHit { id = e.id, friend = e.faction == a.faction, prop = false });
            foreach (var e in props) result.Add(new AreaHit { id = e.id, friend = false, prop = true });
            return result;
        }
    }
}
