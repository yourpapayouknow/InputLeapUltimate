using System.Runtime.InteropServices;

namespace InputLeap.Windows;

public readonly record struct MouseInputEvent(int X, int Y, uint Message, int Data);

public sealed class WindowsInputCapture : IDisposable
{
    private const int WhKeyboardLl = 13, WhMouseLl = 14;
    private const uint LlkhfInjected = 0x10, LlmhfInjected = 0x1, WmQuit = 0x0012;
    private readonly HookProc _keyboardProc, _mouseProc;
    private readonly ManualResetEventSlim _started = new(false);
    private nint _keyboardHook, _mouseHook; private Thread? _thread; private uint _threadId; private Exception? _startError;
    private int _warpX, _warpY, _warpPending;
    public event Action<ushort, bool>? KeyChanged;
    public event Action<MouseInputEvent>? MouseChanged;
    public Func<ushort, bool, bool>? SuppressKey { get; set; }
    public Func<MouseInputEvent, bool>? SuppressMouse { get; set; }

    public WindowsInputCapture() { _keyboardProc = KeyboardHook; _mouseProc = MouseHook; }
    public void Start() { if (_thread is not null) return; _started.Reset(); _startError = null; _thread = new Thread(Run) { IsBackground = true, Name = "InputLeap input capture" }; _thread.Start(); _started.Wait(); if (_startError is not null) { _thread = null; throw new InvalidOperationException("Could not install low-level input hooks.", _startError); } }
    public void Stop() { var thread = _thread; if (thread is null) return; if (_threadId != GetCurrentThreadId()) { PostThreadMessage(_threadId, WmQuit, 0, 0); thread.Join(); } _thread = null; }
    public void Dispose() => Stop();
    public bool WarpCursor(int x, int y) { _warpX = x; _warpY = y; Interlocked.Exchange(ref _warpPending, 1); if (SetCursorPos(x, y)) return true; Interlocked.Exchange(ref _warpPending, 0); return false; }
    public static bool IsInjected(uint flags) => (flags & LlkhfInjected) != 0;
    public static bool IsMouseInjected(uint flags) => (flags & LlmhfInjected) != 0;
    private void Run() { _threadId = GetCurrentThreadId(); try { _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, 0, 0); _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, 0, 0); if (_keyboardHook == 0 || _mouseHook == 0) throw new InvalidOperationException(); } catch (Exception error) { _startError = error; _started.Set(); return; } _started.Set(); while (GetMessage(out _, 0, 0, 0) > 0) { } if (_keyboardHook != 0) UnhookWindowsHookEx(_keyboardHook); if (_mouseHook != 0) UnhookWindowsHookEx(_mouseHook); _keyboardHook = _mouseHook = 0; _threadId = 0; }
    private nint KeyboardHook(int code, nint wParam, nint lParam) { if (code >= 0) { var key = Marshal.PtrToStructure<KbdLlHookStruct>(lParam); if (!IsInjected(key.Flags) && wParam is 0x100 or 0x104 or 0x101 or 0x105) { var down = wParam is 0x100 or 0x104; KeyChanged?.Invoke((ushort)key.VirtualKey, down); if (SuppressKey?.Invoke((ushort)key.VirtualKey, down) == true) return 1; } } return CallNextHookEx(_keyboardHook, code, wParam, lParam); }
    private nint MouseHook(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var mouse = Marshal.PtrToStructure<MouseLlHookStruct>(lParam);
            if (wParam == 0x0200 && Volatile.Read(ref _warpPending) != 0)
            {
                Interlocked.Exchange(ref _warpPending, 0);
                if (mouse.Point.X == _warpX && mouse.Point.Y == _warpY) return CallNextHookEx(_mouseHook, code, wParam, lParam);
            }
            if (!IsMouseInjected(mouse.Flags))
            {
                var input = new MouseInputEvent(mouse.Point.X, mouse.Point.Y, (uint)wParam, unchecked((int)mouse.MouseData)); MouseChanged?.Invoke(input); if (SuppressMouse?.Invoke(input) == true) return 1;
            }
        }
        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }
    private delegate nint HookProc(int code, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct KbdLlHookStruct { public uint VirtualKey, ScanCode, Flags, Time; public nint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseLlHookStruct { public Point Point; public uint MouseData, Flags, Time; public nint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public nint Window; public uint Message; public nuint WParam; public nint LParam; public uint Time; public Point Point; public uint Private; }
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookEx(int idHook, HookProc callback, nint module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg message, nint window, uint min, uint max);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostThreadMessage(uint thread, uint message, nuint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
