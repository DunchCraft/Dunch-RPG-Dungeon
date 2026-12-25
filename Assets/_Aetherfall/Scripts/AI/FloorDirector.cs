// The floor's atmosphere: a title, a line for each chamber, rumours and inscriptions. Authored text by default; a model
// may only reword it, key for key. The journal decides when each line is read out.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Aetherfall.Data;
using Aetherfall.Engine;
using Newtonsoft.Json.Linq;
using Unity.Scripting.LifecycleManagement;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.AI
{
    public sealed class FloorLore
    {
        public long seed;
        public string floorTitle, intro;
        public SMap<string> roomBlurbs = new SMap<string>(), npcRumors = new SMap<string>(), propNotes = new SMap<string>();
    }

    [NoAutoStaticsCleanup]     // read-only tables
    public static class FloorDirector
    {
        static readonly Dictionary<string, string> Impressions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["t01"] = "Above the fallen stair, a fiddle is still playing in the Boar & Bone. Down here, something scratches at the mortar.",
            ["t02"] = "A draught threads the empty eye sockets. Each niche answers with a different note.",
            ["t03"] = "A boot print in the dust ends at the fallen stones. The heel points back the way you came.",
            ["t04"] = "Ash settles on a half-finished game of dice. One cup is still warm.",
            ["t05"] = "Each ripple carries a greasy rainbow to the edge of the cistern.",
            ["t06"] = "Among the pillars, someone has scratched the names off the tombs.",
            ["t07"] = "The oath carved into the altar ends in a smear of soot. Hot oil catches the light.",
            ["t08"] = "Coins glitter in the dark. Beneath the clink of settling metal you hear a slow creak.",
            ["t09"] = "Sodden pages curl on the desk. A dry quill moves against the grain of the wood.",
            ["t10"] = "A pebble drops past the narrow span. You wait for it to land.",
            ["t11"] = "The dust bears a trail of measured steps, each one a little further from the last.",
            ["t12"] = "A sharp tang of sulfur hangs over the sump. The casks bear three different seals.",
            ["t13"] = "Someone has set places for the dead. The fire has burned low beneath the banners.",
            ["t14"] = "Twin flames lean toward the throne. A chain pulls taut in the dark.",
        };

        static readonly Dictionary<string, string> Inscriptions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["lever"] = "A brass hand points down. Beneath it, a row of iron teeth folds flat.",
            ["altar"] = "Swear by the coal beneath your tongue. Speak once and burn forever.",
            ["throne"] = "The crown outlives the skull. The watch outlives the crown.",
            ["bookshelf_dng"] = "A damp ledger lists the hour each scribe stopped breathing.",
            ["tomb_open"] = "On the inside of the lid, a last request scratched in haste. Leave it open.",
            ["chest_wood"] = "The lock bears a warning in tiny letters. Count your fingers twice.",
        };

        static readonly string[] Titles = { "The Cinder Tithe", "Vigil of the Hollow Crown", "The Unquiet Cellars" };

        public static FloorLore Offline(FloorLayout layout, EngineState state)
        {
            var lore = new FloorLore { seed = layout.seed, floorTitle = Titles[(int)(Math.Abs(layout.seed) % 3)], intro = "A cold wind rises from the cellar beneath the Boar & Bone Tavern." };
            foreach (var r in layout.rooms)
                if (Impressions.TryGetValue(r.id.Substring(0, 3), out var blurb)) lore.roomBlurbs[r.id] = blurb;
            // the rumour is about a gated side room, the first the floor has
            var sides = layout.connections.Where(c => layout.rooms[c.to].role == "branch").ToList();
            var gate = sides.FirstOrDefault(c => c.kind != "closed") ?? sides[0];
            var branch = layout.rooms[gate.to];
            var parent = layout.rooms[gate.from].name;
            var hint = gate.kind == "locked" ? "A locked iron door off " + parent + " guards the way to " + branch.name + "."
                : gate.kind == "secret" ? "A cracked wall in " + parent + " hides the way to " + branch.name + "."
                : gate.kind == "chasm" ? "The floor has fallen away off " + parent + ". Only a good leap reaches " + branch.name + "."
                : "A side door off " + parent + " leads to " + branch.name + ".";
            foreach (var e in state.entities.Values)
            {
                if (e.persona != null) lore.npcRumors[e.id] = (e.archetype == "cult_initiate" ? "Keep my name out of it. " : "") + hint;
                string note = null;
                if (e.id.Contains("soul_brazier_")) note = "While these twin flames endure, no blade shall claim the Warden.";
                else if (!Inscriptions.TryGetValue(e.asset ?? "", out note) && (e.tags?.Contains("lever") ?? false)) note = Inscriptions["lever"];
                if (note != null) lore.propNotes[e.id] = note;
            }
            return lore;
        }

        static string Line(JToken t, int limit)
        {
            if (t?.Type != JTokenType.String) throw new FormatException("lore line");
            var s = ((string)t).Trim();
            if (s.Length < 1 || s.Length > limit || Regex.IsMatch(s, @"[<>\x00-\x1f]")) throw new FormatException("lore line");
            return s;
        }

        static SMap<string> Exact(JToken t, SMap<string> keys)
        {
            if (!(t is JObject o) || o.Count != keys.Count) throw new FormatException("lore keys");
            var map = new SMap<string>();
            foreach (var id in keys.Keys) map[id] = Line(o[id], 240);
            return map;
        }

        /// <summary>The same shape, keys and seed as the authored base, or an exception.</summary>
        public static FloorLore Parse(JToken data, FloorLore authored)
        {
            if (!(data is JObject o) || o.Count != 6 || o["seed"]?.Type != JTokenType.Integer || (long)o["seed"] != authored.seed) throw new FormatException("lore shape");
            return new FloorLore
            {
                seed = authored.seed, floorTitle = Line(o["floorTitle"], 65), intro = Line(o["intro"], 240),
                roomBlurbs = Exact(o["roomBlurbs"], authored.roomBlurbs), npcRumors = Exact(o["npcRumors"], authored.npcRumors), propNotes = Exact(o["propNotes"], authored.propNotes),
            };
        }

        public static async Task<FloorLore> Direct(FloorLayout layout, EngineState state)
        {
            var authored = Offline(layout, state);
            if (!AiProvider.Connected) return authored;
            // Only authored atmosphere and allowlisted identifiers. Never the board or a player's message.
            var answer = await AiProvider.Generate("Rewrite this dark fantasy floor in character. Return only the same JSON shape, keys and seed. One short sentence per value. Preserve place names, gate types and directions in rumors. No new facts or outcomes. " + Codec.Write(authored), true, true);
            if (answer == null) return authored;
            try { return Parse(Codec.Parse(answer), authored); }
            catch (Exception) { return authored; }
        }
    }

    /// <summary>One discovery: a new chamber (kind null), a prop's inscription or a rumour.</summary>
    public sealed class Discovery
    {
        public string id, kind;
        public DmEntry entry;
    }

    /// <summary>Discovery is presentation state. Whole movement paths count, so chambers passed through are not missed.</summary>
    public sealed class FloorJournal
    {
        public readonly SortedSet<string> visited = new SortedSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> notedProps = new HashSet<string>(StringComparer.Ordinal), sharedRumors = new HashSet<string>(StringComparer.Ordinal);
        readonly FloorLayout layout;
        readonly FloorLore lore;

        public FloorJournal(FloorLayout layout, FloorLore lore, IEnumerable<string> previous = null, ICollection<string> notes = null)
        {
            this.layout = layout; this.lore = lore;
            if (notes != null)
            {
                foreach (var id in lore.propNotes.Keys) if (notes.Contains("prop-" + id)) notedProps.Add(id);
                foreach (var id in lore.npcRumors.Keys) if (notes.Contains("rumor-" + id)) sharedRumors.Add(id);
            }
            if (previous != null) foreach (var id in previous) visited.Add(id);
        }

        public List<Discovery> Discover(EngineState s, IReadOnlyList<EngineEvent> events, long ts)
        {
            var entries = new List<Discovery>();
            bool Hero(string id) { var e = s.E(id); return e != null && e.faction == "party" && (e.kind == "pc" || e.kind == "npc"); }
            var tiles = new List<Tile>();
            foreach (var ev in events)
            {
                if (ev is Ev.Moved m && Hero(m.entity)) tiles.AddRange(m.path);
                if (ev is Ev.Teleported t && Hero(t.entity)) tiles.Add(t.to);
                if (ev is Ev.Jumped j && Hero(j.entity)) tiles.Add(j.to);
            }
            foreach (var e in s.entities.Values) if (Hero(e.id)) tiles.Add(e.pos);
            var last = events.Count > 0 ? events[events.Count - 1].seq : s.seq;
            double Next() => last + (entries.Count + 1) / 100.0;

            foreach (var tile in tiles)
            {
                var r = layout.RoomAt(tile);
                if (r == null || visited.Contains(r.id) || !lore.roomBlurbs.TryGetValue(r.id, out var blurb)) continue;
                visited.Add(r.id);
                var opening = r.index == 0 ? lore.floorTitle + " · " + lore.intro + " " : "";
                entries.Add(new Discovery { id = r.id, entry = new DmEntry { seq = Next(), kind = "dm", ts = ts, text = opening + r.name + " — " + blurb } });
            }

            void Annotate(string kind, string id)
            {
                var rumor = kind == "rumor";
                var seen = rumor ? sharedRumors : notedProps;
                if (id == null || !(rumor ? lore.npcRumors : lore.propNotes).TryGetValue(id, out var note) || seen.Contains(id)) return;
                seen.Add(id);
                var entity = s.E(id);
                var name = Regex.Replace(!string.IsNullOrEmpty(entity?.name) ? entity.name : entity?.asset ?? id, "_dng$", "").Replace('_', ' ');
                if (name.Length > 0) name = char.ToUpperInvariant(name[0]) + name.Substring(1);
                entries.Add(new Discovery { id = id, kind = kind, entry = new DmEntry { kind = "dm", ts = ts, seq = Next(), text = (rumor ? "Rumor from " : "") + name + " — " + note } });
            }

            foreach (var ev in events)
            {
                if (ev is Ev.ParleyEnded pe && (pe.outcome == "stood_down" || pe.outcome == "yielded")) Annotate("rumor", pe.npcId);
                if (ev is Ev.PropState ps) Annotate("prop", ps.prop);
                if (ev is Ev.TrapDisarmed td)
                {
                    Annotate("prop", td.trap);
                    foreach (var id in lore.propNotes.Keys) if (s.E(id)?.links?.Contains(td.trap) ?? false) Annotate("prop", id);
                }
                if (ev is Ev.StuntResolved q)
                {
                    if (q.consumesPropId != null) Annotate("prop", q.consumesPropId);
                    var actor = s.E(q.actor);
                    if (q.stuntKey == "sensory_check" && actor != null)
                        foreach (var id in lore.propNotes.Keys)
                        {
                            var p = s.E(id)?.pos;
                            if (p != null && Math.Max(Math.Abs(p.Value.x - actor.pos.x), Math.Abs(p.Value.y - actor.pos.y)) <= 2) Annotate("prop", id);
                        }
                }
            }
            return entries;
        }
    }
}
