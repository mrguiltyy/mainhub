using System;
using DiscordRPC;
using DiscordRPC.Logging;

namespace GuIltyAccountManager.Services
{
    public static class DiscordRpcService
    {
        // Paste your Discord Application ID here after creating one at:
        // https://discord.com/developers/applications
        private const string ClientId = "1504267628183814264";

        private static DiscordRpcClient? _client;

        public static bool IsRunning => _client?.IsInitialized == true;

        public static void Initialize()
        {
            if (ClientId == "YOUR_APP_ID_HERE") return; // not configured yet

            try
            {
                _client = new DiscordRpcClient(ClientId)
                {
                    Logger = new NullLogger()
                };
                _client.Initialize();
                Update(0, 0);
            }
            catch { _client = null; }
        }

        // Call this whenever account count or running instance count changes.
        public static void Update(int accountCount, int instanceCount)
        {
            if (_client == null || !_client.IsInitialized) return;

            string state = instanceCount > 0
                ? $"{instanceCount} instance{(instanceCount == 1 ? "" : "s")} running"
                : accountCount > 0
                    ? $"{accountCount} account{(accountCount == 1 ? "" : "s")} loaded"
                    : "Idle";

            _client.SetPresence(new RichPresence
            {
                Details    = "GuIlty Account Manager",
                State      = state,
                Timestamps = Timestamps.Now,
                Assets     = new Assets
                {
                    LargeImageKey  = "logo",
                    LargeImageText = "guiltyhub.lol"
                },
                Buttons = new[]
                {
                    new DiscordRPC.Button { Label = "Join Discord",   Url = "https://discord.gg/Z3vNjHKF3w" },
                    new DiscordRPC.Button { Label = "Visit Website",  Url = "https://guiltyhub.lol"         }
                }
            });
        }

        public static void Shutdown()
        {
            try { _client?.Dispose(); } catch { }
            _client = null;
        }
    }
}
