using InputLeap.Windows;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace InputLeap.WinUI;

public sealed partial class MainWindow : Window
{
    private readonly NativeTrayIcon _tray;
    private bool _clipboardAttached;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);
        AppWindow.Resize(new SizeInt32(680, 610));
        if (AppWindow.TitleBar is { } titleBar)
        {
            titleBar.ButtonBackgroundColor = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);
            titleBar.ButtonInactiveBackgroundColor = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);
        }
        _tray = new NativeTrayIcon(WinRT.Interop.WindowNative.GetWindowHandle(this), "InputLeap: Disconnected");
        _tray.ActivateRequested += Activate;
        _tray.ExitRequested += Close;
        RootFrame.Navigate(typeof(MainPage));
        Activated += (_, _) => TryAttachClipboard();
        if (RootFrame.Content is MainPage page)
        {
            page.SessionStateChanged += state => _tray.SetToolTip($"InputLeap: {state}");
            page.ServerConfigurationVisibilityChanged += visible => AppWindow.Resize(visible ? new SizeInt32(1022, 720) : new SizeInt32(680, 610));
            Closed += (_, _) => { page.DetachClipboardListener(); _tray.Dispose(); };

            page.LanguageChanged += ApplyLanguage;
            ApplyLanguage(page.SelectedLanguage);
        }
    }

    private void ApplyLanguage(string language)
    {
        ShowLogMenuItem.Text = UiStrings.Get(language, "Show Log");
        ChangeSettingsMenuItem.Text = UiStrings.Get(language, "Change Settings...");
        HideMenuItem.Text = UiStrings.Get(language, "Hide");
        QuitMenuItem.Text = UiStrings.Get(language, "Quit");
        HelpMenuButton.Content = UiStrings.Get(language, "Help");
        AboutMenuItem.Text = UiStrings.Get(language, "About InputLeap");
    }

    private void TryAttachClipboard()
    {
        if (_clipboardAttached || RootFrame.Content is not MainPage page) return;
        _clipboardAttached = page.AttachClipboardListener(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private MainPage? Page => RootFrame.Content as MainPage;
    public void StartFromService() => Page?.Start();
    private void ShowLog_Click(object sender, RoutedEventArgs e) => Page?.ShowLog();
    private void ChangeSettings_Click(object sender, RoutedEventArgs e) => Page?.ShowSettings();
    private void Hide_Click(object sender, RoutedEventArgs e) => AppWindow.Hide();
    private void Quit_Click(object sender, RoutedEventArgs e) => Application.Current.Exit();
    private async void About_Click(object sender, RoutedEventArgs e)
    {
        var language = Page?.SelectedLanguage ?? "en";
        await new ContentDialog { XamlRoot = Content.XamlRoot, Title = "InputLeap", Content = UiStrings.Get(language, "Native Windows InputLeap peer"), CloseButtonText = UiStrings.Get(language, "Close") }.ShowAsync();
    }
}
