using System;
using System.Management;
using System.Security.Cryptography;
using System.Text;

namespace GuIltyAccountManager.Services
{
    /// <summary>
    /// Generates a permanent, unforgeable hardware fingerprint for VIP HWID locking.
    /// Combines Motherboard UUID + CPU ID + Primary Drive Serial, then SHA-256 hashes the result.
    /// </summary>
    public static class HwidService
    {
        private static string? _cachedHwid;

        /// <summary>Alias kept for compatibility with SupabaseAuthService calls.</summary>
        public static string Get() => GetHwid();

        public static string GetHwid()
        {
            if (_cachedHwid != null) return _cachedHwid;

            string mbUuid = QueryWmi("Win32_ComputerSystemProduct", "UUID");
            string cpuId  = QueryWmi("Win32_Processor",             "ProcessorId");
            string diskSn = QueryWmiDisk();

            // Normalize: uppercase, trim, remove dashes for consistency
            mbUuid = Normalize(mbUuid);
            cpuId  = Normalize(cpuId);
            diskSn = Normalize(diskSn);

            string raw = $"{mbUuid}|{cpuId}|{diskSn}";

            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
            _cachedHwid = Convert.ToHexString(hash).ToLowerInvariant();
            return _cachedHwid;
        }

        private static string QueryWmi(string wmiClass, string property)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher($"SELECT {property} FROM {wmiClass}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    string? val = obj[property]?.ToString();
                    if (!string.IsNullOrWhiteSpace(val)) return val;
                }
            }
            catch { /* WMI unavailable — use fallback */ }
            return "UNKNOWN";
        }

        private static string QueryWmiDisk()
        {
            try
            {
                // Query primary disk (Index 0) for serial number
                using var searcher = new ManagementObjectSearcher(
                    "SELECT Index, SerialNumber FROM Win32_DiskDrive WHERE Index = 0");
                foreach (ManagementObject obj in searcher.Get())
                {
                    string? sn = obj["SerialNumber"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(sn)) return sn;
                }
            }
            catch { }
            return "UNKNOWN_DISK";
        }

        private static string Normalize(string input)
            => input.ToUpperInvariant().Replace("-", "").Replace(" ", "").Trim();
    }
}
