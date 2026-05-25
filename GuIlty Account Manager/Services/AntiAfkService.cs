using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GuIltyAccountManager.Services
{
    public static class AntiAfkService
    {
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP   = 0x0101;
        private const int  VK_SPACE   = 0x20;

        private static CancellationTokenSource? _cts;
        public  static bool IsRunning => _cts != null;

        public static void Start(int intervalSeconds = 60)
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            Task.Run(async () =>
            {
                var rng = new Random();
                while (!token.IsCancellationRequested)
                {
                    // Random jitter ±20% so it doesn't look mechanical
                    int jitter  = rng.Next(-(intervalSeconds / 5), intervalSeconds / 5);
                    int waitMs  = Math.Max(10_000, (intervalSeconds + jitter) * 1000);
                    await Task.Delay(waitMs, token).ContinueWith(_ => { });

                    if (token.IsCancellationRequested) break;

                    foreach (var proc in MultiInstanceService.GetRunningInstances())
                    {
                        try
                        {
                            IntPtr hwnd = proc.MainWindowHandle;
                            if (hwnd == IntPtr.Zero) continue;
                            MultiInstanceService.SendKeyToWindow(hwnd);
                        }
                        catch { }
                    }
                }
            }, token);
        }

        public static void Stop()
        {
            _cts?.Cancel();
            _cts = null;
        }
    }
}
