using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using GuIltyAccountManager.Models;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Services
{
    public class RobloxApiService
    {
        private readonly HttpClient _http = new();

        // Normalizes a .ROBLOSECURITY cookie value:
        // - strips the ".ROBLOSECURITY=" name prefix if someone pasted the full header
        // - strips the "_|WARNING:...|_" prefix Roblox prepends in browsers
        public static string NormalizeCookie(string raw)
        {
            string c = raw.Trim();
            // Handle ".ROBLOSECURITY=VALUE" paste
            if (c.StartsWith(".ROBLOSECURITY=", StringComparison.OrdinalIgnoreCase))
                c = c[".ROBLOSECURITY=".Length..].Trim();
            // Handle "_|WARNING:...|_VALUE" prefix
            if (c.StartsWith("_|WARNING:", StringComparison.OrdinalIgnoreCase))
            {
                int idx = c.IndexOf("|_", 2);
                if (idx >= 0) c = c[(idx + 2)..].Trim();
            }
            // Strip any characters that are not valid in an HTTP header value
            // (control chars, non-ASCII) — these can come from decryption artifacts
            c = new string(c.Where(ch => ch >= 0x21 && ch <= 0x7E).ToArray());
            return c;
        }

        private HttpClient BuildClient(string cookie)
        {
            var client = new HttpClient();
            client.DefaultRequestHeaders.Add("Cookie", $".ROBLOSECURITY={NormalizeCookie(cookie)}");
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
                "AppleWebKit/537.36 (KHTML, like Gecko) " +
                "Chrome/124.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.Referrer = new Uri("https://www.roblox.com/");
            return client;
        }

        // ── Auth ──────────────────────────────────────────────────────────────

        private static readonly StringContent EmptyJson =
            new StringContent("{}", Encoding.UTF8, "application/json");

        // POST without CSRF → Roblox returns 403 with x-csrf-token in the response headers.
        // HttpClient does NOT throw on 4xx — the header is readable on the 403 response object.
        public async Task<string> GetCsrfTokenAsync(string cookie)
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("Cookie", $".ROBLOSECURITY={cookie}");
            var resp = await client.PostAsync(
                "https://auth.roblox.com/v1/authentication-ticket/",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            if (resp.Headers.TryGetValues("x-csrf-token", out var values))
                return string.Join("", values);
            throw new Exception(
                $"Could not get CSRF token (HTTP {(int)resp.StatusCode}). " +
                "Is the .ROBLOSECURITY cookie valid and not expired?");
        }

        // POST with cookie + CSRF → Roblox returns 200 with rbx-authentication-ticket header.
        public async Task<string> GetAuthTicketAsync(string cookie)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("Cookie", $".ROBLOSECURITY={cookie}");
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            client.DefaultRequestHeaders.Referrer = new Uri("https://www.roblox.com/");
            var resp = await client.PostAsync(
                "https://auth.roblox.com/v1/authentication-ticket/",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            if (resp.Headers.TryGetValues("rbx-authentication-ticket", out var tickets))
                return string.Join("", tickets);
            string body = await resp.Content.ReadAsStringAsync();
            throw new Exception(
                $"Failed to get authentication ticket (HTTP {(int)resp.StatusCode}).\n{body}");
        }

        // ── Launch ────────────────────────────────────────────────────────────

        /// <param name="account">Optional. If supplied, uses a persistent BrowserTrackerId and kills the previous window before launching.</param>
        public async Task LaunchGameAsync(string cookie, long placeId,
            string? jobId = null, string? vipCode = null,
            Models.RobloxAccount? account = null)
        {
            string ticket = await GetAuthTicketAsync(cookie);

            long launchTime = DateTime.UtcNow.ToFileTime();

            // Reuse the same BrowserTrackerId per account so we can kill the previous window
            if (account != null)
            {
                if (string.IsNullOrEmpty(account.BrowserTrackerId))
                    account.BrowserTrackerId =
                        Random.Shared.NextInt64(1_000_000_000L, 9_999_999_999L).ToString();

                // Kill previous Roblox window for this account before launching
                KillRobloxProcess(account.BrowserTrackerId);
                await System.Threading.Tasks.Task.Delay(400);
            }

            long trackerId = account != null
                ? long.Parse(account.BrowserTrackerId)
                : Random.Shared.NextInt64(1_000_000_000L, 9_999_999_999L);

            string launcherUrl;
            if (!string.IsNullOrEmpty(vipCode))
                launcherUrl =
                    $"https://assetgame.roblox.com/game/PlaceLauncher.ashx" +
                    $"?request=RequestPrivateGame&placeId={placeId}" +
                    $"&accessCode={vipCode}&linkCode={vipCode}";
            else if (!string.IsNullOrEmpty(jobId))
                launcherUrl =
                    $"https://assetgame.roblox.com/game/PlaceLauncher.ashx" +
                    $"?request=RequestGameJob&browserTrackerId={trackerId}" +
                    $"&placeId={placeId}&gameId={jobId}&isPlayTogetherGame=false";
            else
                launcherUrl =
                    $"https://assetgame.roblox.com/game/PlaceLauncher.ashx" +
                    $"?request=RequestGame&browserTrackerId={trackerId}" +
                    $"&placeId={placeId}&isPlayTogetherGame=false";

            string uri =
                $"roblox-player:1+launchmode:play" +
                $"+gameinfo:{ticket}" +
                $"+launchtime:{launchTime}" +
                $"+placelauncherurl:{Uri.EscapeDataString(launcherUrl)}" +
                $"+browsertrackerid:{trackerId}" +
                $"+robloxLocale:en_us+gameLocale:en_us+isPlayTogetherGame:false";

            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });

            // Restore saved window position in background
            if (account is { WindowX: not null, WindowY: not null,
                             WindowWidth: not null, WindowHeight: not null })
            {
                _ = RestoreWindowPositionAsync(
                    account.BrowserTrackerId,
                    account.WindowX.Value, account.WindowY.Value,
                    account.WindowWidth.Value, account.WindowHeight.Value);
            }
        }

        // ── Account Info ─────────────────────────────────────────────────────

        public async Task<bool> IsCookieValidAsync(string cookie)
        {
            try
            {
                using var client = BuildClient(cookie);
                var resp = await client.GetAsync("https://users.roblox.com/v1/users/authenticated");
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public async Task<(long userId, string username, string displayName, string avatarUrl)>
            GetAccountInfoAsync(string cookie)
        {
            using var client = BuildClient(cookie);
            var resp = await client.GetAsync("https://users.roblox.com/v1/users/authenticated");
            resp.EnsureSuccessStatusCode();
            var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
            long userId      = json["id"]!.Value<long>();
            string username  = json["name"]!.Value<string>()!;
            string display   = json["displayName"]?.Value<string>() ?? username;

            string avatarUrl = await GetAvatarUrlAsync(userId);
            return (userId, username, display, avatarUrl);
        }

        public async Task<string> GetAvatarUrlAsync(long userId)
        {
            try
            {
                var resp = await _http.GetAsync(
                    $"https://thumbnails.roblox.com/v1/users/avatar-headshot" +
                    $"?userIds={userId}&size=150x150&format=Png&isCircular=false");
                if (!resp.IsSuccessStatusCode) return "";
                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                return json["data"]?[0]?["imageUrl"]?.Value<string>() ?? "";
            }
            catch { return ""; }
        }

        public async Task<long> GetRobuxAsync(string cookie)
        {
            using var client = BuildClient(cookie);
            try
            {
                var resp = await client.GetAsync("https://economy.roblox.com/v1/user/currency");
                if (!resp.IsSuccessStatusCode) return -1;
                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                return json["robux"]?.Value<long>() ?? -1;
            }
            catch { return -1; }
        }

        public async Task<JObject?> GetDetailedInfoAsync(string cookie, long userId)
        {
            using var client = BuildClient(cookie);
            try
            {
                var userResp  = await client.GetAsync($"https://users.roblox.com/v1/users/{userId}");
                var emailResp = await client.GetAsync("https://accountinformation.roblox.com/v1/email");
                var robuxResp = await client.GetAsync("https://economy.roblox.com/v1/user/currency");

                var user  = JObject.Parse(await userResp.Content.ReadAsStringAsync());
                var email = emailResp.IsSuccessStatusCode
                    ? JObject.Parse(await emailResp.Content.ReadAsStringAsync())
                    : null;
                var robux = robuxResp.IsSuccessStatusCode
                    ? JObject.Parse(await robuxResp.Content.ReadAsStringAsync())
                    : null;

                return new JObject
                {
                    ["username"]       = user["name"],
                    ["displayName"]    = user["displayName"],
                    ["description"]    = user["description"],
                    ["created"]        = user["created"],
                    ["isBanned"]       = user["isBanned"],
                    ["robux"]          = robux?["robux"] ?? -1,
                    ["email"]          = email?["emailAddress"] ?? "N/A",
                    ["emailVerified"]  = email?["verified"] ?? false
                };
            }
            catch { return null; }
        }

        // ── Presence / Follow ─────────────────────────────────────────────────

        public async Task<(long placeId, string? jobId)?> GetUserPresenceAsync(string targetUsername)
        {
            try
            {
                // Resolve username → userId
                var reqBody = new StringContent(
                    $"{{\"usernames\":[\"{targetUsername}\"],\"excludeBannedUsers\":false}}",
                    Encoding.UTF8, "application/json");
                var idResp = await _http.PostAsync("https://users.roblox.com/v1/usernames/users", reqBody);
                if (!idResp.IsSuccessStatusCode) return null;
                var idJson  = JObject.Parse(await idResp.Content.ReadAsStringAsync());
                var userId  = idJson["data"]?[0]?["id"]?.Value<long>();
                if (userId == null) return null;

                // Get presence
                var presBody = new StringContent(
                    $"{{\"userIds\":[{userId}]}}", Encoding.UTF8, "application/json");
                var presResp = await _http.PostAsync(
                    "https://presence.roblox.com/v1/presence/users", presBody);
                if (!presResp.IsSuccessStatusCode) return null;
                var presJson  = JObject.Parse(await presResp.Content.ReadAsStringAsync());
                var userPres  = presJson["userPresences"]?[0];
                if (userPres == null) return null;

                int presType = userPres["userPresenceType"]?.Value<int>() ?? 0;
                if (presType != 2) return null; // 2 = InGame

                long placeId = userPres["placeId"]?.Value<long>() ?? 0;
                string? jobId = userPres["gameId"]?.Value<string>();
                if (placeId == 0) return null;

                return (placeId, jobId);
            }
            catch { return null; }
        }

        public async Task FollowUserAsync(string cookie, string targetUsername)
        {
            var presence = await GetUserPresenceAsync(targetUsername);
            if (presence == null)
                throw new Exception($"{targetUsername} is not currently in a game.");
            await LaunchGameAsync(cookie, presence.Value.placeId, presence.Value.jobId);
        }

        // ── Servers ───────────────────────────────────────────────────────────

        public async Task<JArray> GetServersAsync(long placeId, string serverType = "Public")
        {
            var all = new JArray();
            string? cursor = null;
            int pages = 0;
            do
            {
                string url = $"https://games.roblox.com/v1/games/{placeId}/servers/{serverType}" +
                             $"?sortOrder=Asc&limit=100" +
                             (cursor != null ? $"&cursor={cursor}" : "");
                var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) break;
                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                if (json["data"] is JArray data)
                    foreach (var s in data) all.Add(s);
                cursor = json["nextPageCursor"]?.Value<string>();
                pages++;
            }
            while (cursor != null && pages < 5);
            return all;
        }

        // ── Clipboard helpers ─────────────────────────────────────────────────

        public async Task<string> GetAuthTicketForClipboardAsync(string cookie) =>
            await GetAuthTicketAsync(cookie);

        // ── Session management ────────────────────────────────────────────────

        public async Task<bool> LogOutOtherSessionsAsync(string cookie)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var resp = await client.PostAsync(
                "https://auth.roblox.com/v2/logout",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            return resp.IsSuccessStatusCode;
        }

        public async Task<bool> ChangePasswordAsync(string cookie, string oldPw, string newPw)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var body = new StringContent(
                $"{{\"currentPassword\":\"{oldPw}\",\"newPassword\":\"{newPw}\"}}",
                Encoding.UTF8, "application/json");
            var resp = await client.PostAsync(
                "https://auth.roblox.com/v2/user/passwords/change", body);
            return resp.IsSuccessStatusCode;
        }

        // ── Account mutations ─────────────────────────────────────────────────

        /// <summary>Change the Roblox display name (shown above the username).</summary>
        public async Task<bool> SetDisplayNameAsync(string cookie, long userId, string displayName)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var body = new StringContent(
                $"{{\"newDisplayName\":\"{EscapeJson(displayName)}\"}}",
                Encoding.UTF8, "application/json");
            var resp = await client.PatchAsync(
                $"https://users.roblox.com/v1/users/{userId}/display-names", body);
            return resp.IsSuccessStatusCode;
        }

        /// <summary>Change the Roblox account email. Requires the current account password.</summary>
        public async Task<bool> ChangeEmailAsync(string cookie, string password, string newEmail)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var body = new StringContent(
                $"{{\"password\":\"{EscapeJson(password)}\",\"emailAddress\":\"{EscapeJson(newEmail)}\"}}",
                Encoding.UTF8, "application/json");
            var resp = await client.PostAsync(
                "https://accountinformation.roblox.com/v1/email", body);
            return resp.IsSuccessStatusCode;
        }

        /// <summary>Change follow-me privacy setting. value: "All" | "Followers" | "Following" | "Friends" | "NoOne"</summary>
        public async Task<bool> SetFollowPrivacyAsync(string cookie, string value)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var body = new StringContent(
                $"FollowMePrivacy={Uri.EscapeDataString(value)}",
                Encoding.UTF8, "application/x-www-form-urlencoded");
            var resp = await client.PostAsync(
                "https://www.roblox.com/account/settings/follow-me-privacy", body);
            return resp.IsSuccessStatusCode;
        }

        /// <summary>Send a friend request to a user.</summary>
        public async Task<bool> SendFriendRequestAsync(string cookie, long targetUserId)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var resp = await client.PostAsync(
                $"https://friends.roblox.com/v1/users/{targetUserId}/request-friendship",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            return resp.IsSuccessStatusCode;
        }

        // ── Avatar ────────────────────────────────────────────────────────────

        /// <summary>Get the full avatar JSON for a user (scales, body colors, assets).</summary>
        public async Task<string?> GetAvatarJsonAsync(long userId)
        {
            try
            {
                var resp = await _http.GetAsync(
                    $"https://avatar.roblox.com/v2/avatar/users/{userId}/avatar");
                if (!resp.IsSuccessStatusCode) return null;
                return await resp.Content.ReadAsStringAsync();
            }
            catch { return null; }
        }

        /// <summary>Apply an avatar JSON blob (from GetAvatarJsonAsync) to an account.</summary>
        public async Task SetAvatarAsync(string cookie, string avatarJson)
        {
            if (string.IsNullOrWhiteSpace(avatarJson)) return;
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);

            var avatar = Newtonsoft.Json.Linq.JObject.Parse(avatarJson);

            if (avatar.ContainsKey("playerAvatarType"))
            {
                var b = new StringContent(
                    $"{{\"playerAvatarType\":\"{avatar["playerAvatarType"]}\"}}",
                    Encoding.UTF8, "application/json");
                await client.PostAsync("https://avatar.roblox.com/v1/avatar/set-player-avatar-type", b);
            }

            var scaleNode = avatar["scales"] ?? avatar["scale"];
            if (scaleNode != null)
            {
                var b = new StringContent(scaleNode.ToString(), Encoding.UTF8, "application/json");
                await client.PostAsync("https://avatar.roblox.com/v1/avatar/set-scales", b);
            }

            if (avatar.ContainsKey("bodyColors"))
            {
                var b = new StringContent(avatar["bodyColors"]!.ToString(), Encoding.UTF8, "application/json");
                await client.PostAsync("https://avatar.roblox.com/v1/avatar/set-body-colors", b);
            }

            if (avatar.ContainsKey("assets"))
            {
                var b = new StringContent(
                    $"{{\"assets\":{avatar["assets"]}}}",
                    Encoding.UTF8, "application/json");
                await client.PostAsync("https://avatar.roblox.com/v2/avatar/set-wearing-assets", b);
            }
        }

        /// <summary>Get a user's saved outfits (name + id).</summary>
        public async Task<Newtonsoft.Json.Linq.JArray> GetOutfitsAsync(long userId)
        {
            try
            {
                var resp = await _http.GetAsync(
                    $"https://avatar.roblox.com/v1/users/{userId}/outfits?page=1&itemsPerPage=50&isEditable=true");
                if (!resp.IsSuccessStatusCode) return new Newtonsoft.Json.Linq.JArray();
                var json = Newtonsoft.Json.Linq.JObject.Parse(await resp.Content.ReadAsStringAsync());
                return (Newtonsoft.Json.Linq.JArray?)json["data"] ?? new Newtonsoft.Json.Linq.JArray();
            }
            catch { return new Newtonsoft.Json.Linq.JArray(); }
        }

        /// <summary>Get the avatar JSON for a specific outfit id.</summary>
        public async Task<string?> GetOutfitDetailsAsync(long outfitId)
        {
            try
            {
                var resp = await _http.GetAsync(
                    $"https://avatar.roblox.com/v1/outfits/{outfitId}/details");
                return resp.IsSuccessStatusCode ? await resp.Content.ReadAsStringAsync() : null;
            }
            catch { return null; }
        }

        // ── PIN ───────────────────────────────────────────────────────────────

        /// <summary>Returns true if the account has a PIN enabled.</summary>
        public async Task<bool> HasPinAsync(string cookie)
        {
            try
            {
                using var client = BuildClient(cookie);
                var resp = await client.GetAsync("https://auth.roblox.com/v1/account/pin/");
                if (!resp.IsSuccessStatusCode) return false;
                var json = Newtonsoft.Json.Linq.JObject.Parse(await resp.Content.ReadAsStringAsync());
                return json["isEnabled"]?.Value<bool>() == true;
            }
            catch { return false; }
        }

        /// <summary>Attempt to unlock a PIN. Returns true on success.</summary>
        public async Task<bool> UnlockPinAsync(string cookie, string pin)
        {
            if (pin.Length != 4) return false;
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var body = new StringContent(
                $"pin={Uri.EscapeDataString(pin)}",
                Encoding.UTF8, "application/x-www-form-urlencoded");
            var resp = await client.PostAsync("https://auth.roblox.com/v1/account/pin/unlock", body);
            return resp.IsSuccessStatusCode;
        }

        // ── Blocking ──────────────────────────────────────────────────────────

        public async Task<bool> BlockUserAsync(string cookie, long userId)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var resp = await client.PostAsync(
                $"https://usermoderation.roblox.com/v1/users/{userId}/block",
                new StringContent(""));
            return resp.IsSuccessStatusCode;
        }

        public async Task<bool> UnblockUserAsync(string cookie, long userId)
        {
            string csrf = await GetCsrfTokenAsync(cookie);
            using var client = BuildClient(cookie);
            client.DefaultRequestHeaders.Add("x-csrf-token", csrf);
            var resp = await client.PostAsync(
                $"https://usermoderation.roblox.com/v1/users/{userId}/unblock",
                new StringContent(""));
            return resp.IsSuccessStatusCode;
        }

        // ── Presence (batch) ──────────────────────────────────────────────────

        // Returns presence info keyed by userId.
        // presenceType 2 = InGame, 1 = Online, 0 = Offline
        public async Task<JObject> GetPresencesAsync(IEnumerable<long> userIds)
        {
            try
            {
                var body = new StringContent(
                    $"{{\"userIds\":[{string.Join(",", userIds)}]}}",
                    Encoding.UTF8, "application/json");
                var resp = await _http.PostAsync(
                    "https://presence.roblox.com/v1/presence/users", body);
                if (!resp.IsSuccessStatusCode) return new JObject();
                return JObject.Parse(await resp.Content.ReadAsStringAsync());
            }
            catch { return new JObject(); }
        }

        // ── Share link ────────────────────────────────────────────────────────

        // Parses roblox.com/share?code=xxx&type=Server → access code string
        public static string? ParseShareLink(string url)
        {
            try
            {
                var uri = new Uri(url);
                foreach (var part in uri.Query.TrimStart('?').Split('&'))
                {
                    var kv = part.Split('=', 2);
                    if (kv.Length == 2 && kv[0] == "code")
                        return Uri.UnescapeDataString(kv[1]);
                }
            }
            catch { }
            return null;
        }

        // Resolves a private server share code → placeId via the Roblox sharelinks API
        public async Task<(long placeId, string accessCode)?> ResolveShareLinkAsync(string shareCode)
        {
            try
            {
                var body = new StringContent(
                    $"{{\"shareLink\":{{\"code\":\"{shareCode}\",\"shareType\":\"Server\"}}}}",
                    Encoding.UTF8, "application/json");
                var resp = await _http.PostAsync(
                    "https://apis.roblox.com/sharelinks/v1/resolve", body);
                if (!resp.IsSuccessStatusCode) return null;
                var json    = JObject.Parse(await resp.Content.ReadAsStringAsync());
                long placeId = json["privateServerInviteData"]?["placeId"]?.Value<long>() ?? 0;
                string? code = json["privateServerInviteData"]?["accessCode"]?.Value<string>();
                if (placeId == 0 || code == null) return null;
                return (placeId, code);
            }
            catch { return null; }
        }

        // Gets the server with the fewest players for a place
        public async Task<string?> GetLowestPopServerIdAsync(long placeId)
        {
            var servers = await GetServersAsync(placeId);
            return servers
                .OrderBy(s => s["playing"]?.Value<int>() ?? 999)
                .FirstOrDefault()?["id"]?.Value<string>();
        }

        // Returns true if the specific server instance is at or above max player count.
        // Falls back to false (assume not full) on any error so launches still proceed.
        public async Task<bool> IsServerFullAsync(long placeId, string jobId)
        {
            try
            {
                var servers = await GetServersAsync(placeId);
                var server  = servers.FirstOrDefault(s =>
                    s["id"]?.Value<string>() == jobId);
                if (server == null) return false;
                int playing = server["playing"]?.Value<int>() ?? 0;
                int max     = server["maxPlayers"]?.Value<int>() ?? 999;
                return playing >= max;
            }
            catch { return false; }
        }

        // Gets a random server with fewer than half max players
        public async Task<string?> GetRandomLowPopServerIdAsync(long placeId)
        {
            var servers = await GetServersAsync(placeId);
            var lowPop  = servers
                .Where(s =>
                {
                    int playing = s["playing"]?.Value<int>() ?? 999;
                    int max     = s["maxPlayers"]?.Value<int>() ?? 1;
                    return playing < max / 2;
                })
                .ToList();
            if (lowPop.Count == 0) return null;
            int idx = Random.Shared.Next(lowPop.Count);
            return lowPop[idx]["id"]?.Value<string>();
        }

        public async Task<long?> GetUserIdByNameAsync(string username)
        {
            try
            {
                var body = new StringContent(
                    $"{{\"usernames\":[\"{username}\"],\"excludeBannedUsers\":false}}",
                    Encoding.UTF8, "application/json");
                var resp = await _http.PostAsync("https://users.roblox.com/v1/usernames/users", body);
                if (!resp.IsSuccessStatusCode) return null;
                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                return json["data"]?[0]?["id"]?.Value<long>();
            }
            catch { return null; }
        }

        // ── Credential login ──────────────────────────────────────────────────
        //
        // Roblox CSRF pattern for unauthenticated endpoints:
        //   1. POST without x-csrf-token  →  403 + x-csrf-token header
        //   2. POST again WITH that token →  200 + Set-Cookie .ROBLOSECURITY
        //
        // The old code fetched CSRF from /v1/authentication-ticket/ which is an
        // authenticated-only endpoint — it always returned an error for fresh logins.

        private static HttpClient MakeLoginClient(System.Net.CookieContainer jar)
        {
            var handler = new HttpClientHandler { CookieContainer = jar };
            var client  = new HttpClient(handler);
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            // A real browser UA helps avoid bot-detection rejections
            client.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
                "AppleWebKit/537.36 (KHTML, like Gecko) " +
                "Chrome/124.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.Referrer = new Uri("https://www.roblox.com/");
            return client;
        }

        private static string? CookieFromJar(System.Net.CookieContainer jar)
        {
            // .ROBLOSECURITY is set for domain .roblox.com — www.roblox.com matches
            foreach (System.Net.Cookie c in jar.GetCookies(new Uri("https://www.roblox.com/")))
                if (c.Name == ".ROBLOSECURITY") return c.Value;
            foreach (System.Net.Cookie c in jar.GetCookies(new Uri("https://auth.roblox.com/")))
                if (c.Name == ".ROBLOSECURITY") return c.Value;
            return null;
        }

        public async Task<LoginResult> LoginAsync(
            string username, string password,
            string? captchaApiKey = null, string? captchaApiUrl = null)
        {
            try
            {
                var jar    = new System.Net.CookieContainer();
                var client = MakeLoginClient(jar);

                string baseBody =
                    $"{{\"ctype\":\"Username\",\"cvalue\":\"{EscapeJson(username)}\"," +
                    $"\"password\":\"{EscapeJson(password)}\"}}";

                // Step 1 — POST without CSRF → Roblox sends back 403 + CSRF token
                var probe = await client.PostAsync(
                    "https://auth.roblox.com/v2/login",
                    new StringContent(baseBody, Encoding.UTF8, "application/json"));
                if (!probe.Headers.TryGetValues("x-csrf-token", out var tokenVals))
                    return new LoginResult { Status = LoginStatus.Error,
                        ErrorMessage = "Roblox did not return a CSRF token. Try again." };

                client.DefaultRequestHeaders.TryAddWithoutValidation(
                    "x-csrf-token", string.Join("", tokenVals));

                // Step 2 — POST WITH CSRF → actual login
                var loginResp = await client.PostAsync(
                    "https://auth.roblox.com/v2/login",
                    new StringContent(baseBody, Encoding.UTF8, "application/json"));
                string content = await loginResp.Content.ReadAsStringAsync();

                if ((int)loginResp.StatusCode == 403)
                {
                    // Error code 2 = FunCaptcha required
                    bool isCaptcha = false;
                    string? unifiedCaptchaId = null;
                    try
                    {
                        var errObj = JObject.Parse(content)?["errors"]?[0];
                        if (errObj?["code"]?.Value<int>() == 2)
                        {
                            isCaptcha = true;
                            // fieldData is a JSON string inside the outer JSON
                            string? fdRaw = errObj["fieldData"]?.Value<string>();
                            if (!string.IsNullOrEmpty(fdRaw))
                            {
                                var fd = JObject.Parse(fdRaw);
                                unifiedCaptchaId =
                                    fd["unifiedCaptchaId"]?.Value<string>()
                                    ?? fd["captchaId"]?.Value<string>();
                            }
                        }
                    }
                    catch { isCaptcha = true; }

                    if (!isCaptcha)
                        return new LoginResult { Status = LoginStatus.CaptchaRequired };

                    // If a solver key is configured, attempt to solve automatically
                    if (!string.IsNullOrWhiteSpace(captchaApiKey) &&
                        !string.IsNullOrWhiteSpace(captchaApiUrl))
                    {
                        string? token = await CaptchaSolverService.SolveFunCaptchaAsync(
                            captchaApiKey, captchaApiUrl,
                            CaptchaSolverService.RobloxFunCaptchaPublicKey,
                            "https://www.roblox.com/login");

                        if (token != null)
                        {
                            // Retry login with the solved captcha token
                            string retryBody = BuildLoginBody(
                                username, password, unifiedCaptchaId, token);

                            var retryResp = await client.PostAsync(
                                "https://auth.roblox.com/v2/login",
                                new StringContent(retryBody, Encoding.UTF8, "application/json"));
                            string retryContent = await retryResp.Content.ReadAsStringAsync();

                            if (retryResp.IsSuccessStatusCode)
                            {
                                return BuildSuccessResult(retryContent, jar);
                            }
                            // Fall through — token was wrong / expired, report captcha failed
                        }

                        return new LoginResult
                        {
                            Status       = LoginStatus.CaptchaRequired,
                            ErrorMessage = "Captcha token could not be solved. Check your API key and balance."
                        };
                    }

                    return new LoginResult { Status = LoginStatus.CaptchaRequired };
                }

                if (!loginResp.IsSuccessStatusCode)
                {
                    string? msg = null;
                    try { msg = JObject.Parse(content)?["errors"]?[0]?["message"]?.Value<string>(); }
                    catch { }
                    return new LoginResult { Status = LoginStatus.InvalidCredentials,
                        ErrorMessage = msg ?? "Wrong username or password." };
                }

                return BuildSuccessResult(content, jar);
            }
            catch (Exception ex)
            {
                return new LoginResult { Status = LoginStatus.Error, ErrorMessage = ex.Message };
            }
        }

        private static string BuildLoginBody(
            string username, string password,
            string? captchaId, string? captchaToken)
        {
            string base_ =
                $"\"ctype\":\"Username\",\"cvalue\":\"{EscapeJson(username)}\"," +
                $"\"password\":\"{EscapeJson(password)}\"";

            if (!string.IsNullOrEmpty(captchaId) && !string.IsNullOrEmpty(captchaToken))
            {
                base_ +=
                    $",\"captchaId\":\"{EscapeJson(captchaId)}\"" +
                    $",\"captchaToken\":\"{EscapeJson(captchaToken)}\"" +
                    $",\"captchaProvider\":\"PROVIDER_ARKOSE_LABS\"";
            }

            return "{" + base_ + "}";
        }

        private static LoginResult BuildSuccessResult(string content, System.Net.CookieContainer jar)
        {
            var json = JObject.Parse(content);

            if (json["twoStepVerificationData"] != null)
                return new LoginResult
                {
                    Status             = LoginStatus.TwoFactorRequired,
                    TwoFactorTicket    = json["twoStepVerificationData"]?["ticket"]?.Value<string>(),
                    TwoFactorMediaType = json["twoStepVerificationData"]?["mediaType"]?.Value<string>(),
                    UserId             = json["user"]?["id"]?.Value<long>(),
                    Username           = json["user"]?["name"]?.Value<string>()
                };

            string? cookie = CookieFromJar(jar);
            if (cookie == null)
                return new LoginResult { Status = LoginStatus.Error,
                    ErrorMessage = "Login succeeded but the session cookie could not be found." };

            return new LoginResult
            {
                Status   = LoginStatus.Success,
                Cookie   = cookie,
                UserId   = json["user"]?["id"]?.Value<long>(),
                Username = json["user"]?["name"]?.Value<string>()
            };
        }

        public async Task<LoginResult> VerifyTwoFactorAsync(
            string username, string ticket, string code)
        {
            try
            {
                var jar    = new System.Net.CookieContainer();
                var client = MakeLoginClient(jar);

                string bodyJson =
                    $"{{\"username\":\"{EscapeJson(username)}\"," +
                    $"\"ticket\":\"{EscapeJson(ticket)}\"," +
                    $"\"code\":\"{EscapeJson(code)}\"," +
                    $"\"rememberDevice\":false,\"actionType\":\"Login\"}}";

                const string url = "https://auth.roblox.com/v2/twostepverification/login";

                // Step 1 — probe for CSRF token
                var probe = await client.PostAsync(url,
                    new StringContent(bodyJson, Encoding.UTF8, "application/json"));
                if (probe.Headers.TryGetValues("x-csrf-token", out var tokenVals))
                    client.DefaultRequestHeaders.TryAddWithoutValidation(
                        "x-csrf-token", string.Join("", tokenVals));

                // Step 2 — actual verify
                var resp = await client.PostAsync(url,
                    new StringContent(bodyJson, Encoding.UTF8, "application/json"));

                if (!resp.IsSuccessStatusCode)
                {
                    string? msg = null;
                    try
                    {
                        msg = JObject.Parse(await resp.Content.ReadAsStringAsync())
                              ?["errors"]?[0]?["message"]?.Value<string>();
                    }
                    catch { }
                    return new LoginResult { Status = LoginStatus.Error,
                        ErrorMessage = msg ?? "Incorrect or expired verification code." };
                }

                string? cookie = CookieFromJar(jar);
                if (cookie == null)
                    return new LoginResult { Status = LoginStatus.Error,
                        ErrorMessage = "2FA verified but the session cookie could not be found." };

                return new LoginResult { Status = LoginStatus.Success, Cookie = cookie };
            }
            catch (Exception ex)
            {
                return new LoginResult { Status = LoginStatus.Error, ErrorMessage = ex.Message };
            }
        }

        /// <summary>Returns all blocked users for an account.</summary>
        public async Task<Newtonsoft.Json.Linq.JArray> GetBlockedListAsync(string cookie)
        {
            try
            {
                using var client = BuildClient(cookie);
                var resp = await client.GetAsync(
                    "https://usermoderation.roblox.com/v1/users/get-detailed-blocked-users");
                if (!resp.IsSuccessStatusCode) return new Newtonsoft.Json.Linq.JArray();
                var json = Newtonsoft.Json.Linq.JObject.Parse(await resp.Content.ReadAsStringAsync());
                return (Newtonsoft.Json.Linq.JArray?)json["blockedUsers"] ?? new Newtonsoft.Json.Linq.JArray();
            }
            catch { return new Newtonsoft.Json.Linq.JArray(); }
        }

        /// <summary>Unblock every user currently blocked on this account.</summary>
        public async Task<int> UnblockAllAsync(string cookie,
            IProgress<string>? progress = null)
        {
            var blocked = await GetBlockedListAsync(cookie);
            int count = 0;
            foreach (var user in blocked)
            {
                long uid = user["userId"]?.Value<long>() ?? 0;
                if (uid == 0) continue;
                string name = user["name"]?.Value<string>() ?? uid.ToString();
                progress?.Report($"Unblocking {name}…");
                bool ok = await UnblockUserAsync(cookie, uid);
                if (ok) count++;
                await System.Threading.Tasks.Task.Delay(300); // rate-limit buffer
            }
            return count;
        }

        // ── Player search ─────────────────────────────────────────────────────

        /// <summary>
        /// Get the headshot thumbnail URL for a Roblox user (used for server-player matching).
        /// </summary>
        public async Task<string?> GetPlayerThumbnailAsync(long userId, string size = "48x48")
        {
            try
            {
                var resp = await _http.GetAsync(
                    $"https://thumbnails.roblox.com/v1/users/avatar-headshot" +
                    $"?userIds={userId}&size={size}&format=Png");
                if (!resp.IsSuccessStatusCode) return null;
                var json = Newtonsoft.Json.Linq.JObject.Parse(await resp.Content.ReadAsStringAsync());
                return json["data"]?[0]?["imageUrl"]?.Value<string>();
            }
            catch { return null; }
        }

        /// <summary>
        /// Check a single server's playerTokens against a thumbnail URL.
        /// Returns the server jobId if found, null otherwise.
        /// </summary>
        public async Task<string?> FindPlayerInServerAsync(
            Newtonsoft.Json.Linq.JToken server, string targetThumbnailUrl)
        {
            try
            {
                var tokens = server["playerTokens"];
                if (tokens == null || !tokens.HasValues) return null;

                var batchBody = new System.Text.Json.Nodes.JsonArray();
                foreach (var t in tokens)
                    batchBody.Add(new System.Text.Json.Nodes.JsonObject
                    {
                        ["requestId"] = t.Value<string>(),
                        ["type"] = "AvatarHeadShot",
                        ["size"] = "48x48",
                        ["format"] = "Png"
                    });

                var req = new StringContent(
                    batchBody.ToJsonString(), Encoding.UTF8, "application/json");
                var resp = await _http.PostAsync(
                    "https://thumbnails.roblox.com/v1/batch", req);
                if (!resp.IsSuccessStatusCode) return null;

                var json = Newtonsoft.Json.Linq.JObject.Parse(await resp.Content.ReadAsStringAsync());
                bool found = json["data"]?.Any(d =>
                    d["imageUrl"]?.Value<string>() == targetThumbnailUrl) == true;

                return found ? server["id"]?.Value<string>() : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// Scan all public servers for a game searching for a specific player.
        /// Returns the jobId of the server they are in, or null if not found.
        /// </summary>
        public async Task<string?> FindPlayerAcrossServersAsync(
            long placeId, long targetUserId,
            IProgress<string>? progress = null,
            System.Threading.CancellationToken ct = default)
        {
            string? thumbnail = await GetPlayerThumbnailAsync(targetUserId);
            if (thumbnail == null) return null;

            string? cursor = null;
            int page = 0;

            do
            {
                ct.ThrowIfCancellationRequested();
                string url = $"https://games.roblox.com/v1/games/{placeId}/servers/Public" +
                             $"?sortOrder=Asc&limit=100" +
                             (cursor != null ? $"&cursor={cursor}" : "");
                var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) break;

                var json   = Newtonsoft.Json.Linq.JObject.Parse(await resp.Content.ReadAsStringAsync());
                var data   = (Newtonsoft.Json.Linq.JArray?)json["data"];
                cursor     = json["nextPageCursor"]?.Value<string>();

                if (data == null) break;

                progress?.Report($"Scanning page {++page} ({data.Count} servers)…");

                // Check servers concurrently (batches of 10 to avoid hammering)
                for (int i = 0; i < data.Count; i += 10)
                {
                    ct.ThrowIfCancellationRequested();
                    var batch   = data.Skip(i).Take(10);
                    var tasks   = batch.Select(s => FindPlayerInServerAsync(s, thumbnail));
                    var results = await System.Threading.Tasks.Task.WhenAll(tasks);
                    string? found = results.FirstOrDefault(r => r != null);
                    if (found != null) return found;
                    await System.Threading.Tasks.Task.Delay(400, ct);
                }

            } while (cursor != null && page < 20);

            return null;
        }

        // ── Game browser ──────────────────────────────────────────────────────

        /// <summary>Search Roblox games by keyword. Returns up to 40 results.</summary>
        public async Task<Newtonsoft.Json.Linq.JArray> SearchGamesAsync(string keyword, int startRow = 0)
        {
            try
            {
                string url = string.IsNullOrWhiteSpace(keyword)
                    ? $"https://games.roblox.com/v1/games/list?model.startRows={startRow}&model.maxRows=50"
                    : $"https://www.roblox.com/games/list-json?keyword={Uri.EscapeDataString(keyword)}&startRows={startRow}&maxRows=40";

                var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) return new Newtonsoft.Json.Linq.JArray();

                var content = await resp.Content.ReadAsStringAsync();

                // The two endpoints return different shapes — normalise to array
                if (string.IsNullOrWhiteSpace(keyword))
                {
                    var obj = Newtonsoft.Json.Linq.JObject.Parse(content);
                    return (Newtonsoft.Json.Linq.JArray?)obj["games"] ?? new Newtonsoft.Json.Linq.JArray();
                }
                return Newtonsoft.Json.Linq.JArray.Parse(content);
            }
            catch { return new Newtonsoft.Json.Linq.JArray(); }
        }

        /// <summary>Get thumbnail for a Roblox game/place.</summary>
        public async Task<string?> GetGameThumbnailAsync(long universeId)
        {
            try
            {
                var resp = await _http.GetAsync(
                    $"https://thumbnails.roblox.com/v1/games/icons" +
                    $"?universeIds={universeId}&size=150x150&format=Png");
                if (!resp.IsSuccessStatusCode) return null;
                var json = Newtonsoft.Json.Linq.JObject.Parse(await resp.Content.ReadAsStringAsync());
                return json["data"]?[0]?["imageUrl"]?.Value<string>();
            }
            catch { return null; }
        }

        // ── Process helpers ───────────────────────────────────────────────────

        /// <summary>
        /// Kill the Roblox process that was launched with the given BrowserTrackerId.
        /// Safe to call even if no matching process exists.
        /// </summary>
        public static void KillRobloxProcess(string browserTrackerId)
        {
            if (string.IsNullOrEmpty(browserTrackerId)) return;
            try
            {
                foreach (var proc in System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta"))
                {
                    try
                    {
                        string? cmd = GetCommandLine(proc);
                        if (cmd != null && cmd.Contains(browserTrackerId, System.StringComparison.OrdinalIgnoreCase))
                        {
                            proc.CloseMainWindow();
                            System.Threading.Tasks.Task.Delay(300).Wait();
                            if (!proc.HasExited) proc.Kill();
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static string? GetCommandLine(System.Diagnostics.Process proc)
        {
            try
            {
                using var searcher = new System.Management.ManagementObjectSearcher(
                    $"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {proc.Id}");
                foreach (var obj in searcher.Get())
                    return obj["CommandLine"]?.ToString();
            }
            catch { }
            return null;
        }

        // ── Window position ───────────────────────────────────────────────────

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int w, int h, bool repaint);

        /// <summary>
        /// After launch, wait until the Roblox window for this BrowserTrackerId appears,
        /// then move it to the remembered position.
        /// </summary>
        public static async System.Threading.Tasks.Task RestoreWindowPositionAsync(
            string browserTrackerId, int x, int y, int w, int h)
        {
            var deadline = System.DateTime.Now.AddSeconds(45);
            while (System.DateTime.Now < deadline)
            {
                await System.Threading.Tasks.Task.Delay(400);
                foreach (var proc in System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta"))
                {
                    try
                    {
                        if (proc.MainWindowHandle == System.IntPtr.Zero) continue;
                        string? cmd = GetCommandLine(proc);
                        if (cmd != null && cmd.Contains(browserTrackerId))
                        {
                            MoveWindow(proc.MainWindowHandle, x, y, w, h, true);
                            return;
                        }
                    }
                    catch { }
                }
            }
        }

        private static string EscapeJson(string s) =>
            s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
