using InputLeap.Windows;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace InputLeap.WinUI;

public sealed partial class MainWindow : Window
{
    private readonly NativeTrayIcon _tray;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new SizeInt32(620, 470));
        _tray = new NativeTrayIcon(WinRT.Interop.WindowNative.GetWindowHandle(this), "InputLeap: Disconnected");
        _tray.ActivateRequested += Activate;
        _tray.ExitRequested += Close;
        RootFrame.Navigate(typeof(MainPage));
        if (RootFrame.Content is MainPage page)
        {
            page.AttachClipboardListener(WinRT.Interop.WindowNative.GetWindowHandle(this));
            page.SessionStateChanged += state => _tray.SetToolTip($"InputLeap: {state}");
            Closed += (_, _) => { page.DetachClipboardListener(); _tray.Dispose(); };
        }
    }
}
