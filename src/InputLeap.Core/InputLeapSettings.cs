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
    string DownScreenName = "")
{
    public InputLeapSettings Validate()
    {
        if (string.IsNullOrWhiteSpace(ServerHost) || Port is < 1 or > 65535 || Language is not ("en-US" or "zh-Hans") || (!UseTls && FileTransferEnabled)) throw new InvalidDataException("Invalid InputLeap settings.");
        return this;
    }

    public ServerScreenLayout CreateServerScreenLayout(string defaultLocalScreenName)
    {
        var local = string.IsNullOrWhiteSpace(LocalScreenName) ? defaultLocalScreenName : LocalScreenName.Trim();
        var names = new[] { local, LeftScreenName, RightScreenName, UpScreenName, DownScreenName }.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).ToArray();
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length) throw new InvalidDataException("Screen names must be unique.");
        return new ServerScreenLayout(local, [[null, UpScreenName.TrimOrNull(), null], [LeftScreenName.TrimOrNull(), local, RightScreenName.TrimOrNull()], [null, DownScreenName.TrimOrNull(), null]]);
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
