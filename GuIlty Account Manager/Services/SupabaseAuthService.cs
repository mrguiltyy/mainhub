using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Services
{
    public static class SupabaseAuthService
    {
        // ── Fill these in with your Supabase project values ────────────────────
        private const string SupabaseUrl     = "https://wrmtqgazqohzjitnemsn.supabase.co";
        private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6IndybXRxZ2F6cW9oemppdG5lbXNuIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NzkzNzY3NzAsImV4cCI6MjA5NDk1Mjc3MH0.C6hsmoFYs3jpvGkOzCzdyuld39ittBac-NzYeU_Siss";
        // ───────────────────────────────────────────────────────────────────────

        private const string AppVersion = "1.0.0";
        private const string AppUrl     = "https://guiltyhub.lol/api/app/log-login";

        private static readonly string SessionFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GuIltyAccountManager", "session.dat");

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        // ── Public state ───────────────────────────────────────────────────────
        public static bool   IsLoggedIn   { get; private set; }
        public static bool   IsGuest      { get; private set; }
        public static string UserId       { get; private set; } = "";
        public static string Email        { get; private set; } = "";
        public static string DisplayName  { get; private set; } = "Guest";
        public static string Plan         { get; private set; } = "free";

        // ── Internal access for other services ────────────────────────────────
        internal static string Url        => SupabaseUrl;
        internal static string AnonKey    => SupabaseAnonKey;
        internal static string AccessToken { get; private set; } = "";

        // ── Session restore ────────────────────────────────────────────────────
        public static async Task<bool> TryRestoreSessionAsync()
        {
            try
            {
                if (!File.Exists(SessionFile)) return false;
                string enc  = File.ReadAllText(SessionFile);
                string json = EncryptionService.Decrypt(enc);
                if (string.IsNullOrEmpty(json)) return false;

                var s = JsonConvert.DeserializeObject<SessionData>(json);
                if (s == null || string.IsNullOrEmpty(s.RefreshToken)) return false;

                // Try refreshing — access tokens expire in 1 hour
                var refreshed = await RefreshTokenAsync(s.RefreshToken);
                if (refreshed == null) return false;

                ApplySession(refreshed);
                await LoadProfileAsync();
                return true;
            }
            catch { return false; }
        }

        // ── Login ──────────────────────────────────────────────────────────────
        public static async Task<(bool Ok, string? Error)> LoginAsync(string email, string password)
        {
            try
            {
                var payload = JsonConvert.SerializeObject(new { email, password });
                var resp    = await Post($"{SupabaseUrl}/auth/v1/token?grant_type=password", payload);
                var json    = JObject.Parse(resp);

                if (json["error"] != null)
                    return (false, json["error_description"]?.Value<string>() ?? "Login failed.");

                ApplySession(json);
                SaveSession(json);
                await LoadProfileAsync();
                _ = LogLoginAsync(true);
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, $"Connection error: {ex.Message}");
            }
        }

        // ── Register ───────────────────────────────────────────────────────────
        public static async Task<(bool Ok, string? Error)> RegisterAsync(
            string email, string password, string displayName)
        {
            try
            {
                var payload = JsonConvert.SerializeObject(new
                {
                    email,
                    password,
                    data = new { display_name = displayName, username = email.Split('@')[0] }
                });
                var resp = await Post($"{SupabaseUrl}/auth/v1/signup", payload);
                var json = JObject.Parse(resp);

                if (json["error"] != null)
                    return (false, json["error_description"]?.Value<string>() ?? "Registration failed.");

                // Supabase may require email confirmation — check if we have a session
                if (json["access_token"] != null)
                {
                    ApplySession(json);
                    SaveSession(json);
                    await LoadProfileAsync();
                    _ = LogLoginAsync(true);
                    return (true, null);
                }

                // Email confirmation required
                return (true, "confirm_email");
            }
            catch (Exception ex)
            {
                return (false, $"Connection error: {ex.Message}");
            }
        }

        // ── Guest mode ─────────────────────────────────────────────────────────
        public static void SetGuestMode()
        {
            IsLoggedIn  = false;
            IsGuest     = true;
            UserId      = "";
            Email       = "";
            DisplayName = "Guest";
            Plan        = "free";
        }

        // ── Sign out ───────────────────────────────────────────────────────────
        public static async Task SignOutAsync()
        {
            try
            {
                var s = LoadSessionData();
                if (s?.AccessToken != null)
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{SupabaseUrl}/auth/v1/logout");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AccessToken);
                    req.Headers.Add("apikey", SupabaseAnonKey);
                    await Http.SendAsync(req);
                }
            }
            catch { }
            finally
            {
                ClearSession();
            }
        }

        // ── Profile ────────────────────────────────────────────────────────────
        public static string Username { get; private set; } = "";

        public static async Task LoadProfileAsync()
        {
            if (!IsLoggedIn || string.IsNullOrEmpty(UserId)) return;
            try
            {
                var s = LoadSessionData();
                if (s?.AccessToken == null) return;

                var req = new HttpRequestMessage(HttpMethod.Get,
                    $"{SupabaseUrl}/rest/v1/profiles?id=eq.{UserId}&select=plan,display_name,username,warning_count");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AccessToken);
                req.Headers.Add("apikey", SupabaseAnonKey);

                var resp = await Http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();
                var arr = JArray.Parse(body);
                if (arr.Count > 0)
                {
                    Plan        = arr[0]["plan"]?.Value<string>()         ?? "free";
                    DisplayName = arr[0]["display_name"]?.Value<string>() ?? DisplayName;
                    Username    = arr[0]["username"]?.Value<string>()     ?? "";
                }

                // VIP users must pass HWID check before being granted full access
                if (Plan == "vip")
                    await VerifyHwidAsync();
            }
            catch { }
        }

        // ── HWID verification (VIP only) ───────────────────────────────────────
        /// <summary>
        /// Calls the verify_and_bind_hardware RPC.
        /// Returns (true, null) on success/bind, (false, message) on mismatch.
        /// </summary>
        public static async Task<(bool Ok, string? Error)> VerifyHwidAsync()
        {
            try
            {
                string hwid = HwidService.Get();
                var s = LoadSessionData();
                if (s?.AccessToken == null) return (false, "No session");

                var payload = JsonConvert.SerializeObject(new { p_hwid = hwid });
                var req = new HttpRequestMessage(HttpMethod.Post,
                    $"{SupabaseUrl}/rest/v1/rpc/verify_and_bind_hardware");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AccessToken);
                req.Headers.Add("apikey", SupabaseAnonKey);
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                var resp = await Http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();
                var json = JObject.Parse(body);

                if (json["error"] != null)
                    return (false, json["error"]?.Value<string>() ?? "HWID check failed.");

                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, $"HWID error: {ex.Message}");
            }
        }

        // ── Resend confirmation email ──────────────────────────────────────────
        public static async Task<(bool Ok, string? Error)> ResendConfirmationEmailAsync(string email)
        {
            try
            {
                var payload = JsonConvert.SerializeObject(new { type = "signup", email });
                var resp    = await Post($"{SupabaseUrl}/auth/v1/resend", payload);
                var json    = JObject.Parse(resp);

                if (json["error"] != null)
                    return (false, json["error_description"]?.Value<string>() ?? "Could not resend email.");

                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, $"Connection error: {ex.Message}");
            }
        }

        // ── Password reset email ───────────────────────────────────────────────
        public static async Task<(bool Ok, string? Error)> SendPasswordResetAsync(string email)
        {
            try
            {
                var payload = JsonConvert.SerializeObject(new
                {
                    email,
                    redirect_to = "https://guiltyhub.lol/auth/reset-password"
                });
                var resp = await Post($"{SupabaseUrl}/auth/v1/recover", payload);
                var json = JObject.Parse(resp);

                if (json["error"] != null)
                    return (false, json["error_description"]?.Value<string>() ?? "Could not send reset email.");

                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, $"Connection error: {ex.Message}");
            }
        }

        // ── VIP key redemption ─────────────────────────────────────────────────
        public static async Task<(bool Ok, string? Error)> RedeemVipKeyAsync(string key)
        {
            try
            {
                var s = LoadSessionData();
                if (s?.AccessToken == null) return (false, "Not logged in.");

                var payload = JsonConvert.SerializeObject(new { p_key = key.Trim().ToUpperInvariant() });
                var req = new HttpRequestMessage(HttpMethod.Post,
                    $"{SupabaseUrl}/rest/v1/rpc/redeem_vip_key");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AccessToken);
                req.Headers.Add("apikey", SupabaseAnonKey);
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                var resp = await Http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();
                var json = JObject.Parse(body);

                if (json["error"] != null)
                    return (false, json["error"]?.Value<string>() ?? "Key redemption failed.");

                // Reload profile so Plan updates to "vip"
                await LoadProfileAsync();
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, $"Connection error: {ex.Message}");
            }
        }

        // ── Internals ──────────────────────────────────────────────────────────

        private static async Task<JObject?> RefreshTokenAsync(string refreshToken)
        {
            try
            {
                var payload = JsonConvert.SerializeObject(new { refresh_token = refreshToken });
                var resp    = await Post($"{SupabaseUrl}/auth/v1/token?grant_type=refresh_token", payload);
                var json    = JObject.Parse(resp);
                if (json["error"] != null) return null;
                SaveSession(json);
                return json;
            }
            catch { return null; }
        }

        private static void ApplySession(JObject json)
        {
            IsLoggedIn   = true;
            IsGuest      = false;
            UserId       = json["user"]?["id"]?.Value<string>()    ?? "";
            Email        = json["user"]?["email"]?.Value<string>()  ?? "";
            DisplayName  = json["user"]?["user_metadata"]?["display_name"]?.Value<string>()
                        ?? Email.Split('@')[0];
            AccessToken  = json["access_token"]?.Value<string>()   ?? "";
        }

        private static async Task<string> Post(string url, string jsonBody)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("apikey", SupabaseAnonKey);
            req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            var resp = await Http.SendAsync(req);
            return await resp.Content.ReadAsStringAsync();
        }

        private static void SaveSession(JObject json)
        {
            try
            {
                var data = new SessionData
                {
                    AccessToken  = json["access_token"]?.Value<string>()  ?? "",
                    RefreshToken = json["refresh_token"]?.Value<string>()  ?? "",
                    UserId       = json["user"]?["id"]?.Value<string>()    ?? ""
                };
                string enc = EncryptionService.Encrypt(JsonConvert.SerializeObject(data));
                Directory.CreateDirectory(Path.GetDirectoryName(SessionFile)!);
                File.WriteAllText(SessionFile, enc);
            }
            catch { }
        }

        private static SessionData? LoadSessionData()
        {
            try
            {
                if (!File.Exists(SessionFile)) return null;
                string enc = File.ReadAllText(SessionFile);
                string json = EncryptionService.Decrypt(enc);
                return string.IsNullOrEmpty(json)
                    ? null
                    : JsonConvert.DeserializeObject<SessionData>(json);
            }
            catch { return null; }
        }

        private static void ClearSession()
        {
            IsLoggedIn   = false;
            IsGuest      = false;
            UserId       = "";
            Email        = "";
            DisplayName  = "Guest";
            Plan         = "free";
            AccessToken  = "";
            try { if (File.Exists(SessionFile)) File.Delete(SessionFile); } catch { }
        }

        private static async Task LogLoginAsync(bool success)
        {
            try
            {
                var payload = JsonConvert.SerializeObject(new
                {
                    client_name = $"GuIlty Account Manager v{AppVersion}",
                    device_type = "desktop",
                    success
                });
                var req = new HttpRequestMessage(HttpMethod.Post, AppUrl);
                var s   = LoadSessionData();
                if (s?.AccessToken != null)
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AccessToken);
                req.Headers.Add("apikey", SupabaseAnonKey);
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                await Http.SendAsync(req);
            }
            catch { }
        }

        private class SessionData
        {
            public string AccessToken  { get; set; } = "";
            public string RefreshToken { get; set; } = "";
            public string UserId       { get; set; } = "";
        }
    }
}
