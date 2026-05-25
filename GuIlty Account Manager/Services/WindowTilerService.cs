using System;
using System.Runtime.InteropServices;

namespace GuIltyAccountManager.Services
{
    public static class WindowTilerService
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private const int  SW_RESTORE  = 9;
        private const uint SWP_SHOWWIN = 0x0040;

        public static int WinWidth  { get; private set; }
        public static int WinHeight { get; private set; }
        public static int StepOffset{ get; private set; } = 32;

        // Cascade all Roblox windows diagonally.
        // Window size = 40% of screen. Offset = 32px per step, wraps when near edge.
        public static int CascadeInstances()
        {
            var procs  = MultiInstanceService.GetRunningInstances();
            if (procs.Length == 0) return 0;

            int screenW = (int)System.Windows.SystemParameters.PrimaryScreenWidth;
            int screenH = (int)System.Windows.SystemParameters.PrimaryScreenHeight;

            int winW    = (int)(screenW * 0.40);
            int winH    = (int)(screenH * 0.40);
            int offset  = StepOffset;
            WinWidth    = winW;
            WinHeight   = winH;

            // Max steps before we'd go off-screen
            int maxSteps = Math.Min(
                (screenW - winW) / offset,
                (screenH - winH) / offset);

            int step = 0;
            foreach (var p in procs)
            {
                try
                {
                    IntPtr hwnd = p.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;

                    // Restore if minimised
                    ShowWindow(hwnd, SW_RESTORE);

                    int x = (step % (maxSteps + 1)) * offset;
                    int y = (step % (maxSteps + 1)) * offset;

                    SetWindowPos(hwnd, IntPtr.Zero, x, y, winW, winH, SWP_SHOWWIN);
                    step++;
                }
                catch { }
            }

            return step;
        }
    }
}
