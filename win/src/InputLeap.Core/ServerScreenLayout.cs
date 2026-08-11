namespace InputLeap.Core;

public enum ScreenDirection { Left, Right, Up, Down }

public sealed class ServerScreenLayout(string localScreenName, string?[][] gridScreens)
{
    public string LocalScreenName { get; } = localScreenName;

    public string? Neighbor(string screenName, ScreenDirection direction)
    {
        for (var row = 0; row < gridScreens.Length; row++)
        for (var column = 0; column < gridScreens[row].Length; column++)
        {
            if (!string.Equals(gridScreens[row][column], screenName, StringComparison.OrdinalIgnoreCase)) continue;
            var (targetRow, targetColumn) = direction switch
            {
                ScreenDirection.Left => (row, column - 1), ScreenDirection.Right => (row, column + 1),
                ScreenDirection.Up => (row - 1, column), _ => (row + 1, column),
            };
            return targetRow >= 0 && targetRow < gridScreens.Length && targetColumn >= 0 && targetColumn < gridScreens[targetRow].Length
                ? gridScreens[targetRow][targetColumn] : null;
        }
        return null;
    }
}
