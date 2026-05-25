using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Services
{
    public class UpdateInfo
    {
        public string Version     { get; set; } = "";
        public string Changelog   { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public bool   IsMandatory { get; set; }
    }

    public static class UpdaterService
    {
        // ── Configure these to match your GitHub repo ──────────────────────────
        private static readonly string GitHubOwner = "YOUR_GITHUB_USERNAME";
        private static readonly string GitHubRepo  = "guilty-account-manager";
        // ───────────────────────────────────────────────────────────────────────

        public const string CurrentVersion = "1.0.0";

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

        // Returns an UpdateInfo if a newer version exists, otherwise null.
        public static async Task<UpdateInfo?> CheckAsync()
        {
            try
            {
                // First check Supabase app_versions for mandatory update flag
                var supabaseInfo = await CheckSupabaseAsync();
                if (supabaseInfo != null) return supabaseInfo;

                // Fall back to GitHub Releases API
                return await CheckGitHubAsync();
            }
            catch { return null; }
        }

        // ── Auto-update toggle (persisted via AppSettings) ────────────────────
        public static bool AutoUpdateEnabled
        {
            get => StorageService.LoadSettings().AutoUpdate;
            set
            {
                var s = StorageService.LoadSettings();
                s.AutoUpdate = value;
                StorageService.SaveSettings(s);
            }
        }

        // ── Download and apply a new version ──────────────────────────────────
        /// <summary>
        /// Downloads the installer from <paramref name="downloadUrl"/> then:
        /// • If silent=true  → launches the installer silently and exits immediately.
        /// • If silent=false → shows the installer UI (user drives the flow) then exits.
        /// Supports .exe (Inno Setup / NSIS) and .msi installers.
        /// </summary>
        public static async Task ApplyUpdateAsync(
            string downloadUrl,
            bool   silent   = true,
            IProgress<double>? progress = null)
        {
            bool isMsi = downloadUrl.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);

            string ext      = isMsi ? ".msi" : ".exe";
            string tempFile = Path.Combine(Path.GetTempPath(), $"GuIltyAccountManager_update{ext}");

            // Download with progress
            using var resp = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();

            long total      = resp.Content.Headers.ContentLength ?? -1;
            long downloaded = 0;

            await using var stream = await resp.Content.ReadAsStreamAsync();
            await using var file   = File.Create(tempFile);

            var buf = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buf)) > 0)
            {
                await file.WriteAsync(buf.AsMemory(0, read));
                downloaded += read;
                if (total > 0) progress?.Report((double)downloaded / total);
            }

            // Build the launch command based on installer type and silent flag
            ProcessStartInfo psi;

            if (isMsi)
            {
                // msiexec /i installer.msi [/quiet /qn /norestart]
                string args = silent
                    ? $"/i \"{tempFile}\" /quiet /qn /norestart"
                    : $"/i \"{tempFile}\"";

                psi = new ProcessStartInfo("msiexec.exe", args)
                {
                    UseShellExecute = false,
                    CreateNoWindow  = silent
                };
            }
            else
            {
                // Inno Setup: /VERYSILENT /NORESTART
                // NSIS:       /S
                // We try Inno first; both behave acceptably with these flags.
                string args = silent
                    ? "/VERYSILENT /NORESTART /SUPPRESSMSGBOXES"
                    : "";   // no flags → normal wizard UI

                psi = new ProcessStartInfo(tempFile, args)
                {
                    UseShellExecute = true   // needed to trigger UAC prompt if required
                };
            }

            Process.Start(psi);

            // Exit so the installer can overwrite our files
            System.Windows.Application.Current.Dispatcher.Invoke(
                System.Windows.Application.Current.Shutdown);
        }

        // ── Internals ──────────────────────────────────────────────────────────

        private static async Task<UpdateInfo?> CheckSupabaseAsync()
        {
            try
            {
                string url = $"{GetSupabaseUrl()}/rest/v1/app_versions" +
                             "?select=version,changelog,download_url,is_mandatory,min_version" +
                             "&is_stable=eq.true&order=created_at.desc&limit=1";

                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Add("apikey", GetAnonKey());
                var resp = await Http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();
                var arr = JArray.Parse(body);
                if (arr.Count == 0) return null;

                var row = arr[0];
                string latest = row["version"]?.Value<string>() ?? "0.0.0";
                if (!IsNewer(latest, CurrentVersion)) return null;

                return new UpdateInfo
                {
                    Version     = latest,
                    Changelog   = row["changelog"]?.Value<string>()   ?? "",
                    DownloadUrl = row["download_url"]?.Value<string>() ?? "",
                    IsMandatory = row["is_mandatory"]?.Value<bool>()   ?? false
                };
            }
            catch { return null; }
        }

        private static async Task<UpdateInfo?> CheckGitHubAsync()
        {
            if (GitHubOwner == "YOUR_GITHUB_USERNAME") return null;
            try
            {
                Http.DefaultRequestHeaders.UserAgent.TryParseAdd("GuIltyAccountManager");
                string url   = $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases/latest";
                string body  = await Http.GetStringAsync(url);
                var json     = JObject.Parse(body);

                string tag    = (json["tag_name"]?.Value<string>() ?? "v0").TrimStart('v');
                if (!IsNewer(tag, CurrentVersion)) return null;

                string dlUrl = "";
                var assets = json["assets"] as JArray;
                if (assets != null)
                {
                    foreach (var a in assets)
                    {
                        string name = a["name"]?.Value<string>() ?? "";
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            dlUrl = a["browser_download_url"]?.Value<string>() ?? "";
                            break;
                        }
                    }
                }

                return new UpdateInfo
                {
                    Version     = tag,
                    Changelog   = json["body"]?.Value<string>() ?? "",
                    DownloadUrl = dlUrl
                };
            }
            catch { return null; }
        }

        // Returns true if candidate is strictly newer than current (semver comparison).
        public static bool IsNewer(string candidate, string current)
        {
            try
            {
                return new Version(candidate) > new Version(current);
            }
            catch { return false; }
        }

        // Read Supabase config from SupabaseAuthService via reflection to avoid duplication.
        // In practice both are in the same assembly so these are accessed directly.
        private static string GetSupabaseUrl()
        {
            var f = typeof(SupabaseAuthService).GetField(
                "SupabaseUrl",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            return f?.GetValue(null) as string ?? "";
        }

        private static string GetAnonKey()
        {
            var f = typeof(SupabaseAuthService).GetField(
                "SupabaseAnonKey",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            return f?.GetValue(null) as string ?? "";
        }
    }
}
