namespace InputLeap.WinUI;

internal static class WindowsStartupShortcut
{
    private const string Name = "InputLeap.lnk";

    public static void Sync(bool enabled)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Name);
        if (!enabled)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        var shell = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
        var shellObject = Activator.CreateInstance(shell) ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
        var shortcut = shell.GetMethod("CreateShortcut")!.Invoke(shellObject, [path])!;
        shortcut.GetType().GetProperty("TargetPath")!.SetValue(shortcut, Environment.ProcessPath);
        shortcut.GetType().GetProperty("Arguments")!.SetValue(shortcut, "--service");
        shortcut.GetType().GetProperty("WorkingDirectory")!.SetValue(shortcut, AppContext.BaseDirectory);
        shortcut.GetType().GetMethod("Save")!.Invoke(shortcut, null);
    }
}
