using System.Runtime.InteropServices;
using WpmTracker.Core.Models;

namespace WpmTracker.App.Native;

/// <summary>
/// Privacy-preserving global Windows keyboard and mouse click hook.
/// Only emits broad KeyKind classifications and click timestamps — never stores or logs typed characters.
/// </summary>
public sealed class GlobalInputHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_XBUTTONDOWN = 0x020B;

    private const uint LLKHF_INJECTED = 0x00000010;
    private const uint LLKHF_LOWER_IL_INJECTED = 0x00000002;
    private const uint LLMHF_INJECTED = 0x00000001;

    private const int VK_BACK = 0x08;
    private const int VK_TAB = 0x09;
    private const int VK_RETURN = 0x0D;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_PAUSE = 0x13;
    private const int VK_CAPITAL = 0x14;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_SPACE = 0x20;
    private const int VK_PRIOR = 0x21;
    private const int VK_NEXT = 0x22;
    private const int VK_END = 0x23;
    private const int VK_HOME = 0x24;
    private const int VK_LEFT = 0x25;
    private const int VK_DOWN = 0x28;
    private const int VK_SNAPSHOT = 0x2C;
    private const int VK_INSERT = 0x2D;
    private const int VK_DELETE = 0x2E;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_APPS = 0x5D;
    private const int VK_F1 = 0x70;
    private const int VK_F24 = 0x87;
    private const int VK_NUMLOCK = 0x90;
    private const int VK_SCROLL = 0x91;
    private const int VK_LSHIFT = 0xA0;
    private const int VK_RSHIFT = 0xA1;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;

    private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);

    // Keep delegates rooted on the instance so GC never collects them while hooks are active.
    private readonly LowLevelHookProc _keyboardProc;
    private readonly LowLevelHookProc _mouseProc;
    private readonly HashSet<int> _pressedKeys = new();

    private IntPtr _keyboardHookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;
    private bool _disposed;

    public event Action<KeyKind, DateTimeOffset>? KeyPressed;
    public event Action<DateTimeOffset>? MouseClicked;

    public bool IsInstalled => _keyboardHookId != IntPtr.Zero && _mouseHookId != IntPtr.Zero;

    public GlobalInputHook()
    {
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    public void Start()
    {
        if (_disposed || IsInstalled)
        {
            return;
        }

        var moduleHandle = GetModuleHandle(null);
        _keyboardHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
        _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, moduleHandle, 0);

        if (_keyboardHookId == IntPtr.Zero || _mouseHookId == IntPtr.Zero)
        {
            Stop();
            var error = Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"Failed to install global input hooks (Win32 error {error}).");
        }
    }

    public void Stop()
    {
        if (_keyboardHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHookId);
            _keyboardHookId = IntPtr.Zero;
        }

        if (_mouseHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }

        _pressedKeys.Clear();
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var msg = wParam.ToInt32();
                var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

                // Ignore injected synthetic events (macros/automation).
                if ((hookStruct.flags & (LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED)) == 0)
                {
                    var vkCode = (int)hookStruct.vkCode;

                    if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                    {
                        _pressedKeys.Remove(vkCode);
                    }
                    else if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                    {
                        // Ignore held-key auto-repeats so holding a key down doesn't inflate speed.
                        if (_pressedKeys.Add(vkCode))
                        {
                            var kind = ClassifyVirtualKey(vkCode);
                            if (kind != KeyKind.Ignore)
                            {
                                KeyPressed?.Invoke(kind, DateTimeOffset.UtcNow);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Never allow exceptions inside a low-level Windows hook callback.
            }
        }

        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var msg = wParam.ToInt32();
                if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN || msg == WM_XBUTTONDOWN)
                {
                    var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if ((hookStruct.flags & LLMHF_INJECTED) == 0)
                    {
                        MouseClicked?.Invoke(DateTimeOffset.UtcNow);
                    }
                }
            }
            catch
            {
                // Never allow exceptions inside a low-level Windows hook callback.
            }
        }

        return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private static KeyKind ClassifyVirtualKey(int vkCode)
    {
        // Standalone modifier and lock keys are ignored.
        if (vkCode is VK_SHIFT or VK_LSHIFT or VK_RSHIFT
            or VK_CONTROL or VK_LCONTROL or VK_RCONTROL
            or VK_MENU or VK_LMENU or VK_RMENU
            or VK_LWIN or VK_RWIN or VK_APPS
            or VK_CAPITAL or VK_NUMLOCK or VK_SCROLL or VK_PAUSE or VK_SNAPSHOT)
        {
            return KeyKind.Ignore;
        }

        // If Ctrl, Alt, or Win is held, treat the combo as a shortcut break rather than typing.
        var ctrlDown = IsKeyDown(VK_CONTROL) || IsKeyDown(VK_LCONTROL) || IsKeyDown(VK_RCONTROL);
        var altDown = IsKeyDown(VK_MENU) || IsKeyDown(VK_LMENU) || IsKeyDown(VK_RMENU);
        var winDown = IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN);
        if (ctrlDown || altDown || winDown)
        {
            return KeyKind.Break;
        }

        if (vkCode is VK_SPACE or VK_RETURN or VK_TAB)
        {
            return KeyKind.WordSeparator;
        }

        if (vkCode == VK_BACK)
        {
            return KeyKind.Backspace;
        }

        // Digits 0-9, Letters A-Z, Numpad 0-9
        if ((vkCode >= 0x30 && vkCode <= 0x39)
            || (vkCode >= 0x41 && vkCode <= 0x5A)
            || (vkCode >= 0x60 && vkCode <= 0x69))
        {
            return KeyKind.Alphanumeric;
        }

        // Standard typing punctuation & numpad operators
        if ((vkCode >= 0xBA && vkCode <= 0xC0)
            || (vkCode >= 0xDB && vkCode <= 0xDF)
            || vkCode == 0xE2
            || (vkCode >= 0x6A && vkCode <= 0x6F))
        {
            return KeyKind.Punctuation;
        }

        // Navigation, Escape, Delete, Function keys break a continuous typing burst
        if (vkCode == VK_ESCAPE
            || (vkCode >= VK_PRIOR && vkCode <= VK_DOWN)
            || vkCode is VK_INSERT or VK_DELETE
            || (vkCode >= VK_F1 && vkCode <= VK_F24))
        {
            return KeyKind.Break;
        }

        return KeyKind.Ignore;
    }

    private static bool IsKeyDown(int vkCode) => (GetAsyncKeyState(vkCode) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
