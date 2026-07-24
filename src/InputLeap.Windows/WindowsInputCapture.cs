using System.Runtime.InteropServices;

namespace InputLeap.Windows;

public sealed class WindowsInputCapture : IDisposable
{
    private const int WhKeyboardLl = 13, WhMouseLl = 14;
    private const uint LlkhfInjected = 0x10;
    private readonly HookProc _keyboardProc, _mouseProc;
    private nint _keyboardHook, _mouseHook;
    public event Action<ushort, bool>? KeyChanged;

    public WindowsInputCapture()
    {
        _keyboardProc = KeyboardHook; _mouseProc = MouseHook;
    }
    public void Start()
    {
        if (_keyboardHook != 0) return;
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, 0, 0);
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, 0, 0);
        if (_keyboardHook == 0 || _mouseHook == 0) { Stop(); throw new InvalidOperationException("Could not install low-level input hooks."); }
    }
    public void Stop()
    {
        if (_keyboardHook != 0) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != 0) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = 0;
    }
    public void Dispose() => Stop();
    public static bool IsInjected(uint flags) => (flags & LlkhfInjected) != 0;
    private nint KeyboardHook(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            if (!IsInjected(key.Flags) && wParam is 0x100 or 0x104 or 0x101 or 0x105) KeyChanged?.Invoke((ushort)key.VirtualKey, wParam is 0x100 or 0x104);
        }
        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }
    private nint MouseHook(int code, nint wParam, nint lParam) => CallNextHookEx(_mouseHook, code, wParam, lParam);
    private delegate nint HookProc(int code, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential)] private struct KbdLlHookStruct { public uint VirtualKey, ScanCode, Flags, Time; public nint ExtraInfo; }
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookEx(int idHook, HookProc callback, nint module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
}
