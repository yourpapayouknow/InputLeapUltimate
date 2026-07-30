using System.Runtime.InteropServices;
using InputLeap.Core;

namespace InputLeap.Windows;

public readonly record struct VirtualDesktopBounds(int X, int Y, int Width, int Height)
{
    public static VirtualDesktopBounds Current => new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
    public static (int X, int Y) PrimaryCenter => (GetSystemMetrics(0) >> 1, GetSystemMetrics(1) >> 1);
    public ScreenDirection? EdgeAt(int x, int y)
    {
        if (x <= X) return ScreenDirection.Left;
        if (x >= X + Width - 1) return ScreenDirection.Right;
        if (y <= Y) return ScreenDirection.Up;
        if (y >= Y + Height - 1) return ScreenDirection.Down;
        return null;
    }
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
}
