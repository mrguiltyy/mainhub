using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GuIltyAccountManager.Services
{
    public class GlobalHotkeyService : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int IdRecord  = 1;
        private const int IdPlay    = 2;
        private const int IdStop    = 3;

        private readonly IntPtr _hwnd;
        private readonly HwndSource _source;
        private readonly System.Collections.Generic.Dictionary<int, Action> _handlers = new();

        public event Action? OnRecord;
        public event Action? OnPlay;
        public event Action? OnStop;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const uint MOD_NONE = 0;

        public GlobalHotkeyService(IntPtr windowHandle, int vkRecord, int vkPlay, int vkStop)
        {
            _hwnd   = windowHandle;
            _source = HwndSource.FromHwnd(_hwnd);
            _source.AddHook(WndProc);

            Bind(IdRecord, vkRecord, () => OnRecord?.Invoke());
            Bind(IdPlay,   vkPlay,   () => OnPlay?.Invoke());
            Bind(IdStop,    vkStop,    () => OnStop?.Invoke());
        }

        private void Bind(int id, int vk, Action action)
        {
            if (!RegisterHotKey(_hwnd, id, MOD_NONE, (uint)vk)) return;
            _handlers[id] = action;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (_handlers.TryGetValue(id, out var action))
                {
                    action();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            UnregisterHotKey(_hwnd, IdRecord);
            UnregisterHotKey(_hwnd, IdPlay);
            UnregisterHotKey(_hwnd, IdStop);
            _source.RemoveHook(WndProc);
        }
    }
}
