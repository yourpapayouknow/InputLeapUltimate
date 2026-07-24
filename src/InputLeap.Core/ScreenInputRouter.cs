namespace InputLeap.Core;

/// <summary>Tracks which configured screen owns captured input.</summary>
public sealed class ScreenInputRouter(ServerScreenLayout layout)
{
    public string ActiveScreenName { get; private set; } = layout.LocalScreenName;
    public bool IsLocal => string.Equals(ActiveScreenName, layout.LocalScreenName, StringComparison.OrdinalIgnoreCase);

    public bool Switch(ScreenDirection direction)
    {
        var next = layout.Neighbor(ActiveScreenName, direction);
        if (next is null) return false;
        ActiveScreenName = next;
        return true;
    }

    public void ReturnToLocal() => ActiveScreenName = layout.LocalScreenName;
}
