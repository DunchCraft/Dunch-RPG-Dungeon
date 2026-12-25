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
        public string encounterTier = "room";
    }

    public sealed class SavedRun
    {
        public string roomKey = "floor";
        public long seed;
        public EngineState state;
        public List<string> visited;
        /// <summary>the floor builder that made it; 0 for runs from before the branching floors</summary>
        public int layout;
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
        /// <summary>the heroes, in slot order; null in saves from before parties could be rebuilt</summary>
        public List<HeroSlot> roster;
        /// <summary>the party has been through the waygate at least once</summary>
        public bool actOneComplete;
        /// <summary>which zone the company is in and what it left in the outdoor ones; null in older saves</summary>
        public WorldCampaignState world;
        /// <summary>set on reading, never written: the saved floor was from an older builder and could not be kept</summary>
        public bool RetiredRun { get; set; }
    }

    [NoAutoStaticsCleanup]     // read-only patterns
    public static class SaveCodec
    {
        public const string FileName = "af_save_v1.json";
        static readonly Regex BadKey = new Regex(@"api.?key|password|authorization|access.?token|host.?key|provider|__proto__|^constructor$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex Secret = new Regex(@"(?:AIza[\w-]{20,}|sk-[\w-]{12,}|Bearer\s+\S+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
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
            var stripped = new List<(GridState grid, int[] heights)>();
            if (save.world?.zones != null)
                foreach (var kv in save.world.zones)
                {
                    var g = kv.Value?.grid;
                    if (g?.heights != null && Wildlands.Has(g.roomId))
                    {
                        stripped.Add((g, g.heights));
                        g.heights = null;
                    }
                }
            string raw;
            try { raw = Codec.Write(save); }
            finally
            {
                foreach (var (g, h) in stripped) g.heights = h;
            }
            if (!BadKey.IsMatch(raw) && !Secret.IsMatch(raw)) return raw;
            var t = Codec.Parse(raw);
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
                if (!Valid(save)) return null;
                if (save.world?.zones != null)
                    foreach (var kv in save.world.zones)
                    {
                        var g = kv.Value?.grid;
                        if (g != null && g.heights == null && Wildlands.Has(g.roomId) && Wildlands.Heights(g.roomId) is int[] h && h.Length == g.w * g.h)
                            g.heights = (int[])h.Clone();
                    }
                // saves made before turn cooldowns still carry spell slots and per-rest charges
                foreach (var e in save.activeRun?.state.entities.Values ?? Enumerable.Empty<Entity>())
                    if (e.classKit != null) Engine.Classes.DropRetiredPools(e.classKit);
                if (save.roster == null) Migrate(save);
                // an older floor cannot be rebuilt around its saved state; the company keeps everything it carried
                if (save.activeRun != null && save.activeRun.layout != FloorBuilder.Version) { save.activeRun = null; save.RetiredRun = true; }
                return save;
            }
            catch (Exception) { return null; }
        }

        /// <summary>A save that kept builds by class name: the classic four take slots, and the builds go with them.</summary>
        static void Migrate(SoloSave save)
        {
            var draft = Party.Default();
            foreach (var slot in draft) slot.id = slot.classId;
            (save.roster, save.carryover) = Party.Muster(draft, save.carryover);
        }

        static bool Counts(SMap<int> m) => m != null && m.Values.All(n => n >= 0);

        public static bool Valid(SoloSave v)
        {
            if (v == null || v.version != 1) return false;
            var sc = v.scenario;
            if (sc == null || sc.roomKey != "floor" && sc.roomKey != "tavern" || sc.level != 1 && sc.level != 3 && sc.level != 5
                || Array.IndexOf(new[] { "room", "standard", "hard", "boss", "showcase" }, sc.encounterTier) < 0) return false;
            if (v.partyLevel != null && (v.partyLevel < 1 || v.partyLevel > 5)) return false;
            if (v.roster != null && !Party.Valid(v.roster)) return false;
            var c = v.carryover;
            if (c == null || !Counts(c.stash) || !Counts(c.inventory) || c.heroes == null) return false;
            if (c.heroes.Values.Any(h => h?.equipped == null || h.talents == null || h.equipped.Values.Any(x => x == null) || h.talents.Any(x => x == null))) return false;
            if (v.world != null && !ValidWorld(v.world)) return false;
            return v.activeRun == null || ValidRun(v.activeRun);
        }

        static bool ValidWorld(WorldCampaignState w) =>
            w.zones != null && Zones.All.Contains(w.zone) && w.zones.All(kv => Zones.Outdoor(kv.Key) && ValidBoard(kv.Value, Zones.BoardOf(kv.Key)));

        static bool ValidRun(SavedRun r)
        {
            if (r.roomKey != "floor" || !ValidBoard(r.state, "t00_act1_floor") || r.seed != r.state.seed) return false;
            return r.visited == null || r.visited.All(id => id != null);
        }

        /// <summary>A board in play that can be put back on the table as it is.</summary>
        static bool ValidBoard(EngineState s, string roomId)
        {
            if (s == null || s.version != 1 || s.entities == null || s.grid == null || s.turn == null
                || s.initiative == null || s.mode != "free_roam" && s.mode != "tactical") return false;
            var g = s.grid;
            if (g.roomId != roomId || g.cells == null || g.w <= 0 || g.h <= 0 || g.cells.Length != (long)g.w * g.h
                || (g.heights != null && g.heights.Length != (long)g.w * g.h) || g.edges == null) return false;
            if (s.turn.moveLeft == null || s.turn.diagParity == null || s.turn.res == null || s.inventory == null || s.stash == null || s.looted == null || s.surfaces == null || s.clouds == null) return false;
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
