using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace InputLeap.Windows;

/// <summary>Owns an OLE delayed CF_HDROP clipboard object on its STA message loop.</summary>
[SupportedOSPlatform("windows")]
public sealed class DelayedFileDropClipboard(Func<Task<IReadOnlyList<string>>> resolvePaths) : IDisposable
{
    private const uint WmQuit = 0x0012;
    private readonly ManualResetEventSlim _ready = new();
    private Thread? _thread;
    private uint _threadId;
    private Exception? _error;

    public void Publish()
    {
        if (_thread is not null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "InputLeap delayed file clipboard" };
        _thread.SetApartmentState(ApartmentState.STA); _thread.Start(); _ready.Wait();
        if (_error is not null) throw new InvalidOperationException("Could not publish delayed file clipboard.", _error);
    }

    public void Dispose()
    {
        var thread = _thread; if (thread is null) return;
        // Let an in-flight Explorer paste finish without blocking the WinUI thread.
        PostThreadMessage(_threadId, WmQuit, 0, 0); _thread = null;
    }

    private void Run()
    {
        DelayedFileDropDataObject? dataObject = null; var initialized = false;
        try
        {
            if (OleInitialize(0) < 0) throw new COMException("OLE initialization failed.");
            initialized = true;
            PeekMessage(out _, 0, 0, 0, 0); _threadId = GetCurrentThreadId();
            dataObject = new DelayedFileDropDataObject(resolvePaths);
            if (OleSetClipboard(dataObject) < 0) throw new COMException("OleSetClipboard failed.");
            _ready.Set();
            while (GetMessage(out var message, 0, 0, 0) > 0) { TranslateMessage(ref message); DispatchMessage(ref message); }
        }
        catch (Exception error) { _error = error; _ready.Set(); }
        finally { if (dataObject is not null && OleIsCurrentClipboard(dataObject) == 0) OleSetClipboard(null); if (initialized) OleUninitialize(); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Msg { public nint Window; public uint Message; public nuint WParam; public nint LParam; public uint Time; public int X, Y; public uint Private; }
    [DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("ole32.dll")] private static extern int OleSetClipboard(IDataObject? data);
    [DllImport("ole32.dll")] private static extern int OleIsCurrentClipboard(IDataObject data);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Msg message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg message, nint window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Msg message);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref Msg message);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostThreadMessage(uint thread, uint message, nuint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
