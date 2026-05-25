using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GuIltyAccountManager.Models;

namespace GuIltyAccountManager.Services
{
    public class WatchdogService
    {
        // account username → last known PID
        private readonly ConcurrentDictionary<string, int> _pidMap  = new();
        // account username → relaunch info
        private readonly ConcurrentDictionary<string, WatchEntry> _entries = new();

        private CancellationTokenSource? _cts;
        public  bool IsRunning => _cts != null;

        public event Action<string>? OnStatusUpdate;
        public event Action<string>? OnCrashDetected;

        private readonly RobloxApiService _api;

        public WatchdogService(RobloxApiService api) => _api = api;

        // ── Registration ────────────────────────────────────────────────────────

        // Call this BEFORE launching the account. Returns the set of existing PIDs
        // so TrackAfterLaunch can detect the new one.
        public HashSet<int> SnapshotPids() =>
            MultiInstanceService.GetRunningInstances()
                                .Select(p => p.Id)
                                .ToHashSet();

        // Call ~8-12 s AFTER launching an account.
        // Compares current PIDs against the pre-launch snapshot to find the new one.
        public void TrackAfterLaunch(RobloxAccount account, string cookie,
            long placeId, string? jobId, string? vipCode,
            HashSet<int> prelaunchPids)
        {
            var current = MultiInstanceService.GetRunningInstances()
                                              .Select(p => p.Id)
                                              .ToHashSet();
            int newPid = current.Except(prelaunchPids)
                                .Except(_pidMap.Values)
                                .FirstOrDefault();

            var entry = new WatchEntry
            {
                Account  = account,
                Cookie   = cookie,
                PlaceId  = placeId,
                JobId    = jobId,
                VipCode  = vipCode,
                Pid      = newPid
            };

            _entries[account.Username] = entry;
            if (newPid != 0)
                _pidMap[account.Username] = newPid;
        }

        // ── Watchdog loop ───────────────────────────────────────────────────────

        public void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            Task.Run(async () =>
            {
                var rng = new Random();
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(5000, token).ContinueWith(_ => { });
                    if (token.IsCancellationRequested) break;

                    foreach (var kv in _entries.ToList())
                    {
                        string      username = kv.Key;
                        WatchEntry  entry    = kv.Value;

                        bool alive = IsAlive(entry.Pid);
                        if (alive) continue;

                        OnCrashDetected?.Invoke(username);
                        OnStatusUpdate?.Invoke($"Watchdog: {username} crashed — relaunching…");

                        // Small random delay to stagger relaunches
                        await Task.Delay(rng.Next(1000, 3000), token)
                                  .ContinueWith(_ => { });

                        await RelaunchAsync(entry, token);
                    }
                }
            }, token);
        }

        public void Stop()
        {
            _cts?.Cancel();
            _cts = null;
        }

        public void Remove(string username)
        {
            _entries.TryRemove(username, out _);
            _pidMap.TryRemove(username, out _);
        }

        public void Clear()
        {
            _entries.Clear();
            _pidMap.Clear();
        }

        public IEnumerable<WatchEntry> GetEntries() => _entries.Values;

        // ── Helpers ─────────────────────────────────────────────────────────────

        private static bool IsAlive(int pid)
        {
            if (pid == 0) return false;
            try
            {
                var p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch { return false; }
        }

        private async Task RelaunchAsync(WatchEntry entry, CancellationToken token)
        {
            try
            {
                var preLaunch = SnapshotPids();

                MultiInstanceService.StartMutexWatcher();
                await _api.LaunchGameAsync(entry.Cookie, entry.PlaceId,
                    entry.JobId, entry.VipCode);

                // Wait for new process to appear
                await Task.Delay(10_000, token).ContinueWith(_ => { });

                TrackAfterLaunch(entry.Account, entry.Cookie,
                    entry.PlaceId, entry.JobId, entry.VipCode, preLaunch);

                OnStatusUpdate?.Invoke(
                    $"Watchdog: {entry.Account.Username} relaunched.");
            }
            catch (Exception ex)
            {
                OnStatusUpdate?.Invoke(
                    $"Watchdog: failed to relaunch {entry.Account.Username} — {ex.Message}");
            }
        }

        public class WatchEntry
        {
            public RobloxAccount Account  { get; set; } = null!;
            public string        Cookie   { get; set; } = "";
            public long          PlaceId  { get; set; }
            public string?       JobId    { get; set; }
            public string?       VipCode  { get; set; }
            public int           Pid      { get; set; }
        }
    }
}
