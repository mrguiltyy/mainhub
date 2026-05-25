using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GuIltyAccountManager.Services
{
    public sealed class RobloxWindowLayout
    {
        public int Pid { get; init; }
        public IntPtr Hwnd { get; init; }
        public int ClientWidth { get; init; }
        public int ClientHeight { get; init; }
        public int ScreenX { get; init; }
        public int ScreenY { get; init; }
        public int Index { get; init; }
    }

    public static class WindowLayoutService
    {
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT pt);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        public static IReadOnlyList<RobloxWindowLayout> ScanLayouts()
        {
            var procs = MultiInstanceService.GetRunningInstances();
            var list  = new List<RobloxWindowLayout>();
            int idx   = 0;

            foreach (var p in procs)
            {
                try
                {
                    IntPtr hwnd = p.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;
                    if (!GetClientRect(hwnd, out RECT r)) continue;

                    var origin = new POINT { X = 0, Y = 0 };
                    ClientToScreen(hwnd, ref origin);

                    int w = r.Right - r.Left;
                    int h = r.Bottom - r.Top;
                    if (w < 100 || h < 100) continue;

                    list.Add(new RobloxWindowLayout
                    {
                        Pid          = p.Id,
                        Hwnd         = hwnd,
                        ClientWidth  = w,
                        ClientHeight = h,
                        ScreenX      = origin.X,
                        ScreenY      = origin.Y,
                        Index        = idx++
                    });
                }
                catch { }
            }

            return list;
        }

        public static RobloxWindowLayout? GetLeadWindow()
        {
            var layouts = ScanLayouts();
            return layouts.Count > 0 ? layouts[0] : null;
        }

        public static bool TryGetLayoutForProcess(Process proc, out RobloxWindowLayout layout)
        {
            layout = null!;
            try
            {
                IntPtr hwnd = proc.MainWindowHandle;
                if (hwnd == IntPtr.Zero) return false;
                if (!GetClientRect(hwnd, out RECT r)) return false;

                var origin = new POINT { X = 0, Y = 0 };
                ClientToScreen(hwnd, ref origin);

                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;
                if (w < 100 || h < 100) return false;

                layout = new RobloxWindowLayout
                {
                    Pid         = proc.Id,
                    Hwnd        = hwnd,
                    ClientWidth = w,
                    ClientHeight = h,
                    ScreenX     = origin.X,
                    ScreenY     = origin.Y
                };
                return true;
            }
            catch { return false; }
        }
    }
}
