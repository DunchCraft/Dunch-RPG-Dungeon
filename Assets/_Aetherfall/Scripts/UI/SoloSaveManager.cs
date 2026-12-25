// Playing alone: the autosave, resuming a floor where it stood, the long rest on the way back to the tavern, and carrying
// the party's gear and talents from one board to the next. At a co-op table it keeps its hands off.
using System;
using System.Collections.Generic;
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
        WorldCampaignState world = new WorldCampaignState();
        float wait = -1;
        bool guideSeen, fxOn = true, ready, actOne, exitCheckPending;

        public string FilePath => path;
        public SavedRun Pending => pending;
        public bool GuideSeen => guideSeen;
        /// <summary>The party has been through the waygate.</summary>
        public bool ActOneComplete => actOne;
        /// <summary>A floor is locked for this run, so the company is fixed until it ends.</summary>
        public bool RunLocked => pending != null && !Seated;
        /// <summary>The company is in a fight: there is no walking or teleporting away from it.</summary>
        public bool CannotLeave => !Seated && (Fighting(Current) || Enclosed);
        public bool Enclosed => !Seated && OnFloor(Current) && !Finished(Current);
        static bool Fighting(EngineState s) => s != null && s.mode == "tactical" && !Finished(s);
        /// <summary>Which zone the company is in, and what it left out in the country.</summary>
        public WorldCampaignState World => world;
        /// <summary>The outdoor boards as the company last left them (a co-op table reads these when it opens).</summary>
        public IEnumerable<KeyValuePair<string, EngineState>> KeptZones => world.zones;

        /// <summary>The game on the table, or null before the first board.</summary>
        EngineState Current => board.Store?.state;
        public string ResumeLabel => pending == null || Seated ? null : $"Resume Dungeon Floor (Seed {pending.seed} · Lv {Campaign.PartyLevel(pending.state)})";
        static bool OnFloor(EngineState s) => s != null && s.grid.roomId == FloorBuilder.FloorId;
        bool Seated => table != null && table.Seated;

        public void Setup(TabletopBoard target, HudController controller, DungeonMaster master, CoopTable coop, string directory)
        {
            board = target; hud = controller; dm = master; table = coop;
            path = Path.Combine(string.IsNullOrEmpty(directory) ? Application.persistentDataPath : directory, SaveCodec.FileName);
            board.Fed += events =>
            {
                if (!OnlyRounds(events)) Queue();
                Seals(events);
                for (int i = 0; i < events.Count; i++)
                    if (events[i] is Ev.PropState ps && ps.state == Exits.Taken) { exitCheckPending = true; break; }
            };
            board.Loaded += () => { exitCheckPending = true; Queue(); };
        }

        /// <summary>
        /// Sentries and townsfolk walking their rounds are not worth a write: out in the country the file is large, and one
        /// after every step would stutter. Whatever the company does next saves where they had got to.
        /// </summary>
        bool OnlyRounds(IReadOnlyList<EngineEvent> events)
        {
            var s = Current;
            if (s == null || s.mode != "free_roam") return false;
            foreach (var ev in events)
                if (!(ev is Ev.PatrolAdvanced || ev is Ev.SearchTick || ev is Ev.Faced || ev is Ev.SurfacesTicked || ev is Ev.Moved m && s.E(m.entity)?.faction != "party"))
                    return false;
            return true;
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
            actOne = saved?.actOneComplete ?? false;
            pending = saved?.activeRun;
            world = saved?.world ?? new WorldCampaignState();
            if (pending != null && Finished(pending.state)) pending = null;
            try
            {
                if (saved == null) Begin(seed, null);
                else if (pending != null && (pending.state.mode == "tactical" || saved.scenario?.roomKey == "floor"))
                {
                    // quitting is not a way out of the cellar or a fight: reopen where the company stood, unrested
                    dm?.Resume(pending.visited);
                    Present(Scenarios.For(pending.state));
                    if (pending.state.mode == "tactical") board.Say("The fight you left is still going");
                }
                else if (Zones.Outdoor(world.zone) && world.Left(world.zone) is EngineState left)
                {
                    if (Finished(left))
                    {
                        Present(Scenarios.For(RallyOutdoor(left, saved.roster, saved.carryover, saved.partyLevel ?? saved.scenario.level)));
                        board.Say("Your company came round and fell back to safety.");
                    }
                    else
                    {
                        // out in the country the company is where it was, as it was
                        Present(Scenarios.For(left));
                        if (left.mode == "tactical") board.Say("The fight you left is still going");
                    }
                }
                else Present(Tavern(saved.scenario.seed, saved.partyLevel ?? saved.scenario.level, saved.roster, saved.carryover));
            }
            catch (Exception e)
            {
                Debug.LogWarning("Save: could not be restored (" + e.GetType().Name + ")");
                pending = null;
                Begin(seed, null);
                saved = null;
            }
            board.Effects = fxOn;
            ready = true;
            if (saved?.RetiredRun == true) board.Say("The cellar has shifted and the old floor is gone. Your company kept its gear.");
            if (existed && saved == null) board.Say("Could not restore this save. Started a fresh party.");
            if (!guideSeen) hud.Modals.Guide();
        }

        /// <summary>A new campaign sets out on the road to Willowmere. The seed decides which bands are abroad.</summary>
        void Begin(long seed, List<HeroSlot> roster)
        {
            world = new WorldCampaignState { zone = Zones.Overworld };
            Present(Scenarios.Build(Wildlands.Road, seed, roster));
            board.Say(Act1StoryConfig.Opening);
        }

        string news;

        /// <summary>News that waits for the board to be quiet: what a strongbox held, or a way a band has marked.</summary>
        void Seals(IReadOnlyList<EngineEvent> events)
        {
            foreach (var ev in events)
                if (ev is Ev.StashChanged loot && loot.lootedProp != null && Act1.CampOf(loot.lootedProp) is Act1StoryConfig.Camp camp)
                    news = $"You also take {camp.seal}. {camp.boon}";
                else if (ev is Ev.Spawned marked && Act1.Told(marked.entity) is string told) news = told;
        }

        /// <summary>Tell it the Primer has been seen.</summary>
        public void MarkGuideSeen()
        {
            if (guideSeen) return;
            guideSeen = true;
            Queue();
        }

        static Scenario Tavern(long seed, int level, List<HeroSlot> roster, Carryover carry)
        {
            var state = Encounters.BuildTavernState(seed, new EncounterOpts { level = level, party = roster });
            Campaign.Apply(state, carry);
            return Scenarios.For(state);
        }

        void Present(Scenario s) => board.Load(s.state, s.dressing, s.title, s.focus);

        /// <summary>The party on the table as numbered slots, with what each of them carries.</summary>
        (List<HeroSlot> roster, Carryover carry) Company()
        {
            var state = Current;
            if (state == null) return (Party.Default(), new Carryover());
            return Party.Muster(Party.On(state), Campaign.Extract(state));
        }

        /// <summary>Back to the tavern with a party rebuilt on the Roster Ledger: a new slot list, the same campaign.</summary>
        public void Recruit(IReadOnlyList<HeroSlot> draft)
        {
            var state = Current;
            if (state == null || Seated) return;
            if (RunLocked) { board.Say("The company is set until this run ends"); return; }
            var (roster, carry) = Party.Muster(draft, Campaign.Extract(state));
            var level = Campaign.PartyLevel(state);
            var seed = state.seed;
            Flush();
            Present(Tavern(seed, level, roster, carry));
        }

        /// <summary>Delete the save and start a new campaign with these heroes.</summary>
        public void NewCampaign(IReadOnlyList<HeroSlot> draft, long? seed = null)
        {
            if (Seated) return;
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { board.Say("The save could not be deleted"); return; }
            pending = null;
            actOne = false;
            var (roster, _) = Party.Muster(draft, null);
            Begin(seed ?? DateTime.UtcNow.Ticks % 1000000 + 1, roster);
        }

        /// <summary>
        /// Move the party to another board. Leaving the cellar requires physically climbing the entry stairs (or finishing
        /// the run); returning to the tavern grants a long rest while keeping the locked floor as it was left.
        /// </summary>
        public void Travel(string key, long seed)
        {
            var source = Current;
            if (Seated) return;
            if (Fighting(source)) { board.Say("You can't leave in the middle of a fight"); return; }
            bool climbedOut = OnFloor(source) && key == Scenarios.Tavern && Exits.Destination(source) == Zones.Tavern;
            if (OnFloor(source) && !Finished(source) && !climbedOut)
            {
                board.Say(key == Scenarios.Floor ? "The company is already in the cellar" : "Reach the entry stairs to climb out of the cellar");
                return;
            }
            if (Wildlands.Has(key)) { Journey(Zones.ZoneOf(key)); return; }
            if (key == Scenarios.Floor && pending != null) { Resume(); return; }
            if (OnFloor(source)) Lock();
            if (source != null) world.Keep(source);
            if (key == Scenarios.Tavern) world.zone = Zones.Tavern;
            var (roster, carry) = Company();
            if (key == Scenarios.Tavern)
            {
                Put(Tavern(source?.seed ?? seed, source == null ? 1 : Campaign.PartyLevel(source), roster, carry));
                if (climbedOut) board.Say("You climb out to the Boar & Bone and take a long rest.");
            }
            else Put(Readied(Scenarios.Build(key, seed, roster)));
        }

        /// <summary>Step directly down the cellar stair in campaign mode (resuming a locked floor, or descending at current party level).</summary>
        public void DescendCellar()
        {
            var source = Current;
            if (Seated || source == null) return;
            if (Fighting(source)) { board.Say("You can't leave in the middle of a fight"); return; }
            if (OnFloor(source) && !Finished(source)) { board.Say("The company is already in the cellar"); return; }
            if (pending != null) { Resume(); return; }
            var (roster, _) = Company();
            var level = Math.Max(1, Math.Min(5, Campaign.PartyLevel(source)));
            var contract = Scenarios.Contract(new FloorOptions { seed = source.seed, level = level, tier = "standard", party = roster });
            Embark(contract, roster);
        }

        EngineState RallyOutdoor(EngineState failed, List<HeroSlot> roster, Carryover carry, int level)
        {
            world.Keep(Encounters.StandDown(failed));
            var rally = world.Left(Zones.SmallTown) != null ? Zones.SmallTown : Zones.Overworld;
            var mended = Encounters.StandDown(world.Left(rally) ?? failed);
            var slots = roster ?? Party.Default();
            var spawns = Wildlands.Get(Zones.BoardOf(rally)).spawns.party;
            foreach (var pc in Encounters.PartyFor(spawns, slots, level))
            {
                mended.entities[pc.id] = pc;
                if (!Pathfinding.CanStand(mended, pc.id, pc.pos)) pc.pos = Pathfinding.NearestStand(mended, pc.id, pc.pos, 3) ?? pc.pos;
            }
            if (carry != null) Campaign.Apply(mended, carry);
            world.zone = rally;
            world.Keep(mended);
            return mended;
        }

        /// <summary>Fall back to Willowmere (or the road's start) after an outdoor defeat without skipping Highcairn's gate.</summary>
        public void RegroupOutdoor()
        {
            var source = Current;
            if (Seated || source == null) return;
            var (roster, carry) = Company();
            var level = Campaign.PartyLevel(source);
            Present(Scenarios.For(RallyOutdoor(source, roster, carry, level)));
            Queue();
            Flush();
            board.Say("Your company came round and fell back to safety.");
        }

        /// <summary>Walk to another zone. The road mends nothing; only the tavern does.</summary>
        public void Journey(string zone)
        {
            var source = Current;
            if (Seated || source == null) return;
            if (!Zones.Outdoor(zone)) { Travel(Scenarios.Tavern, source.seed); return; }
            if (Fighting(source)) { board.Say("You can't leave in the middle of a fight"); return; }
            if (OnFloor(source)) { board.Say("The road starts at the tavern door"); return; }
            if (source.grid.roomId == Zones.BoardOf(zone)) return;
            Flush();
            Present(Scenarios.For(world.Arrive(zone, source)));
        }

        /// <summary>Set out on a contract with a roster chosen for it: builds follow their heroes to their new slots.</summary>
        public void Embark(Scenario s, IReadOnlyList<HeroSlot> draft)
        {
            if (Current != null) Campaign.Apply(s.state, Party.Muster(draft, Campaign.Extract(Current)).carry);
            Readied(s);
            Flush();
            if (s.key == Scenarios.Floor) pending = null;
            Present(s);
        }

        /// <summary>A new floor feels what was taken from the camps above it.</summary>
        Scenario Readied(Scenario s)
        {
            if (s.key == Scenarios.Floor) Act1.Boons(s.state, Current != null && Zones.ZoneOf(Current.grid.roomId) == Zones.Overworld ? Current : world.Left(Zones.Overworld));
            return s;
        }

        /// <summary>Give up the locked floor. The company keeps what it carries.</summary>
        public void Abandon()
        {
            if (Seated || pending == null) return;
            pending = null;
            Queue();
            Flush();
        }

        /// <summary>Snapshot the floor on the table as the locked run, or let it go if the run is over.</summary>
        void Lock()
        {
            var state = Current;
            if (!OnFloor(state) || Seated) return;
            pending = Finished(state) ? null : Snapshot(state);
        }

        SavedRun Snapshot(EngineState state) => new SavedRun { seed = state.seed, state = state, visited = dm?.Visited ?? pending?.visited, layout = FloorBuilder.Version };

        /// <summary>Put a built board on the table, the party bringing their gear, talents and supplies.</summary>
        public void Put(Scenario s)
        {
            if (Current != null && s.key != Scenarios.Tavern) Campaign.Apply(s.state, Company().carry);
            Flush();
            if (s.key == Scenarios.Floor) pending = null;
            Present(s);
        }

        /// <summary>Back down to the locked floor: the company arrives at its entry, rested, with what it carries now.</summary>
        public void Resume()
        {
            if (pending == null || Seated || OnFloor(Current)) return;
            var run = pending;
            var (roster, carry) = Company();
            var level = Math.Max(Campaign.PartyLevel(run.state), Current == null ? 1 : Campaign.PartyLevel(Current));
            Flush();
            dm?.Resume(run.visited);
            Present(Scenarios.For(Encounters.ReenterFloor(run.state, roster, carry, level)));
        }

        static bool Finished(EngineState s)
        {
            if (s == null) return false;
            bool hasPc = false, allOut = true;
            Entity boss = null;
            foreach (var e in s.entities.Values)
            {
                if (e.archetype == "vaelen_ashcrown" && boss == null) boss = e;
                if (e.faction != "party" || e.kind != "pc" && e.kind != "npc") continue;
                if (e.kind == "pc") hasPc = true;
                bool down = Conditions.Has(e, "downed");
                bool shade = Conditions.Has(e, "shade");
                bool standing = !e.dead && !shade && !down;
                bool rollingSaves = s.mode == "tactical" && down && !Conditions.Has(e, "stabilized") && !e.dead && !shade;
                if (standing || rollingSaves) allOut = false;
            }
            bool defeat = hasPc && allOut;
            bool floor = s.grid.roomId == FloorBuilder.FloorId;
            bool outdoor = Zones.IsOutdoor(s);
            if (!defeat && !floor && !outdoor && boss == null) return false;
            var gate = floor ? Waygate.Of(s) : null;
            bool won = gate != null ? gate.state == Waygate.Entered : boss != null && boss.dead && s.mode == "free_roam";
            return defeat || won;
        }

        void Queue()
        {
            if (ready && !Seated) wait = Debounce;
        }

        void Update()
        {
            if (!ready) return;
            // a hero took a road out
            if (exitCheckPending && !Seated && Current != null && !board.Busy)
            {
                exitCheckPending = false;
                if (Current.mode == "free_roam" && Exits.Destination(Current) is string to) Journey(to);
            }
            if (news != null && !board.Busy) { board.Say(news); news = null; }
            if (board.Effects != fxOn) { fxOn = board.Effects; Queue(); }
            bool moving = board != null && (board.Busy || board.Strides != null && board.Strides.Walking);
            if (wait >= 0 && !moving && (wait -= Time.unscaledDeltaTime) < 0) Save();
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
            var onFloor = OnFloor(state);
            var outdoor = Zones.IsOutdoor(state);
            if (!onFloor && !outdoor && state.grid.roomId != "t00_boar_and_bone") return false;      // single rooms are practice boards
            if (outdoor) { world.zone = Zones.ZoneOf(state.grid.roomId); world.Keep(state); }
            else if (!onFloor) world.zone = Zones.Tavern;
            var level = Campaign.PartyLevel(state);
            var (roster, carry) = Company();
            if (onFloor)
            {
                // the floor on the table is the locked run, until it is won or lost
                if (Waygate.Of(state)?.state == Waygate.Entered) actOne = true;
                pending = Finished(state) ? null : Snapshot(state);
            }
            var run = pending;
            var save = new SoloSave
            {
                savedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), guideSeen = guideSeen, fxOn = fxOn, partyLevel = level, activeRun = run,
                carryover = carry, roster = roster, actOneComplete = actOne, world = world,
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
