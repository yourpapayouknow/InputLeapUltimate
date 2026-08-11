using System.Runtime.InteropServices;

namespace InputLeap.Windows;

public readonly record struct MouseInputEvent(int X, int Y, uint Message, int Data);
public readonly record struct PrimaryMouseMotion(int X, int Y, uint Mark);
public readonly record struct SecondaryMouseMotion(int DeltaX, int DeltaY, uint Mark);

public sealed class WindowsInputCapture : IDisposable
{
    private const int WhKeyboardLl = 13, WhMouseLl = 14;
    private const uint LlkhfInjected = 0x10, LlmhfInjected = 0x1, WmQuit = 0x0012, WmMark = 0x8001;
    private readonly HookProc _keyboardProc, _mouseProc;
    private readonly ManualResetEventSlim _started = new(false);
    private readonly WindowsMouseMotionLifecycle _motion = new();
    private nint _keyboardHook, _mouseHook; private Thread? _thread; private uint _threadId; private Exception? _startError;
    private int _warpX, _warpY, _warpPending;
    public event Action<ushort, bool>? KeyChanged;
    public event Action<MouseInputEvent>? MouseChanged;
    public Func<ushort, bool, bool>? SuppressKey { get; set; }
    public Func<MouseInputEvent, bool>? SuppressMouse { get; set; }
    public Func<PrimaryMouseMotion, bool>? SuppressPrimaryMotion { get; set; }
    public Func<SecondaryMouseMotion, bool>? SuppressSecondaryMotion { get; set; }
    public uint CurrentMark => _motion.Mark;
    public bool IsOnScreen => _motion.IsOnScreen;

    public WindowsInputCapture() { _keyboardProc = KeyboardHook; _mouseProc = MouseHook; }
    public void Start() { if (_thread is not null) return; if (GetCursorPos(out var point)) _motion.SaveMousePosition(point.X, point.Y); _started.Reset(); _startError = null; _thread = new Thread(Run) { IsBackground = true, Name = "InputLeap input capture" }; _thread.Start(); _started.Wait(); if (_startError is not null) { _thread = null; throw new InvalidOperationException("Could not install low-level input hooks.", _startError); } }
    public void Stop() { var thread = _thread; if (thread is null) return; if (_threadId != GetCurrentThreadId()) { PostThreadMessage(_threadId, WmQuit, 0, 0); thread.Join(); } _thread = null; }
    public void Dispose() => Stop();
    public bool CanLeave() => GetCursorPos(out _);
    public bool Leave(int centerX, int centerY) { if (!CanLeave() || !WarpCursor(centerX, centerY)) return false; NextMark(); _motion.Leave(centerX, centerY); return true; }
    public bool Enter(int x, int y) { if (!WarpCursor(x, y)) return false; NextMark(); _motion.Enter(x, y); return true; }
    public static bool IsInjected(uint flags) => (flags & LlkhfInjected) != 0;
    public static bool IsMouseInjected(uint flags) => (flags & LlmhfInjected) != 0;
    private void Run() { _threadId = GetCurrentThreadId(); try { _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, 0, 0); _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, 0, 0); if (_keyboardHook == 0 || _mouseHook == 0) throw new InvalidOperationException(); } catch (Exception error) { _startError = error; _started.Set(); return; } _started.Set(); while (GetMessage(out var message, 0, 0, 0) > 0) if (message.Message == WmMark) _motion.ReceiveMark((uint)message.WParam); if (_keyboardHook != 0) UnhookWindowsHookEx(_keyboardHook); if (_mouseHook != 0) UnhookWindowsHookEx(_mouseHook); _keyboardHook = _mouseHook = 0; _threadId = 0; }
    private nint KeyboardHook(int code, nint wParam, nint lParam) { if (code >= 0) { var key = Marshal.PtrToStructure<KbdLlHookStruct>(lParam); if (!IsInjected(key.Flags) && wParam is 0x100 or 0x104 or 0x101 or 0x105) { var down = wParam is 0x100 or 0x104; KeyChanged?.Invoke((ushort)key.VirtualKey, down); if (SuppressKey?.Invoke((ushort)key.VirtualKey, down) == true) return 1; } } return CallNextHookEx(_keyboardHook, code, wParam, lParam); }
    private nint MouseHook(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var mouse = Marshal.PtrToStructure<MouseLlHookStruct>(lParam);
            if (IsMouseInjected(mouse.Flags)) return CallNextHookEx(_mouseHook, code, wParam, lParam);
            if (wParam == 0x0200)
            {
                if (Volatile.Read(ref _warpPending) != 0 && mouse.Point.X == _warpX && mouse.Point.Y == _warpY)
                {
                    Interlocked.Exchange(ref _warpPending, 0);
                    return _motion.IsOnScreen ? CallNextHookEx(_mouseHook, code, wParam, lParam) : 1;
                }
                var bounds = VirtualDesktopBounds.Current; var center = VirtualDesktopBounds.PrimaryCenter;
                var motion = _motion.Move(mouse.Point.X, mouse.Point.Y, bounds, center.X, center.Y);
                if (motion.NeedsWarp) WarpCursorNoFlush(center.X, center.Y);
                if (motion.Kind == WindowsMouseMotionKind.Primary && SuppressPrimaryMotion?.Invoke(new PrimaryMouseMotion(motion.X, motion.Y, motion.Mark)) == true) return 1;
                if (motion.Kind == WindowsMouseMotionKind.Secondary && SuppressSecondaryMotion?.Invoke(new SecondaryMouseMotion(motion.X, motion.Y, motion.Mark)) == true) return 1;
                return _motion.IsOnScreen ? CallNextHookEx(_mouseHook, code, wParam, lParam) : 1;
            }
            var input = new MouseInputEvent(mouse.Point.X, mouse.Point.Y, (uint)wParam, unchecked((int)mouse.MouseData)); MouseChanged?.Invoke(input); if (SuppressMouse?.Invoke(input) == true) return 1;
        }
        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }
    private bool WarpCursor(int x, int y) { _motion.PreWarp(x, y); _warpX = x; _warpY = y; Interlocked.Exchange(ref _warpPending, 1); var moved = SetCursorPos(x, y); Thread.Yield(); _motion.PostWarp(); if (moved) return true; Interlocked.Exchange(ref _warpPending, 0); return false; }
    private void WarpCursorNoFlush(int x, int y) => _ = WarpCursor(x, y);
    private void NextMark() { var mark = _motion.NextMark(); if (_threadId == 0 || !PostThreadMessage(_threadId, WmMark, mark, 0)) _motion.ReceiveMark(mark); }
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
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostThreadMessage(uint thread, uint message, nuint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}

internal enum WindowsMouseMotionKind { Ignored, Primary, Secondary, BogusSecondary }
internal readonly record struct WindowsMouseMotion(WindowsMouseMotionKind Kind, int X, int Y, uint Mark)
{
    public bool NeedsWarp => Kind is WindowsMouseMotionKind.Secondary or WindowsMouseMotionKind.BogusSecondary;
}

internal sealed class WindowsMouseMotionLifecycle
{
    private int _xCursor, _yCursor;
    private bool _hasPosition, _warping;
    public bool IsOnScreen { get; private set; } = true;
    public uint Mark { get; private set; }
    public uint MarkReceived { get; private set; }

    public void SaveMousePosition(int x, int y) { _xCursor = x; _yCursor = y; _hasPosition = true; }
    public uint NextMark() => ++Mark;
    public void ReceiveMark(uint mark) => MarkReceived = mark;
    public void Leave(int x, int y) { SaveMousePosition(x, y); IsOnScreen = false; }
    public void Enter(int x, int y) { SaveMousePosition(x, y); IsOnScreen = true; }
    public void PreWarp(int x, int y) { SaveMousePosition(x, y); _warping = true; }
    public void PostWarp() => _warping = false;

    public WindowsMouseMotion Move(int x, int y, VirtualDesktopBounds bounds, int centerX, int centerY)
    {
        if (!_hasPosition) { SaveMousePosition(x, y); return new(WindowsMouseMotionKind.Ignored, 0, 0, Mark); }
        var deltaX = x - _xCursor; var deltaY = y - _yCursor;
        if (_warping || Mark != MarkReceived || deltaX == 0 && deltaY == 0) return new(WindowsMouseMotionKind.Ignored, 0, 0, Mark);
        SaveMousePosition(x, y);
        if (IsOnScreen) return new(WindowsMouseMotionKind.Primary, x, y, Mark);
        const int bogusZoneSize = 10;
        var bogus = -deltaX + bogusZoneSize > centerX - bounds.X ||
                    deltaX + bogusZoneSize > bounds.X + bounds.Width - centerX ||
                    -deltaY + bogusZoneSize > centerY - bounds.Y ||
                    deltaY + bogusZoneSize > bounds.Y + bounds.Height - centerY;
        return new(bogus ? WindowsMouseMotionKind.BogusSecondary : WindowsMouseMotionKind.Secondary, deltaX, deltaY, Mark);
    }
}
