using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace InputLeap.Windows;

[ComVisible(true)]
[Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDataObjectAsyncCapability
{
    void SetAsyncMode([MarshalAs(UnmanagedType.Bool)] bool asyncMode);
    void GetAsyncMode([MarshalAs(UnmanagedType.Bool)] out bool asyncMode);
    void StartOperation(nint reserved);
    void InOperation([MarshalAs(UnmanagedType.Bool)] out bool inOperation);
    void EndOperation(int result, nint reserved, uint effects);
}

/// <summary>Explorer asks this COM data object for CF_HDROP only when the user pastes.</summary>
[ComVisible(true)]
public sealed class DelayedFileDropDataObject(Func<Task<IReadOnlyList<string>>> resolvePaths) : IDataObject, IDataObjectAsyncCapability
{
    private const short CfHDrop = 15;
    private const uint GmemMoveable = 0x0002;
    private volatile bool _asyncMode = true;
    private volatile bool _inOperation;

    public void GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        if (format.cfFormat != CfHDrop || format.dwAspect != DVASPECT.DVASPECT_CONTENT || (format.tymed & TYMED.TYMED_HGLOBAL) == 0) throw new COMException("Unsupported clipboard format.", unchecked((int)0x80040064));
        var paths = resolvePaths().GetAwaiter().GetResult();
        if (paths.Count == 0) throw new COMException("File transfer cancelled.", unchecked((int)0x80040064));
        medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = CreateDropFiles(paths) };
    }

    public int QueryGetData(ref FORMATETC format) => format.cfFormat == CfHDrop && format.dwAspect == DVASPECT.DVASPECT_CONTENT && (format.tymed & TYMED.TYMED_HGLOBAL) != 0 ? 0 : unchecked((int)0x80040064);
    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new COMException("Not supported.", unchecked((int)0x80004001));
    public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) { formatOut = formatIn; return 1; }
    public void SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) => throw new COMException("Not supported.", unchecked((int)0x80004001));
    public IEnumFORMATETC EnumFormatEtc(DATADIR direction) => direction == DATADIR.DATADIR_GET ? new FormatEnumerator() : throw new COMException("Not supported.", unchecked((int)0x80004001));
    public int DAdvise(ref FORMATETC format, ADVF advf, IAdviseSink adviseSink, out int connection) { connection = 0; return unchecked((int)0x80004001); }
    public void DUnadvise(int connection) => throw new COMException("Not supported.", unchecked((int)0x80004001));
    public int EnumDAdvise(out IEnumSTATDATA enumAdvise) { enumAdvise = null!; return unchecked((int)0x80004001); }
    public void SetAsyncMode(bool asyncMode) => _asyncMode = asyncMode;
    public void GetAsyncMode(out bool asyncMode) => asyncMode = _asyncMode;
    public void StartOperation(nint reserved) => _inOperation = true;
    public void InOperation(out bool inOperation) => inOperation = _inOperation;
    public void EndOperation(int result, nint reserved, uint effects) => _inOperation = false;

    private static nint CreateDropFiles(IReadOnlyList<string> paths)
    {
        var text = string.Join('\0', paths.Select(Path.GetFullPath)) + "\0\0"; var bytes = Encoding.Unicode.GetBytes(text); const int headerSize = 20;
        var memory = GlobalAlloc(GmemMoveable, (nuint)(headerSize + bytes.Length)); if (memory == 0) throw new OutOfMemoryException();
        var pointer = GlobalLock(memory); if (pointer == 0) { GlobalFree(memory); throw new OutOfMemoryException(); }
        try { Marshal.WriteInt32(pointer, 0, headerSize); Marshal.WriteInt32(pointer, 16, 1); Marshal.Copy(bytes, 0, pointer + headerSize, bytes.Length); }
        finally { GlobalUnlock(memory); }
        return memory;
    }

    private sealed class FormatEnumerator : IEnumFORMATETC
    {
        private bool _served;
        public int Next(int count, FORMATETC[] formats, int[] fetched) { if (_served || count < 1) return 1; formats[0] = new FORMATETC { cfFormat = CfHDrop, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL }; if (fetched is { Length: > 0 }) fetched[0] = 1; _served = true; return 0; }
        public int Skip(int count) { _served = true; return 1; }
        public int Reset() { _served = false; return 0; }
        public void Clone(out IEnumFORMATETC enumerator) => enumerator = new FormatEnumerator();
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
}
