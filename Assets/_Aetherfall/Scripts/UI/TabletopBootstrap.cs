// Put this in an empty scene, press Play, and there is a game to play: the board, the HUD, the Dungeon Master, the co-op
// table and, on the launch scene, the save.
using Aetherfall.Data;
using Aetherfall.View;
using UnityEngine;

namespace Aetherfall.UI
{
    public sealed class TabletopBootstrap : MonoBehaviour
    {
        public TabletopAssets assets;
        public UiAssets ui;
        public string board = Scenarios.Tavern;
        public long seed = 42;
        /// <summary>The launch scene: open in the tavern with the saved party and keep it saved.</summary>
        public bool saves;
        /// <summary>The developer board: the F3 inspector.</summary>
        public bool inspector;
        /// <summary>Where the save lives; empty means the player's own data folder.</summary>
        public string saveDirectory;

        public TabletopBoard Board { get; private set; }
        public HudController Hud { get; private set; }
        public DungeonMaster Dm { get; private set; }
        public CoopTable Table { get; private set; }
        public SoloSaveManager Solo { get; private set; }

        void Start()
        {
            Board = TabletopBoard.Create(assets);
            Hud = HudController.Create(Board, ui);
            var input = Board.gameObject.AddComponent<MovementInputController>();
            input.board = Board;
            input.covered = Hud.Covers;
            input.typing = () => Hud.Capturing;
            Dm = new DungeonMaster(Board, Hud);
            Hud.dm = Dm;
            Table = Board.gameObject.AddComponent<CoopTable>();
            Table.Setup(Board, Hud);
            Hud.coop = Table;
            Board.ContractRequested += () => Hud.Modals.Quest();
            Board.CellarRequested += DescendCellar;
            Hud.load = Load;
            Hud.put = Put;
            if (inspector) gameObject.AddComponent<DevInspector>().Setup(Board);
            if (!saves) { Load(board); return; }
            Solo = gameObject.AddComponent<SoloSaveManager>();
            Solo.Setup(Board, Hud, Dm, Table, SaveFolder());
            Hud.solo = Solo;
            Solo.Launch(seed);
            if (TableProbe.Asked) gameObject.AddComponent<TableProbe>().game = this;
        }

        void DescendCellar()
        {
            if (Table != null && Table.Seated) Table.DescendCellar();
            else if (Solo != null) Solo.DescendCellar();
            else Hud.Modals.Quest();
        }

        /// <summary>"-aetherfall-saves folder" on the command line keeps a trial run away from the real save.</summary>
        string SaveFolder()
        {
            var args = System.Environment.GetCommandLineArgs();
            var at = System.Array.IndexOf(args, "-aetherfall-saves");
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : saveDirectory;
        }

        public void Load(string key)
        {
            board = key;
            if (Solo != null && !Table.Seated) Solo.Travel(key, seed);
            else
            {
                var state = Board.Store?.state;
                Put(Scenarios.Build(key, seed, state == null ? null : Party.Muster(Party.On(state), null).party));
            }
        }

        public void Put(Scenario scenario)
        {
            if (Table != null && Table.Seated) Table.Travel(scenario);
            else if (Solo != null) Solo.Put(scenario);
            else Board.Load(scenario.state, scenario.dressing, scenario.title, scenario.focus);
        }
    }
}
