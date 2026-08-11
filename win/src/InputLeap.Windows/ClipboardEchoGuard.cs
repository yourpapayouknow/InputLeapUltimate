namespace InputLeap.Windows;

/// <summary>Suppresses the single clipboard notification caused by a remote update.</summary>
public sealed class ClipboardEchoGuard
{
    private string? _pendingRemoteText;

    public void MarkRemote(string text) => _pendingRemoteText = text;

    public void ClearPending() => _pendingRemoteText = null;

    public bool ShouldPublish(string text)
    {
        if (!string.Equals(_pendingRemoteText, text, StringComparison.Ordinal))
            return true;

        _pendingRemoteText = null;
        return false;
    }
}
