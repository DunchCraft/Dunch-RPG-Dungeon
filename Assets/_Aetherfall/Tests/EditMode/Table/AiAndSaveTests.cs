// The Dungeon Master's provider requests and quiet rule, the key never leaving memory, and the save file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Aetherfall.AI;
using Aetherfall.Data;
using Aetherfall.Engine;
using Aetherfall.UI;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Aetherfall.Tests.EditMode
{
    public class AiAndSaveTests
    {
        const string FakeKey = "sk-FAKE-not-a-real-key-000000000000";

        Func<AiRequest, Task<AiResponse>> transport;
        AiRequest sent;
        AiResponse answer;

        [SetUp]
        public void Begin()
        {
            transport = AiProvider.Transport;
            answer = new AiResponse { status = 200, body = "{}" };
            AiProvider.Transport = r => { sent = r; return Task.FromResult(answer); };
        }

        [TearDown]
        public void End()
        {
            AiProvider.Clear();
            AiProvider.Transport = transport;
        }

        [Test]
        public void GeminiIsAskedProperlyAndItsThoughtsAreSkipped()
        {
            AiProvider.SetHostKey("gemini", FakeKey);
            answer.body = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"hmm\",\"thought\":true},{\"text\":\"Done.\"}]}}]}";
            Assert.That(AiProvider.Generate("x").Result, Is.EqualTo("Done."));
            Assert.That(sent.url, Does.EndWith("models/gemini-3.5-flash-lite:generateContent"));
            Assert.That(sent.url, Does.Not.Contain(FakeKey));
            Assert.That(sent.headers["x-goog-api-key"], Is.EqualTo(FakeKey));
            Assert.That(sent.body, Does.Contain("\"maxOutputTokens\":1536").And.Not.Contain(FakeKey));
        }

        [Test]
        public void TestKeyAnswersWithFixedWords()
        {
            string Probe(int status) { answer = new AiResponse { status = status, body = FakeKey }; return AiProvider.Test("openai", FakeKey).Result.detail; }
            Assert.That(Probe(200), Is.EqualTo("Connected ✓"));
            Assert.That(Probe(401), Is.EqualTo("401 Key rejected"));
            Assert.That(Probe(404), Is.EqualTo("404 Model not found"));
            Assert.That(Probe(429), Is.EqualTo("429 Rate limited"));
            Assert.That(Probe(0), Is.EqualTo("Connection failed"));
            Assert.That(AiProvider.Connected, Is.False, "a test does not connect");
            Assert.That(AiProvider.Test("offline", "").Result.ok, Is.True);
        }

        [Test]
        public void TheQuietDmStaysShortAndInventsNoWounds()
        {
            const string fact = "Brand tips the table over for cover.";
            Assert.That(GroundedFilter.Allows("Brand flips the table and crouches behind it.", fact, "Brand", false), Is.True);
            Assert.That(GroundedFilter.Allows("Brand flips the table and is badly wounded.", fact, "Brand", false), Is.False);
            Assert.That(GroundedFilter.Allows("Brand flips the table as dread doom shrouds the abyss.", fact, "Brand", false), Is.False);
            Assert.That(GroundedFilter.Allows("Brand " + string.Join(" ", Enumerable.Repeat("very", 30)) + " flips it.", fact, "Brand", false), Is.False);
        }

        /// <summary>The key is one private static field, and nothing in the AI code can put it on disk or in the log.</summary>
        [Test]
        public void TheKeyHasNowhereToGo()
        {
            var session = typeof(AiProvider).GetNestedType("Session", BindingFlags.NonPublic);
            Assert.That(session.IsNestedPrivate, Is.True);
            var holders = typeof(AiProvider).Assembly.GetTypes().SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                .Where(f => f.FieldType == session).ToList();
            Assert.That(holders.Count, Is.EqualTo(1));
            Assert.That(holders[0].IsPrivate, Is.True);
            Assert.That(typeof(AiProvider).GetProperties().Select(p => p.Name), Has.None.EqualTo("Key"));

            var root = Path.Combine(Application.dataPath, "_Aetherfall/Scripts");
            var forbidden = new Regex(@"PlayerPrefs|EditorPrefs|Debug\.Log|Console\.Write|File\.(Write|Append|Create|Open)|StreamWriter");
            foreach (var file in Directory.GetFiles(Path.Combine(root, "AI"), "*.cs"))
                Assert.That(forbidden.IsMatch(Regex.Replace(File.ReadAllText(file), @"//[^\n]*", "")), Is.False, Path.GetFileName(file));      // comments may name them
            // only the Dungeon Master panel hands a key over
            var callers = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).Where(f => File.ReadAllText(f).Contains("SetHostKey(")).Select(Path.GetFileName).OrderBy(n => n);
            Assert.That(callers, Is.EquivalentTo(new[] { "AiProvider.cs", "DungeonMaster.cs" }));
        }

        static SoloSave FloorSave()
        {
            var layout = FloorBuilder.Build(731);
            var state = Encounters.BuildFloorEncounter(layout, new FloorOptions { seed = 731 });
            return new SoloSave
            {
                savedAt = 1, guideSeen = true, carryover = Campaign.Extract(state), roster = Party.Default(), partyLevel = 1,
                scenario = new SaveScenario { roomKey = "floor", seed = 731, encounterTier = "standard" },
                activeRun = new SavedRun { seed = 731, state = state, visited = new List<string> { layout.rooms[0].id }, layout = FloorBuilder.Version },
            };
        }

        [Test]
        public void ASavedFloorReadsBackExactly()
        {
            var save = FloorSave();
            var back = SaveCodec.Read(SaveCodec.Write(save));
            Assert.That(back, Is.Not.Null);
            Assert.That(Canon.Hash(back.activeRun.state), Is.EqualTo(Canon.Hash(save.activeRun.state)));
            Assert.That(back.activeRun.visited, Is.EqualTo(save.activeRun.visited));
        }

        [Test]
        public void AFloorFromTheOldBuilderIsLetGoButTheCompanyKeepsItsGear()
        {
            var save = FloorSave();
            save.activeRun.layout = 0;
            save.carryover.stash["potion_greater"] = 3;
            var back = SaveCodec.Read(SaveCodec.Write(save));
            Assert.That(back.activeRun, Is.Null);
            Assert.That(back.RetiredRun, Is.True);
            Assert.That(back.carryover.stash.Get("potion_greater"), Is.EqualTo(3));
            Assert.That(SaveCodec.Write(back), Does.Not.Contain("etiredRun"));
        }

        [Test]
        public void SecretsAreScrubbedAndDamagedSavesRefused()
        {
            var save = FloorSave();
            save.activeRun.state.entities.Values.First(e => e.kind == "pc").name = "Bearer abcdefgh " + FakeKey;
            var text = SaveCodec.Write(save);
            Assert.That(text, Does.Not.Contain(FakeKey));
            var poisoned = text.Insert(1, "\"apiKey\":\"" + FakeKey + "\",\"provider\":\"x\",");
            var back = SaveCodec.Read(poisoned);
            Assert.That(back, Is.Not.Null);
            Assert.That(SaveCodec.Write(back), Does.Not.Contain("apiKey"));
            Assert.That(SaveCodec.Read("not json"), Is.Null);
            Assert.That(SaveCodec.Read("{\"version\":2}"), Is.Null);
            save.activeRun.seed = 5;
            Assert.That(SaveCodec.Write(save), Is.Null, "a run that does not match its own state is not written");
        }

        [Test]
        public void TheShippedScenesOpenWhereTheyShould()
        {
            TabletopBootstrap Open(string name)
            {
                EditorSceneManager.OpenScene("Assets/_Aetherfall/Scenes/" + name + ".unity", OpenSceneMode.Single);
                var b = UnityEngine.Object.FindAnyObjectByType<TabletopBootstrap>();
                Assert.That(b, Is.Not.Null, name);
                Assert.That(b.assets, Is.Not.Null);
                Assert.That(b.ui, Is.Not.Null);
                return b;
            }
            var launch = Open("AetherfallLaunch");
            Assert.That(launch.board, Is.EqualTo("tavern"));
            Assert.That(launch.saves, Is.True);
            var dev = Open("DevBoard");
            Assert.That(dev.board, Is.EqualTo("t06_pillared_crypt"));
            Assert.That(dev.inspector, Is.True);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }
    }
}
