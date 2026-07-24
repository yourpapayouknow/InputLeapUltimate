using System.Runtime.InteropServices;

namespace InputLeap.Windows;

public sealed class WindowsInputInjector
{
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint MouseMove = 0x0001;
    private const uint MouseAbsolute = 0x8000;
    private const uint MouseVirtualDesktop = 0x4000;
    private const uint KeyUpFlag = 0x0002;
    private readonly HashSet<ushort> _pressedModifiers = [];

    public void MoveAbsolute(int x, int y, int originX, int originY, int width, int height) => Send(new Input { Type = InputMouse, Data = new InputUnion { Mouse = new MouseInput { Dx = VirtualDesktopCoordinates.ToAbsolute(x, originX, width), Dy = VirtualDesktopCoordinates.ToAbsolute(y, originY, height), Flags = MouseMove | MouseAbsolute | MouseVirtualDesktop } } });
    public void KeyDown(ushort virtualKey) { Send(Key(virtualKey, false)); if (IsModifier(virtualKey)) _pressedModifiers.Add(virtualKey); }
    public void KeyUp(ushort virtualKey) { Send(Key(virtualKey, true)); _pressedModifiers.Remove(virtualKey); }
    public void ReleaseModifiers() { foreach (var key in _pressedModifiers.ToArray()) Send(Key(key, true)); _pressedModifiers.Clear(); }
    private static bool IsModifier(ushort key) => key is 0x10 or 0x11 or 0x12 or 0x5b or 0x5c;
    private static Input Key(ushort key, bool up) => new() { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = key, Flags = up ? KeyUpFlag : 0 } } };
    private static void Send(Input input) { if (SendInput(1, [input], Marshal.SizeOf<Input>()) != 1) throw new InvalidOperationException("SendInput failed."); }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int Dx; public int Dy; public uint Data; public uint Flags; public uint Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { public ushort VirtualKey; public ushort Scan; public uint Flags; public uint Time; public nint Extra; }
}
