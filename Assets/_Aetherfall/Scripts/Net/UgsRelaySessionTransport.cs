// Play over the internet: anonymous sign-in, a Unity session with a shareable join code, and Unity Relay (UDP on
// Windows, WebSockets on the web). The sessions only carry messages; the room itself is replicated at every seat, so
// losing the relay host costs a reconnect, not the game.
using System;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;

namespace Aetherfall.Net
{
    public sealed class UgsRelaySessionTransport : ReplicaTransport, IRejoinable
    {
        public const int MaxPlayers = 4;
        readonly ISession session;

        /// <summary>The code friends type to join.</summary>
        public string Code => session.Code;
        readonly string profile;
        /// <summary>long enough for the session to move its relay to another player first</summary>
        public float Patience => 12;

        /// <summary>Unverified against the real service. The same signed-in player keeps the same id, and so the same seat.</summary>
        public async Task<ITableTransport> Rejoin() => await Join(Code, profile);

        UgsRelaySessionTransport(IPeerLink link, ISession session, bool creator, string profile) : base(link, AuthenticationService.Instance.PlayerId, creator)
        {
            this.session = session;
            this.profile = profile;
        }

        static async Task SignIn(string profile)
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                var options = new InitializationOptions();
                if (!string.IsNullOrEmpty(profile)) options.SetProfile(profile);
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        static NetworkOptions Protocol() => new NetworkOptions
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            RelayProtocol = RelayProtocol.WSS,
#else
            RelayProtocol = RelayProtocol.DTLS,
#endif
        };

        public static async Task<UgsRelaySessionTransport> Host(string profile = null)
        {
            await SignIn(profile);
            var link = new RelayLink();
            var options = new SessionOptions { MaxPlayers = MaxPlayers, IsPrivate = true }
                .WithRelayNetwork().WithNetworkHandler(link).WithNetworkOptions(Protocol()).WithHostMigration(new NothingToMigrate());
            var session = await MultiplayerService.Instance.CreateSessionAsync(options);
            return new UgsRelaySessionTransport(link, session, true, profile);
        }

        public static async Task<UgsRelaySessionTransport> Join(string code, string profile = null)
        {
            await SignIn(profile);
            var link = new RelayLink();
            var options = new JoinSessionOptions().WithNetworkHandler(link).WithNetworkOptions(Protocol()).WithHostMigration(new NothingToMigrate());
            var session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code.Trim().ToUpperInvariant(), options);
            return new UgsRelaySessionTransport(link, session, false, profile);
        }

        public override void Close()
        {
            if (!Open) return;
            base.Close();
            _ = Leave();
        }

        async Task Leave()
        {
            try { await session.LeaveAsync(); }
            catch (SessionException) { /* the session is already gone */ }
        }

        /// <summary>Session migration moves the relay to a new host. The room is already on every seat, so nothing rides along.</summary>
        sealed class NothingToMigrate : IMigrationDataHandler
        {
            public byte[] Generate() => new byte[] { 0 };
            public void Apply(byte[] migrationData) { }
        }
    }
}
