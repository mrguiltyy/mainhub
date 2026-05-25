using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GuIltyAccountManager.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Services
{
    public static class ChatService
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

        // ── Link detection ─────────────────────────────────────────────────────
        private static readonly Regex LinkRegex = new(
            @"https?://\S+|www\.\S+|\S+\.(com|net|org|io|gg|lol|xyz|co|me|tv|ly|app)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // ── Rate limiting (local, resets on app restart) ───────────────────────
        private static int      _dailyCount   = 0;
        private static DateTime _dailyResetAt = DateTime.Today.AddDays(1);
        private const  int      FREE_DAILY_LIMIT = 50;

        // ── Banned words cache (loaded from Supabase on first use) ─────────────
        private static HashSet<string>? _bannedWords;

        // ─────────────────────────────────────────────────────────────────────

        private static string Url     => SupabaseAuthService.Url;
        private static string AnonKey => SupabaseAuthService.AnonKey;
        private static string Token   => SupabaseAuthService.AccessToken;

        // ── Rooms ──────────────────────────────────────────────────────────────

        public static async Task<List<ChatRoom>> GetMyRoomsAsync()
        {
            try
            {
                var req = Get($"{Url}/rest/v1/chat_rooms?created_by=eq.{SupabaseAuthService.UserId}&order=created_at.desc&limit=30");
                var body = await SendAsync(req);
                return JsonConvert.DeserializeObject<List<ChatRoom>>(body) ?? new();
            }
            catch { return new(); }
        }

        public static async Task<List<ChatRoom>> GetPublicRoomsAsync()
        {
            try
            {
                var req = Get($"{Url}/rest/v1/chat_rooms?is_public=eq.true&invite_only=eq.false&order=created_at.desc&limit=20");
                var body = await SendAsync(req);
                return JsonConvert.DeserializeObject<List<ChatRoom>>(body) ?? new();
            }
            catch { return new(); }
        }

        public static async Task<(ChatRoom? Room, string? Error)> CreateRoomAsync(
            string name, bool isPublic, bool inviteOnly)
        {
            if (SupabaseAuthService.Plan != "vip")
                return (null, "VIP required to create rooms.");

            try
            {
                string code = MakeCode();
                var payload = JsonConvert.SerializeObject(new
                {
                    name,
                    code,
                    created_by  = SupabaseAuthService.UserId,
                    is_public   = isPublic,
                    invite_only = inviteOnly,
                });
                var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/rest/v1/chat_rooms");
                req.Headers.Add("apikey", AnonKey);
                req.Headers.Add("Prefer", "return=representation");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                var resp = await Http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                    return (null, $"Error: {body}");

                var arr  = JArray.Parse(body);
                var room = arr.Count > 0
                    ? JsonConvert.DeserializeObject<ChatRoom>(arr[0].ToString())
                    : null;

                // Auto-add owner as member
                if (room != null)
                    await AddMemberAsync(room.Id, SupabaseAuthService.UserId);

                return (room, null);
            }
            catch (Exception ex)
            {
                return (null, $"Connection error: {ex.Message}");
            }
        }

        public static async Task<(ChatRoom? Room, string? Error)> JoinRoomByCodeAsync(string code)
        {
            try
            {
                var req = Get($"{Url}/rest/v1/chat_rooms?code=eq.{code.ToUpper()}&select=*&limit=1");
                string body = await SendAsync(req);
                var arr = JArray.Parse(body);
                if (arr.Count == 0)
                    return (null, "Room not found. Check the code and try again.");

                var room = JsonConvert.DeserializeObject<ChatRoom>(arr[0].ToString())!;

                if (room.InviteOnly)
                {
                    bool isMember = await IsMemberAsync(room.Id, SupabaseAuthService.UserId);
                    if (!isMember && room.CreatedBy != SupabaseAuthService.UserId)
                        return (null, "This is a private room. You need to be invited by the owner.");
                }

                // Add to members if not already
                await AddMemberAsync(room.Id, SupabaseAuthService.UserId);
                return (room, null);
            }
            catch (Exception ex)
            {
                return (null, $"Connection error: {ex.Message}");
            }
        }

        public static async Task DeleteRoomAsync(string roomId)
        {
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Delete,
                    $"{Url}/rest/v1/chat_rooms?id=eq.{roomId}");
                req.Headers.Add("apikey", AnonKey);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
                await Http.SendAsync(req);
            }
            catch { }
        }

        // ── Members ────────────────────────────────────────────────────────────

        public static async Task<bool> IsMemberAsync(string roomId, string userId)
        {
            try
            {
                var req = Get($"{Url}/rest/v1/chat_room_members?room_id=eq.{roomId}&user_id=eq.{userId}&select=user_id&limit=1");
                string body = await SendAsync(req);
                var arr = JArray.Parse(body);
                return arr.Count > 0;
            }
            catch { return false; }
        }

        public static async Task<int> GetMemberCountAsync(string roomId)
        {
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get,
                    $"{Url}/rest/v1/chat_room_members?room_id=eq.{roomId}&select=user_id");
                req.Headers.Add("apikey", AnonKey);
                req.Headers.Add("Prefer", "count=exact");
                if (!string.IsNullOrEmpty(Token))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);

                var resp = await Http.SendAsync(req);
                if (resp.Headers.TryGetValues("Content-Range", out var vals))
                {
                    // Content-Range: 0-9/42
                    var part = vals.First().Split('/');
                    if (part.Length == 2 && int.TryParse(part[1], out int n)) return n;
                }
                string body = await resp.Content.ReadAsStringAsync();
                return JArray.Parse(body).Count;
            }
            catch { return 0; }
        }

        public static async Task<bool> AddMemberAsync(string roomId, string userId)
        {
            try
            {
                var payload = JsonConvert.SerializeObject(new { room_id = roomId, user_id = userId });
                var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/rest/v1/chat_room_members");
                req.Headers.Add("apikey", AnonKey);
                req.Headers.Add("Prefer", "resolution=ignore-duplicates");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                var resp = await Http.SendAsync(req);
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        // Invite a user to a private room by their display_name or username
        public static async Task<(bool Ok, string? Error)> InviteByUsernameAsync(
            string roomId, string username)
        {
            try
            {
                // Look up the user's ID from profiles
                var req = Get(
                    $"{Url}/rest/v1/profiles?or=(username.eq.{Uri.EscapeDataString(username)},display_name.eq.{Uri.EscapeDataString(username)})&select=id&limit=1");
                string body = await SendAsync(req);
                var arr = JArray.Parse(body);
                if (arr.Count == 0)
                    return (false, $"No account found for \"{username}\".");

                string targetId = arr[0]["id"]!.Value<string>()!;

                // Check 10-member cap for private rooms
                int count = await GetMemberCountAsync(roomId);
                if (count >= 10)
                    return (false, "This room is full (10 member limit).");

                bool ok = await AddMemberAsync(roomId, targetId);
                return ok ? (true, null) : (false, "Failed to add member.");
            }
            catch (Exception ex)
            {
                return (false, $"Error: {ex.Message}");
            }
        }

        // ── Messages ───────────────────────────────────────────────────────────

        public static async Task<List<ChatMessage>> GetMessagesAsync(string roomId, int limit = 60)
        {
            try
            {
                var req = Get(
                    $"{Url}/rest/v1/chat_messages?room_id=eq.{roomId}&order=created_at.desc&limit={limit}");
                string body = await SendAsync(req);
                var msgs = JsonConvert.DeserializeObject<List<ChatMessage>>(body) ?? new();
                msgs.Reverse();
                return msgs;
            }
            catch { return new(); }
        }

        public static async Task<List<ChatMessage>> GetMessagesSinceAsync(
            string roomId, DateTime since)
        {
            try
            {
                string iso = since.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                var req = Get(
                    $"{Url}/rest/v1/chat_messages?room_id=eq.{roomId}&created_at=gt.{iso}&order=created_at.asc&limit=50");
                string body = await SendAsync(req);
                return JsonConvert.DeserializeObject<List<ChatMessage>>(body) ?? new();
            }
            catch { return new(); }
        }

        public static async Task<(bool Ok, string? Error)> SendMessageAsync(
            string roomId, string content)
        {
            content = content.Trim();
            if (string.IsNullOrEmpty(content)) return (false, "Message is empty.");
            if (content.Length > 500)          return (false, "Message too long (500 char max).");

            // Link check
            if (LinkRegex.IsMatch(content))
                return (false, "Links are not allowed in chat.");

            // Banned words
            var banned = await GetBannedWordsAsync();
            string lower = content.ToLower();
            foreach (var w in banned)
                if (lower.Contains(w))
                    return (false, "Your message contains a banned word.");

            // Rate limit for free users
            if (SupabaseAuthService.Plan != "vip")
            {
                if (DateTime.Now >= _dailyResetAt)
                {
                    _dailyCount  = 0;
                    _dailyResetAt = DateTime.Today.AddDays(1);
                }
                if (_dailyCount >= FREE_DAILY_LIMIT)
                    return (false, $"Daily limit reached ({FREE_DAILY_LIMIT} messages/day). Upgrade to VIP for unlimited chat.");
            }

            try
            {
                var payload = JsonConvert.SerializeObject(new
                {
                    room_id  = roomId,
                    user_id  = SupabaseAuthService.UserId,
                    username = SupabaseAuthService.DisplayName,
                    content,
                });
                var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/rest/v1/chat_messages");
                req.Headers.Add("apikey", AnonKey);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                var resp = await Http.SendAsync(req);
                if (!resp.IsSuccessStatusCode)
                {
                    string err = await resp.Content.ReadAsStringAsync();
                    return (false, $"Send failed: {err}");
                }

                if (SupabaseAuthService.Plan != "vip")
                    _dailyCount++;

                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, $"Connection error: {ex.Message}");
            }
        }

        // ── Banned words ───────────────────────────────────────────────────────

        private static async Task<HashSet<string>> GetBannedWordsAsync()
        {
            if (_bannedWords != null) return _bannedWords;
            try
            {
                var req = Get($"{Url}/rest/v1/chat_banned_words?select=word&limit=200");
                string body = await SendAsync(req);
                var arr = JArray.Parse(body);
                _bannedWords = new HashSet<string>(
                    arr.Select(t => t["word"]!.Value<string>()!.ToLower()),
                    StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                _bannedWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            return _bannedWords;
        }

        // ── Helpers ────────────────────────────────────────────────────────────

        private static HttpRequestMessage Get(string url)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("apikey", AnonKey);
            if (!string.IsNullOrEmpty(Token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            return req;
        }

        private static async Task<string> SendAsync(HttpRequestMessage req)
        {
            var resp = await Http.SendAsync(req);
            return await resp.Content.ReadAsStringAsync();
        }

        private static string MakeCode()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var rng = new Random();
            return new string(Enumerable.Range(0, 6)
                .Select(_ => chars[rng.Next(chars.Length)]).ToArray());
        }
    }
}
