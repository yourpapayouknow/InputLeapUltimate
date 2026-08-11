using System.Runtime.InteropServices;
using InputLeap.Protocol;

namespace InputLeap.Windows;

/// <summary>Window-message clipboard listener with one-shot remote echo suppression.</summary>
public sealed class NativeClipboardListener : IDisposable
{
    private const uint WmClipboardUpdate = 0x031D;
    private readonly nint _window;
    private readonly GCHandle _handle;
    private bool _attached;
    private int _suppressFileChange;
    private long _suppressedFileSequence = -1;
    private readonly ClipboardEchoGuard _echoGuard = new();

    public NativeClipboardListener(nint window)
    {
        _window = window;
        _handle = GCHandle.Alloc(this);
    }

    public event Action<string>? TextChanged;
    public event Action<IReadOnlyList<string>>? FilesChanged;
    public event Action<ClipboardImage>? ImageChanged;

    public bool Attach()
    {
        if (_attached) return true;
        if (!SetWindowSubclass(_window, SubclassProcedure, 1, GCHandle.ToIntPtr(_handle))) return false;
        if (AddClipboardFormatListener(_window)) { _attached = true; return true; }
        RemoveWindowSubclass(_window, SubclassProcedure, 1); return false;
    }

    public bool TrySetRemoteText(string text)
    {
        _echoGuard.MarkRemote(text);
        if (WindowsTextClipboard.SetText(text)) return true;
        _echoGuard.ClearPending();
        return false;
    }

    public bool TrySetRemoteImage(ClipboardImage image)
    {
        if (WindowsImageClipboard.SetImage(image)) { SuppressNextFileChange(GetClipboardSequenceNumber()); return true; }
        Interlocked.Exchange(ref _suppressFileChange, 0);
        Interlocked.Exchange(ref _suppressedFileSequence, -1);
        return false;
    }

    public void SuppressNextFileChange(uint sequence)
    {
        Interlocked.Exchange(ref _suppressedFileSequence, sequence);
        Interlocked.Exchange(ref _suppressFileChange, 1);
    }

    public void SuppressNextFileChange() => SuppressNextFileChange(GetClipboardSequenceNumber());

    internal IReadOnlyList<string>? ReadChangedFiles(Func<IReadOnlyList<string>> readPaths)
        => ReadChangedFiles(readPaths, GetClipboardSequenceNumber());

    internal IReadOnlyList<string>? ReadChangedFiles(
        Func<IReadOnlyList<string>> readPaths,
        uint sequence)
    {
        if (Volatile.Read(ref _suppressFileChange) != 0)
        {
            var suppressedSequence = Interlocked.Read(ref _suppressedFileSequence);
            if (suppressedSequence < 0) return readPaths();
            if ((uint)suppressedSequence == sequence) return null;
            Interlocked.Exchange(ref _suppressFileChange, 0);
            Interlocked.Exchange(ref _suppressedFileSequence, -1);
        }
        return readPaths();
    }

    internal void PublishChange(string? text, IReadOnlyList<string>? paths, ClipboardImage? image = null)
    {
        if (paths is { Count: > 0 }) { FilesChanged?.Invoke(paths); return; }
        if (image is not null) { ImageChanged?.Invoke(image); return; }
        if (text is not null && _echoGuard.ShouldPublish(text)) TextChanged?.Invoke(text);
    }

    public void Dispose()
    {
        if (_attached) { RemoveClipboardFormatListener(_window); RemoveWindowSubclass(_window, SubclassProcedure, 1); _attached = false; }
        if (_handle.IsAllocated) _handle.Free();
    }

    private static nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam, nuint id, nint reference)
    {
        if (message == WmClipboardUpdate && GCHandle.FromIntPtr(reference).Target is NativeClipboardListener listener)
        {
            var paths = listener.ReadChangedFiles(FileClipboardOfferSource.ReadClipboardPaths);
            if (paths is null) return DefSubclassProc(window, message, wParam, lParam);
            var image = paths.Count == 0 ? WindowsImageClipboard.GetImage() : null;
            var text = paths.Count == 0 && image is null ? WindowsTextClipboard.GetText() : null;
            listener.PublishChange(text, paths, image);
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }

    private delegate nint SubclassProc(nint window, uint message, nuint wParam, nint lParam, nuint id, nint reference);
    private static readonly SubclassProc SubclassProcedure = WindowProcedure;

    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RemoveClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("comctl32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowSubclass(nint window, SubclassProc procedure, nuint id, nint reference);
    [DllImport("comctl32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RemoveWindowSubclass(nint window, SubclassProc procedure, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
}
