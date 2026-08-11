using System.Runtime.InteropServices;

namespace InputLeap.Windows;

/// <summary>Small Shell notification icon bound to the WinUI top-level window.</summary>
public sealed class NativeTrayIcon : IDisposable
{
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NifMessage = 1, NifIcon = 2, NifTip = 4;
    private const uint WmApp = 0x8000, CallbackMessage = WmApp + 72, WmLButtonUp = 0x0202, WmRButtonUp = 0x0205, TpmReturnCmd = 0x0100;
    private readonly nint _window;
    private readonly SubclassProc _procedure;
    private GCHandle _self;
    private bool _installed;

    public event Action? ActivateRequested;
    public event Action? ExitRequested;

    public NativeTrayIcon(nint window, string tooltip)
    {
        _window = window; _procedure = WindowProcedure; _self = GCHandle.Alloc(this);
        if (!SetWindowSubclass(window, _procedure, 72, GCHandle.ToIntPtr(_self))) { _self.Free(); throw new InvalidOperationException("Could not install tray callback."); }
        _installed = true; Update(tooltip, NimAdd);
    }

    public void SetToolTip(string tooltip) => Update(tooltip, NimModify);

    public void Dispose()
    {
        Update(string.Empty, NimDelete);
        if (_installed) { RemoveWindowSubclass(_window, _procedure, 72); _installed = false; }
        if (_self.IsAllocated) _self.Free();
    }

    private void Update(string tooltip, uint operation)
    {
        var data = new NotifyIconData { cbSize = Marshal.SizeOf<NotifyIconData>(), hWnd = _window, uID = 1, uFlags = NifMessage | NifIcon | (operation == NimDelete ? 0u : NifTip), uCallbackMessage = CallbackMessage, hIcon = LoadIcon(0, 32512), szTip = tooltip[..Math.Min(tooltip.Length, 127)] };
        if (!ShellNotifyIcon(operation, ref data) && operation != NimDelete) throw new InvalidOperationException("Could not create notification icon.");
    }

    private nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam, nuint id, nint reference)
    {
        if (message == CallbackMessage && (uint)lParam is WmLButtonUp or WmRButtonUp) ShowMenu();
        return DefSubclassProc(window, message, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenu(menu, 0, 1, "Show InputLeap"); AppendMenu(menu, 0, 2, "Exit"); GetCursorPos(out var point); SetForegroundWindow(_window);
            switch (TrackPopupMenu(menu, TpmReturnCmd, point.X, point.Y, 0, _window, 0)) { case 1: ActivateRequested?.Invoke(); break; case 2: ExitRequested?.Invoke(); break; }
        }
        finally { DestroyMenu(menu); }
    }

    private delegate nint SubclassProc(nint window, uint message, nuint wParam, nint lParam, nuint id, nint reference);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct NotifyIconData { public int cbSize; public nint hWnd; public uint uID, uFlags, uCallbackMessage; public nint hIcon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("comctl32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowSubclass(nint window, SubclassProc procedure, nuint id, nint reference);
    [DllImport("comctl32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RemoveWindowSubclass(nint window, SubclassProc procedure, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint LoadIcon(nint instance, int icon);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AppendMenu(nint menu, uint flags, nuint id, string text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rectangle);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyMenu(nint menu);
}
