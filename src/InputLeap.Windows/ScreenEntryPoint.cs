using InputLeap.Core;

namespace InputLeap.Windows;

public static class ScreenEntryPoint
{
    public static (ushort X, ushort Y) Map(ScreenDirection direction, int sourceX, int sourceY, VirtualDesktopBounds source, ushort targetWidth, ushort targetHeight)
    {
        var width = Math.Max(1, (int)targetWidth); var height = Math.Max(1, (int)targetHeight);
        var x = Scale(sourceX - source.X, source.Width, width); var y = Scale(sourceY - source.Y, source.Height, height);
        return direction switch { ScreenDirection.Left => ((ushort)(width - 1), (ushort)y), ScreenDirection.Right => (0, (ushort)y), ScreenDirection.Up => ((ushort)x, (ushort)(height - 1)), _ => ((ushort)x, 0) };
    }

    private static int Scale(int value, int sourceLength, int targetLength) => sourceLength <= 1 ? 0 : Math.Clamp((int)((long)Math.Clamp(value, 0, sourceLength - 1) * (targetLength - 1) / (sourceLength - 1)), 0, targetLength - 1);
}
