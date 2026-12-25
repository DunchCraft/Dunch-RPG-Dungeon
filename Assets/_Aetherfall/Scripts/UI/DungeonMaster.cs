// The Dungeon Master at this board. Typed attempts are ruled on here when playing alone, and sent to the host at a
// shared table. Alone, it also narrates and notes each new room; at a table the host does that for everyone.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.AI;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.View;
using UnityEngine;

namespace Aetherfall.UI
{
    public sealed class DungeonMaster : IDungeonMaster
    {
        readonly TabletopBoard board;
        readonly HudController hud;
        Milestones milestones;
        FloorJournal journal;
        List<string> resume;
        bool thinking, collecting;

        /// <summary>The rooms of this floor the party has stood in, for the save.</summary>
        public List<string> Visited => journal?.visited.ToList() ?? milestones?.Visited.ToList();
        public bool Thinking => thinking;
        public string Unavailable => null;

        public DungeonMaster(TabletopBoard board, HudController hud)
        {
            this.board = board;
            this.hud = hud;
            hud.Codex.Log.Narrated = true;
            board.Loaded += BeginFloor;
            board.Fed += OnFed;
        }

        /// <summary>The next board loaded is a saved floor: these rooms have been seen.</summary>
        public void Resume(IEnumerable<string> visited) => resume = visited?.ToList();

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        async void BeginFloor()
        {
            var store = board.Store;
            var seen = resume ?? new List<string>();
            resume = null;
            journal = null;
            milestones = null;
            if (board.Seat != null || store == null || store.state.grid.roomId != "t00_act1_floor") return;
            try
            {
                var layout = FloorBuilder.Build(store.state.seed);
                milestones = new Milestones(layout, seen);
                var lore = await FloorDirector.Direct(layout, store.state.Copy());
                if (store != board.Store) return;
                journal = new FloorJournal(layout, lore, seen);
                Discover(new List<EngineEvent>());
            }
            catch (Exception e) { Debug.LogWarning("Dungeon Master: the floor notes failed (" + e.GetType().Name + ")"); }
        }

        void Discover(IReadOnlyList<EngineEvent> events)
        {
            if (journal == null) return;
            foreach (var d in journal.Discover(board.State, events, Now)) hud.Codex.Write(d.entry);
        }

        async void OnFed(IReadOnlyList<EngineEvent> events)
        {
            if (board.Seat != null || collecting) return;
            var store = board.Store;
            try
            {
                var more = events.ToList();
                var had = more.Count;
                collecting = true;
                try
                {
                    milestones?.Collect(store, more);      // the party levels up as it gets deeper
                    Act1.CollectOverlandMilestones(store, more);
                    if (more.Count > had) board.Feed(more.Skip(had).ToList());
                }
                finally { collecting = false; }
                Discover(events);
                if (Narrator.NeedsCompose(events))
                {
                    var entry = await Narrator.Compose(events, store.state.Copy(), Now);
                    if (entry != null && store == board.Store) hud.Codex.Write(entry);
                }
            }
            catch (Exception e) { Debug.LogWarning("Dungeon Master: narration failed (" + e.GetType().Name + ")"); }
        }

        public void Attempt(string hero, string text) => Ask(hero, text, false);
        public void Say(string hero, string text) => Ask(hero, text, true);

        async void Ask(string hero, string text, bool parley)
        {
            if (string.IsNullOrWhiteSpace(text) || board.State.E(hero) == null) return;
            if (board.Seat != null)
            {
                board.Dispatch(parley ? (Intent)new In.RequestParley { entity = hero, prompt = text } : new In.RequestStunt { entity = hero, prompt = text });
                return;
            }
            if (thinking) { board.Say("The Dungeon Master is still thinking"); return; }
            thinking = true;
            var store = board.Store;
            try
            {
                var intent = parley ? await ParleyAi.Arbitrate(store.state.Copy(), hero, text) : await Arbitrator.Arbitrate(store.state.Copy(), hero, text);
                if (intent != null && store == board.Store) board.Dispatch(intent);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Dungeon Master: ruling failed (" + e.GetType().Name + ")");
                board.Say("Unable to resolve that");
            }
            finally
            {
                thinking = false;
                hud.Invalidate();
            }
        }

        public string Connect(string provider, string key, string model)
        {
            if (board.Seat != null && !board.Seat.IsHost) return "Only the host holds the key at a shared table";
            AiProvider.SetHostKey(provider, key, model);
            return null;
        }

        public async void Test(string provider, string key, string model, Action<KeyProbe> done)
        {
            try
            {
                var probe = await AiProvider.Test(provider, key, model);
                done(new KeyProbe { ok = probe.ok, detail = probe.detail });
            }
            catch (Exception) { done(new KeyProbe { ok = false, detail = "Connection failed" }); }
        }

        public void Forget() => AiProvider.Clear();
    }
}
