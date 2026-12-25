// Turns what a player typed into one intent the engine can rule on. The model, when there is one, only picks from a
// whitelist built here; the engine still checks every choice and rolls every die.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;
using Grid = Aetherfall.Engine.Grid;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.AI
{
    [NoAutoStaticsCleanup]     // read-only tables
    public static class Arbitrator
    {
        /// <summary>The offline word matcher: which kind of stunt this sounds like.</summary>
        public static string OfflineCategory(string text)
        {
            bool Has(string pattern) => Regex.IsMatch(text, pattern);
            if (Has("throw|toss|hurl") && Has("ally|rogue|cleric|wizard|fighter|friend")) return "ally_toss";
            if (Has("^(light|douse) torch$")) return "flavor";
            if (Has("flip (the |a )?table")) return "flip_table";
            if (Has("rug|carpet")) return "trip_rug";
            if (Has("chandelier|brazier|shelf|bookcase|keg|barrel|embers")) return "drop_prop";
            if (Has("seduc|persuad|intimidat|charm|deceiv")) return "social";
            if (Has("sand|dirt|blind|eyes")) return "blind_trick";
            if (Has("distract|feint")) return "distract";
            if (Has("vault|jump|leap")) return "vault_leap";
            if (Has("kill|banish|strike|smash|decapitat")) return "strike";
            if (Has(@"lick|inspect|listen|sniff|search|taste|examine|check|investigate|\blook\b|study|scan")) return "sensory_check";
            return "flavor";
        }

        static bool Upright(Entity e) => e.kind == "prop" && e.tags.Contains("flippable") && e.state != "flipped" && e.state != "broken";

        /// <summary>Compact whitelist for the model: only what this hero can see and reach.</summary>
        public static StuntContext Context(EngineState s, string actor)
        {
            var a = s.E(actor);
            var seen = Sorting.Stable(s.entities.Values.Where(e => !e.dead && e.id != actor && Grid.Span(a.pos, e.pos) <= 12 && Los.HasLineOfSight(s, a.pos, e.pos)), (l, r) =>
            {
                var c = Grid.Span(a.pos, l.pos) - Grid.Span(a.pos, r.pos);
                return c != 0 ? c : string.CompareOrdinal(l.id, r.id);
            });
            StuntContext.Row Row(Entity e, string label) => new StuntContext.Row { id = e.id, label = label, dist = Grid.Span(a.pos, e.pos) };
            return new StuntContext
            {
                props = seen.Where(e => StuntRules.PropKind(e) != null || Upright(e)).Take(8).Select(e => Row(e, StuntRules.PropKind(e) ?? "table")).ToList(),
                hostiles = seen.Where(e => e.faction == "hostile" && e.kind != "prop" && !e.hidden && !e.disguised).Take(6).Select(e => Row(e, e.name)).ToList(),
                allies = seen.Where(e => e.kind == "pc" && e.faction == "party" && Grid.Span(a.pos, e.pos) <= 1).Take(4).Select(e => Row(e, e.name)).ToList(),
                width = s.grid.w, height = s.grid.h,
            };
        }

        static readonly (string kind, string pattern)[] PropWords =
        {
            ("rug", "rug|carpet"), ("shelf", "shelf|bookcase"), ("chandelier", "chandelier"), ("powder_keg", "keg"), ("barrel_oil", "oil"),
            ("barrel_water", "water"), ("brazier", "brazier|embers"),
        };

        /// <summary>One intent for the text. The state is only read, and is read again by the engine when the intent is dispatched.</summary>
        public static async Task<Intent> Arbitrate(EngineState s, string actor, string input)
        {
            var prompt = (input ?? "").Trim();
            if (prompt.Length > 160) prompt = prompt.Substring(0, 160);
            var text = prompt.ToLowerInvariant();
            var a = s.E(actor);
            var direct = FastCommandParser.Parse(prompt, s, actor);
            if (direct != null) return direct;

            In.ResolveStunt Say(string key) => new In.ResolveStunt { actor = actor, prompt = prompt, stuntKey = key };
            In.ResolveStunt Refuse(string line) { var r = Say("flavor"); r.refuse = line; return r; }

            // Objects first: what is not in the room is refused, and a named object is what gets checked, not the whole chamber.
            var named = ObjectFinder.Find(text, s, actor);
            if (named != null)
            {
                if (!named.present) return Refuse("There is no " + named.noun + " in sight.");
                if (named.door != null && Regex.IsMatch(text, @"\b(?:open|close|pick|unlock|force|smash|break|kick|bash)\b"))
                    return Refuse(named.door.state == "locked" && Regex.IsMatch(text, @"\bopen\b") ? "The door is locked." : "Move to the doorway first.");
                if (Regex.IsMatch(text, @"\b(?:check|inspect|examine|search|investigate|study|scan|look|read|open)\b"))
                {
                    if (named.door != null) return Refuse("The door is " + named.door.state + ".");
                    if (Regex.IsMatch(text, @"\b(?:open|loot)\b") && named.noun == "chest" && named.entity != null)
                        return Refuse((s.looted?.Get(named.entity.id) ?? false) ? "The chest is empty." : "Move next to the chest first.");
                    var check = Say("sensory_check");
                    check.focus = named.noun;
                    check.target = named.entity?.id;
                    return check;
                }
                if (Regex.IsMatch(text, @"\b(?:smash|break|destroy|bash)\b") && !(named.entity != null && StuntRules.PropKind(named.entity) != null))
                    return named.entity?.kind == "prop" ? new In.Attack { entity = actor, target = named.entity.id } : (Intent)Refuse("The " + named.noun + " will not break.");
                if (named.noun == "lever") return Refuse("Move next to the lever first.");
            }

            // With a host key the model picks the category and, where it can, the exact ids from the whitelist.
            // Without one (or when its answer is rejected) the offline word matcher does both jobs.
            var choice = AiProvider.Connected ? await AiProvider.Classify(prompt, Context(s, actor)) : null;
            var key = choice?.stuntKey ?? OfflineCategory(text);
            var q = Say(key);
            if (key == "sensory_check" && Regex.IsMatch(text, "lick|taste|sniff")) q.focus = "curiosity";
            bool usesProp = key == "drop_prop" || key == "trip_rug" || key == "flip_table";
            bool usesFoe = key == "blind_trick" || key == "distract" || key == "social" || key == "strike";
            if (choice != null)
            {
                if (usesProp && choice.propId != null) q.consumesPropId = choice.propId;
                if (usesFoe && choice.targetId != null) q.target = choice.targetId;
                if (key == "ally_toss" && choice.allyId != null) q.allyId = choice.allyId;
                if ((key == "ally_toss" || key == "vault_leap") && choice.destTile != null) q.destTile = choice.destTile;
            }

            var list = Sorting.Stable(s.entities.Values.Where(e => !e.dead && e.id != actor && Los.HasLineOfSight(s, a.pos, e.pos)),
                (l, r) => Grid.Span(a.pos, l.pos) - Grid.Span(a.pos, r.pos));
            bool Mentions(Entity e) => text.Contains((e.name ?? e.id).ToLowerInvariant()) || e.classKit != null && text.Contains(e.classKit.classId.ToLowerInvariant());

            // "wizard ii" also says "wizard": the longest name said is the one meant
            int Said(Entity e) => text.Contains((e.name ?? e.id).ToLowerInvariant()) ? (e.name ?? e.id).Length : 0;

            if (key == "flip_table") q.consumesPropId = q.consumesPropId ?? list.Find(Upright)?.id;
            else if (key == "drop_prop" || key == "trip_rug")
            {
                if (q.consumesPropId == null)
                {
                    var requested = PropWords.FirstOrDefault(w => Regex.IsMatch(text, w.pattern)).kind;
                    q.consumesPropId = list.Find(e =>
                    {
                        var k = StuntRules.PropKind(e);
                        if (k == null || (key == "trip_rug" ? k != "rug" : k == "rug")) return false;
                        return requested != null ? k == requested : !text.Contains("barrel") || k.StartsWith("barrel");
                    })?.id;
                }
            }
            else if (key == "ally_toss" || key == "vault_leap")
            {
                var mover = key == "ally_toss" ? (q.allyId != null ? s.E(q.allyId) : Sorting.Stable(list.Where(e => e.kind == "pc" && Mentions(e)), (l, r) => Said(r) - Said(l)).FirstOrDefault()) : a;
                if (mover == null) return q;
                if (mover.id != a.id) q.allyId = mover.id;
                var coords = Regex.Match(text, @"(\d{1,4})\s*,\s*(\d{1,4})");
                if (q.destTile != null) { /* chosen from the bounded answer; the engine still checks the landing */ }
                else if (coords.Success) q.destTile = new Tile(int.Parse(coords.Groups[1].Value), int.Parse(coords.Groups[2].Value));
                else
                {
                    double dx = Math.Sign(mover.pos.x - a.pos.x), dy = Math.Sign(mover.pos.y - a.pos.y);
                    if (dx == 0 && mover.id == a.id) dx = 1;
                    for (var i = 3; i > 0; i--)
                    {
                        var t = new Tile(mover.pos.x + i * dx, mover.pos.y + i * dy);
                        if (StuntRules.Landing(s, mover, t)) { q.destTile = t; break; }
                    }
                }
            }
            else if (key != "sensory_check" && key != "flavor" && q.target == null)
            {
                var enemies = list.Where(e => e.faction == "hostile" && e.kind != "prop").ToList();
                q.target = (enemies.Find(Mentions)
                            ?? enemies.Find(e => (e.name ?? "").ToLowerInvariant().Split(' ').Any(w => w.Length > 3 && text.Contains(w)))
                            ?? enemies.FirstOrDefault())?.id;
            }
            return q;
        }
    }
}
