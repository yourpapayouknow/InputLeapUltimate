using InputLeap.Protocol;

namespace InputLeap.Core;

/// <summary>Coordinates a delayed clipboard request without reading source data before paste.</summary>
public sealed class LazyFilePasteCoordinator
{
    private sealed class Entry(FileClipboardOffer offer, FileClipboardItem item, Action<FileClipboardRequest> request)
    {
        public FileClipboardOffer Offer { get; } = offer;
        public FileClipboardItem Item { get; } = item;
        public Action<FileClipboardRequest> Request { get; } = request;
        public TaskCompletionSource<string?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Requested { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Entry> _entries = [];

    public void Install(FileClipboardOffer offer, Action<FileClipboardRequest> sendRequest)
    {
        lock (_gate)
        {
            foreach (var entry in _entries.Values) entry.Completion.TrySetResult(null);
            _entries.Clear();
            foreach (var item in offer.Items) _entries[item.Id] = new Entry(offer, item, sendRequest);
        }
    }

    public Task<string?> ResolveAsync(Guid itemId)
    {
        Entry? entry; FileClipboardRequest? request = null;
        lock (_gate)
        {
            if (!_entries.TryGetValue(itemId, out entry)) return Task.FromResult<string?>(null);
            if (!entry.Requested) { entry.Requested = true; request = new FileClipboardRequest(entry.Offer.Id, [itemId]); }
        }
        if (request is not null) entry.Request(request);
        return entry.Completion.Task;
    }

    public FileClipboardItem? Item(Guid transferId)
    {
        lock (_gate) return _entries.TryGetValue(transferId, out var entry) ? entry.Item : null;
    }

    public void Complete(Guid transferId, string path)
    {
        lock (_gate) if (_entries.TryGetValue(transferId, out var entry)) entry.Completion.TrySetResult(path);
    }

    public void Fail(Guid transferId)
    {
        lock (_gate) if (_entries.Remove(transferId, out var entry)) entry.Completion.TrySetResult(null);
    }

    public void Cancel(FileClipboardRequest request)
    {
        lock (_gate) foreach (var id in request.ItemIds.Where(id => _entries.TryGetValue(id, out var entry) && entry.Offer.Id == request.OfferId)) { _entries[id].Completion.TrySetResult(null); _entries.Remove(id); }
    }

    public void CancelAll()
    {
        lock (_gate) { foreach (var entry in _entries.Values) entry.Completion.TrySetResult(null); _entries.Clear(); }
    }

    public void HandleSessionState(SessionState state)
    {
        if (state is SessionState.Disconnected or SessionState.Connecting or SessionState.Failed) CancelAll();
    }
}
