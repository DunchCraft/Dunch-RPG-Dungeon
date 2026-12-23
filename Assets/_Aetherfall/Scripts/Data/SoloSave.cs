// The solo save, af_save_v1: the campaign and nothing else. It is checked in full before it is believed, and scrubbed on
// the way in and on the way out, so a key or token can never be written to disk or restored from it.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aetherfall.Engine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Scripting.LifecycleManagement;

namespace Aetherfall.Data
{
    public sealed class SaveScenario
    {
        /// <summary>floor or tavern</summary>
        public string roomKey = "tavern";
        public long seed = 42;
        public int level = 1;
        public string encounterTier = "room", partyMode = "full_party";
    }

    public sealed class SavedRun
    {
        public string roomKey = "floor";
        public long seed;
        public EngineState state;
        public List<string> visited;
    }

    public sealed class SoloSave
    {
        public int version = 1;
        public long savedAt;
        public bool guideSeen;
        public bool fxOn = true;
        public SaveScenario scenario = new SaveScenario();
        public Carryover carryover = new Carryover();
        public SavedRun activeRun;
        public int? partyLevel;
    }

    [NoAutoStaticsCleanup]     // read-only patterns
    public static class SaveCodec
    {
        public const string FileName = "af_save_v1.json";
        static readonly Regex BadKey = new Regex(@"api.?key|password|authorization|access.?token|host.?key|provider|__proto__|^constructor$", RegexOptions.IgnoreCase);
        static readonly Regex Secret = new Regex(@"(?:AIza[\w-]{20,}|sk-[\w-]{12,}|Bearer\s+\S+)", RegexOptions.IgnoreCase);
        static readonly string[] Classes = { "fighter", "rogue", "cleric", "wizard" };

        static void Scrub(JToken t)
        {
            if (t is JObject o)
                foreach (var p in o.Properties().ToList())
                {
                    if (BadKey.IsMatch(p.Name)) p.Remove();
                    else Scrub(p.Value);
                }
            else if (t is JArray a)
                foreach (var item in a) Scrub(item);
            else if (t is JValue v && v.Type == JTokenType.String && Secret.IsMatch((string)v)) v.Value = "";
        }

        /// <summary>The file's text, or null when the save is not one that could be read back.</summary>
        public static string Write(SoloSave save)
        {
            if (!Valid(save)) return null;
            var t = Codec.Parse(Codec.Write(save));
            Scrub(t);
            return t.ToString(Formatting.None);
        }

        /// <summary>The save, or null for anything damaged, foreign or incomplete.</summary>
        public static SoloSave Read(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                var t = Codec.Parse(json);
                Scrub(t);
                if (!(t is JObject o) || (int?)o["version"] != 1) return null;
                var save = Codec.Read<SoloSave>(t);
                return Valid(save) ? save : null;
            }
            catch (Exception) { return null; }
        }

        static bool Counts(SMap<int> m) => m != null && m.Values.All(n => n >= 0);

        public static bool Valid(SoloSave v)
        {
            if (v == null || v.version != 1) return false;
            var sc = v.scenario;
            if (sc == null || sc.roomKey != "floor" && sc.roomKey != "tavern" || sc.level != 1 && sc.level != 3 && sc.level != 5
                || sc.partyMode != "full_party" && sc.partyMode != "solo_duo"
                || Array.IndexOf(new[] { "room", "standard", "hard", "boss", "showcase" }, sc.encounterTier) < 0) return false;
            if (v.partyLevel != null && (v.partyLevel < 1 || v.partyLevel > 5)) return false;
            var c = v.carryover;
            if (c == null || !Counts(c.stash) || !Counts(c.inventory) || c.heroes == null) return false;
            if (c.heroes.Values.Any(h => h?.equipped == null || h.talents == null || h.equipped.Values.Any(x => x == null) || h.talents.Any(x => x == null))) return false;
            return v.activeRun == null || ValidRun(v.activeRun);
        }

        static bool ValidRun(SavedRun r)
        {
            var s = r.state;
            if (r.roomKey != "floor" || s == null || s.version != 1 || r.seed != s.seed || s.entities == null || s.grid == null || s.turn == null
                || s.initiative == null || s.mode != "free_roam" && s.mode != "tactical") return false;
            var g = s.grid;
            if (g.roomId != "t00_act1_floor" || g.cells == null || g.w <= 0 || g.h <= 0 || g.cells.Length != (long)g.w * g.h || g.edges == null) return false;
            if (s.turn.moveLeft == null || s.turn.diagParity == null || s.turn.res == null || s.inventory == null || s.stash == null || s.surfaces == null || s.clouds == null) return false;
            if (r.visited != null && r.visited.Any(id => id == null)) return false;
            foreach (var kv in s.entities)
            {
                var e = kv.Value;
                if (e == null || e.id != kv.Key || e.tags == null) return false;
                if (e.kind == "pc" && (e.classKit == null || Array.IndexOf(Classes, e.classKit.classId) < 0 || e.classKit.abilities == null || e.classKit.pools == null)) return false;
            }
            return s.entities.Values.Any(e => e.kind == "pc" && e.classKit != null && e.faction == "party");
        }
    }
}
