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
                    var x = reader.ReadUInt16(); var y = reader.ReadUInt16(); _ = reader.ReadUInt32(); var enterMask = reader.ReadUInt16(); EnsureEnd(reader);
                    injector.SetModifierMask(enterMask); MoveAbsolute(x, y); return true;
                case "DKDN":
                    var downId = reader.ReadUInt16(); var downMask = reader.ReadUInt16(); _ = reader.ReadUInt16(); EnsureEnd(reader);
                    if (InputLeapKeyMap.TryToVirtualKey(downId, out var down)) { injector.SetModifierMask(downMask); injector.KeyDown(down); } return true;
                case "DKRP":
                    var repeatId = reader.ReadUInt16(); var repeatMask = reader.ReadUInt16(); _ = reader.ReadUInt16(); _ = reader.ReadUInt16(); EnsureEnd(reader);
                    if (InputLeapKeyMap.TryToVirtualKey(repeatId, out var repeat)) { injector.SetModifierMask(repeatMask); injector.KeyDown(repeat); } return true;
                case "DKUP":
                    var upId = reader.ReadUInt16(); var upMask = reader.ReadUInt16(); _ = reader.ReadUInt16(); EnsureEnd(reader);
                    if (InputLeapKeyMap.TryToVirtualKey(upId, out var up)) { injector.SetModifierMask(upMask); injector.KeyUp(up); } return true;
                case "DMDN": var downButton = Button(reader.ReadUInt8()); EnsureEnd(reader); injector.MouseDown(downButton); return true;
                case "DMUP": var upButton = Button(reader.ReadUInt8()); EnsureEnd(reader); injector.MouseUp(upButton); return true;
                case "DMMV":
                    var moveX = reader.ReadUInt16(); var moveY = reader.ReadUInt16(); EnsureEnd(reader);
                    MoveAbsolute(moveX, moveY); return true;
                case "DMRM": var dx = reader.ReadInt16(); var dy = reader.ReadInt16(); EnsureEnd(reader); injector.MoveRelative(dx, dy); return true;
                case "DMWM": var xDelta = reader.ReadInt16(); var yDelta = reader.ReadInt16(); EnsureEnd(reader); injector.MouseWheel(xDelta, yDelta); return true;
                case "COUT": EnsureEnd(reader); injector.ReleaseModifiers(); return true;
                default: return false;
            }
        }
        catch (ProtocolException) { return false; }
    }

    private void MoveAbsolute(int x, int y)
    {
        var bounds = VirtualDesktopBounds.Current;
        var position = bounds.ProtocolToPhysical(x, y, VirtualDesktopBounds.CurrentDpi);
        injector.MoveAbsolute(position.X, position.Y, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }
    private static MouseButton Button(byte button) => button switch { 1 => MouseButton.Left, 2 => MouseButton.Right, 3 => MouseButton.Middle, 4 => MouseButton.X1, 5 => MouseButton.X2, _ => throw new ProtocolException(ProtocolErrorCode.FormatMismatch) };
    private static void EnsureEnd(ProtocolReader reader) { if (reader.BytesRemaining != 0) throw new ProtocolException(ProtocolErrorCode.FormatMismatch); }
}
