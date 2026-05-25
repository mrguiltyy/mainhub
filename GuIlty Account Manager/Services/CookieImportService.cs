using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Services
{
    public static class CookieImportService
    {
        public static bool TryImportFromChrome(out string cookie, out string errorMessage)
        {
            cookie       = "";
            errorMessage = "";

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roots = new[]
            {
                Path.Combine(local, "Google", "Chrome",      "User Data"),
                Path.Combine(local, "Google", "Chrome Beta", "User Data"),
                Path.Combine(local, "Google", "Chrome SxS",  "User Data"),
                Path.Combine(local, "Google", "Chrome Dev",  "User Data"),
            };

            var lastError = new List<string>();

            foreach (string root in roots)
            {
                if (!Directory.Exists(root)) continue;

                string localState = Path.Combine(root, "Local State");
                if (!File.Exists(localState)) continue;

                byte[] aesKey;
                try
                {
                    string json    = File.ReadAllText(localState);
                    string? b64Key = JObject.Parse(json)?["os_crypt"]?["encrypted_key"]?.Value<string>();
                    if (b64Key == null)
                    {
                        lastError.Add($"{root}: os_crypt.encrypted_key not found in Local State.");
                        continue;
                    }
                    byte[] encKey = Convert.FromBase64String(b64Key);
                    aesKey = ProtectedData.Unprotect(
                        encKey[5..], null, DataProtectionScope.CurrentUser);
                }
                catch (Exception ex)
                {
                    lastError.Add($"{root}: failed to read/decrypt master key — {ex.Message}");
                    continue;
                }

                var profiles = new List<string> { "Default" };
                for (int i = 1; i <= 10; i++) profiles.Add($"Profile {i}");

                foreach (string profile in profiles)
                {
                    var cookiePaths = new[]
                    {
                        Path.Combine(root, profile, "Network", "Cookies"),
                        Path.Combine(root, profile, "Cookies"),
                    };

                    foreach (string dbPath in cookiePaths)
                    {
                        if (!File.Exists(dbPath)) continue;

                        string tmp = Path.GetTempFileName();
                        try
                        {
                            File.Copy(dbPath, tmp, overwrite: true);

                            string? found;
                            string? dbError;
                            if (TryReadFromDb(tmp, aesKey, out found, out dbError))
                            {
                                cookie = found!;
                                return true;
                            }
                            if (dbError != null)
                                lastError.Add($"{root}/{profile}: {dbError}");
                        }
                        catch (Exception ex)
                        {
                            lastError.Add($"Could not copy {dbPath}: {ex.Message}");
                        }
                        finally
                        {
                            try { File.Delete(tmp); } catch { }
                        }
                    }
                }
            }

            errorMessage = lastError.Count == 0
                ? "No Chrome installation found.\nChrome must be installed and you must be logged into Roblox in Chrome."
                : string.Join("\n", lastError);

            return false;
        }

        // Returns the first decryptable cookie — used by TryImportFromChrome.
        private static bool TryReadFromDb(
            string dbPath, byte[] aesKey,
            out string? cookie, out string? error)
        {
            var all = ReadAllCookiesFromDb(dbPath, aesKey, out error);
            cookie = all.Count > 0 ? all[0] : null;
            return cookie != null;
        }

        // Returns ALL .ROBLOSECURITY cookies in a Chromium cookie database.
        // One row per logged-in Roblox account session.
        private static List<string> ReadAllCookiesFromDb(
            string dbPath, byte[] aesKey, out string? error, bool readOnly = false)
        {
            error = null;
            var results = new List<string>();
            try
            {
                // Immutable=True lets SQLite read WAL-mode databases while another process
                // holds the write lock (e.g. a running browser). Safe for read-only use.
                string connStr = readOnly
                    ? $"Data Source={dbPath};Mode=ReadOnly;Immutable=True"
                    : $"Data Source={dbPath};Mode=ReadOnly";
                using var conn = new SqliteConnection(connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                // No LIMIT — every .ROBLOSECURITY row is a separate account session
                cmd.CommandText =
                    "SELECT encrypted_value FROM cookies " +
                    "WHERE host_key='.roblox.com' AND name='.ROBLOSECURITY'";

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    if (reader.IsDBNull(0)) continue;
                    byte[] enc = (byte[])reader.GetValue(0);
                    if (enc.Length < 3) continue;

                    // Chrome 127+ App-Bound Encryption — skip, can't decrypt externally
                    if (enc[0] == 'v' && enc[1] == '2' && enc[2] == '0')
                    {
                        error = "v20"; // signal to caller that v20 was encountered
                        continue;
                    }

                    // Standard AES-256-GCM: "v10" | 12-byte nonce | ciphertext | 16-byte tag
                    if (enc[0] == 'v' && enc[1] == '1' && enc[2] == '0')
                    {
                        if (enc.Length < 3 + 12 + 16) continue;
                        try
                        {
                            byte[] nonce      = enc[3..15];
                            byte[] tag        = enc[^16..];
                            byte[] ciphertext = enc[15..^16];
                            byte[] plaintext  = new byte[ciphertext.Length];

                            using var aes = new AesGcm(aesKey, 16);
                            aes.Decrypt(nonce, ciphertext, tag, plaintext);

                            // Trim null bytes that sometimes appear at the end of the plaintext buffer
                            string val = Encoding.UTF8.GetString(plaintext).TrimEnd('\0').Trim();
                            if (!string.IsNullOrEmpty(val))
                                results.Add(val);
                        }
                        catch { /* auth-tag mismatch or bad key — skip row */ }
                        continue;
                    }

                    // No encryption prefix — some older/custom Chromium builds store plaintext
                    string plain = Encoding.UTF8.GetString(enc).TrimEnd('\0').Trim();
                    if (!string.IsNullOrEmpty(plain))
                        results.Add(plain);
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            return results;
        }

        // Backwards-compatible overload so existing callers still compile.
        public static bool TryImportFromChrome(out string cookie)
            => TryImportFromChrome(out cookie, out _);

        // ── Full PC scan ──────────────────────────────────────────────────────

        public static List<(string Browser, string Profile, string Cookie)> ScanAllCookies()
        {
            var results = new List<(string, string, string)>();
            var seen    = new HashSet<string>();

            string local   = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            // ── Chromium-based browsers ───────────────────────────────────────
            var chromiumBrowsers = new[]
            {
                ("Chrome",    Path.Combine(local,   "Google",         "Chrome",           "User Data")),
                ("Chrome β",  Path.Combine(local,   "Google",         "Chrome Beta",      "User Data")),
                ("Canary",    Path.Combine(local,   "Google",         "Chrome SxS",       "User Data")),
                ("Edge",      Path.Combine(local,   "Microsoft",      "Edge",             "User Data")),
                ("Brave",     Path.Combine(local,   "BraveSoftware",  "Brave-Browser",    "User Data")),
                ("Opera",     Path.Combine(appdata, "Opera Software", "Opera Stable"                )),
                ("Opera GX",  Path.Combine(appdata, "Opera Software", "Opera GX Stable"            )),
                ("Vivaldi",   Path.Combine(local,   "Vivaldi",        "User Data"                  )),
                ("Yandex",    Path.Combine(local,   "Yandex",         "YandexBrowser",    "User Data")),
            };

            foreach (var (browser, root) in chromiumBrowsers)
            {
                if (!Directory.Exists(root)) continue;

                string localState = Path.Combine(root, "Local State");
                if (!File.Exists(localState)) continue;

                byte[] aesKey;
                try
                {
                    string json   = File.ReadAllText(localState);
                    string? b64   = JObject.Parse(json)?["os_crypt"]?["encrypted_key"]?.Value<string>();
                    if (b64 == null) continue;
                    byte[] encKey = Convert.FromBase64String(b64);
                    aesKey = ProtectedData.Unprotect(encKey[5..], null, DataProtectionScope.CurrentUser);
                }
                catch { continue; }

                var profileNames = new List<string> { "Default" };
                for (int i = 1; i <= 20; i++) profileNames.Add($"Profile {i}");

                foreach (string profileName in profileNames)
                {
                    // Try Network\Cookies first (Chrome 96+), then root Cookies
                    var cookiePaths = new[]
                    {
                        Path.Combine(root, profileName, "Network", "Cookies"),
                        Path.Combine(root, profileName, "Cookies"),
                    };

                    string? foundDb = null;
                    foreach (string p in cookiePaths)
                    { if (File.Exists(p)) { foundDb = p; break; } }
                    if (foundDb == null) continue;

                    // Try direct read-only access first — SQLite WAL mode supports concurrent
                    // readers even while the browser is open, so we get the latest cookie data
                    // (including new logins still in the WAL) without needing to copy files.
                    // Fall back to a file copy if direct access is denied.
                    List<string> cookies;
                    bool directOk = false;
                    try
                    {
                        cookies   = ReadAllCookiesFromDb(foundDb, aesKey, out _, readOnly: true);
                        directOk  = true;
                    }
                    catch { cookies = new List<string>(); }

                    if (!directOk || cookies.Count == 0)
                    {
                        // Fallback: copy main DB + WAL/SHM then read from the copy
                        string tmp = Path.GetTempFileName();
                        try
                        {
                            File.Copy(foundDb, tmp, overwrite: true);
                            foreach (string ext in new[] { "-wal", "-shm" })
                            {
                                string side = foundDb + ext;
                                if (File.Exists(side))
                                    try { File.Copy(side, tmp + ext, overwrite: true); } catch { }
                            }
                            cookies = ReadAllCookiesFromDb(tmp, aesKey, out _);
                        }
                        catch { cookies = new List<string>(); }
                        finally
                        {
                            try { File.Delete(tmp); } catch { }
                            foreach (string ext in new[] { "-wal", "-shm" })
                                try { File.Delete(tmp + ext); } catch { }
                        }
                    }

                    foreach (string c in cookies)
                        if (seen.Add(c))
                            results.Add((browser, profileName, c));
                }
            }

            // ── Firefox: plaintext cookies in moz_cookies ─────────────────────
            string ffBase = Path.Combine(appdata, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(ffBase))
            {
                foreach (string profileDir in Directory.GetDirectories(ffBase))
                {
                    string dbPath = Path.Combine(profileDir, "cookies.sqlite");
                    if (!File.Exists(dbPath)) continue;

                    string tmp = Path.GetTempFileName();
                    try
                    {
                        File.Copy(dbPath, tmp, overwrite: true);
                        foreach (string ext in new[] { "-wal", "-shm" })
                        {
                            string side = dbPath + ext;
                            if (File.Exists(side))
                                try { File.Copy(side, tmp + ext, overwrite: true); } catch { }
                        }

                        using var conn = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly");
                        conn.Open();
                        using var cmd = conn.CreateCommand();
                        // No LIMIT — all accounts
                        cmd.CommandText =
                            "SELECT value FROM moz_cookies " +
                            "WHERE host='.roblox.com' AND name='.ROBLOSECURITY'";
                        using var reader = cmd.ExecuteReader();
                        while (reader.Read())
                        {
                            if (reader.IsDBNull(0)) continue;
                            string val = reader.GetString(0).TrimEnd('\0').Trim();
                            if (!string.IsNullOrEmpty(val) && seen.Add(val))
                                results.Add(("Firefox", Path.GetFileName(profileDir), val));
                        }
                    }
                    catch { }
                    finally
                    {
                        try { File.Delete(tmp); } catch { }
                        foreach (string ext in new[] { "-wal", "-shm" })
                            try { File.Delete(tmp + ext); } catch { }
                    }
                }
            }

            // ── Roblox Studio: registry cookie store ──────────────────────────
            ScanRobloxStudioRegistry(results, seen);

            return results;
        }

        // ── Saved browser credentials (Login Data) ────────────────────────────
        // Returns Roblox username+password pairs saved in any Chromium browser.
        // Passwords stored under v20 App-Bound Encryption (Chrome 127+) are skipped.
        public static List<(string Browser, string Profile, string Username, string Password)>
            ScanSavedCredentials()
        {
            var results = new List<(string, string, string, string)>();
            var seen    = new HashSet<string>(); // "browser:username" dedup

            string local   = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            var browsers = new[]
            {
                ("Chrome",   Path.Combine(local,   "Google",        "Chrome",        "User Data")),
                ("Chrome β", Path.Combine(local,   "Google",        "Chrome Beta",   "User Data")),
                ("Canary",   Path.Combine(local,   "Google",        "Chrome SxS",    "User Data")),
                ("Edge",     Path.Combine(local,   "Microsoft",     "Edge",          "User Data")),
                ("Brave",    Path.Combine(local,   "BraveSoftware", "Brave-Browser", "User Data")),
                ("Opera",    Path.Combine(appdata, "Opera Software","Opera Stable"             )),
                ("Opera GX", Path.Combine(appdata, "Opera Software","Opera GX Stable"         )),
                ("Vivaldi",  Path.Combine(local,   "Vivaldi",       "User Data"               )),
                ("Yandex",   Path.Combine(local,   "Yandex",        "YandexBrowser","User Data")),
            };

            foreach (var (browser, root) in browsers)
            {
                if (!Directory.Exists(root)) continue;

                string localState = Path.Combine(root, "Local State");
                if (!File.Exists(localState)) continue;

                byte[] aesKey;
                try
                {
                    string json = File.ReadAllText(localState);
                    string? b64 = JObject.Parse(json)?["os_crypt"]?["encrypted_key"]?.Value<string>();
                    if (b64 == null) continue;
                    byte[] encKey = Convert.FromBase64String(b64);
                    aesKey = ProtectedData.Unprotect(encKey[5..], null, DataProtectionScope.CurrentUser);
                }
                catch { continue; }

                var profileNames = new List<string> { "Default" };
                for (int i = 1; i <= 20; i++) profileNames.Add($"Profile {i}");

                foreach (string profileName in profileNames)
                {
                    string dbPath = Path.Combine(root, profileName, "Login Data");
                    if (!File.Exists(dbPath)) continue;

                    string tmp = Path.GetTempFileName();
                    try
                    {
                        File.Copy(dbPath, tmp, overwrite: true);

                        using var conn = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly");
                        conn.Open();
                        using var cmd = conn.CreateCommand();
                        cmd.CommandText =
                            "SELECT username_value, password_value FROM logins " +
                            "WHERE (origin_url LIKE '%roblox.com%' OR action_url LIKE '%roblox.com%') " +
                            "AND blacklisted_by_user = 0 AND username_value != ''";

                        using var reader = cmd.ExecuteReader();
                        while (reader.Read())
                        {
                            if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;
                            string username = reader.GetString(0).Trim();
                            if (string.IsNullOrEmpty(username)) continue;

                            byte[] enc = (byte[])reader.GetValue(1);
                            string? password = DecryptCredential(enc, aesKey);
                            if (string.IsNullOrEmpty(password)) continue;

                            string key = $"{browser}:{username.ToLowerInvariant()}";
                            if (seen.Add(key))
                                results.Add((browser, profileName, username, password));
                        }
                    }
                    catch { }
                    finally { try { File.Delete(tmp); } catch { } }
                }
            }

            return results;
        }

        // Decrypts a Chromium Login Data password_value — identical layout to cookies.
        private static string? DecryptCredential(byte[] enc, byte[] aesKey)
        {
            if (enc.Length < 3) return null;

            if (enc[0] == 'v' && enc[1] == '2' && enc[2] == '0')
                return null; // App-Bound Encryption — cannot decrypt externally

            if (enc[0] == 'v' && enc[1] == '1' && enc[2] == '0')
            {
                if (enc.Length < 3 + 12 + 16) return null;
                try
                {
                    byte[] nonce      = enc[3..15];
                    byte[] tag        = enc[^16..];
                    byte[] ciphertext = enc[15..^16];
                    byte[] plaintext  = new byte[ciphertext.Length];
                    using var aes = new AesGcm(aesKey, 16);
                    aes.Decrypt(nonce, ciphertext, tag, plaintext);
                    string val = Encoding.UTF8.GetString(plaintext).TrimEnd('\0').Trim();
                    return string.IsNullOrEmpty(val) ? null : val;
                }
                catch { return null; }
            }

            string plain = Encoding.UTF8.GetString(enc).TrimEnd('\0').Trim();
            return string.IsNullOrEmpty(plain) ? null : plain;
        }

        private static void ScanRobloxStudioRegistry(
            List<(string, string, string)> results, HashSet<string> seen)
        {
            // Roblox Studio stores session cookies in the registry under two known paths
            var regPaths = new[]
            {
                @"SOFTWARE\Roblox\RobloxStudioBrowser\roblox.com",
                @"SOFTWARE\Roblox\RobloxStudio\CookieStore\roblox.com",
            };

            foreach (string regPath in regPaths)
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(regPath);
                    if (key == null) continue;

                    foreach (string name in key.GetValueNames())
                    {
                        string? raw = key.GetValue(name) as string;
                        if (string.IsNullOrEmpty(raw)) continue;

                        // The value might be the full cookie string or just the token
                        string cookie = RobloxApiService.NormalizeCookie(raw);
                        if (cookie.Length > 50 && seen.Add(cookie))
                            results.Add(("Roblox Studio", name, cookie));
                    }
                }
                catch { }
            }
        }
    }
}
