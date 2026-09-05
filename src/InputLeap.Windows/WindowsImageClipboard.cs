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

    private static void Log(string message)
    {
        try
        {
            var logPath = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "InputLeap", "debug.log");
            System.IO.File.AppendAllText(logPath, $"[{System.DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}\r\n");
        }
        catch { }
    }

    public static bool SetImage(ClipboardImage image)
    {
        var format = image.Format switch { ClipboardPayload.BitmapFormat => CfDib, ClipboardPayload.PngFormat => PngFormat, _ => 0u };
        Log($"SetImage started: format={format}, size={image.Data.Length}");
        if (format == 0 || image.Data.Length == 0) { Log("SetImage: format or data is invalid"); return false; }
        if (!OpenClipboard(0)) { Log($"SetImage: OpenClipboard failed, error={Marshal.GetLastWin32Error()}"); return false; }
        try
        {
            if (!EmptyClipboard()) { Log($"SetImage: EmptyClipboard failed, error={Marshal.GetLastWin32Error()}"); return false; }
            var handle = GlobalAlloc(GmemMoveable, (nuint)image.Data.Length);
            if (handle == 0) { Log($"SetImage: GlobalAlloc failed, error={Marshal.GetLastWin32Error()}"); return false; }
            var pointer = GlobalLock(handle);
            if (pointer == 0) { Log($"SetImage: GlobalLock failed, error={Marshal.GetLastWin32Error()}"); GlobalFree(handle); return false; }
            try { Marshal.Copy(image.Data, 0, pointer, image.Data.Length); }
            finally { GlobalUnlock(handle); }
            var result = SetClipboardData(format, handle);
            if (result != 0) { Log("SetImage: SetClipboardData succeeded"); return true; }
            Log($"SetImage: SetClipboardData failed, error={Marshal.GetLastWin32Error()}");
            GlobalFree(handle); return false;
        }
        catch (System.Exception ex)
        {
            Log($"SetImage: exception={ex.Message}\n{ex.StackTrace}");
            return false;
        }
        finally { CloseClipboard(); }
    }

    public static bool SetImageAndDib(ClipboardImage image, byte[]? dibData)
    {
        var format = image.Format switch { ClipboardPayload.BitmapFormat => CfDib, ClipboardPayload.PngFormat => PngFormat, _ => 0u };
        Log($"SetImageAndDib started: format={format}, size={image.Data.Length}, dibSize={dibData?.Length ?? 0}");
        if (format == 0 || image.Data.Length == 0) { Log("SetImageAndDib: format or data is invalid"); return false; }
        if (!OpenClipboard(0)) { Log($"SetImageAndDib: OpenClipboard failed, error={Marshal.GetLastWin32Error()}"); return false; }
        try
        {
            if (!EmptyClipboard()) { Log($"SetImageAndDib: EmptyClipboard failed, error={Marshal.GetLastWin32Error()}"); return false; }
            
            // 1. Set the original format (e.g. PNG)
            var handle = GlobalAlloc(GmemMoveable, (nuint)image.Data.Length);
            if (handle != 0)
            {
                var pointer = GlobalLock(handle);
                if (pointer != 0)
                {
                    try { Marshal.Copy(image.Data, 0, pointer, image.Data.Length); }
                    finally { GlobalUnlock(handle); }
                    if (SetClipboardData(format, handle) == 0)
                    {
                        Log($"SetImageAndDib: SetClipboardData failed for format={format}, error={Marshal.GetLastWin32Error()}");
                        GlobalFree(handle);
                    }
                    else
                    {
                        Log($"SetImageAndDib: SetClipboardData succeeded for format={format}");
                    }
                }
                else 
                { 
                    Log($"SetImageAndDib: GlobalLock failed for format={format}, error={Marshal.GetLastWin32Error()}"); 
                    GlobalFree(handle); 
                }
            }
            else { Log($"SetImageAndDib: GlobalAlloc failed for format={format}, error={Marshal.GetLastWin32Error()}"); }

            // 2. Set the DIB format if available and not original
            if (dibData != null && dibData.Length > 0 && format != CfDib)
            {
                var dibHandle = GlobalAlloc(GmemMoveable, (nuint)dibData.Length);
                if (dibHandle != 0)
                {
                    var dibPointer = GlobalLock(dibHandle);
                    if (dibPointer != 0)
                    {
                        try { Marshal.Copy(dibData, 0, dibPointer, dibData.Length); }
                        finally { GlobalUnlock(dibPointer); }
                        if (SetClipboardData(CfDib, dibHandle) == 0)
                        {
                            Log($"SetImageAndDib: SetClipboardData failed for CfDib, error={Marshal.GetLastWin32Error()}");
                            GlobalFree(dibHandle);
                        }
                        else
                        {
                            Log("SetImageAndDib: SetClipboardData succeeded for CfDib");
                        }
                    }
                    else 
                    { 
                        Log($"SetImageAndDib: GlobalLock failed for CfDib, error={Marshal.GetLastWin32Error()}"); 
                        GlobalFree(dibHandle); 
                    }
                }
                else { Log($"SetImageAndDib: GlobalAlloc failed for CfDib, error={Marshal.GetLastWin32Error()}"); }
            }
            return true;
        }
        catch (System.Exception ex)
        {
            Log($"SetImageAndDib: exception={ex.Message}\n{ex.StackTrace}");
            return false;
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
