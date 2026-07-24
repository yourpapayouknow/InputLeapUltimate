using System.Runtime.InteropServices;

namespace InputLeap.Windows;

public readonly record struct VirtualDesktopBounds(int X, int Y, int Width, int Height)
{
    public static VirtualDesktopBounds Current => new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
}
