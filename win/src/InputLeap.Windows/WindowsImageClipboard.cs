using System.Runtime.InteropServices;
using InputLeap.Protocol;

namespace InputLeap.Windows;

public static class WindowsImageClipboard
{
    private const uint CfDib = 8, GmemMoveable = 0x0002;
    private static readonly uint PngFormat = RegisterClipboardFormat("PNG");

    public static ClipboardImage? GetImage()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (attempt > 0) Thread.Sleep(20);
            if (!OpenClipboard(0)) { Thread.Sleep(20); continue; }
            try
            {
                var format = PreferredFormat(IsClipboardFormatAvailable(PngFormat), IsClipboardFormatAvailable(CfDib));
                if (format == 0) return null;
                var handle = GetClipboardData(format); if (handle == 0) continue;
                var size = GlobalSize(handle); if (size == 0 || size > int.MaxValue) continue;
                var pointer = GlobalLock(handle); if (pointer == 0) continue;
                try
                {
                    var data = new byte[(int)size]; Marshal.Copy(pointer, data, 0, data.Length);
                    return new(format == CfDib ? ClipboardPayload.BitmapFormat : ClipboardPayload.PngFormat, data);
                }
                finally { GlobalUnlock(handle); }
            }
            finally { CloseClipboard(); }
        }
        return null;
    }

    internal static uint PreferredFormat(bool pngAvailable, bool dibAvailable) => pngAvailable ? PngFormat : dibAvailable ? CfDib : 0;

    public static bool SetImage(ClipboardImage image)
    {
        var format = image.Format switch { ClipboardPayload.BitmapFormat => CfDib, ClipboardPayload.PngFormat => PngFormat, _ => 0u };
        if (format == 0 || image.Data.Length == 0 || !OpenClipboard(0)) return false;
        try
        {
            if (!EmptyClipboard()) return false;
            var handle = GlobalAlloc(GmemMoveable, (nuint)image.Data.Length); if (handle == 0) return false;
            var pointer = GlobalLock(handle); if (pointer == 0) { GlobalFree(handle); return false; }
            try { Marshal.Copy(image.Data, 0, pointer, image.Data.Length); }
            finally { GlobalUnlock(handle); }
            if (SetClipboardData(format, handle) != 0) return true;
            GlobalFree(handle); return false;
        }
        finally { CloseClipboard(); }
    }

    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint RegisterClipboardFormat(string format);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nuint GlobalSize(nint memory);
}
