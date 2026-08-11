using System.Runtime.Versioning;
using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Windows;

[SupportedOSPlatform("windows")]
public sealed class OutgoingFileTransferService(FileClipboardOfferSource source, OutgoingFileTransferCache cache, ControlTlsConfiguration tls)
{
    public async Task<IReadOnlyList<Guid>> SendRequestedAsync(FileClipboardRequest request, string host, int port = QuicFileMessage.DefaultPort, CancellationToken cancellationToken = default)
    {
        if (request.OfferId != source.Offer.Id || request.ItemIds.Any(id => !source.Paths.ContainsKey(id))) throw new InvalidDataException("Request does not match offered files.");
        var failed = new List<Guid>();
        foreach (var itemId in request.ItemIds)
        {
            OutgoingFilePayload? payload = null;
            try { payload = await Task.Run(() => cache.Prepare(source, itemId), cancellationToken).ConfigureAwait(false); await QuicFileTransferSender.SendFileAsync(payload.Path, host, port, tls, itemId, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { failed.Add(itemId); }
            finally { if (payload?.IsArchive == true) cache.Clean(itemId); }
        }
        return failed;
    }
}
