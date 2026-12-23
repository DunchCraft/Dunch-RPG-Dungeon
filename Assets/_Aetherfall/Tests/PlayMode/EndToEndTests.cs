#if UNITY_EDITOR
// The last gate, played through the shipped bootstrap: tavern, a contract for seed 731, a quit and a resume from the
// save, victory in the sanctum, and the long rest back at the Boar and Bone. Plus a co-op table over loopback.
using System.Collections;
using System.IO;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.Net;
using Aetherfall.UI;
using Aetherfall.View;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aetherfall.Tests.PlayMode
{
    public class EndToEndTests
    {
        string folder;
        readonly System.Collections.Generic.List<GameObject> made = new System.Collections.Generic.List<GameObject>();

        [SetUp]
        public void Begin()
        {
            folder = Path.Combine(Application.temporaryCachePath, "e2e-" + System.Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void End()
        {
            foreach (var go in made) if (go != null) Object.DestroyImmediate(go);
            made.Clear();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        IEnumerator Launch(System.Action<TabletopBootstrap> done, bool saves = true)
        {
            var go = new GameObject("bootstrap");
            go.SetActive(false);
            var b = go.AddComponent<TabletopBootstrap>();
            b.assets = AssetDatabase.LoadAssetAtPath<TabletopAssets>("Assets/_Aetherfall/Settings/TabletopAssets.asset");
            b.ui = AssetDatabase.LoadAssetAtPath<UiAssets>("Assets/_Aetherfall/UI/UiAssets.asset");
            b.saves = saves;
            b.saveDirectory = folder;
            go.SetActive(true);
            yield return null;
            made.Add(go);
            made.Add(b.Board.gameObject);
            done(b);
        }

        void Quit(TabletopBootstrap b)
        {
            b.Solo?.Flush();
            Object.DestroyImmediate(b.Board.gameObject);
            Object.DestroyImmediate(b.gameObject);
        }

        [UnityTest]
        public IEnumerator TavernToSeed731ResumeVictoryAndLongRest()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b);
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"));
            Assert.That(game.Hud.Modals.Top, Is.EqualTo("guide"), "a first visit opens the Primer");
            game.Hud.Modals.Close("guide");

            game.Hud.Put(Scenarios.Contract(new FloorOptions { seed = 731 }));
            yield return null;
            Assert.That(game.Board.State.seed, Is.EqualTo(731));
            Assert.That(game.Codex().Pages.Any(p => p.kind == "discovery"), Is.True, "the first chamber is noted");
            var rogue = game.Board.State.E("rogue").pos;
            game.Board.Dispatch(new In.Face { entity = "rogue", facing = 180 });
            var hash = game.Board.Store.Hash();
            Quit(game);
            Assert.That(File.Exists(Path.Combine(folder, SaveCodec.FileName)), Is.True);

            yield return Launch(b => game = b);
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"), "the game always opens in the tavern");
            Assert.That(game.Hud.Modals.Top, Is.Null, "the Primer is shown once");
            Assert.That(game.Solo.ResumeLabel, Does.Contain("Seed 731"));
            game.Solo.Resume();
            yield return null;
            Assert.That(game.Board.Store.Hash(), Is.EqualTo(hash), "the floor is as it was left");
            Assert.That(game.Board.State.E("rogue").pos, Is.EqualTo(rogue));

            // the sanctum: stand the fighter beside Vaelen, leave Vaelen at one hit point and no other foes, and strike
            var state = game.Board.State.Copy();
            var boss = state.entities.Values.Single(e => e.archetype == "vaelen_ashcrown");
            foreach (var id in state.entities.Values.Where(e => e.faction == "hostile" && e != boss).Select(e => e.id).ToList()) state.entities.Remove(id);
            boss.hp = 1;
            boss.ac = 1;
            var fighter = state.E("fighter");
            fighter.pos = new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1) }
                .Select(d => new Aetherfall.Engine.Tile(boss.pos.x + d.Item1, boss.pos.y + d.Item2))
                .First(t => Aetherfall.Engine.Grid.CellAt(state.grid, t.Cell) != CellKind.Void && !state.entities.Values.Any(e => e != fighter && e.pos.Cell == t.Cell));
            var s = Scenarios.For(state);
            game.Board.AiEnabled = false;
            game.Board.Load(s.state, s.dressing, s.title, s.focus);
            for (var turn = 0; turn < 60 && !game.Board.State.E(boss.id).dead; turn++)
            {
                var now = game.Board.State;
                if (now.mode == "tactical" && now.turn.active != "fighter") game.Board.Dispatch(new In.EndTurn());
                else
                {
                    game.Board.Dispatch(new In.Attack { entity = "fighter", target = boss.id });
                    if (game.Board.State.mode == "tactical" && !game.Board.State.E(boss.id).dead) game.Board.Dispatch(new In.EndTurn());
                }
            }
            Assert.That(game.Board.State.E(boss.id).dead, Is.True);
            if (game.Board.State.mode == "tactical") game.Board.Dispatch(new In.EndCombat { force = true });
            game.Hud.Refresh();
            Assert.That(game.Hud.Model.summary?.outcome, Is.EqualTo("victory"));
            game.Solo.Save();
            var won = SaveCodec.Read(File.ReadAllText(game.Solo.FilePath));
            Assert.That(won.activeRun, Is.Null, "a finished run is not offered again");

            game.Board.State.E("fighter").hp = 1;
            game.Hud.Travel(Scenarios.Tavern);
            yield return null;
            var rested = game.Board.State;
            Assert.That(rested.grid.roomId, Is.EqualTo("t00_boar_and_bone"));
            Assert.That(rested.E("fighter").hp, Is.EqualTo(rested.E("fighter").maxHp), "a long rest");
            Assert.That(game.Solo.ResumeLabel, Is.Null);
        }

        [UnityTest]
        public IEnumerator LeavingATableReturnsToYourOwnCampaign()
        {
            TabletopBootstrap game = null;
            yield return Launch(b => game = b);
            game.Hud.Modals.Close("guide");
            game.Board.Dispatch(new In.GrantSampleLoot());
            var mine = game.Board.State.stash.Count + game.Board.State.inventory.Values.Sum();
            const string code = "E2E8";
            var open = game.Table.HostOn(LocalLoopbackTransport.Host(code), "Host", code);
            for (var i = 0; i < 600 && !open.IsCompleted; i++) yield return null;
            game.Table.Travel(Scenarios.Build("t01_cellar_stair"));
            for (var i = 0; i < 60; i++) yield return null;
            game.Table.Leave();
            yield return null;
            Assert.That(game.Board.State.grid.roomId, Is.EqualTo("t00_boar_and_bone"));
            Assert.That(game.Board.State.stash.Count + game.Board.State.inventory.Values.Sum(), Is.EqualTo(mine), "the campaign is as it was");
        }

        [UnityTest]
        public IEnumerator TwoCopiesShareATableOverLoopback()
        {
            TabletopBootstrap host = null, guest = null;
            yield return Launch(b => host = b, false);
            yield return Launch(b => guest = b, false);
            const string code = "E2E7";
            var open = host.Table.HostOn(LocalLoopbackTransport.Host(code), "Host", code);
            for (var i = 0; i < 600 && !open.IsCompleted; i++) yield return null;
            Assert.That(open.IsCompleted && !open.IsFaulted, Is.True);
            var link = LocalLoopbackTransport.Join(code);
            Assert.That(link, Is.Not.Null);
            var join = guest.Table.JoinOn(link, "Guest");
            for (var i = 0; i < 600 && !join.IsCompleted; i++) yield return null;
            Assert.That(join.IsCompleted && !join.IsFaulted, Is.True, join.Exception?.Message);

            var mine = (string)null;
            for (var i = 0; i < 300 && mine == null; i++)
            {
                yield return null;
                mine = guest.Table.Meta.seats.Where(kv => kv.Value == guest.Table.Uid).Select(kv => kv.Key).FirstOrDefault();
            }
            Assert.That(mine, Is.Not.Null, "a newcomer is given a hero");

            var seq = host.Board.State.seq;
            guest.Board.Dispatch(new In.Face { entity = mine, facing = 135 });
            for (var i = 0; i < 300 && (guest.Board.State.seq <= seq || guest.Board.State.seq != host.Board.State.seq); i++) yield return null;
            Assert.That(guest.Board.State.seq, Is.GreaterThan(seq));
            Assert.That(guest.Board.Store.Hash(), Is.EqualTo(host.Board.Store.Hash()));

            guest.Table.Leave();
            host.Table.Leave();
        }
    }

    static class E2e
    {
        public static CodexLog Codex(this TabletopBootstrap b) => b.Hud.Codex.Log;
    }
}
#endif
