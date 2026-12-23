// What the interface needs from the Dungeon Master and the table. The HUD talks to these, so it works without either:
// the stand-ins here say plainly that they are not connected.
using System;

namespace Aetherfall.UI
{
    public struct KeyProbe { public bool ok; public string detail; }

    public interface IDungeonMaster
    {
        /// <summary>Why nothing typed can be ruled on right now, or null.</summary>
        string Unavailable { get; }
        /// <summary>A hero tries something beyond the basic verbs.</summary>
        void Attempt(string hero, string text);
        /// <summary>A hero says something of their own in a parley.</summary>
        void Say(string hero, string text);
        /// <summary>Host key for a model, held in memory only. An empty key means the offline DM.</summary>
        string Connect(string provider, string key, string model);
        void Test(string provider, string key, string model, Action<KeyProbe> done);
        void Forget();
    }

    public interface ICoopTable
    {
        string Unavailable { get; }
        /// <summary>online: over the internet through a relay; otherwise between copies of the game on this computer.</summary>
        void Create(string name, bool online);
        void Join(string name, string code, bool online);
    }

    public sealed class NoDungeonMaster : IDungeonMaster
    {
        public const string Reason = "The Dungeon Master is not connected in this build";
        public string Unavailable => Reason;
        public void Attempt(string hero, string text) { }
        public void Say(string hero, string text) { }
        public string Connect(string provider, string key, string model) => Reason;
        public void Test(string provider, string key, string model, Action<KeyProbe> done) => done(new KeyProbe { ok = false, detail = Reason });
        public void Forget() { }
    }

    public sealed class NoCoopTable : ICoopTable
    {
        public const string Reason = "Co-op tables are not available on this board";
        public string Unavailable => Reason;
        public void Create(string name, bool online) { }
        public void Join(string name, string code, bool online) { }
    }
}
