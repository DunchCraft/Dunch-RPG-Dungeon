// Playing alone: the autosave, resuming a floor where it stood, the long rest on the way back to the tavern, and carrying
// the party's gear and talents from one board to the next. At a co-op table it keeps its hands off.
using System;
using System.IO;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.View;
using UnityEngine;

namespace Aetherfall.UI
{
    public sealed class SoloSaveManager : MonoBehaviour
    {
        public const float Debounce = 0.4f;
        public const long FirstSeed = 42;

        TabletopBoard board;
        HudController hud;
        DungeonMaster dm;
        CoopTable table;
        string path;
        SavedRun pending;
        float wait = -1;
        bool guideSeen, fxOn = true, ready;

        public string FilePath => path;
        public SavedRun Pending => pending;
        public bool GuideSeen => guideSeen;
        /// <summary>The game on the table, or null before the first board.</summary>
        EngineState Current => board.Store?.state;
        public string ResumeLabel => pending == null || Seated ? null : $"Resume Dungeon Floor (Seed {pending.seed} · Lv {Campaign.PartyLevel(pending.state)})";
        bool Seated => table != null && table.Seated;

        public void Setup(TabletopBoard target, HudController controller, DungeonMaster master, CoopTable coop, string directory)
        {
            board = target; hud = controller; dm = master; table = coop;
            path = Path.Combine(string.IsNullOrEmpty(directory) ? Application.persistentDataPath : directory, SaveCodec.FileName);
            board.Fed += _ => Queue();
            board.Loaded += Queue;
        }

        SoloSave ReadFile()
        {
            try { return File.Exists(path) ? SaveCodec.Read(File.ReadAllText(path)) : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>Open in the tavern with the saved party, and show the Primer to a first-time player.</summary>
        public void Launch(long seed = FirstSeed)
        {
            var existed = File.Exists(path);
            var saved = ReadFile();
            guideSeen = saved?.guideSeen ?? false;
            fxOn = saved?.fxOn ?? true;
            pending = saved?.activeRun;
            if (pending != null && Finished(pending.state)) pending = null;
            try
            {
                if (saved == null) hud.Put(Scenarios.Build(Scenarios.Tavern, seed));
                else Present(Tavern(saved.scenario.seed, saved.partyLevel ?? saved.scenario.level, saved.scenario.partyMode, saved.carryover));
            }
            catch (Exception e)
            {
                Debug.LogWarning("Save: could not be restored (" + e.GetType().Name + ")");
                pending = null;
                hud.Put(Scenarios.Build(Scenarios.Tavern, seed));
                saved = null;
            }
            board.Effects = fxOn;
            ready = true;
            if (existed && saved == null) board.Say("Could not restore this save. Started a fresh party.");
            if (!guideSeen) hud.Modals.Guide();
        }

        /// <summary>Tell it the Primer has been seen.</summary>
        public void MarkGuideSeen()
        {
            if (guideSeen) return;
            guideSeen = true;
            Queue();
        }

        static Scenario Tavern(long seed, int level, string partyMode, Carryover carry)
        {
            var state = Encounters.BuildTavernState(seed, new EncounterOpts { level = level, partyMode = partyMode });
            Campaign.Apply(state, carry);
            return Scenarios.For(state);
        }

        void Present(Scenario s) => board.Load(s.state, s.dressing, s.title, s.focus);

        /// <summary>Move the party to another board. Going back to the tavern is a long rest.</summary>
        public void Travel(string key, long seed)
        {
            var source = Current;
            if (key == Scenarios.Tavern)
                Put(Tavern(source?.seed ?? seed, source == null ? 1 : Campaign.PartyLevel(source), "full_party", source == null ? new Carryover() : Campaign.Extract(source)));
            else Put(Scenarios.Build(key, seed));
        }

        /// <summary>Put a built board on the table, the party bringing their gear, talents and supplies.</summary>
        public void Put(Scenario s)
        {
            if (Current != null && s.key != Scenarios.Tavern) Campaign.Apply(s.state, Campaign.Extract(Current));
            Flush();
            if (s.key == Scenarios.Floor) pending = null;
            Present(s);
        }

        /// <summary>Carry on the saved floor exactly where it stood.</summary>
        public void Resume()
        {
            if (pending == null || Seated) return;
            var run = pending;
            Flush();
            pending = null;
            dm?.Resume(run.visited);
            Present(Scenarios.For(run.state));
        }

        /// <summary>Delete the save and start over with a new party.</summary>
        public void Clear()
        {
            if (Seated) return;
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { board.Say("The save could not be deleted"); return; }
            pending = null;
            wait = -1;
            Present(Scenarios.Build(Scenarios.Tavern, FirstSeed));
            wait = -1;
        }

        static bool Finished(EngineState s) => HudModel.Build(s, null, "", null, null).summary != null;

        void Queue()
        {
            if (ready && !Seated) wait = Debounce;
        }

        void Update()
        {
            if (!ready) return;
            if (board.Effects != fxOn) { fxOn = board.Effects; Queue(); }
            if (wait >= 0 && (wait -= Time.unscaledDeltaTime) < 0) Save();
        }

        /// <summary>Write now if a write is waiting.</summary>
        public void Flush()
        {
            if (wait >= 0) Save();
        }

        public bool Save()
        {
            wait = -1;
            var state = Current;
            if (state == null || Seated) return false;
            var onFloor = state.grid.roomId == "t00_act1_floor";
            if (!onFloor && state.grid.roomId != "t00_boar_and_bone") return false;      // single rooms are practice boards
            var level = Campaign.PartyLevel(state);
            var run = !onFloor ? pending : Finished(state) ? null : new SavedRun { seed = state.seed, state = state, visited = dm?.Visited };
            var save = new SoloSave
            {
                savedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), guideSeen = guideSeen, fxOn = fxOn, partyLevel = level, activeRun = run,
                carryover = Campaign.Extract(state),
                scenario = new SaveScenario { roomKey = onFloor ? "floor" : "tavern", seed = state.seed, level = level >= 5 ? 5 : level >= 3 ? 3 : 1, encounterTier = onFloor ? "standard" : "room" },
            };
            var text = SaveCodec.Write(save);
            if (text == null) return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var next = path + ".tmp";
                File.WriteAllText(next, text);
                if (File.Exists(path)) File.Replace(next, path, null);
                else File.Move(next, path);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                board.Say("Local saving is unavailable");
                return false;
            }
        }

        void OnApplicationQuit() => Flush();
        void OnApplicationPause(bool paused) { if (paused) Flush(); }
        void OnDestroy() { if (board != null && board.Store != null) Flush(); }
    }
}
