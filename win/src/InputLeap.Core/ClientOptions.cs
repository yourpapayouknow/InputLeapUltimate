namespace InputLeap.Core;

public sealed class ClientOptions
{
    public const uint Heartbeat = 0x4841_5254;
    public const uint ClipboardSharing = 0x434C_5053;
    public const uint ClipboardSharingSize = 0x434C_535A;
    private readonly Dictionary<uint, int> _values = [];

    public ClientOptions() { }
    public ClientOptions(IReadOnlyList<uint> wireValues)
    {
        if (wireValues.Count % 2 != 0) throw new ArgumentException("Options must be id/value pairs.", nameof(wireValues));
        for (var i = 0; i < wireValues.Count; i += 2) _values[wireValues[i]] = unchecked((int)wireValues[i + 1]);
    }

    public int? this[uint id] => _values.GetValueOrDefault(id) is var value && _values.ContainsKey(id) ? value : null;
    public bool ClipboardSharingEnabled => (this[ClipboardSharing] ?? 1) != 0 && this[ClipboardSharingSize] != 0;
    public int? MaximumClipboardSize => this[ClipboardSharingSize] is { } value ? Math.Max(0, value) : null;
    public TimeSpan? HeartbeatRate => this[Heartbeat] is > 0 and var milliseconds ? TimeSpan.FromMilliseconds(milliseconds) : null;
}
