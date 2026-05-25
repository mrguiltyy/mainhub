using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GuIltyAccountManager.Services
{
    public static class MultiInstanceService
    {
        // ── P/Invoke ────────────────────────────────────────────────────────────

        [DllImport("ntdll.dll")]
        private static extern uint NtQuerySystemInformation(
            uint SystemInformationClass, IntPtr SystemInformation,
            uint SystemInformationLength, ref uint ReturnLength);

        [DllImport("ntdll.dll")]
        private static extern uint NtQueryObject(
            IntPtr Handle, uint ObjectInformationClass,
            IntPtr ObjectInformation, uint ObjectInformationLength,
            ref uint ReturnLength);

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess,
            bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll")]
        private static extern bool DuplicateHandle(
            IntPtr hSourceProcess, IntPtr hSourceHandle,
            IntPtr hTargetProcess, out IntPtr lpTargetHandle,
            uint dwDesiredAccess, bool bInheritHandle, uint dwOptions);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg,
            IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT pt);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT pt);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT pt);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", EntryPoint = "SendInput")]
        private static extern uint SendInputKb(uint nInputs, INPUT_FULL[] pInputs, int cbSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint Type;
            public MOUSEINPUT Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int Dx, Dy;
            public uint MouseData, Flags, Time;
            public IntPtr ExtraInfo;
        }

        private const uint INPUT_MOUSE           = 0;
        private const uint MOUSEEVENTF_LEFTDOWN  = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP    = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP   = 0x0010;
        private const uint MOUSEEVENTF_ABSOLUTE  = 0x8000;
        private const uint MOUSEEVENTF_MOVE      = 0x0001;
        private const uint INPUT_KEYBOARD        = 1;
        private const uint KEYEVENTF_UNICODE     = 0x0004;
        private const uint KEYEVENTF_KEYUP       = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort Vk, Scan;
            public uint Flags, Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT Mouse;
            [FieldOffset(0)] public KEYBDINPUT Keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT_FULL
        {
            public uint Type;
            public INPUTUNION U;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        // ── Structs ─────────────────────────────────────────────────────────────

        // SystemExtendedHandleInformation (64) has a well-defined 64-bit layout —
        // no alignment ambiguity unlike the older SystemHandleInformation (16).
        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_HANDLE_EX
        {
            public IntPtr  Object;                  // 8 bytes
            public IntPtr  UniqueProcessId;          // 8 bytes
            public IntPtr  HandleValue;              // 8 bytes (the actual handle)
            public uint    GrantedAccess;            // 4 bytes
            public ushort  CreatorBackTraceIndex;    // 2 bytes
            public ushort  ObjectTypeIndex;          // 2 bytes
            public uint    HandleAttributes;         // 4 bytes
            public uint    Reserved;                 // 4 bytes
        }   // Total: 40 bytes on 64-bit

        [StructLayout(LayoutKind.Sequential)]
        private struct UNICODE_STRING
        {
            public ushort Length;
            public ushort MaximumLength;
            public IntPtr Buffer;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct OBJECT_NAME_INFORMATION
        {
            public UNICODE_STRING Name;
        }

        // ── Constants ───────────────────────────────────────────────────────────

        private const uint STATUS_INFO_LENGTH_MISMATCH      = 0xC0000004;
        private const uint SystemExtendedHandleInformation  = 64;
        private const uint PROCESS_DUP_HANDLE               = 0x0040;
        private const uint DUPLICATE_CLOSE_SOURCE           = 0x0001;
        private const uint DUPLICATE_SAME_ACCESS            = 0x0002;
        private const uint ObjectNameInformation            = 1;
        private const uint WM_KEYDOWN                       = 0x0100;
        private const uint WM_KEYUP                         = 0x0101;
        private const uint WM_LBUTTONDOWN                   = 0x0201;
        private const uint WM_LBUTTONUP                     = 0x0202;
        private const uint WM_RBUTTONDOWN                   = 0x0204;
        private const uint WM_RBUTTONUP                     = 0x0205;
        private const int  VK_SPACE                         = 0x20;

        // ── Singleton killer ────────────────────────────────────────────────────

        // Force-closes the Roblox singleton mutex by finding and closing Roblox's
        // own handle to it via DuplicateHandle+DUPLICATE_CLOSE_SOURCE.
        // Simply calling OpenMutex+CloseHandle on our side does nothing — the
        // mutex lives as long as Roblox holds its handle.
        public static bool KillSingleton()
        {
            var robloxPids = GetRunningInstances()
                .Select(p => p.Id)
                .ToHashSet();

            if (robloxPids.Count == 0) return false;

            uint   bufSize = 0x80000;
            IntPtr buf     = Marshal.AllocHGlobal((int)bufSize);
            bool   killed  = false;

            try
            {
                uint retLen = 0;
                uint status;

                do
                {
                    status = NtQuerySystemInformation(
                        SystemExtendedHandleInformation, buf, bufSize, ref retLen);

                    if (status == STATUS_INFO_LENGTH_MISMATCH)
                    {
                        bufSize = retLen + 0x10000;
                        Marshal.FreeHGlobal(buf);
                        buf = Marshal.AllocHGlobal((int)bufSize);
                    }
                }
                while (status == STATUS_INFO_LENGTH_MISMATCH);

                if (status != 0) return false;

                // Header: ULONG_PTR count + ULONG_PTR reserved = 2 × IntPtr.Size
                long   count     = Marshal.ReadIntPtr(buf).ToInt64();
                int    entrySize = Marshal.SizeOf<SYSTEM_HANDLE_EX>();  // 40 bytes
                IntPtr ptr       = buf + 2 * IntPtr.Size;

                for (long i = 0; i < count; i++, ptr += entrySize)
                {
                    var entry = Marshal.PtrToStructure<SYSTEM_HANDLE_EX>(ptr);
                    int pid   = (int)entry.UniqueProcessId.ToInt64();

                    if (!robloxPids.Contains(pid)) continue;

                    IntPtr hProc = OpenProcess(PROCESS_DUP_HANDLE, false, pid);
                    if (hProc == IntPtr.Zero) continue;

                    try
                    {
                        IntPtr handle = entry.HandleValue;

                        // Duplicate into our process so we can query the name
                        if (!DuplicateHandle(hProc, handle,
                            GetCurrentProcess(), out IntPtr dup,
                            0, false, DUPLICATE_SAME_ACCESS))
                            continue;

                        try
                        {
                            // Timeout guard — some handle types block NtQueryObject
                            string? name = null;
                            var t = Task.Run(() => name = GetObjectName(dup));
                            t.Wait(120);

                            if (name == null) continue;
                            if (!name.Contains("singleton",
                                StringComparison.OrdinalIgnoreCase)) continue;

                            // Close the handle INSIDE Roblox's process.
                            // This destroys the mutex object once Roblox holds
                            // no more references to it.
                            DuplicateHandle(hProc, handle,
                                IntPtr.Zero, out _, 0, false, DUPLICATE_CLOSE_SOURCE);

                            killed = true;
                        }
                        finally { CloseHandle(dup); }
                    }
                    finally { CloseHandle(hProc); }
                }
            }
            finally { Marshal.FreeHGlobal(buf); }

            return killed;
        }

        private static string? GetObjectName(IntPtr handle)
        {
            uint size = 512;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                uint ret    = 0;
                uint status = NtQueryObject(
                    handle, ObjectNameInformation, buf, size, ref ret);

                if (status == STATUS_INFO_LENGTH_MISMATCH && ret > 0)
                {
                    Marshal.FreeHGlobal(buf);
                    buf    = Marshal.AllocHGlobal((int)ret);
                    size   = ret;
                    status = NtQueryObject(
                        handle, ObjectNameInformation, buf, size, ref ret);
                }

                if (status != 0) return null;

                var info = Marshal.PtrToStructure<OBJECT_NAME_INFORMATION>(buf);
                if (info.Name.Length == 0 || info.Name.Buffer == IntPtr.Zero)
                    return null;

                return Marshal.PtrToStringUni(
                    info.Name.Buffer, info.Name.Length / 2);
            }
            catch { return null; }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // Hammers the singleton kill every 200 ms for durationMs.
        // Run this right before each launch so we catch the mutex however late
        // Roblox's bootstrapper creates it.
        public static void StartMutexWatcher(int durationMs = 20_000)
        {
            Task.Run(async () =>
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < durationMs)
                {
                    KillSingleton();
                    await Task.Delay(200);
                }
            });
        }

        // ── Anti-AFK ────────────────────────────────────────────────────────────

        public static void SendKeyToWindow(IntPtr hwnd, int vk = VK_SPACE)
        {
            PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, IntPtr.Zero);
            System.Threading.Thread.Sleep(80);
            PostMessage(hwnd, WM_KEYUP, (IntPtr)vk, IntPtr.Zero);
        }

        private static IntPtr MakeLParam(int x, int y) =>
            (IntPtr)((y << 16) | (x & 0xFFFF));

        public static void SendClickToWindow(IntPtr hwnd, int clientX, int clientY, bool rightClick = false)
        {
            IntPtr lp = MakeLParam(clientX, clientY);
            if (rightClick)
            {
                PostMessage(hwnd, WM_RBUTTONDOWN, (IntPtr)2, lp);
                System.Threading.Thread.Sleep(60);
                PostMessage(hwnd, WM_RBUTTONUP, IntPtr.Zero, lp);
            }
            else
            {
                PostMessage(hwnd, WM_LBUTTONDOWN, (IntPtr)1, lp);
                System.Threading.Thread.Sleep(60);
                PostMessage(hwnd, WM_LBUTTONUP, IntPtr.Zero, lp);
            }
        }

        /// <summary>Focus window and click at client coords — reliable for Roblox UI on many tabs.</summary>
        public static void SendFocusedClickToWindow(IntPtr hwnd, int clientX, int clientY, bool rightClick = false)
        {
            var pt = new POINT { X = clientX, Y = clientY };
            if (!ClientToScreen(hwnd, ref pt)) return;

            SetForegroundWindow(hwnd);
            System.Threading.Thread.Sleep(120);
            SetCursorPos(pt.X, pt.Y);
            System.Threading.Thread.Sleep(40);

            uint down = rightClick ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN;
            uint up   = rightClick ? MOUSEEVENTF_RIGHTUP   : MOUSEEVENTF_LEFTUP;

            var inputs = new INPUT[2];
            inputs[0] = new INPUT { Type = INPUT_MOUSE, Mouse = new MOUSEINPUT { Flags = down } };
            inputs[1] = new INPUT { Type = INPUT_MOUSE, Mouse = new MOUSEINPUT { Flags = up } };
            SendInput(2, inputs, Marshal.SizeOf<INPUT>());
            System.Threading.Thread.Sleep(80);
        }

        public static void SendTextToWindow(IntPtr hwnd, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            SetForegroundWindow(hwnd);
            System.Threading.Thread.Sleep(150);

            foreach (char c in text)
            {
                var down = new INPUT_FULL
                {
                    Type = INPUT_KEYBOARD,
                    U = new INPUTUNION
                    {
                        Keyboard = new KEYBDINPUT
                        {
                            Scan = c, Flags = KEYEVENTF_UNICODE
                        }
                    }
                };
                var up = down;
                up.U.Keyboard.Flags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;

                var batch = new[] { down, up };
                SendInputKb(2, batch, Marshal.SizeOf<INPUT_FULL>());
                System.Threading.Thread.Sleep(25);
            }
            System.Threading.Thread.Sleep(100);
        }

        public static bool TryGetCursorClientPosition(IntPtr hwnd, out int clientX, out int clientY)
        {
            clientX = clientY = 0;
            if (!GetCursorPos(out POINT screen)) return false;
            if (!GetClientRect(hwnd, out RECT r)) return false;

            var pt = new POINT { X = screen.X, Y = screen.Y };
            if (!ScreenToClient(hwnd, ref pt)) return false;

            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (pt.X < 0 || pt.Y < 0 || pt.X >= w || pt.Y >= h) return false;

            clientX = pt.X;
            clientY = pt.Y;
            return true;
        }

        // ── Process helpers ─────────────────────────────────────────────────────

        public static Process[] GetRunningInstances() =>
            Process.GetProcessesByName("RobloxPlayerBeta")
                   .Concat(Process.GetProcessesByName("RobloxPlayer"))
                   .OrderBy(p => { try { return p.StartTime; } catch { return DateTime.MaxValue; } })
                   .ToArray();

        public static void KillInstance(int pid)
        {
            try { Process.GetProcessById(pid).Kill(); } catch { }
        }

        public static void KillAllInstances()
        {
            foreach (var p in GetRunningInstances())
                try { p.Kill(); } catch { }
        }
    }
}
