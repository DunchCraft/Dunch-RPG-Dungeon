using System.IO;
using Aetherfall.Engine;
using NUnit.Framework;

namespace Aetherfall.Tests.EditMode.Parity
{
    /// <summary>
    /// The port against the TypeScript reference: the same floor layouts, and the same state after every command of the
    /// recorded fights and exploration scripts. Regenerate with `node Tools/Parity/gen-golden.mjs`.
    /// </summary>
    public sealed class ParityTests
    {
        [Test, Timeout(600000)]
        public void MatchesTheReferenceCommandForCommand()
        {
            // the recording was made with blows passing through walls, which the game no longer allows
            ParityReport report;
            Los.WallsStopBlows = false;
            try { report = ParityRunner.Run(File.ReadAllText("Assets/_Aetherfall/Tests/EditMode/Parity/golden.json")); }
            finally { Los.WallsStopBlows = true; }
            TestContext.WriteLine($"layouts {report.layouts}, scenarios {report.scenarios}, commands {report.commands}");
            Assert.That(report.layouts, Is.EqualTo(50));
            Assert.That(report.scenarios, Is.GreaterThan(150));
            Assert.That(report.commands, Is.GreaterThan(15000));
            Assert.That(report.failures, Is.Empty, string.Join("\n", report.failures));
        }
    }
}
