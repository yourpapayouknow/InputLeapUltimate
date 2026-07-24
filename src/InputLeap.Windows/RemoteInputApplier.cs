using InputLeap.Protocol;

namespace InputLeap.Windows;

public sealed class RemoteInputApplier(WindowsInputInjector injector)
{
    public bool Apply(Message message)
    {
        try
        {
            var reader = new ProtocolReader(message.Body);
            switch (message.Code)
            {
                case "DKDN" or "DKRP":
                    if (!InputLeapKeyMap.TryToVirtualKey(reader.ReadUInt16(), out var down)) return false;
                    injector.KeyDown(down); return true;
                case "DKUP":
                    if (!InputLeapKeyMap.TryToVirtualKey(reader.ReadUInt16(), out var up)) return false;
                    injector.KeyUp(up); return true;
                case "DMDN": injector.MouseDown(Button(reader.ReadUInt8())); return true;
                case "DMUP": injector.MouseUp(Button(reader.ReadUInt8())); return true;
                case "DMMV":
                    var bounds = VirtualDesktopBounds.Current; injector.MoveAbsolute(reader.ReadUInt16(), reader.ReadUInt16(), bounds.X, bounds.Y, bounds.Width, bounds.Height); return true;
                case "DMRM": injector.MoveRelative(reader.ReadInt16(), reader.ReadInt16()); return true;
                case "DMWM": _ = reader.ReadInt16(); injector.MouseWheel(reader.ReadInt16()); return true;
                case "COUT": injector.ReleaseModifiers(); return true;
                default: return false;
            }
        }
        catch (ProtocolException) { return false; }
    }

    private static MouseButton Button(byte button) => button switch { 1 => MouseButton.Left, 2 => MouseButton.Middle, 3 => MouseButton.Right, 4 => MouseButton.X1, 5 => MouseButton.X2, _ => throw new ProtocolException(ProtocolErrorCode.FormatMismatch) };
}
