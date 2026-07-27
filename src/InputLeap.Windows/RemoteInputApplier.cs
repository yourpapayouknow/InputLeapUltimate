using InputLeap.Protocol;

namespace InputLeap.Windows;

public sealed class RemoteInputApplier(WindowsInputInjector injector)
{
    public void ReleaseModifiers() => injector.ReleaseModifiers();

    public bool Apply(Message message)
    {
        try
        {
            var reader = new ProtocolReader(message.Body);
            switch (message.Code)
            {
                case "CINN":
                    var bounds = VirtualDesktopBounds.Current; var x = reader.ReadUInt16(); var y = reader.ReadUInt16(); _ = reader.ReadUInt32(); injector.SetModifierMask(reader.ReadUInt16()); EnsureEnd(reader); injector.MoveAbsolute(x, y, bounds.X, bounds.Y, bounds.Width, bounds.Height); return true;
                case "DKDN":
                    if (!InputLeapKeyMap.TryToVirtualKey(reader.ReadUInt16(), out var down)) return false;
                    injector.SetModifierMask(reader.ReadUInt16()); _ = reader.ReadUInt16(); EnsureEnd(reader); injector.KeyDown(down); return true;
                case "DKRP":
                    if (!InputLeapKeyMap.TryToVirtualKey(reader.ReadUInt16(), out var repeat)) return false;
                    injector.SetModifierMask(reader.ReadUInt16()); _ = reader.ReadUInt16(); _ = reader.ReadUInt16(); EnsureEnd(reader); injector.KeyDown(repeat); return true;
                case "DKUP":
                    if (!InputLeapKeyMap.TryToVirtualKey(reader.ReadUInt16(), out var up)) return false;
                    injector.SetModifierMask(reader.ReadUInt16()); _ = reader.ReadUInt16(); EnsureEnd(reader); injector.KeyUp(up); return true;
                case "DMDN": injector.MouseDown(Button(reader.ReadUInt8())); EnsureEnd(reader); return true;
                case "DMUP": injector.MouseUp(Button(reader.ReadUInt8())); EnsureEnd(reader); return true;
                case "DMMV":
                    var moveBounds = VirtualDesktopBounds.Current; injector.MoveAbsolute(reader.ReadUInt16(), reader.ReadUInt16(), moveBounds.X, moveBounds.Y, moveBounds.Width, moveBounds.Height); EnsureEnd(reader); return true;
                case "DMRM": injector.MoveRelative(reader.ReadInt16(), reader.ReadInt16()); EnsureEnd(reader); return true;
                case "DMWM": var xDelta = reader.ReadInt16(); var yDelta = reader.ReadInt16(); EnsureEnd(reader); injector.MouseWheel(xDelta, yDelta); return true;
                case "COUT": EnsureEnd(reader); injector.ReleaseModifiers(); return true;
                default: return false;
            }
        }
        catch (ProtocolException) { return false; }
    }

    private static MouseButton Button(byte button) => button switch { 1 => MouseButton.Left, 2 => MouseButton.Right, 3 => MouseButton.Middle, 4 => MouseButton.X1, 5 => MouseButton.X2, _ => throw new ProtocolException(ProtocolErrorCode.FormatMismatch) };
    private static void EnsureEnd(ProtocolReader reader) { if (reader.BytesRemaining != 0) throw new ProtocolException(ProtocolErrorCode.FormatMismatch); }
}
