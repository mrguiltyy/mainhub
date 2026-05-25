using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Services
{
    public class AnnouncementInfo
    {
        public string Message { get; set; } = "";
        public string Type    { get; set; } = "info"; // info | warning | danger | success
    }

    public static class AnnouncementService
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

        public static async Task<AnnouncementInfo?> GetActiveAsync()
        {
            try
            {
                var url = $"{SupabaseAuthService.Url}/rest/v1/app_announcements" +
                          "?is_active=eq.true&select=message,type&order=created_at.desc&limit=1";

                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Add("apikey", SupabaseAuthService.AnonKey);
                if (!string.IsNullOrEmpty(SupabaseAuthService.AccessToken))
                    req.Headers.Authorization =
                        new AuthenticationHeaderValue("Bearer", SupabaseAuthService.AccessToken);

                var resp = await Http.SendAsync(req);
                var body = await resp.Content.ReadAsStringAsync();
                var arr  = JArray.Parse(body);

                if (arr.Count == 0) return null;

                return new AnnouncementInfo
                {
                    Message = arr[0]["message"]?.Value<string>() ?? "",
                    Type    = arr[0]["type"]?.Value<string>()    ?? "info",
                };
            }
            catch { return null; }
        }
    }
}
