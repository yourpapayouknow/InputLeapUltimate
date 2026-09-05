using System.Runtime.InteropServices;
using System.Text;
using InputLeap.Protocol;
using InputLeap.Core;

namespace InputLeap.Windows;

public sealed class FileClipboardOfferSource(FileClipboardOffer offer, IReadOnlyDictionary<Guid, string> paths)
{
    public FileClipboardOffer Offer { get; } = offer;
    public IReadOnlyDictionary<Guid, string> Paths { get; } = paths;

    private static ulong GetDirectorySize(string path, ulong limit)
    {
        ulong size = 0;
        var di = new DirectoryInfo(path);
        foreach (var fi in di.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            size += (ulong)fi.Length;
            if (size > limit) return size;
        }
        return size;
    }

    public static FileClipboardOfferSource FromPaths(IEnumerable<string> sourcePaths, Guid? offerId = null)
    {
        var paths = sourcePaths.Select(Path.GetFullPath).ToArray();
        var items = new List<FileClipboardItem>(); var byId = new Dictionary<Guid, string>();
        var limit = QuicFileMessage.MaximumFileSize;
        foreach (var path in paths)
        {
            FileSystemInfo info = File.Exists(path) ? new FileInfo(path) : Directory.Exists(path) ? new DirectoryInfo(path) : throw new FileNotFoundException("Clipboard source disappeared.", path);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Reparse points cannot be transferred.");
            var id = Guid.NewGuid(); var directory = info is DirectoryInfo;
            var size = directory ? 0UL : (ulong)((FileInfo)info).Length;
            if (directory)
            {
                var dirSize = GetDirectorySize(path, limit);
                if (dirSize > limit) throw new InvalidDataException($"Directory uncompressed size exceeds 256MiB limit.");
            }
            else
            {
                if (size > limit) throw new InvalidDataException($"File size exceeds 256MiB limit.");
            }
            items.Add(new FileClipboardItem(id, info.Name, directory ? FileClipboardItemKind.Directory : FileClipboardItemKind.File, size, new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(), directory ? FileClipboardArchiveFormat.Zip : null));
            byId[id] = path;
        }
        return new FileClipboardOfferSource(new FileClipboardOffer(offerId ?? Guid.NewGuid(), items), byId);
    }

    public static IReadOnlyList<string> ReadClipboardPaths()
    {
        const uint CfHDrop = 15;
        if (!OpenClipboard(0)) return [];
        try
        {
            var handle = GetClipboardData(CfHDrop); if (handle == 0) return [];
            var count = DragQueryFile(handle, 0xFFFFFFFF, null, 0); var paths = new List<string>((int)count);
            for (uint i = 0; i < count; i++) { var length = DragQueryFile(handle, i, null, 0); var buffer = new StringBuilder((int)length + 1); DragQueryFile(handle, i, buffer, (uint)buffer.Capacity); paths.Add(buffer.ToString()); }
            return paths;
        }
        finally { CloseClipboard(); }
    }

    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFile(nint drop, uint index, StringBuilder? file, uint length);
}
