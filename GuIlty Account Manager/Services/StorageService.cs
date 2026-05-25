using System;
using System.Collections.Generic;
using System.IO;
using GuIltyAccountManager.Models;
using Newtonsoft.Json;

namespace GuIltyAccountManager.Services
{
    public static class StorageService
    {
        private static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GuIltyAccountManager");

        private static readonly string AccountsFile      = Path.Combine(DataDir, "accounts.json");
        private static readonly string SettingsFile      = Path.Combine(DataDir, "settings.json");
        private static readonly string SavedServersFile  = Path.Combine(DataDir, "servers.json");

        // Set after successful password unlock; null = no password protection active
        public static byte[]? ActiveKey { get; set; }

        static StorageService() => Directory.CreateDirectory(DataDir);

        // ── Accounts ────────────────────────────────────────────────────────

        public static List<RobloxAccount> LoadAccounts()
        {
            if (!File.Exists(AccountsFile)) return new();
            try
            {
                string raw = File.ReadAllText(AccountsFile);

                if (ActiveKey != null)
                {
                    string? json = PasswordCryptoService.Decrypt(raw, ActiveKey);
                    if (json == null) throw new InvalidOperationException("Decryption failed — wrong key.");
                    return JsonConvert.DeserializeObject<List<RobloxAccount>>(json) ?? new();
                }

                return JsonConvert.DeserializeObject<List<RobloxAccount>>(raw) ?? new();
            }
            catch { return new(); }
        }

        public static void SaveAccounts(List<RobloxAccount> accounts)
        {
            string json = JsonConvert.SerializeObject(accounts, Formatting.Indented);

            if (ActiveKey != null)
                File.WriteAllText(AccountsFile, PasswordCryptoService.Encrypt(json, ActiveKey));
            else
                File.WriteAllText(AccountsFile, json);
        }

        // Re-encrypt existing accounts file with a new key (or decrypt to plain if newKey is null)
        public static void ReEncryptAccounts(byte[]? oldKey, byte[]? newKey)
        {
            if (!File.Exists(AccountsFile)) return;

            string raw = File.ReadAllText(AccountsFile);
            string json;

            if (oldKey != null)
            {
                string? decrypted = PasswordCryptoService.Decrypt(raw, oldKey);
                if (decrypted == null) throw new InvalidOperationException("Could not decrypt with old key.");
                json = decrypted;
            }
            else
            {
                json = raw; // was plaintext
            }

            if (newKey != null)
                File.WriteAllText(AccountsFile, PasswordCryptoService.Encrypt(json, newKey));
            else
                File.WriteAllText(AccountsFile, json);
        }

        // Wipe accounts file and clear password settings — used by forgot-password reset
        public static void WipeAllData(Models.AppSettings settings)
        {
            if (File.Exists(AccountsFile)) File.Delete(AccountsFile);
            settings.PasswordEnabled  = false;
            settings.PasswordSalt     = "";
            settings.PasswordVerifier = "";
            SaveSettings(settings);
        }

        // ── Saved Servers ───────────────────────────────────────────────────

        public static List<Models.SavedServer> LoadSavedServers()
        {
            if (!File.Exists(SavedServersFile)) return new();
            try
            {
                string json = File.ReadAllText(SavedServersFile);
                return JsonConvert.DeserializeObject<List<Models.SavedServer>>(json) ?? new();
            }
            catch { return new(); }
        }

        public static void SaveSavedServers(List<Models.SavedServer> servers)
        {
            string json = JsonConvert.SerializeObject(servers, Formatting.Indented);
            File.WriteAllText(SavedServersFile, json);
        }

        // ── Settings ────────────────────────────────────────────────────────

        public static AppSettings LoadSettings()
        {
            if (!File.Exists(SettingsFile)) return new();
            try
            {
                string json = File.ReadAllText(SettingsFile);
                return JsonConvert.DeserializeObject<AppSettings>(json) ?? new();
            }
            catch { return new(); }
        }

        public static void SaveSettings(AppSettings settings)
        {
            string json = JsonConvert.SerializeObject(settings, Formatting.Indented);
            File.WriteAllText(SettingsFile, json);
        }
    }
}
