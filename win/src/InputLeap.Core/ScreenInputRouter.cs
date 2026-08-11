namespace InputLeap.Core;

public readonly record struct ScreenPointerRoute(string ScreenName, int X, int Y, string? LeaveScreen = null, bool Enter = false, bool ReturnedLocal = false);

/// <summary>Tracks which configured screen owns captured input.</summary>
public sealed class ScreenInputRouter(ServerScreenLayout layout)
{
    private int _x;
    private int _y;
    public string ActiveScreenName { get; private set; } = layout.LocalScreenName;
    public bool IsLocal => string.Equals(ActiveScreenName, layout.LocalScreenName, StringComparison.OrdinalIgnoreCase);

    public bool Switch(ScreenDirection direction)
    {
        var next = layout.Neighbor(ActiveScreenName, direction);
        if (next is null) return false;
        ActiveScreenName = next;
        return true;
    }

    public void ReturnToLocal() => ActiveScreenName = layout.LocalScreenName;

    public ScreenPointerRoute? EnterRemote(ScreenDirection direction, int sourceX, int sourceY, int sourceOriginX, int sourceOriginY, int sourceWidth, int sourceHeight, Func<string, (int Width, int Height)?> screenSize)
    {
        if (!IsLocal || layout.Neighbor(layout.LocalScreenName, direction) is not { } targetName || screenSize(targetName) is not { } target) return null;
        (_x, _y) = Map(direction, sourceX - sourceOriginX, sourceY - sourceOriginY, sourceWidth, sourceHeight, target.Width, target.Height);
        ActiveScreenName = targetName;
        return new(targetName, _x, _y, Enter: true);
    }

    public ScreenPointerRoute? MoveRemote(int deltaX, int deltaY, int localOriginX, int localOriginY, int localWidth, int localHeight, Func<string, (int Width, int Height)?> screenSize)
    {
        if (IsLocal) return null;
        var currentName = ActiveScreenName;
        if (screenSize(currentName) is not { } current) return Return(localOriginX + localWidth / 2, localOriginY + localHeight / 2, currentName);
        _x = (int)Math.Clamp((long)_x + deltaX, int.MinValue, int.MaxValue);
        _y = (int)Math.Clamp((long)_y + deltaY, int.MinValue, int.MaxValue);
        var direction = Outside(_x, _y, current.Width, current.Height);
        if (direction is null) return new(currentName, _x, _y);
        var targetName = layout.Neighbor(currentName, direction.Value);
        if (targetName is null) return Clamp(currentName, current.Width, current.Height);
        if (string.Equals(targetName, layout.LocalScreenName, StringComparison.OrdinalIgnoreCase))
        {
            var point = MapBack(direction.Value, _x, _y, current.Width, current.Height, localOriginX, localOriginY, localWidth, localHeight);
            return Return(point.X, point.Y, currentName);
        }
        if (screenSize(targetName) is not { } target) return Clamp(currentName, current.Width, current.Height);
        (_x, _y) = Map(direction.Value, _x, _y, current.Width, current.Height, target.Width, target.Height);
        ActiveScreenName = targetName;
        return new(targetName, _x, _y, currentName, Enter: true);
    }

    private ScreenPointerRoute Clamp(string screenName, int width, int height)
    {
        _x = Math.Clamp(_x, 0, Math.Max(1, width) - 1); _y = Math.Clamp(_y, 0, Math.Max(1, height) - 1);
        return new(screenName, _x, _y);
    }

    private ScreenPointerRoute Return(int x, int y, string leaveScreen)
    {
        ReturnToLocal();
        return new(layout.LocalScreenName, x, y, leaveScreen, ReturnedLocal: true);
    }

    private static ScreenDirection? Outside(int x, int y, int width, int height)
    {
        if (x < 0) return ScreenDirection.Left;
        if (x >= Math.Max(1, width)) return ScreenDirection.Right;
        if (y < 0) return ScreenDirection.Up;
        if (y >= Math.Max(1, height)) return ScreenDirection.Down;
        return null;
    }

    private static (int X, int Y) Map(ScreenDirection direction, int sourceX, int sourceY, int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        var x = Scale(sourceX, sourceWidth, targetWidth); var y = Scale(sourceY, sourceHeight, targetHeight);
        return direction switch
        {
            ScreenDirection.Left => (Math.Max(1, targetWidth) - 1, y),
            ScreenDirection.Right => (0, y),
            ScreenDirection.Up => (x, Math.Max(1, targetHeight) - 1),
            _ => (x, 0),
        };
    }

    private static (int X, int Y) MapBack(ScreenDirection direction, int sourceX, int sourceY, int sourceWidth, int sourceHeight, int originX, int originY, int width, int height)
    {
        var x = originX + Scale(sourceX, sourceWidth, width); var y = originY + Scale(sourceY, sourceHeight, height);
        return direction switch
        {
            ScreenDirection.Left => (originX + Math.Max(0, width - 2), y),
            ScreenDirection.Right => (originX + Math.Min(1, Math.Max(0, width - 1)), y),
            ScreenDirection.Up => (x, originY + Math.Max(0, height - 2)),
            _ => (x, originY + Math.Min(1, Math.Max(0, height - 1))),
        };
    }

    private static int Scale(int position, int sourceLength, int targetLength)
    {
        if (sourceLength <= 1 || targetLength <= 1) return 0;
        var fraction = Math.Clamp((double)position / (sourceLength - 1), 0, 1);
        return (int)Math.Round(fraction * (targetLength - 1), MidpointRounding.AwayFromZero);
    }
}
