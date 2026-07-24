using System.Text.Json;

namespace InputLeap.Core;

public enum InputLeapRole { Server, Client }

public sealed record InputLeapSettings(
    InputLeapRole Role = InputLeapRole.Server,
    string ServerHost = "127.0.0.1",
    int Port = 24800,
    bool ClipboardSharingEnabled = true,
    bool FileTransferEnabled = true,
    string Language = "en-US")
{
    public InputLeapSettings Validate()
    {
        if (string.IsNullOrWhiteSpace(ServerHost) || Port is < 1 or > 65535 || Language is not ("en-US" or "zh-Hans")) throw new InvalidDataException("Invalid InputLeap settings.");
        return this;
    }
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
