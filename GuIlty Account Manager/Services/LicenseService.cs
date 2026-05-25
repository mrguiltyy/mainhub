using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using GuIltyAccountManager.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Services
{
    // Validates GuIlty Account Manager pro license keys.
    //
    // API contract (implement at ApiUrl):
    //   GET /api/license/validate?key=GUILTY-XXXX
    //   200 OK  → { "valid": true,  "plan": "pro" }
    //   200 OK  → { "valid": false, "error": "Key not found." }
    public static class LicenseService
    {
        private const string ApiUrl  = "https://guiltyhub.lol/api/license/validate";
        private const int    CacheDays = 30; // offline grace period

        private static readonly string CacheFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GuIltyAccountManager", "license.cache");

        public static bool   IsPro { get; private set; }
        public static string Plan  { get; private set; } = "free";

        // Call once on startup with the saved key (may be null/empty for free users).
        public static async Task InitAsync(string? key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                IsPro = false;
                Plan  = "free";
                return;
            }

            var cached = TryLoadCache(key);
            if (cached != null)
            {
                IsPro = cached.IsPro;
                Plan  = cached.Plan;
                // Refresh silently in background if cache is aging
                if (cached.CachedAt < DateTime.UtcNow.AddDays(-7))
                    _ = RefreshAsync(key);
                return;
            }

            // No valid cache — try online now
            await RefreshAsync(key);
        }

        // Explicitly validate a key (called from the "Activate" dialog).
        // Returns (valid, plan, errorMessage).
        public static async Task<(bool Valid, string Plan, string? Error)> ValidateAsync(string key)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                var resp = await http.GetAsync(
                    $"{ApiUrl}?key={Uri.EscapeDataString(key.Trim())}");
                string body = await resp.Content.ReadAsStringAsync();
                var json    = JObject.Parse(body);

                bool   valid = json["valid"]?.Value<bool>()   ?? false;
                string plan  = json["plan"]?.Value<string>()  ?? "free";
                string? err  = json["error"]?.Value<string>();

                if (valid)
                {
                    IsPro = plan != "free";
                    Plan  = plan;
                    SaveCache(key.Trim(), plan);
                }

                return (valid, plan, err);
            }
            catch (Exception ex)
            {
                // Network error — check if we have a stale cache to fall back on
                var stale = TryLoadCache(key, ignoreTtl: true);
                if (stale != null)
                {
                    IsPro = stale.IsPro;
                    Plan  = stale.Plan;
                    return (stale.IsPro, stale.Plan, "Offline — using cached activation.");
                }
                return (false, "free", $"Could not reach license server: {ex.Message}");
            }
        }

        public static void Deactivate()
        {
            IsPro = false;
            Plan  = "free";
            try { if (File.Exists(CacheFile)) File.Delete(CacheFile); } catch { }
        }

        // ── internals ──────────────────────────────────────────────────────────

        private static async Task RefreshAsync(string key)
        {
            var (valid, plan, _) = await ValidateAsync(key);
            IsPro = valid && plan != "free";
            Plan  = plan;
        }

        private static CacheEntry? TryLoadCache(string key, bool ignoreTtl = false)
        {
            try
            {
                if (!File.Exists(CacheFile)) return null;
                string enc = File.ReadAllText(CacheFile);
                string json = EncryptionService.Decrypt(enc);
                if (string.IsNullOrEmpty(json)) return null;
                var e = JsonConvert.DeserializeObject<CacheEntry>(json);
                if (e == null || e.Key != key.Trim()) return null;
                if (!ignoreTtl && e.ExpiresAt < DateTime.UtcNow) return null;
                return e;
            }
            catch { return null; }
        }

        private static void SaveCache(string key, string plan)
        {
            try
            {
                var e = new CacheEntry
                {
                    Key       = key,
                    Plan      = plan,
                    IsPro     = plan != "free",
                    CachedAt  = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddDays(CacheDays)
                };
                string json = JsonConvert.SerializeObject(e);
                File.WriteAllText(CacheFile, EncryptionService.Encrypt(json));
            }
            catch { }
        }

        private class CacheEntry
        {
            public string   Key       { get; set; } = "";
            public string   Plan      { get; set; } = "free";
            public bool     IsPro     { get; set; }
            public DateTime CachedAt  { get; set; }
            public DateTime ExpiresAt { get; set; }
        }
    }
}
