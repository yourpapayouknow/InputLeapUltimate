using InputLeap.Protocol;

namespace InputLeap.Windows;

public sealed record OutgoingFilePayload(Guid ItemId, string Path, bool IsArchive);

public sealed class OutgoingFileTransferCache(string cacheDirectory)
{
    public OutgoingFilePayload Prepare(FileClipboardOfferSource source, Guid itemId)
    {
        if (!source.Paths.TryGetValue(itemId, out var path)) throw new InvalidDataException("Requested item was not offered.");
        var item = source.Offer.Items.Single(candidate => candidate.Id == itemId);
        if (item.Kind == FileClipboardItemKind.File) return new OutgoingFilePayload(itemId, path, false);
        var directory = Path.Combine(cacheDirectory, itemId.ToString("N")); Directory.CreateDirectory(directory);
        var archive = Path.Combine(directory, item.Name + ".zip");
        try { SafeDirectoryArchive.Create(path, archive); return new OutgoingFilePayload(itemId, archive, true); }
        catch { Clean(itemId); throw; }
    }

    public void Clean(Guid itemId)
    {
        var directory = Path.Combine(cacheDirectory, itemId.ToString("N"));
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
