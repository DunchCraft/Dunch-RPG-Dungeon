using System.IO;
using System.Linq;
using System.Reflection;
using Aetherfall.Engine;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine.Assemblies;

namespace Aetherfall.Tests.EditMode
{
    public sealed class ArchitectureTests
    {
        static Assembly Load(string name) => CurrentAssemblies.GetLoadedAssemblies().Single(a => a.GetName().Name == name);

        [Test]
        public void EveryAssemblyCompiles([Values("Aetherfall.Engine", "Aetherfall.Data", "Aetherfall.View", "Aetherfall.Net", "Aetherfall.AI", "Aetherfall.UI",
            "Aetherfall.Editor", "Aetherfall.Tests.EditMode", "Aetherfall.Tests.PlayMode")] string name) => Assert.That(Load(name), Is.Not.Null);

        [Test]
        public void EngineNeverTouchesUnity()
        {
            var file = Directory.GetFiles("Assets/_Aetherfall", "Aetherfall.Engine.asmdef", SearchOption.AllDirectories).Single();
            Assert.That((bool)JObject.Parse(File.ReadAllText(file))["noEngineReferences"], Is.True);
            var refs = Load("Aetherfall.Engine").GetReferencedAssemblies().Select(a => a.Name).ToArray();
            Assert.That(refs.Where(r => r.StartsWith("Unity")), Is.Empty);
        }

        [Test]
        public void LowerLayersDoNotKnowTheUpperOnes()
        {
            string[] Refs(string n) => Load(n).GetReferencedAssemblies().Select(a => a.Name).Where(a => a.StartsWith("Aetherfall")).ToArray();
            Assert.That(Refs("Aetherfall.Engine"), Is.Empty);
            Assert.That(Refs("Aetherfall.Data").Except(new[] { "Aetherfall.Engine" }), Is.Empty);
            Assert.That(Refs("Aetherfall.View").Except(new[] { "Aetherfall.Engine", "Aetherfall.Data" }), Is.Empty);
        }

        [Test]
        public void RequiredPackagesAreDeclared([Values("com.unity.render-pipelines.universal", "com.unity.inputsystem", "com.unity.ugui", "com.unity.modules.uielements",
            "com.unity.netcode.gameobjects", "com.unity.services.multiplayer", "com.unity.test-framework")] string id) =>
            Assert.That(JObject.Parse(File.ReadAllText("Packages/manifest.json"))["dependencies"][id], Is.Not.Null);

        [TestCase(1.005, 1.0), TestCase(2.675, 2.68), TestCase(-0.31, -0.31), TestCase(3.14159, 3.14)]
        public void Round2KeepsHundredths(double value, double expected) => Assert.That(Quantize.Round2(value), Is.EqualTo(expected));
    }
}
