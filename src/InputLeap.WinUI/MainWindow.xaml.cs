using InputLeap.Windows;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace InputLeap.WinUI;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new SizeInt32(620, 470));
        RootFrame.Navigate(typeof(MainPage));
        if (RootFrame.Content is MainPage page)
        {
            page.AttachClipboardListener(WinRT.Interop.WindowNative.GetWindowHandle(this));
            Closed += (_, _) => page.DetachClipboardListener();
        }
    }
}
