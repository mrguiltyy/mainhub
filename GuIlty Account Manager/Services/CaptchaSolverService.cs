using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Services
{
    public static class CaptchaSolverService
    {
        // FunCaptcha public key for the Roblox login page — constant across all accounts
        public const string RobloxFunCaptchaPublicKey = "A2A14B1D-1AF3-C791-9BBC-EE33CC7A0A6F";

        // Arkose Labs service URL required by some solvers
        private const string ArkoseServiceUrl = "https://client-api.arkoselabs.com";

        // Maps human-readable provider names to their 2captcha-compatible base URLs
        public static readonly Dictionary<string, string> ProviderUrls = new()
        {
            ["NoCaptcha AI"] = "https://api.nocaptchaai.com",
            ["2Captcha"]     = "https://2captcha.com",
        };

        /// <summary>
        /// Submits a FunCaptcha task and polls until solved (up to 2 minutes).
        /// Returns the solved token string, or null on failure.
        /// </summary>
        public static async Task<string?> SolveFunCaptchaAsync(
            string apiKey, string apiBaseUrl, string publicKey, string pageUrl)
        {
            if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiBaseUrl))
                return null;

            apiBaseUrl = apiBaseUrl.TrimEnd('/');

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.Add("User-Agent", "GuIltyAccountManager/1.0");

            // ── Submit task ────────────────────────────────────────────────
            var submitParams = new Dictionary<string, string>
            {
                ["key"]       = apiKey,
                ["method"]    = "funcaptcha",
                ["publickey"] = publicKey,
                ["surl"]      = ArkoseServiceUrl,
                ["pageurl"]   = pageUrl,
                ["json"]      = "1",
            };

            string taskId;
            try
            {
                var resp = await http.PostAsync(
                    $"{apiBaseUrl}/in.php",
                    new FormUrlEncodedContent(submitParams));
                string body = await resp.Content.ReadAsStringAsync();

                taskId = ParseTaskId(body);
                if (taskId == null!) return null;
            }
            catch
            {
                return null;
            }

            // ── Poll for result (max 24 × 5 s = 120 s) ────────────────────
            for (int attempt = 0; attempt < 24; attempt++)
            {
                await Task.Delay(5000);
                try
                {
                    var pollResp = await http.GetAsync(
                        $"{apiBaseUrl}/res.php" +
                        $"?key={Uri.EscapeDataString(apiKey)}" +
                        $"&action=get&id={Uri.EscapeDataString(taskId)}&json=1");

                    string pollBody = await pollResp.Content.ReadAsStringAsync();
                    string? token  = ParseResult(pollBody);

                    if (token == "NOT_READY") continue;
                    return token; // null on error, string on success
                }
                catch
                {
                    continue;
                }
            }

            return null; // timeout
        }

        private static string? ParseTaskId(string body)
        {
            body = body.Trim();
            try
            {
                var j = JObject.Parse(body);
                int status = j["status"]?.Value<int>() ?? 0;
                if (status != 1) return null;
                return j["request"]?.Value<string>();
            }
            catch
            {
                if (body.StartsWith("OK|", StringComparison.OrdinalIgnoreCase))
                    return body[3..];
                return null;
            }
        }

        private static string? ParseResult(string body)
        {
            body = body.Trim();
            try
            {
                var j = JObject.Parse(body);
                string? req = j["request"]?.Value<string>() ?? "";
                int status  = j["status"]?.Value<int>() ?? 0;

                if (req is "CAPCHA_NOT_READY" or "CAPTCHA_NOT_READY") return "NOT_READY";
                if (status == 1 && !string.IsNullOrEmpty(req)) return req;
                return null; // error
            }
            catch
            {
                if (body is "CAPCHA_NOT_READY" or "CAPTCHA_NOT_READY") return "NOT_READY";
                if (body.StartsWith("OK|", StringComparison.OrdinalIgnoreCase)) return body[3..];
                return null;
            }
        }
    }
}
