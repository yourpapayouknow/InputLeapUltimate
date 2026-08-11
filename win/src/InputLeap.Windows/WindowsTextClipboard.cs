using System.Runtime.InteropServices;

namespace InputLeap.Windows;

public static class WindowsTextClipboard
{
    private const uint CfUnicodeText = 13, GmemMoveable = 0x0002;

    public static string? GetText()
    {
        if (!OpenClipboard(0)) return null;
        try
        {
            var handle = GetClipboardData(CfUnicodeText); if (handle == 0) return null;
            var pointer = GlobalLock(handle); if (pointer == 0) return null;
            try { return Marshal.PtrToStringUni(pointer); }
            finally { GlobalUnlock(handle); }
        }
        finally { CloseClipboard(); }
    }

    public static bool SetText(string text)
    {
        if (!OpenClipboard(0)) return false;
        try
        {
            if (!EmptyClipboard()) return false;
            var bytes = checked((text.Length + 1) * sizeof(char)); var handle = GlobalAlloc(GmemMoveable, (nuint)bytes); if (handle == 0) return false;
            var pointer = GlobalLock(handle); if (pointer == 0) { GlobalFree(handle); return false; }
            try { Marshal.Copy((text + '\0').ToCharArray(), 0, pointer, text.Length + 1); }
            finally { GlobalUnlock(handle); }
            if (SetClipboardData(CfUnicodeText, handle) != 0) return true;
            GlobalFree(handle); return false;
        }
        finally { CloseClipboard(); }
    }

    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
}
