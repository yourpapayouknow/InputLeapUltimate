namespace InputLeap.Windows;

public static class VirtualDesktopCoordinates
{
    public static int ToAbsolute(int coordinate, int origin, int length)
    {
        if (length <= 1) return 0;
        var value = (long)(coordinate - origin) * 65535 / (length - 1);
        return (int)Math.Clamp(value, 0, 65535);
    }
}
