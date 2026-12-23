// "Is there really a chest here?" Finds the physical object a player names among what the hero can see: props, doors
// and the room's fixed dressing. Anything named but not present is refused before a die is rolled.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aetherfall.Data;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;
using Grid = Aetherfall.Engine.Grid;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.AI
{
    public sealed class NamedDoor { public int x, y; public string dir, state; }

    public sealed class Named
    {
        public string noun;
        public bool present;
        public Entity entity;
        public NamedDoor door;
    }

    [NoAutoStaticsCleanup]     // read-only tables
    public static class ObjectFinder
    {
        /// <summary>label, how players say it, how the game's ids say it</summary>
        static readonly (string noun, Regex said, Regex id)[] Nouns =
        {
            Noun("chest", @"\b(?:chest|coffer|strongbox)(?:es|s)?\b", "chest"), Noun("lever", @"\b(?:lever|switch)(?:es|s)?\b", "lever"),
            Noun("altar", @"\b(?:altar|shrine)s?\b", "altar"), Noun("throne", @"\bthrones?\b", "throne"), Noun("keg", @"\bkegs?\b", "keg"),
            Noun("barrel", @"\b(?:barrel|cask)s?\b", "barrel|keg"), Noun("crate", @"\b(?:crate|box)(?:es|s)?\b", "crate"), Noun("brazier", @"\bbraziers?\b", "brazier"),
            Noun("chandelier", @"\bchandeliers?\b", "chandelier|hanging"), Noun("shelf", @"\b(?:bookshel(?:f|ves)|bookcases?|shel(?:f|ves))\b", "shelf"),
            Noun("rug", @"\b(?:rug|carpet)s?\b", @"\brug|_rug"), Noun("coffin", @"\b(?:coffin|casket|sarcophag\w+|tomb|crypt lid)s?\b", "coffin|tomb|sarcoph"),
            Noun("statue", @"\bstatues?\b", "statue"), Noun("gravestone", @"\b(?:gravestone|headstone)s?\b", "gravestone"),
            Noun("fireplace", @"\b(?:fireplace|hearth)s?\b", "fireplace"), Noun("painting", @"\b(?:painting|portrait)s?\b", "painting"),
            Noun("quest board", @"\b(?:quest|notice) ?boards?\b", "quest"), Noun("cabinet", @"\b(?:cabinet|cupboard|wardrobe)s?\b", "cabinet"),
            Noun("table", @"\b(?:table|desk)s?\b", "table"), Noun("fountain", @"\b(?:fountain|well)s?\b(?= |$)(?<!\bas well)", "fountain|_well"),
            Noun("mirror", @"\bmirrors?\b", "mirror"), Noun("candle", @"\bcandles?\b", "candle"), Noun("banner", @"\b(?:banner|tapestry|tapestries)s?\b", "banner"),
            Noun("cage", @"\bcages?\b", "cage"), Noun("cauldron", @"\bcauldrons?\b", "cauldron"), Noun("skull", @"\bskulls?\b", "skull|bonepile"),
            Noun("bone pile", @"\bbone ?piles?\b", "bonepile"), Noun("window", @"\bwindows?\b", "window"), Noun("trapdoor", @"\b(?:trapdoor|hatch)(?:es|s)?\b", "hatch"),
            Noun("lectern", @"\blecterns?\b", "lectern"), Noun("pillar", @"\b(?:pillar|column)s?\b", "pillar|column"),
        };
        static readonly Regex Acts = new Regex(@"\b(?:check|inspect|examine|search|investigate|study|scan|look|read|touch|pick|force|open|close|loot|unlock|use|pull|push|tip|flip|drop|shoot|smash|break|bash|kick|destroy|knock|climb|grab|take|lift|move|light|douse|hide|jump|throw|turn|cut)\b");
        static readonly Regex Looks = new Regex(@"\b(?:check|inspect|examine|search|investigate|study|open|loot)\b\s+(?:in |inside |under |behind |around |for )?(?:the|a|an|that|this)\s+([a-z]+(?: [a-z]+)?)");
        /// <summary>words that mean the room itself, or something that is not a fixture</summary>
        static readonly Regex Room = new Regex(@"\b(?:room|chamber|floor|ground|walls?|ceiling|area|hall|hallway|corridor|passage|cellar|crypt|tavern|shadows?|dark|darkness|corners?|air|surroundings|place|tiles?|stones?|stonework|masonry|perimeter|exits?|way|path|cracks?|gaps?|traps?|noises?|sounds?|footsteps|enem(?:y|ies)|foes?|guards?|bod(?:y|ies)|corpses?|remains|clues?|secrets?|space|scene|water|fire)\b");
        static readonly Regex Filler = new Regex("^(?:in|on|at|by|near|for|with|and|to|of|from|over|under|behind|there|here|closely|carefully|quickly|again|old|big|small|large|strange|glowing)$");

        static (string, Regex, Regex) Noun(string noun, string said, string id) => (noun, new Regex(said), new Regex(id));

        static string Words(Entity e) => $"{e.id} {e.asset} {e.name} {string.Join(" ", e.tags ?? new List<string>())}".ToLowerInvariant();

        static IEnumerable<string> Scenery(string room)
        {
            try { return RoomCatalog.Dressing(room).items.Select(i => i.asset); }
            catch (KeyNotFoundException) { return Enumerable.Empty<string>(); }
        }

        public static Named Find(string raw, EngineState s, string actor)
        {
            var t = raw.ToLowerInvariant();
            var a = s.E(actor);
            if (a == null || !Acts.IsMatch(t)) return null;
            bool See(Tile p) => Grid.Span(a.pos, p) <= 14 && Los.HasLineOfSight(s, a.pos, p);
            var things = Sorting.Stable(s.entities.Values.Where(e => !e.dead && e.id != actor && See(e.pos)), (l, r) =>
            {
                var c = Grid.Span(a.pos, l.pos) - Grid.Span(a.pos, r.pos);
                return c != 0 ? c : string.CompareOrdinal(l.id, r.id);
            });
            // hidden traps are not "in sight": naming one must not confirm it
            var props = things.Where(e => e.kind == "prop" ? e.trap == null || e.trap.revealed : e.disguised).ToList();
            var scenery = Scenery(Grid.RoomKeyAt(s.grid, a.pos) ?? "").Where(x => x != null).ToList();

            if (Regex.IsMatch(t, @"\b(?:doors?|locks?)\b"))
            {
                var doors = s.grid.edges.Where(kv => kv.Value.kind == "door" && kv.Value.door != null).Select(kv =>
                {
                    var (x, y, d) = FastCommandParser.Edge(kv.Key);
                    return new NamedDoor { x = x, y = y, dir = d, state = kv.Value.door.state };
                }).Where(d => See(new Tile(d.x, d.y)) || See(new Tile(d.x + (d.dir == "E" ? 1 : 0), d.y + (d.dir == "S" ? 1 : 0))));
                var door = Sorting.Stable(doors, (l, r) => Grid.DoorDistance(a.pos, l.x, l.y, l.dir).CompareTo(Grid.DoorDistance(a.pos, r.x, r.y, r.dir))).FirstOrDefault();
                return new Named { noun = "door", present = door != null, door = door };
            }
            foreach (var (noun, said, id) in Nouns)
            {
                if (!said.IsMatch(t)) continue;
                var found = props.Find(e => noun == "chest" ? Equipment.ContainerProp(e) || e.disguised || id.IsMatch(Words(e)) : id.IsMatch(Words(e)));
                return new Named { noun = noun, present = found != null || scenery.Any(x => id.IsMatch(x)), entity = found };
            }
            // anything else the player asks to look at ("examine the gargoyle") must match something visible by name
            var looked = Looks.Match(t);
            if (!looked.Success || Room.IsMatch(looked.Groups[1].Value)) return null;
            var words = looked.Groups[1].Value.Split(' ').Where(w => !Filler.IsMatch(w)).ToList();
            if (words.Count == 0) return null;
            var entity = things.Find(e => words.Any(w => w.Length > 2 && Words(e).Contains(w)));
            if (entity != null && entity.kind != "prop") return null;   // a creature: not an object to check
            return new Named { noun = string.Join(" ", words), present = entity != null || scenery.Any(x => words.Any(x.Contains)), entity = entity };
        }
    }
}
