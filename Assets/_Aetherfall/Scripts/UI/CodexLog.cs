// What the Living Codex has written. Pages are only for stunts, parley and discoveries; every die roll is kept in a
// ledger beside them, so any of it can be explained on request.
using System.Collections.Generic;
using System.Linq;
using Aetherfall.AI;
using Aetherfall.Data;
using Aetherfall.Engine;

namespace Aetherfall.UI
{
    public sealed class CodexPage
    {
        public int seq;
        /// <summary>stunt, parley, discovery or recap</summary>
        public string kind;
        public string text;
        /// <summary>a Dungeon Master's entry: its place among others of the same event</summary>
        public double order;
        public List<CheckResult> rolls = new List<CheckResult>();
    }

    public sealed class CodexLog
    {
        public const int Kept = 60;
        readonly List<CodexPage> pages = new List<CodexPage>();
        readonly List<CheckResult> ledger = new List<CheckResult>();

        public IReadOnlyList<CodexPage> Pages => pages;
        public IReadOnlyList<CheckResult> Ledger => ledger;
        public CodexPage Latest => pages.Count > 0 ? pages[pages.Count - 1] : null;
        public CheckResult LastRoll => ledger.Count > 0 ? ledger[ledger.Count - 1] : null;

        /// <summary>With a Dungeon Master writing, pages are its entries; events only feed the roll ledger.</summary>
        public bool Narrated;
        readonly SortedDictionary<int, CheckResult> bySeq = new SortedDictionary<int, CheckResult>();

        public void Clear() { pages.Clear(); ledger.Clear(); bySeq.Clear(); }

        /// <summary>Put one of the Dungeon Master's entries on its page. A repeat is ignored.</summary>
        public bool Write(DmEntry e)
        {
            if (e == null || string.IsNullOrEmpty(e.text) || pages.Any(p => p.order == e.seq && p.text == e.text)) return false;
            var page = new CodexPage
            {
                seq = (int)e.seq, order = e.seq, text = e.text, kind = e.kind == "dm" ? "discovery" : e.kind,
                rolls = e.whySeqs == null ? new List<CheckResult>() : e.whySeqs.Where(bySeq.ContainsKey).Select(s => bySeq[s]).ToList(),
            };
            var at = pages.Count;
            while (at > 0 && pages[at - 1].order > page.order) at--;
            pages.Insert(at, page);
            if (pages.Count > Kept) pages.RemoveAt(0);
            return true;
        }

        /// <summary>Take in one batch of events. Returns true when a new page was written.</summary>
        public bool Record(IReadOnlyList<EngineEvent> events, EngineState s)
        {
            var rolls = events.OfType<Ev.CheckRolled>().Select(e => e.check).ToList();
            ledger.AddRange(rolls);
            while (ledger.Count > Kept) ledger.RemoveAt(0);
            foreach (var e in events.OfType<Ev.CheckRolled>()) bySeq[e.seq] = e.check;
            while (bySeq.Count > Kept) bySeq.Remove(bySeq.Keys.First());
            if (Narrated) return false;

            string Name(string id) => s.E(id)?.name ?? "Someone";
            var written = false;
            void Write(int seq, string kind, string text)
            {
                pages.Add(new CodexPage { seq = seq, kind = kind, text = text, rolls = rolls.Where(c => c.kind != "initiative").ToList() });
                written = true;
                if (pages.Count > Kept) pages.RemoveAt(0);
            }
            foreach (var ev in events)
            {
                switch (ev)
                {
                    case Ev.StuntResolved stunt when !string.IsNullOrEmpty(stunt.reason):
                        Write(ev.seq, "stunt", stunt.reason);
                        break;
                    case Ev.NpcChallenged challenge:
                        Write(ev.seq, "parley", $"{Name(challenge.entity)} challenges {Name(challenge.hero)}.");
                        break;
                    case Ev.ParleyStarted started when started.parley != null:
                        Write(ev.seq, "parley", $"{Name(started.parley.initiator)} opens talks with {Name(started.parley.npcId)}.");
                        break;
                    case Ev.ParleyUpdated talk when talk.approach != null:
                        var passed = rolls.LastOrDefault(c => c.actor == talk.actor);
                        Write(ev.seq, "parley", $"{Name(talk.actor)} tries to {talk.approach.Replace('_', ' ')}{(passed == null ? "" : passed.Passed ? ", and it lands" : ", and it falls short")}.");
                        break;
                    case Ev.ParleyEnded ended:
                        Write(ev.seq, "parley", $"The talk with {Name(ended.npcId)} ends: {(ended.outcome ?? "left").Replace('_', ' ')}.");
                        break;
                    case Ev.TrapRevealed trap:
                        Write(ev.seq, "discovery", $"{Name(trap.by)} spots a trap.");
                        break;
                    case Ev.Spawned spawned when Act1.Told(spawned.entity) is string told:
                        Write(ev.seq, "discovery", told);
                        break;
                    case Ev.EdgeRevealed _:
                        Write(ev.seq, "discovery", "A hidden way shows itself.");
                        break;
                }
            }
            return written;
        }

        public string Recap(string room)
        {
            if (pages.Count == 0) return $"Previously: the party entered {room}. Nothing of note has happened yet.";
            var recent = pages.Skip(System.Math.Max(0, pages.Count - 3)).Select(p => p.text);
            return "Previously: " + string.Join(" ", recent);
        }

        public static string Title(CheckResult c, EngineState s)
        {
            var actor = s.E(c.actor)?.name ?? c.actor;
            var target = c.targetId == null ? "" : " vs " + (s.E(c.targetId)?.name ?? c.targetId);
            return $"{actor} · {HudModel.Words(c.skillOrSave)}{target}";
        }
    }
}
