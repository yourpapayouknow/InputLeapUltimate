using System.Runtime.InteropServices;
using InputLeap.Core;

namespace InputLeap.Windows;

public readonly record struct VirtualDesktopBounds(int X, int Y, int Width, int Height)
{
    public static VirtualDesktopBounds Current => new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
    // ponytail: the protocol has one rectangular scale; preserve physical pixels when multiple monitors may use different DPIs.
    public static uint CurrentDpi => GetSystemMetrics(80) == 1 ? GetDpiForSystem() : 96;
    public static (int X, int Y) PrimaryCenter => (GetSystemMetrics(0) >> 1, GetSystemMetrics(1) >> 1);
    public (int Width, int Height) ProtocolSize(uint dpi) => (ProtocolLength(Width, dpi), ProtocolLength(Height, dpi));
    public (int X, int Y) ProtocolToPhysical(int x, int y, uint dpi)
    {
        var size = ProtocolSize(dpi);
        return (X + Scale(x, size.Width, Width), Y + Scale(y, size.Height, Height));
    }
    private static int ProtocolLength(int physicalLength, uint dpi)
    {
        if (physicalLength <= 1 || dpi == 0) return physicalLength;
        return (int)Math.Round((double)(physicalLength - 1) * 96 / dpi) + 1;
    }
    private static int Scale(int value, int sourceLength, int destinationLength)
    {
        if (sourceLength <= 1 || destinationLength <= 1) return 0;
        return (int)Math.Round((double)value * (destinationLength - 1) / (sourceLength - 1));
    }
    public ScreenDirection? EdgeAt(int x, int y)
    {
        if (x <= X) return ScreenDirection.Left;
        if (x >= X + Width - 1) return ScreenDirection.Right;
        if (y <= Y) return ScreenDirection.Up;
        if (y >= Y + Height - 1) return ScreenDirection.Down;
        return null;
    }
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
}
