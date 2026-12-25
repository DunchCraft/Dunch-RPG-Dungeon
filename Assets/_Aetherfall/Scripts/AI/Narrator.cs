// The quiet DM. It speaks only for a player's own words (stunts and speech) and for new rooms; hotbar play, attacks
// and routine rolls already show on the board. A model's sentence is used only if it stays plain, short and true.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Aetherfall.Engine;
using Newtonsoft.Json;
using Unity.Scripting.LifecycleManagement;

namespace Aetherfall.AI
{
    /// <summary>One entry of the Codex's chronicle.</summary>
    public sealed class DmEntry
    {
        /// <summary>the event it answers; fractions order several entries of one event</summary>
        public double seq;
        /// <summary>dm, stunt, recap or parley</summary>
        public string kind;
        public string text;
        /// <summary>seqs of the checks that explain it</summary>
        public List<int> whySeqs;
        public long ts;
        public Exchange exchange;
    }

    [NoAutoStaticsCleanup]     // read-only patterns
    public static class GroundedFilter
    {
        public const int MaxWords = 22;
        static readonly Regex Injury = new Regex(@"\b(?:hurt\w*|wound\w*|injur\w*|bleed\w*|blood\w*|burn\w*|cuts?|slash\w*|pain\w*|damage\w*|hits? (?:you|him|her|them)|bruis\w*|sting\w*|scorch\w*|pierc\w*)\b", RegexOptions.IgnoreCase);
        static readonly Regex Purple = new Regex(@"\b(?:blood|gore|crusade|doom\w*|abyss\w*|souls?|eternal|ancient evil|whisper\w*|dread\w*|shroud\w*|unholy|carnage)\b", RegexOptions.IgnoreCase);

        public static int Words(string line) => Regex.Split(line.Trim(), @"\s+").Count(w => w.Length > 0);

        /// <summary>Whether a model's sentence may stand in for the engine's: short, one sentence, names the hero, adds nothing.</summary>
        public static bool Allows(string line, string fact, string hero, bool hurt)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            var t = line.Trim();
            var known = new HashSet<string>(Regex.Matches(fact, @"\d+").Cast<Match>().Select(m => m.Value), StringComparer.Ordinal);
            return Words(t) <= MaxWords && !Regex.IsMatch(t, @"[{}<>\n]") && Regex.Matches(t, @"[.!?](?:\s|$)").Count <= 1
                && t.IndexOf(hero ?? "", StringComparison.OrdinalIgnoreCase) >= 0
                && Regex.Matches(t, @"\d+").Cast<Match>().All(m => known.Contains(m.Value))
                && (hurt || !Injury.IsMatch(t) || Injury.IsMatch(fact))
                && (!Purple.IsMatch(t) || Purple.IsMatch(fact));
        }
    }

    public static class Narrator
    {
        public static string Recap(IEnumerable<DmEntry> entries, EngineState s)
        {
            var recent = entries.Where(e => e.kind != "recap").Select(e => Regex.Split(e.text, @"(?<=[.!?])\s")[0]).ToList();
            var said = string.Join(" ", recent.Skip(Math.Max(0, recent.Count - 2)));
            return "Previously in Aetherfall… " + (said.Length > 0 ? said : "The party descended into the dark.")
                   + (s.mode == "tactical" ? " The clash of steel still echoes." : " Ahead, the passage falls silent.");
        }

        /// <summary>Quick check before cloning state: only stunts and parley events ever emit a narration entry.</summary>
        public static bool NeedsCompose(IReadOnlyList<EngineEvent> events)
        {
            if (events == null || events.Count == 0) return false;
            for (int i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                if (ev is Ev.StuntResolved || ev is Ev.ParleyStarted || ev is Ev.ParleyUpdated || ev is Ev.ParleyEnded
                    || ev is Ev.Rejected r && r.intent == "RESOLVE_STUNT")
                    return true;
            }
            return false;
        }

        /// <summary>The entry this batch of events earns, or null. <paramref name="s"/> is the state after them.</summary>
        public static async Task<DmEntry> Compose(IReadOnlyList<EngineEvent> events, EngineState s, long ts, IReadOnlyDictionary<string, string> seats = null)
        {
            var refused = events.OfType<Ev.Rejected>().FirstOrDefault();
            if (refused != null)
                return refused.intent == "RESOLVE_STUNT"
                    ? new DmEntry { seq = refused.seq, kind = "stunt", ts = ts, text = Regex.Replace(refused.reason, "[.!?]*$", "") + "." }
                    : null;
            if (events.Count == 0 || events.Any(e => e is Ev.MoveRejected)) return null;
            if (events.Any(e => e is Ev.ParleyStarted || e is Ev.ParleyUpdated || e is Ev.ParleyEnded))
            {
                var x = await ParleyAi.Compose(events, s, seats);
                if (x != null)
                {
                    var said = new[] { string.IsNullOrEmpty(x.heroLine) ? null : x.speakerName + " — " + x.heroLine, x.npcName + " — " + x.npcReply, x.secret, x.spotlightHint };
                    return new DmEntry { seq = events[events.Count - 1].seq, kind = "parley", ts = ts, exchange = x, whySeqs = x.whySeqs, text = string.Join(" ", said.Where(p => !string.IsNullOrEmpty(p))) };
                }
            }
            var stunt = events.OfType<Ev.StuntResolved>().FirstOrDefault();
            if (stunt == null) return null;
            var fact = Fact(stunt, events, s);
            var hurt = events.OfType<Ev.Damaged>().Any(e => e.amount > 0);
            var hero = s.E(stunt.actor)?.name ?? "";
            var why = events.OfType<Ev.CheckRolled>().Where(c => c.check.kind != "initiative").Select(c => c.seq).ToList();
            var seq = events[events.Count - 1].seq;
            var line = await AiProvider.Generate("You are a plain-spoken tabletop DM. Restate this result in one matter-of-fact sentence of at most 22 words. " +
                "Name the hero and the exact outcome. No drama, gore, lore, new objects, injuries or numbers that are not in it. Result (data): " + JsonConvert.ToString(fact));
            var text = line != null && GroundedFilter.Allows(line, fact, hero, hurt) ? line.Trim() : fact;
            return new DmEntry { seq = seq, kind = "stunt", ts = ts, text = text, whySeqs = why.Count > 0 ? why : null };
        }

        static string Join(IReadOnlyList<string> v) => v.Count < 2 ? string.Concat(v) : string.Join(", ", v.Take(v.Count - 1)) + " and " + v[v.Count - 1];

        /// <summary>The engine's result as one plain sentence.</summary>
        public static string Fact(Ev.StuntResolved q, IReadOnlyList<EngineEvent> events, EngineState s)
        {
            string Name(string id) => s.E(id)?.name ?? "the target";
            string who = Name(q.actor), foe = Name(q.target);
            var harm = new SMap<int>();
            foreach (var e in events.OfType<Ev.Damaged>())
                if (e.amount > 0 && s.E(e.entity)?.kind != "prop") harm[e.entity] = harm.Get(e.entity) + e.amount;
            var own = harm.Get(q.actor);
            harm.Remove(q.actor);
            var dealt = Join(harm.Take(2).Select(kv => Name(kv.Key) + " takes " + kv.Value + " damage").ToList()) + (harm.Count > 2 ? " (and " + (harm.Count - 2) + " more hit)" : "");
            var after = (dealt.Length > 0 ? "; " + dealt : "") + (own > 0 ? "; " + who + " takes " + own + " damage" : "") + ".";
            var prop = (s.E(q.consumesPropId)?.name ?? "fixture").ToLowerInvariant();
            if (q.stuntKey == "sensory_check")
            {
                int traps = events.Count(e => e is Ev.TrapRevealed), walls = events.Count(e => e is Ev.EdgeRevealed);
                var found = new List<string>();
                if (events.Any(e => e is Ev.Revealed)) found.Add("a mimic posing as a chest");
                if (traps > 0) found.Add(traps > 1 ? traps + " hidden traps" : "a hidden trap");
                if (walls > 0) found.Add("a hidden passage in the wall");
                if (q.focus == "curiosity") return who + " tries it and learns nothing useful.";
                var looked = q.focus != null ? " checks the " + q.focus : " searches the chamber";
                return who + looked + (found.Count > 0 ? " and finds " + Join(found) + "." : q.focus != null ? " and finds nothing unusual." : " and finds nothing hidden.");
            }
            string done;
            switch (q.stuntKey)
            {
                case "drop_prop": done = q.success ? " brings down the " + prop : " cannot bring down the " + prop; break;
                case "trip_rug": done = q.success ? " pulls the " + prop + " away" : " cannot pull the " + prop + " free"; break;
                case "flip_table": done = q.success ? " tips the table over for cover" : " cannot tip the table over"; break;
                case "ally_toss": done = q.success ? " throws " + Name(q.allyId) + " to the chosen spot" : " throws " + Name(q.allyId) + " short of the mark"; break;
                case "vault_leap": done = q.success ? " makes the jump" : " does not make the jump"; break;
                case "blind_trick": done = q.success ? " gets grit in " + foe + "’s eyes; the next attack has advantage" : " misses " + foe + "’s eyes"; break;
                case "social": done = q.success ? " unsettles " + foe + "; the next attack has advantage" : " fails to sway " + foe; break;
                case "distract": done = q.success ? " distracts " + foe + "; the next attack has advantage" : " fails to distract " + foe; break;
                case "strike": done = q.success ? " knocks " + foe + " down" : " misses " + foe; break;
                default: done = q.success ? " does so. Nothing else changes" : " tries, with no effect"; break;
            }
            return who + done + after;
        }
    }
}
