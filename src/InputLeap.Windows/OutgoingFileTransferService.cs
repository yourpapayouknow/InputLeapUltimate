using System.Runtime.Versioning;
using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Windows;

[SupportedOSPlatform("windows")]
public sealed class OutgoingFileTransferService(FileClipboardOfferSource source, OutgoingFileTransferCache cache, ControlTlsConfiguration tls)
{
    public async Task SendRequestedAsync(FileClipboardRequest request, string host, int port = QuicFileMessage.DefaultPort, CancellationToken cancellationToken = default)
    {
        if (request.OfferId != source.Offer.Id || request.ItemIds.Any(id => !source.Paths.ContainsKey(id))) throw new InvalidDataException("Request does not match offered files.");
        foreach (var itemId in request.ItemIds)
        {
            var payload = cache.Prepare(source, itemId);
            try { await QuicFileTransferSender.SendFileAsync(payload.Path, host, port, tls, itemId, cancellationToken); }
            finally { if (payload.IsArchive) cache.Clean(itemId); }
        }
    }
}
