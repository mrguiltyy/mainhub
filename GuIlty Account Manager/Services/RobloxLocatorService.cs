using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace GuIltyAccountManager.Services
{
    public static class RobloxLocatorService
    {
        private static string? _cachedPath;

        public static string GetPlayerExe()
        {
            if (_cachedPath != null && File.Exists(_cachedPath))
                return _cachedPath;

            _cachedPath = TryRegistry()
                ?? TryVersionsFolder()
                ?? throw new Exception(
                    "Could not find RobloxPlayerBeta.exe.\n\n" +
                    "Make sure Roblox is installed and try launching it once before using this app.");

            return _cachedPath;
        }

        // Strategy 1: registry URI handler roblox-player://
        // HKCU takes precedence over HKLM — always check it first so we get the
        // currently-installed version, not a stale HKLM/HKCR entry.
        private static string? TryRegistry()
        {
            // Check HKCU first (Roblox writes here on install/update)
            string? result = TryRegistryHive(
                Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Classes\roblox-player\shell\open\command"));

            // Fallback to HKCR (merged view, may lag behind HKCU)
            result ??= TryRegistryHive(
                Registry.ClassesRoot.OpenSubKey(@"roblox-player\shell\open\command"));

            return result;
        }

        private static string? TryRegistryHive(RegistryKey? key)
        {
            if (key == null) return null;
            try
            {
                string? cmd = key.GetValue(null)?.ToString();
                if (string.IsNullOrEmpty(cmd)) return null;

                // Value looks like: "C:\Users\...\RobloxPlayerBeta.exe" %1
                int start = cmd.IndexOf('"');
                int end   = cmd.IndexOf('"', start + 1);
                if (start >= 0 && end > start)
                {
                    string exe = cmd.Substring(start + 1, end - start - 1);
                    if (File.Exists(exe)) return exe;
                }

                // Unquoted fallback
                string plain = cmd.Split(' ')[0].Trim('"');
                if (File.Exists(plain)) return plain;
            }
            catch { }
            finally { key.Dispose(); }
            return null;
        }

        // Strategy 2: scan %LocalAppData%\Roblox\Versions\ for the newest folder
        // that contains RobloxPlayerBeta.exe
        private static string? TryVersionsFolder()
        {
            try
            {
                string versionsDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Roblox", "Versions");

                if (!Directory.Exists(versionsDir)) return null;

                var exe = Directory
                    .GetDirectories(versionsDir)
                    .Select(d => Path.Combine(d, "RobloxPlayerBeta.exe"))
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTime)
                    .FirstOrDefault();

                return exe;
            }
            catch { }

            return null;
        }
    }
}
