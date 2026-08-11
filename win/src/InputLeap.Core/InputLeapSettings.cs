using System.Text.Json;

namespace InputLeap.Core;

public enum InputLeapRole { Server, Client }

public sealed record InputLeapSettings(
    InputLeapRole Role = InputLeapRole.Server,
    string ServerHost = "127.0.0.1",
    int Port = 24800,
    bool ClipboardSharingEnabled = true,
    bool FileTransferEnabled = true,
    string Language = "en-US",
    bool UseTls = true,
    string LocalScreenName = "",
    string LeftScreenName = "",
    string RightScreenName = "",
    string UpScreenName = "",
    string DownScreenName = "",
    string FileTransferDirectory = "",
    bool MinimizeToTray = false,
    bool HideOnStartup = false,
    bool AutoStart = false,
    bool ShowTrayIcon = true,
    string NetworkAddress = "",
    bool RequireClientCertificate = false,
    string LogLevel = "Info",
    bool LogToFile = false,
    string LogFile = "",
    bool SwitchAfterWaiting = false,
    int SwitchAfterWaitingMilliseconds = 250,
    bool SwitchOnDoubleTap = false,
    int SwitchOnDoubleTapMilliseconds = 250,
    bool CheckClientsEvery = false,
    int CheckClientsEveryMilliseconds = 5000,
    bool UseRelativeMouseMoves = false,
    bool SynchronizeScreenSavers = true,
    bool DontTakeForegroundWindow = false,
    bool IgnoreAutoConfigClients = false,
    bool DeadCornerTopLeft = false,
    bool DeadCornerTopRight = false,
    bool DeadCornerBottomLeft = false,
    bool DeadCornerBottomRight = false,
    int DeadCornerSize = 0,
    string?[][]? ServerScreenGrid = null)
{
    public InputLeapSettings Validate()
    {
        if (string.IsNullOrWhiteSpace(ServerHost) || Port is < 1 or > 65535 || Language is not ("en-US" or "zh-Hans") || (!UseTls && FileTransferEnabled)) throw new InvalidDataException("Invalid InputLeap settings.");
        if (SwitchAfterWaitingMilliseconds is < 0 or > 60_000 || SwitchOnDoubleTapMilliseconds is < 0 or > 60_000 || CheckClientsEveryMilliseconds is < 0 or > 60_000 || DeadCornerSize is < 0 or > 100) throw new InvalidDataException("Invalid advanced server settings.");
        if (ServerScreenGrid is not null) ValidateScreenGrid(ServerScreenGrid);
        if (!string.IsNullOrWhiteSpace(FileTransferDirectory)) try { _ = Path.GetFullPath(FileTransferDirectory); } catch (Exception error) when (error is ArgumentException or NotSupportedException) { throw new InvalidDataException("Invalid file transfer directory.", error); }
        return this;
    }

    public string?[][] GetServerScreenGrid(string defaultLocalScreenName)
    {
        if (ServerScreenGrid is not null)
        {
            ValidateScreenGrid(ServerScreenGrid);
            return ServerScreenGrid.Select(row => row.ToArray()).ToArray();
        }
        var local = string.IsNullOrWhiteSpace(LocalScreenName) ? defaultLocalScreenName : LocalScreenName.Trim();
        var migrated = new string?[][] { [null, null, UpScreenName.TrimOrNull(), null, null], [null, LeftScreenName.TrimOrNull(), local, RightScreenName.TrimOrNull(), null], [null, null, DownScreenName.TrimOrNull(), null, null] };
        ValidateScreenGrid(migrated);
        return migrated;
    }

    public ServerScreenLayout CreateServerScreenLayout(string defaultLocalScreenName)
    {
        var local = string.IsNullOrWhiteSpace(LocalScreenName) ? defaultLocalScreenName : LocalScreenName.Trim();
        return new ServerScreenLayout(local, GetServerScreenGrid(defaultLocalScreenName));
    }

    public string ToServerConfiguration(string defaultLocalScreenName)
    {
        var local = string.IsNullOrWhiteSpace(LocalScreenName) ? defaultLocalScreenName : LocalScreenName.Trim();
        var grid = GetServerScreenGrid(defaultLocalScreenName);
        var screens = grid.SelectMany(row => row).Where(name => name is not null).Cast<string>().ToArray();
        if (screens.Any(name => name.IndexOfAny(['\r', '\n', '\t', ':']) >= 0) || screens.Distinct(StringComparer.OrdinalIgnoreCase).Count() != screens.Length) throw new InvalidDataException("Invalid screen name.");
        var output = new System.Text.StringBuilder("section: screens\n");
        foreach (var screen in screens) output.Append('\t').Append(screen).Append(":\n");
        output.Append("end\n\nsection: links\n");
        for (var row = 0; row < grid.Length; row++) for (var column = 0; column < grid[row].Length; column++)
        {
            var screen = grid[row][column]; if (screen is null) continue;
            output.Append('\t').Append(screen).Append(":\n");
            if (column > 0 && grid[row][column - 1] is { } left) output.Append("\t\tleft = ").Append(left).Append('\n');
            if (column + 1 < grid[row].Length && grid[row][column + 1] is { } right) output.Append("\t\tright = ").Append(right).Append('\n');
            if (row > 0 && grid[row - 1][column] is { } up) output.Append("\t\tup = ").Append(up).Append('\n');
            if (row + 1 < grid.Length && grid[row + 1][column] is { } down) output.Append("\t\tdown = ").Append(down).Append('\n');
        }
        return output.Append("end\n").ToString();
    }

    private static void ValidateScreenGrid(string?[][] grid)
    {
        if (grid.Length != 3 || grid.Any(row => row.Length != 5)) throw new InvalidDataException("Invalid server screen grid.");
        var names = grid.SelectMany(row => row).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!.Trim()).ToArray();
        if (names.Any(name => name.IndexOfAny(['\r', '\n', '\t', ':']) >= 0) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length) throw new InvalidDataException("Invalid screen name.");
    }
}

internal static class ScreenNameExtensions
{
    public static string? TrimOrNull(this string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class InputLeapSettingsStore(string path)
{
    public InputLeapSettings Load()
    {
        if (!File.Exists(path)) return new InputLeapSettings();
        return (JsonSerializer.Deserialize<InputLeapSettings>(File.ReadAllBytes(path)) ?? new InputLeapSettings()).Validate();
    }

    public void Save(InputLeapSettings settings)
    {
        settings.Validate(); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp"; File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(settings)); File.Move(temporary, path, true);
    }
}
