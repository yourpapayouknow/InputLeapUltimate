using Microsoft.UI.Xaml;

namespace InputLeap.WinUI;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, error) =>
        {
            try
            {
                var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "startup-error.log");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, error.Exception.ToString());
            }
            catch { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
        if (Environment.GetCommandLineArgs().Any(argument => argument.Equals("--service", StringComparison.OrdinalIgnoreCase)))
            (_window as MainWindow)?.StartFromService();
    }
}
