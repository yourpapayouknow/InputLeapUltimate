using InputLeap.Protocol;

namespace InputLeap.Windows;

public sealed class CapturedInputMessageMapper
{
    private int? _lastX, _lastY;
    public short LastDeltaX { get; private set; }
    public short LastDeltaY { get; private set; }

    public Message? Key(ushort virtualKey, bool down, ushort mask = 0, bool repeat = false)
        => InputLeapKeyMap.TryFromVirtualKey(virtualKey, out var keyId) ? repeat ? ControlMessages.KeyRepeat(keyId, mask) : down ? ControlMessages.KeyDown(keyId, mask) : ControlMessages.KeyUp(keyId, mask) : null;

    public Message? Mouse(MouseInputEvent input)
    {
        switch (input.Message)
        {
            case 0x0200:
                var x = _lastX; var y = _lastY; _lastX = input.X; _lastY = input.Y;
                if (x is null || y is null) return null;
                LastDeltaX = (short)Math.Clamp(input.X - x.Value, short.MinValue, short.MaxValue); LastDeltaY = (short)Math.Clamp(input.Y - y.Value, short.MinValue, short.MaxValue);
                return ControlMessages.MouseRelative(LastDeltaX, LastDeltaY);
            case 0x0201: return ControlMessages.MouseDown(1);
            case 0x0202: return ControlMessages.MouseUp(1);
            case 0x0204: return ControlMessages.MouseDown(2);
            case 0x0205: return ControlMessages.MouseUp(2);
            case 0x0207: return ControlMessages.MouseDown(3);
            case 0x0208: return ControlMessages.MouseUp(3);
            case 0x020B: return ControlMessages.MouseDown((input.Data >> 16 & 0xFFFF) == 1 ? (byte)4 : (byte)5);
            case 0x020C: return ControlMessages.MouseUp((input.Data >> 16 & 0xFFFF) == 1 ? (byte)4 : (byte)5);
            case 0x020A: return ControlMessages.MouseWheel(0, unchecked((short)(input.Data >> 16)));
            case 0x020E: return ControlMessages.MouseWheel(unchecked((short)(input.Data >> 16)), 0);
            default: return null;
        }
    }

    public void ResetMouse(int x, int y) { _lastX = x; _lastY = y; LastDeltaX = LastDeltaY = 0; }
}
