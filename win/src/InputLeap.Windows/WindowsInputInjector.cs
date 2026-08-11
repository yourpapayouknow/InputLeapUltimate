using System.Runtime.InteropServices;

namespace InputLeap.Windows;

public enum MouseButton { Left, Right, Middle, X1, X2 }

public sealed class WindowsInputInjector
{
    private const uint InputMouse = 0, InputKeyboard = 1;
    private const uint MouseMove = 0x0001, MouseLeftDown = 0x0002, MouseLeftUp = 0x0004, MouseRightDown = 0x0008, MouseRightUp = 0x0010, MouseMiddleDown = 0x0020, MouseMiddleUp = 0x0040, MouseWheelFlag = 0x0800, MouseHorizontalWheelFlag = 0x1000, MouseXDown = 0x0080, MouseXUp = 0x0100, MouseAbsolute = 0x8000, MouseVirtualDesktop = 0x4000;
    private const uint KeyUpFlag = 0x0002;
    private readonly HashSet<ushort> _pressedModifiers = [];

    public void MoveAbsolute(int x, int y, int originX, int originY, int width, int height) => Send(Mouse(VirtualDesktopCoordinates.ToAbsolute(x, originX, width), VirtualDesktopCoordinates.ToAbsolute(y, originY, height), MouseMove | MouseAbsolute | MouseVirtualDesktop));
    public void MoveRelative(int x, int y) => Send(Mouse(x, y, MouseMove));
    public void MouseDown(MouseButton button) => Send(Button(button, false));
    public void MouseUp(MouseButton button) => Send(Button(button, true));
    public void MouseWheel(int xDelta, int yDelta) { if (yDelta != 0) Send(Mouse(0, 0, MouseWheelFlag, unchecked((uint)yDelta))); if (xDelta != 0) Send(Mouse(0, 0, MouseHorizontalWheelFlag, unchecked((uint)xDelta))); }
    public void KeyDown(ushort virtualKey) { Send(Key(virtualKey, false)); if (IsModifier(virtualKey)) _pressedModifiers.Add(virtualKey); }
    public void KeyUp(ushort virtualKey) { Send(Key(virtualKey, true)); _pressedModifiers.Remove(virtualKey); }
    public void SetModifierMask(ushort mask)
    {
        if (((mask & 0x0001) != 0) != ((GetKeyState(0x14) & 1) != 0)) { Send(Key(0x14, false)); Send(Key(0x14, true)); }
        var desired = ModifierKeys(mask);
        foreach (var key in _pressedModifiers.Except(desired).ToArray()) KeyUp(key);
        foreach (var key in desired.Except(_pressedModifiers)) KeyDown(key);
    }
    internal static HashSet<ushort> ModifierKeys(ushort mask) => new[] { (Mask: (ushort)0x0002, Key: (ushort)0xA0), (Mask: (ushort)0x0004, Key: (ushort)0xA2), (Mask: (ushort)0x0008, Key: (ushort)0xA4), (Mask: (ushort)0x0010, Key: (ushort)0x5B) }.Where(value => (mask & value.Mask) != 0).Select(value => value.Key).ToHashSet();
    public void ReleaseModifiers() { foreach (var key in _pressedModifiers.ToArray()) Send(Key(key, true)); _pressedModifiers.Clear(); }
    private static bool IsModifier(ushort key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5;
    private static Input Key(ushort key, bool up) => new() { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = key, Flags = up ? KeyUpFlag : 0 } } };
    private static Input Button(MouseButton button, bool up) => button switch
    {
        MouseButton.Left => Mouse(0, 0, up ? MouseLeftUp : MouseLeftDown),
        MouseButton.Right => Mouse(0, 0, up ? MouseRightUp : MouseRightDown),
        MouseButton.Middle => Mouse(0, 0, up ? MouseMiddleUp : MouseMiddleDown),
        MouseButton.X1 => Mouse(0, 0, up ? MouseXUp : MouseXDown, 1),
        MouseButton.X2 => Mouse(0, 0, up ? MouseXUp : MouseXDown, 2),
        _ => throw new ArgumentOutOfRangeException(nameof(button)),
    };
    private static Input Mouse(int x, int y, uint flags, uint data = 0) => new() { Type = InputMouse, Data = new InputUnion { Mouse = new MouseInput { Dx = x, Dy = y, Data = data, Flags = flags } } };
    private static void Send(Input input) { if (SendInput(1, [input], Marshal.SizeOf<Input>()) != 1) throw new InvalidOperationException("SendInput failed; foreground process may be at a higher integrity level."); }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern short GetKeyState(int virtualKey);
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int Dx; public int Dy; public uint Data; public uint Flags; public uint Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { public ushort VirtualKey; public ushort Scan; public uint Flags; public uint Time; public nint Extra; }
}
