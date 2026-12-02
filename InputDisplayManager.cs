using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Cloudless;

internal static class InputDisplayManager
{
    private static InputDisplaySession? _session;

    internal static bool IsEnabled => _session != null;

    internal static void Toggle() => SetEnabled(!IsEnabled);

    internal static void SetEnabled(bool enabled)
    {
        if (enabled == IsEnabled)
            return;

        if (enabled)
        {
            _session = new InputDisplaySession();
            return;
        }

        InputDisplaySession? session = _session;
        _session = null;
        session?.Dispose();
    }

    internal static void Shutdown() => SetEnabled(false);

    internal static string FormatKeyChord(IEnumerable<int> keys) => InputDisplaySession.FormatKeyChord(keys);

    internal static string GetKeyLabel(int virtualKey) => InputDisplaySession.GetKeyLabel(virtualKey);

    private sealed class InputDisplaySession : IDisposable
    {
        private const int WhKeyboardLl = 13;
        private const int WhMouseLl = 14;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;
        private const int WmLButtonDown = 0x0201;
        private const int WmLButtonUp = 0x0202;
        private const int WmRButtonDown = 0x0204;
        private const int WmRButtonUp = 0x0205;
        private const int WmMButtonDown = 0x0207;
        private const int WmMButtonUp = 0x0208;
        private const int WmMouseWheel = 0x020A;
        private const int VkLButton = 0x01;
        private const int VkRButton = 0x02;
        private const int VkMButton = 0x04;
        private const int VkLShift = 0xA0;
        private const int VkRShift = 0xA1;
        private const int VkLControl = 0xA2;
        private const int VkRControl = 0xA3;
        private const int VkLMenu = 0xA4;
        private const int VkRMenu = 0xA5;
        private const long RecentEventDurationMs = 5400;
        private const long MouseButtonPulseMs = 220;

        private readonly DispatcherTimer _timer;
        private readonly InputDisplayOverlayWindow _overlay;
        private readonly ConcurrentQueue<NativeInputEvent> _pendingInputs = new();
        private readonly HashSet<int> _pressedKeys = new();
        private readonly HashSet<int> _pressedMouseButtons = new();
        private readonly Dictionary<int, long> _mouseButtonPulseExpiry = new();
        private readonly List<TimedActivity> _recentActivities = new();
        private readonly HookProcedure _keyboardProcedure;
        private readonly HookProcedure _mouseProcedure;
        private IntPtr _keyboardHook;
        private IntPtr _mouseHook;
        private bool _disposed;

        internal InputDisplaySession()
        {
            _keyboardProcedure = KeyboardHookCallback;
            _mouseProcedure = MouseHookCallback;
            _overlay = new InputDisplayOverlayWindow();
            _timer = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(30)
            };
            _timer.Tick += Timer_Tick;

            try
            {
                IntPtr moduleHandle = GetModuleHandle(null);
                _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProcedure, moduleHandle, 0);
                if (_keyboardHook == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not install the global keyboard observer.");

                _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProcedure, moduleHandle, 0);
                if (_mouseHook == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not install the global mouse observer.");

                _overlay.Show();
                AddActivity("Input display enabled", Environment.TickCount64);
                _timer.Start();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _timer.Stop();
            _timer.Tick -= Timer_Tick;

            if (_keyboardHook != IntPtr.Zero)
            {
                if (!UnhookWindowsHookEx(_keyboardHook))
                    Trace.WriteLine($"Failed to remove keyboard hook: {Marshal.GetLastWin32Error()}");
                _keyboardHook = IntPtr.Zero;
            }

            if (_mouseHook != IntPtr.Zero)
            {
                if (!UnhookWindowsHookEx(_mouseHook))
                    Trace.WriteLine($"Failed to remove mouse hook: {Marshal.GetLastWin32Error()}");
                _mouseHook = IntPtr.Zero;
            }

            _pendingInputs.Clear();
            if (_overlay.IsVisible)
                _overlay.Close();
        }

        private IntPtr KeyboardHookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                try
                {
                    int message = wParam.ToInt32();
                    NativeInputKind? kind = message switch
                    {
                        WmKeyDown or WmSysKeyDown => NativeInputKind.KeyDown,
                        WmKeyUp or WmSysKeyUp => NativeInputKind.KeyUp,
                        _ => null
                    };
                    if (kind.HasValue)
                    {
                        KeyboardHookData data = Marshal.PtrToStructure<KeyboardHookData>(lParam);
                        _pendingInputs.Enqueue(new NativeInputEvent(kind.Value, unchecked((int)data.VirtualKey)));
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"Input display keyboard hook failed to process an event: {ex}");
                }
            }

            return CallNextHookEx(_keyboardHook, code, wParam, lParam);
        }

        private IntPtr MouseHookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                try
                {
                    int message = wParam.ToInt32();
                    NativeInputKind? kind = message switch
                    {
                        WmLButtonDown or WmRButtonDown or WmMButtonDown => NativeInputKind.MouseDown,
                        WmLButtonUp or WmRButtonUp or WmMButtonUp => NativeInputKind.MouseUp,
                        WmMouseWheel => NativeInputKind.MouseWheel,
                        _ => null
                    };
                    if (kind.HasValue)
                    {
                        int codeOrDelta = message switch
                        {
                            WmLButtonDown or WmLButtonUp => VkLButton,
                            WmRButtonDown or WmRButtonUp => VkRButton,
                            WmMButtonDown or WmMButtonUp => VkMButton,
                            WmMouseWheel => ReadWheelDelta(lParam),
                            _ => 0
                        };
                        _pendingInputs.Enqueue(new NativeInputEvent(kind.Value, codeOrDelta));
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"Input display mouse hook failed to process an event: {ex}");
                }
            }

            return CallNextHookEx(_mouseHook, code, wParam, lParam);
        }

        private void Timer_Tick(object? sender, EventArgs e)
        {
            long now = Environment.TickCount64;
            while (_pendingInputs.TryDequeue(out NativeInputEvent input))
                ProcessInput(input, now);

            ReconcileHeldInput();
            _recentActivities.RemoveAll(activity => activity.ExpiresAt <= now);
            foreach (int button in _mouseButtonPulseExpiry
                         .Where(pair => pair.Value <= now)
                         .Select(pair => pair.Key)
                         .ToArray())
            {
                _mouseButtonPulseExpiry.Remove(button);
            }

            string heldKeys = FormatKeyChord(_pressedKeys);
            string[] recentActivities = _recentActivities
                .AsEnumerable()
                .Reverse()
                .Select(activity => activity.Text)
                .ToArray();
            _overlay.UpdateInput(
                heldKeys,
                IsMouseButtonHighlighted(VkLButton, now),
                IsMouseButtonHighlighted(VkMButton, now),
                IsMouseButtonHighlighted(VkRButton, now),
                recentActivities);
        }

        private void ProcessInput(NativeInputEvent input, long now)
        {
            switch (input.Kind)
            {
                case NativeInputKind.KeyDown:
                    if (_pressedKeys.Add(input.Code))
                        AddActivity(FormatKeyChord(_pressedKeys), now);
                    break;
                case NativeInputKind.KeyUp:
                    _pressedKeys.Remove(input.Code);
                    break;
                case NativeInputKind.MouseDown:
                    if (_pressedMouseButtons.Add(input.Code))
                    {
                        _mouseButtonPulseExpiry[input.Code] = now + MouseButtonPulseMs;
                        AddActivity($"{GetMouseButtonName(input.Code)} down", now);
                    }
                    break;
                case NativeInputKind.MouseUp:
                    _pressedMouseButtons.Remove(input.Code);
                    _mouseButtonPulseExpiry[input.Code] = now + MouseButtonPulseMs;
                    AddActivity($"{GetMouseButtonName(input.Code)} up", now);
                    break;
                case NativeInputKind.MouseWheel:
                    int notches = Math.Max(1, Math.Abs(input.Code) / 120);
                    string direction = input.Code > 0 ? "Wheel ↑" : "Wheel ↓";
                    string wheelActivity = notches > 1 ? $"{direction} ×{notches}" : direction;
                    string modifierChord = FormatModifierChord(_pressedKeys);
                    string mouseButtonChord = FormatHeldMouseButtons(_pressedMouseButtons);
                    string inputChord = string.Join(" + ", new[] { modifierChord, mouseButtonChord }
                        .Where(part => part.Length > 0));
                    AddActivity(
                        inputChord.Length == 0 ? wheelActivity : $"{inputChord} + {wheelActivity}",
                        now);
                    break;
            }
        }

        private bool IsMouseButtonHighlighted(int button, long now) =>
            _pressedMouseButtons.Contains(button) ||
            _mouseButtonPulseExpiry.TryGetValue(button, out long expiry) && expiry > now;

        private void ReconcileHeldInput()
        {
            foreach (int key in _pressedKeys.Where(key => !IsVirtualKeyDown(key)).ToArray())
                _pressedKeys.Remove(key);

            foreach (int button in _pressedMouseButtons.Where(button => !IsVirtualKeyDown(button)).ToArray())
                _pressedMouseButtons.Remove(button);
        }

        private void AddActivity(string text, long now)
        {
            _recentActivities.RemoveAll(activity => activity.ExpiresAt <= now);
            _recentActivities.Add(new TimedActivity(text, now + RecentEventDurationMs));
        }

        internal static string FormatKeyChord(IEnumerable<int> keys)
        {
            int[] pressedKeys = keys.Distinct().ToArray();
            List<string> labels = GetModifierLabels(pressedKeys);

            labels.AddRange(pressedKeys
                .Where(key => !IsModifierKey(key))
                .Order()
                .Select(GetKeyLabel));

            return labels.Count == 0 ? string.Empty : string.Join(" + ", labels);
        }

        private static string FormatModifierChord(IEnumerable<int> keys) =>
            string.Join(" + ", GetModifierLabels(keys.Distinct().ToArray()));

        private static string FormatHeldMouseButtons(IEnumerable<int> buttons)
        {
            HashSet<int> heldButtons = buttons.ToHashSet();
            return string.Join(" + ", new[]
            {
                (VkLButton, "Left click"),
                (VkMButton, "Center click"),
                (VkRButton, "Right click")
            }
            .Where(button => heldButtons.Contains(button.Item1))
            .Select(button => button.Item2));
        }

        private static List<string> GetModifierLabels(int[] pressedKeys)
        {
            List<string> labels = new(4);
            if (pressedKeys.Any(IsWindowsKey))
                labels.Add("Win");
            if (pressedKeys.Any(IsControlKey))
                labels.Add("Ctrl");
            if (pressedKeys.Any(IsAltKey))
                labels.Add("Alt");
            if (pressedKeys.Any(IsShiftKey))
                labels.Add("Shift");
            return labels;
        }

        internal static string GetKeyLabel(int virtualKey)
        {
            if (virtualKey is >= 0x41 and <= 0x5A)
                return ((char)virtualKey).ToString();
            if (virtualKey is >= 0x30 and <= 0x39)
                return ((char)virtualKey).ToString();
            if (virtualKey is >= 0x70 and <= 0x87)
                return $"F{virtualKey - 0x6F}";
            if (virtualKey is >= 0x60 and <= 0x69)
                return $"Num {virtualKey - 0x60}";

            return virtualKey switch
            {
                0x08 => "Backspace",
                0x09 => "Tab",
                0x0D => "Enter",
                0x10 or VkLShift or VkRShift => "Shift",
                0x11 or VkLControl or VkRControl => "Ctrl",
                0x12 or VkLMenu or VkRMenu => "Alt",
                0x13 => "Pause",
                0x14 => "Caps Lock",
                0x1B => "Esc",
                0x20 => "Space",
                0x21 => "Page Up",
                0x22 => "Page Down",
                0x23 => "End",
                0x24 => "Home",
                0x25 => "←",
                0x26 => "↑",
                0x27 => "→",
                0x28 => "↓",
                0x2C => "Print Screen",
                0x2D => "Insert",
                0x2E => "Delete",
                0x5B or 0x5C => "Win",
                0x6A => "Num *",
                0x6B => "Num +",
                0x6D => "Num -",
                0x6E => "Num .",
                0x6F => "Num /",
                0xBA => ";",
                0xBB => "=",
                0xBC => ",",
                0xBD => "-",
                0xBE => ".",
                0xBF => "/",
                0xC0 => "`",
                0xDB => "[",
                0xDC => "\\",
                0xDD => "]",
                0xDE => "'",
                _ => GetFallbackKeyLabel(virtualKey)
            };
        }

        private static string GetFallbackKeyLabel(int virtualKey)
        {
            Key key = KeyInterop.KeyFromVirtualKey(virtualKey);
            return key == Key.None ? $"VK {virtualKey:X2}" : key.ToString();
        }

        private static string GetMouseButtonName(int button) => button switch
        {
            VkLButton => "Left",
            VkMButton => "Center",
            VkRButton => "Right",
            _ => "Mouse"
        };

        private static bool IsModifierKey(int key) =>
            IsWindowsKey(key) || IsControlKey(key) || IsAltKey(key) || IsShiftKey(key);

        private static bool IsWindowsKey(int key) => key is 0x5B or 0x5C;
        private static bool IsControlKey(int key) => key is 0x11 or VkLControl or VkRControl;
        private static bool IsAltKey(int key) => key is 0x12 or VkLMenu or VkRMenu;
        private static bool IsShiftKey(int key) => key is 0x10 or VkLShift or VkRShift;

        private static bool IsVirtualKeyDown(int virtualKey)
        {
            if (IsControlKey(virtualKey))
                return IsKeyDown(VkLControl) || IsKeyDown(VkRControl);
            if (IsAltKey(virtualKey))
                return IsKeyDown(VkLMenu) || IsKeyDown(VkRMenu);
            if (IsShiftKey(virtualKey))
                return IsKeyDown(VkLShift) || IsKeyDown(VkRShift);
            return IsKeyDown(virtualKey);
        }

        private static bool IsKeyDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

        private static int ReadWheelDelta(IntPtr lParam)
        {
            MouseHookData data = Marshal.PtrToStructure<MouseHookData>(lParam);
            return unchecked((short)((data.MouseData >> 16) & 0xFFFF));
        }

        private static IntPtr SetWindowsHookEx(int hookType, HookProcedure callback, IntPtr moduleHandle, uint threadId) =>
            SetWindowsHookExNative(hookType, callback, moduleHandle, threadId);

        private delegate IntPtr HookProcedure(int code, IntPtr wParam, IntPtr lParam);

        private enum NativeInputKind
        {
            KeyDown,
            KeyUp,
            MouseDown,
            MouseUp,
            MouseWheel
        }

        private readonly record struct NativeInputEvent(NativeInputKind Kind, int Code);
        private readonly record struct TimedActivity(string Text, long ExpiresAt);

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardHookData
        {
            internal uint VirtualKey;
            internal uint ScanCode;
            internal uint Flags;
            internal uint Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            internal int X;
            internal int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseHookData
        {
            internal NativePoint Point;
            internal uint MouseData;
            internal uint Flags;
            internal uint Time;
            internal UIntPtr ExtraInfo;
        }

        [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
        private static extern IntPtr SetWindowsHookExNative(int hookType, HookProcedure callback, IntPtr moduleHandle, uint threadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? moduleName);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);
    }
}
