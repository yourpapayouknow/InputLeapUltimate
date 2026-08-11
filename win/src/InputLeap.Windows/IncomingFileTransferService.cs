using InputLeap.Protocol;

namespace InputLeap.Windows;

public sealed class IncomingFileTransferService(string cacheDirectory)
{
    public string Complete(FileClipboardItem item, string receivedPath)
    {
        if (item.Kind == FileClipboardItemKind.File) return receivedPath;
        if (item.ArchiveFormat != FileClipboardArchiveFormat.Zip) throw new InvalidDataException("Directory transfer is not a ZIP archive.");
        var destination = Path.Combine(cacheDirectory, item.Id.ToString("N"));
        try { return SafeDirectoryArchive.ExtractSingleRoot(receivedPath, destination, item.Name); }
        catch { if (Directory.Exists(destination)) Directory.Delete(destination, true); throw; }
    }

    public void Clean(Guid itemId)
    {
        var directory = Path.Combine(cacheDirectory, itemId.ToString("N"));
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
