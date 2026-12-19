using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using System.Windows.Interop;
using AutoTVSwitch.Native;

namespace AutoTVSwitch.Core
{
    /// <summary>Registers global hotkeys via RegisterHotKey on a message-only window.</summary>
    public sealed class HotkeyManager : IDisposable
    {
        private readonly HwndSource _source;
        private readonly Dictionary<int, Action> _actions = new();
        private readonly HashSet<(uint mods, uint vk)> _registered = new();
        private int _nextId = 1;
        private bool _disposed;

        public HotkeyManager()
        {
            var p = new HwndSourceParameters("AutoTVSwitchHotkeys") { ParentWindow = new IntPtr(-3) }; // HWND_MESSAGE
            _source = new HwndSource(p);
            _source.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var a))
            {
                handled = true;
                a();
            }
            return IntPtr.Zero;
        }

        public void Clear()
        {
            if (_disposed) return;
            foreach (var id in _actions.Keys) NativeMethods.UnregisterHotKey(_source.Handle, id);
            _actions.Clear();
            _registered.Clear();
            _nextId = 1;
        }

        public bool Register(string hotkey, Action action)
        {
            if (_disposed) return false;
            if (!TryParse(hotkey, out uint mods, out uint vk)) return false;
            if (!_registered.Add((mods, vk)))
            {
                Logger.Warn($"Hotkey {hotkey} is assigned more than once.");
                return false;
            }
            int id = _nextId++;
            if (!NativeMethods.RegisterHotKey(_source.Handle, id, mods | NativeMethods.MOD_NOREPEAT, vk))
            {
                _registered.Remove((mods, vk));
                Logger.Warn($"Hotkey {hotkey} is already in use by another application.");
                return false;
            }
            _actions[id] = action;
            return true;
        }

        public static bool TryParse(string text, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Split('+').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count < 2) return false;
            foreach (var p in parts.Take(parts.Count - 1))
            {
                switch (p.ToLowerInvariant())
                {
                    case "ctrl": mods |= NativeMethods.MOD_CONTROL; break;
                    case "alt": mods |= NativeMethods.MOD_ALT; break;
                    case "shift": mods |= NativeMethods.MOD_SHIFT; break;
                    case "win": mods |= NativeMethods.MOD_WIN; break;
                    default: return false;
                }
            }
            var keyText = parts.Last();
            Key key;
            if (keyText.Length == 1 && char.IsDigit(keyText[0])) key = Key.D0 + (keyText[0] - '0');
            else if (!Enum.TryParse(keyText, true, out key)) return false;
            vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            return mods != 0 && vk != 0;
        }

        /// <summary>Formats a key press for display/storage, e.g. "Ctrl+Alt+1".</summary>
        public static string Format(ModifierKeys mods, Key key)
        {
            var parts = new List<string>();
            if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            string k = key >= Key.D0 && key <= Key.D9 ? ((int)(key - Key.D0)).ToString()
                     : key >= Key.NumPad0 && key <= Key.NumPad9 ? "NumPad" + (int)(key - Key.NumPad0)
                     : key.ToString();
            parts.Add(k);
            return string.Join("+", parts);
        }

        public void Dispose()
        {
            if (_disposed) return;
            Clear();
            _disposed = true;
            _source.RemoveHook(WndProc);
            _source.Dispose();
        }
    }
}
