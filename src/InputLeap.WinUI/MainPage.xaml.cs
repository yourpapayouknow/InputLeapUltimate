using InputLeap.Core;
using InputLeap.Protocol;
using InputLeap.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;

namespace InputLeap.WinUI;

public sealed partial class MainPage : Page
{
    public event Action<SessionState>? SessionStateChanged;
    public event Action<bool>? ServerConfigurationVisibilityChanged;
    private ControlServer _server = new();
    private ControlClient _client = new(Environment.MachineName);
    private readonly RemoteInputApplier _remoteInput = new(new WindowsInputInjector());
    private readonly LazyFilePasteCoordinator _filePaste = new();
    private readonly InputLeapSettingsStore _settingsStore = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "settings.json"));
    private InputLeapSettings _settings = new();
    private NativeClipboardListener? _clipboard;
    private DelayedFileDropClipboard? _fileDropClipboard;
    private ServerInputCaptureSession? _serverInput;
    private ControlTlsConfiguration? _tls;
    private QuicFileTransferReceiver? _fileReceiver;
    private FileClipboardOfferSource? _outgoingFiles;
    private readonly Dictionary<Guid, FileClipboardItem> _incomingFiles = [];
    private string TransferCache => string.IsNullOrWhiteSpace(_settings.FileTransferDirectory) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "Transfers") : _settings.FileTransferDirectory;
    private uint _clipboardSequence;
    private bool _loadingSettings;
    private nint _window;
    private string?[][] _screenGrid = [];

    public MainPage()
    {
        InitializeComponent();
        try { _settings = _settingsStore.Load(); } catch { }
        _loadingSettings = true;
        RoleSelection.SelectedIndex = _settings.Role == InputLeapRole.Server ? 0 : 1; ServerEnabled.IsChecked = RoleSelection.SelectedIndex == 0; ClientEnabled.IsChecked = RoleSelection.SelectedIndex == 1; ServerSection.IsHitTestVisible = ServerEnabled.IsChecked == true; ClientSection.IsHitTestVisible = ClientEnabled.IsChecked == true; ServerHost.Text = _settings.ServerHost; PortBox.Value = _settings.Port; NetworkAddress.Text = _settings.NetworkAddress;
        ConfigClipboardToggle.IsChecked = _settings.ClipboardSharingEnabled; FileTransferToggle.IsChecked = _settings.FileTransferEnabled; ConfigServerFileTransferToggle.IsChecked = _settings.FileTransferEnabled; TlsToggle.IsChecked = _settings.UseTls; FileTransferToggle.IsEnabled = _settings.UseTls;
        FileTransferDirectory.Text = _settings.FileTransferDirectory; MinimizeToTrayToggle.IsChecked = _settings.MinimizeToTray; HideOnStartupToggle.IsChecked = _settings.HideOnStartup; ShowTrayIconToggle.IsChecked = _settings.ShowTrayIcon; RequireClientCertificateToggle.IsChecked = _settings.RequireClientCertificate; LogToFileToggle.IsChecked = _settings.LogToFile; LogFile.Text = _settings.LogFile; LogLevelSelection.SelectedIndex = new[] { "Error", "Warning", "Note", "Info", "Debug", "Debug1", "Debug2" }.ToList().IndexOf(_settings.LogLevel); if (LogLevelSelection.SelectedIndex < 0) LogLevelSelection.SelectedIndex = 3;
        LocalScreenName.Text = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        SettingsScreenName.Text = LocalScreenName.Text;
        _screenGrid = _settings.GetServerScreenGrid(LocalScreenName.Text);
        SwitchAfterWaitingToggle.IsChecked = _settings.SwitchAfterWaiting; SwitchAfterWaitingMilliseconds.Value = _settings.SwitchAfterWaitingMilliseconds; SwitchOnDoubleTapToggle.IsChecked = _settings.SwitchOnDoubleTap; SwitchOnDoubleTapMilliseconds.Value = _settings.SwitchOnDoubleTapMilliseconds; CheckClientsEveryToggle.IsChecked = _settings.CheckClientsEvery; CheckClientsEveryMilliseconds.Value = _settings.CheckClientsEveryMilliseconds; UseRelativeMouseMovesToggle.IsChecked = _settings.UseRelativeMouseMoves; SynchronizeScreenSaversToggle.IsChecked = _settings.SynchronizeScreenSavers; DontTakeForegroundWindowToggle.IsChecked = _settings.DontTakeForegroundWindow; IgnoreAutoConfigClientsToggle.IsChecked = _settings.IgnoreAutoConfigClients; DeadCornerTopLeftToggle.IsChecked = _settings.DeadCornerTopLeft; DeadCornerTopRightToggle.IsChecked = _settings.DeadCornerTopRight; DeadCornerBottomLeftToggle.IsChecked = _settings.DeadCornerBottomLeft; DeadCornerBottomRightToggle.IsChecked = _settings.DeadCornerBottomRight; DeadCornerSize.Value = _settings.DeadCornerSize;
        LanguageSelection.SelectedIndex = _settings.Language == "zh-Hans" ? 1 : 0; ApplyLanguage(); _loadingSettings = false;
        BuildScreenGrid();
        IpAddressText.Text = $"IP addresses: {string.Join(", ", System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().SelectMany(network => network.GetIPProperties().UnicastAddresses).Select(address => address.Address).Where(address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))}";
        UpdateFingerprint();
        FileTransferCacheCleanup.CleanStale(TransferCache, TimeSpan.FromDays(7), DateTime.UtcNow);
        WireSessions();
    }

    public void AttachClipboardListener(nint window) { _window = window; _clipboard = new NativeClipboardListener(window); _clipboard.TextChanged += SendClipboardAsync; _clipboard.FilesChanged += SendFileOfferAsync; _clipboard.Attach(); }
    public void DetachClipboardListener() { _clipboard?.Dispose(); _fileDropClipboard?.Dispose(); _fileReceiver?.DisposeAsync().AsTask().GetAwaiter().GetResult(); _fileReceiver = null; _serverInput?.Dispose(); _serverInput = null; _filePaste.CancelAll(); }

    private void SettingsChanged(object sender, RoutedEventArgs args) => SaveSettings();
    private void SettingsValueChanged(object sender, RoutedEventArgs args)
    {
        if (ReferenceEquals(sender, TlsToggle))
        {
            FileTransferToggle.IsEnabled = TlsToggle.IsChecked == true;
            if (TlsToggle.IsChecked != true) FileTransferToggle.IsChecked = false;
        }
    }
    private void ScreenNameChanged(object sender, RoutedEventArgs args)
    {
        if (sender is TextBox textBox && ReferenceEquals(textBox, LocalScreenName)) SettingsScreenName.Text = LocalScreenName.Text;
        else LocalScreenName.Text = SettingsScreenName.Text;
        ReplaceLocalScreenNameInGrid();
        SaveSettings();
    }

    private async void BrowseTransferDirectory_Click(object sender, RoutedEventArgs args)
    {
        var picker = new global::Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _window);
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;
        FileTransferDirectory.Text = folder.Path;
    }
    private async void BrowseLogFile_Click(object sender, RoutedEventArgs args)
    {
        var picker = new global::Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "input-leap" };
        picker.FileTypeChoices.Add("Log file", [".log"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _window);
        var file = await picker.PickSaveFileAsync();
        if (file is not null) LogFile.Text = file.Path;
    }
    private void SettingsScreenNameChanged(object sender, RoutedEventArgs args) { LocalScreenName.Text = SettingsScreenName.Text; ReplaceLocalScreenNameInGrid(); }
    private void SettingsOk_Click(object sender, RoutedEventArgs args) { LocalScreenName.Text = SettingsScreenName.Text; SaveSettings(); BackToMain_Click(sender, args); }
    private void SettingsCancel_Click(object sender, RoutedEventArgs args) { SettingsScreenName.Text = _settings.LocalScreenName; PortBox.Value = _settings.Port; NetworkAddress.Text = _settings.NetworkAddress; TlsToggle.IsChecked = _settings.UseTls; RequireClientCertificateToggle.IsChecked = _settings.RequireClientCertificate; FileTransferToggle.IsChecked = _settings.FileTransferEnabled; FileTransferDirectory.Text = _settings.FileTransferDirectory; MinimizeToTrayToggle.IsChecked = _settings.MinimizeToTray; HideOnStartupToggle.IsChecked = _settings.HideOnStartup; ShowTrayIconToggle.IsChecked = _settings.ShowTrayIcon; LogToFileToggle.IsChecked = _settings.LogToFile; LogFile.Text = _settings.LogFile; LogLevelSelection.SelectedIndex = new[] { "Error", "Warning", "Note", "Info", "Debug", "Debug1", "Debug2" }.ToList().IndexOf(_settings.LogLevel); SettingsView.Visibility = Visibility.Collapsed; MainView.Visibility = Visibility.Visible; }
    private void RoleEnabled_Click(object sender, RoutedEventArgs args)
    {
        if (_loadingSettings) return;
        if (sender is CheckBox checkBox && checkBox == ServerEnabled && ServerEnabled.IsChecked == true) { ClientEnabled.IsChecked = false; RoleSelection.SelectedIndex = 0; }
        else if (sender is CheckBox && ClientEnabled.IsChecked == true) { ServerEnabled.IsChecked = false; RoleSelection.SelectedIndex = 1; }
        else if (ServerEnabled.IsChecked != true && ClientEnabled.IsChecked != true)
        {
            if (RoleSelection.SelectedIndex == 0) ServerEnabled.IsChecked = true; else ClientEnabled.IsChecked = true;
        }
        ServerSection.IsHitTestVisible = ServerEnabled.IsChecked == true; ClientSection.IsHitTestVisible = ClientEnabled.IsChecked == true; SaveSettings();
    }
    private void LanguageSelection_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_loadingSettings) return;
        _settings = _settings with { Language = LanguageSelection.SelectedIndex == 1 ? "zh-Hans" : "en-US" };
        ApplyLanguage(); SaveSettings();
    }

    private void SaveSettings()
    {
        if (_loadingSettings || PortBox is null) return;
        var port = (int)PortBox.Value;
        if (port is < 1 or > 65535) return;
        var useTls = TlsToggle.IsChecked == true; FileTransferToggle.IsEnabled = useTls; if (!useTls) FileTransferToggle.IsChecked = false;
        _settings = new InputLeapSettings(
            Role: RoleSelection.SelectedIndex == 0 ? InputLeapRole.Server : InputLeapRole.Client, ServerHost: ServerHost.Text.Trim(), Port: port,
            ClipboardSharingEnabled: ConfigClipboardToggle.IsChecked == true, FileTransferEnabled: FileTransferToggle.IsChecked == true, Language: _settings.Language,
            UseTls: useTls, LocalScreenName: LocalScreenName.Text.Trim(), FileTransferDirectory: FileTransferDirectory.Text.Trim(),
            MinimizeToTray: MinimizeToTrayToggle.IsChecked == true, HideOnStartup: HideOnStartupToggle.IsChecked == true, ShowTrayIcon: ShowTrayIconToggle.IsChecked == true,
            NetworkAddress: NetworkAddress.Text.Trim(), RequireClientCertificate: RequireClientCertificateToggle.IsChecked == true,
            LogLevel: ((ComboBoxItem)LogLevelSelection.SelectedItem).Content?.ToString() ?? "Info", LogToFile: LogToFileToggle.IsChecked == true, LogFile: LogFile.Text.Trim(),
            SwitchAfterWaiting: SwitchAfterWaitingToggle.IsChecked == true, SwitchAfterWaitingMilliseconds: (int)SwitchAfterWaitingMilliseconds.Value,
            SwitchOnDoubleTap: SwitchOnDoubleTapToggle.IsChecked == true, SwitchOnDoubleTapMilliseconds: (int)SwitchOnDoubleTapMilliseconds.Value,
            CheckClientsEvery: CheckClientsEveryToggle.IsChecked == true, CheckClientsEveryMilliseconds: (int)CheckClientsEveryMilliseconds.Value,
            UseRelativeMouseMoves: UseRelativeMouseMovesToggle.IsChecked == true, SynchronizeScreenSavers: SynchronizeScreenSaversToggle.IsChecked == true,
            DontTakeForegroundWindow: DontTakeForegroundWindowToggle.IsChecked == true, IgnoreAutoConfigClients: IgnoreAutoConfigClientsToggle.IsChecked == true,
            DeadCornerTopLeft: DeadCornerTopLeftToggle.IsChecked == true, DeadCornerTopRight: DeadCornerTopRightToggle.IsChecked == true,
            DeadCornerBottomLeft: DeadCornerBottomLeftToggle.IsChecked == true, DeadCornerBottomRight: DeadCornerBottomRightToggle.IsChecked == true,
            DeadCornerSize: (int)DeadCornerSize.Value, ServerScreenGrid: CloneScreenGrid());
        UpdateFingerprint();
        try { _settingsStore.Save(_settings); } catch { UpdateState(SessionState.Failed); }
    }

    private void UpdateFingerprint()
    {
        SslFingerprintExpander.IsEnabled = false;
        SslFingerprintSummary.Text = SslFingerprintText.Text = "Unavailable";
        if (!_settings.UseTls) return;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "SSL", "InputLeap.pem");
        if (!File.Exists(path)) return;
        try
        {
            using var certificate = global::System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPemFile(path);
            var value = InputLeapFingerprints.Format(global::System.Security.Cryptography.SHA256.HashData(certificate.RawData));
            SslFingerprintSummary.Text = value;
            SslFingerprintText.Text = value;
            SslFingerprintExpander.IsEnabled = true;
        }
        catch { }
    }

    private async void SendClipboardAsync(string text)
    {
        if (!_settings.ClipboardSharingEnabled) return;
        var message = ControlMessages.Clipboard(0, unchecked(++_clipboardSequence), 0, TextClipboardCodec.Encode(text));
        try
        {
            if (RoleSelection.SelectedIndex == 0 && _server.State is SessionState.Connecting or SessionState.Handshaking or SessionState.Ready) await _server.BroadcastAsync(message);
            else if (RoleSelection.SelectedIndex == 1 && _client.State == SessionState.Ready) await _client.SendAsync(message);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private void ApplyRemoteClipboard(Message message)
    {
        if (!_settings.ClipboardSharingEnabled) return;
        var text = ControlMessages.TryReadClipboard(message, out var data) ? TextClipboardCodec.Decode(data) : null;
        if (text is not null) DispatcherQueue.TryEnqueue(() => _clipboard?.TrySetRemoteText(text));
    }

    private void ApplyRemoteInput(Message message)
    {
        if (!_remoteInput.Apply(message)) DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed));
    }

    private void ApplyRemoteFileClipboard(Message message)
    {
        if (!_settings.FileTransferEnabled || !ControlMessages.TryDecodeFileClipboard(message, out var fileClipboard) || fileClipboard is null) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (fileClipboard.Type == "offer" && fileClipboard.Offer is { } offer)
            {
                foreach (var item in offer.Items) _incomingFiles[item.Id] = item;
                _filePaste.Install(offer, SendFileRequest); _fileDropClipboard?.Dispose();
                _fileDropClipboard = new DelayedFileDropClipboard(async () =>
                {
                    var paths = await Task.WhenAll(offer.Items.Select(item => _filePaste.ResolveAsync(item.Id)));
                    return paths.Where(path => path is not null).Cast<string>().ToArray();
                });
                try { _clipboard?.SuppressNextFileChange(); _fileDropClipboard.Publish(); } catch { UpdateState(SessionState.Failed); }
            }
            else if (fileClipboard.Type == "request" && fileClipboard.Request is { } fileRequest && RoleSelection.SelectedIndex == 1) SendRequestedFilesAsync(fileRequest, _settings.ServerHost);
            else if (fileClipboard.Type == "cancel" && fileClipboard.Request is { } request) _filePaste.Cancel(request);
        });
    }

    private async void SendFileRequest(FileClipboardRequest request)
    {
        var message = ControlMessages.FileClipboard(FileClipboardMessage.FromRequest(request).Encode());
        try
        {
            if (RoleSelection.SelectedIndex == 0) await _server.SendFileClipboardRequestToSourceAsync(request);
            else await _client.SendAsync(message);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        try
        {
            if (RoleSelection.SelectedIndex == 0)
            {
                ConfigureTlsSessions(true);
                _server.ConfigureInputRouting(_settings.CreateServerScreenLayout(Environment.MachineName));
                await _server.StartAsync(_settings.Port);
                _serverInput ??= new ServerInputCaptureSession(_server);
                _serverInput.Start();
                await StartFileReceiverAsync();
            }
            else { ConfigureTlsSessions(false); await _client.ConnectAsync(_settings.ServerHost, _settings.Port); await StartFileReceiverAsync(); }
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private async void StopButton_Click(object sender, RoutedEventArgs e) { _serverInput?.Dispose(); _serverInput = null; if (_fileReceiver is not null) await _fileReceiver.DisposeAsync(); _fileReceiver = null; await _client.DisconnectAsync(); await _server.StopAsync(); }

    private void StartMenu_Click(object sender, RoutedEventArgs e) => StartButton_Click(sender, e);
    private void StopMenu_Click(object sender, RoutedEventArgs e) => StopButton_Click(sender, e);
    private async void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        _serverInput?.Dispose(); _serverInput = null;
        if (_fileReceiver is not null) await _fileReceiver.DisposeAsync();
        _fileReceiver = null;
        await _client.DisconnectAsync();
        await _server.StopAsync();
        StartButton_Click(sender, e);
    }
    private async void SaveMenu_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        var picker = new global::Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "input-leap" }; picker.FileTypeChoices.Add("InputLeap configuration", [".conf"]); WinRT.Interop.InitializeWithWindow.Initialize(picker, _window);
        var file = await picker.PickSaveFileAsync(); if (file is null) return;
        try { await global::Windows.Storage.FileIO.WriteTextAsync(file, _settings.ToServerConfiguration(Environment.MachineName)); }
        catch { UpdateState(SessionState.Failed); }
    }
    private async void SendFileMenu_Click(object sender, RoutedEventArgs e)
    {
        var host = RoleSelection.SelectedIndex == 0 && _server.TryGetActivePeer(out var peer) ? peer.Host : RoleSelection.SelectedIndex == 1 && _client.State == SessionState.Ready ? _settings.ServerHost : null;
        if (!_settings.FileTransferEnabled || _tls is null || host is null) return;
        var picker = new global::Windows.Storage.Pickers.FileOpenPicker(); picker.FileTypeFilter.Add("*"); WinRT.Interop.InitializeWithWindow.Initialize(picker, _window);
        var file = await picker.PickSingleFileAsync(); if (file is null) return;
        try { await QuicFileTransferSender.SendFileAsync(file.Path, host, 24801, _tls); }
        catch { UpdateState(SessionState.Failed); }
    }
    private void ServerConfigurationMenu_Click(object sender, RoutedEventArgs e) => ShowServerConfiguration();
    private void BackToMain_Click(object sender, RoutedEventArgs e) { SaveSettings(); SettingsView.Visibility = Visibility.Collapsed; ServerConfigurationView.Visibility = Visibility.Collapsed; ServerConfigurationEditor.Visibility = Visibility.Collapsed; MainView.Visibility = Visibility.Visible; ServerConfigurationVisibilityChanged?.Invoke(false); }
    private void ServerFileTransferToggle_Toggled(object sender, RoutedEventArgs e) => FileTransferToggle.IsChecked = ConfigServerFileTransferToggle.IsChecked;
    private void ServerConfigurationOk_Click(object sender, RoutedEventArgs e) { SaveSettings(); CloseServerConfiguration(); }
    private void ServerConfigurationCancel_Click(object sender, RoutedEventArgs e) { _screenGrid = _settings.GetServerScreenGrid(LocalScreenName.Text); CloseServerConfiguration(); }
    private void CloseServerConfiguration() { ServerConfigurationEditor.Visibility = Visibility.Collapsed; MainView.Visibility = Visibility.Visible; ServerConfigurationVisibilityChanged?.Invoke(false); }
    private string?[][] CloneScreenGrid() => _screenGrid.Select(row => row.ToArray()).ToArray();

    private void ReplaceLocalScreenNameInGrid()
    {
        if (_screenGrid.Length != 3) return;
        var oldName = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        var newName = LocalScreenName.Text.Trim();
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++)
        {
            if (string.Equals(_screenGrid[row][column], oldName, StringComparison.OrdinalIgnoreCase)) _screenGrid[row][column] = newName;
        }
        if (!_screenGrid.SelectMany(row => row).Any(name => string.Equals(name, newName, StringComparison.OrdinalIgnoreCase))) _screenGrid[1][2] = newName;
        BuildScreenGrid();
    }

    private void BuildScreenGrid()
    {
        if (ScreenGridHost is null || _screenGrid.Length != 3) return;
        var grid = new Grid { RowSpacing = 4, ColumnSpacing = 4 };
        for (var index = 0; index < 3; index++) grid.RowDefinitions.Add(new RowDefinition());
        for (var index = 0; index < 5; index++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++)
        {
            var cell = new Border { BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"], BorderThickness = new Thickness(1), MinHeight = 78, AllowDrop = true, Tag = (row, column) };
            cell.DragOver += ScreenGrid_DragOver; cell.Drop += ScreenCell_Drop;
            Grid.SetRow(cell, row); Grid.SetColumn(cell, column);
            if (_screenGrid[row][column] is { } screenName)
            {
                var card = new Border { BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"], BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, CanDrag = true, Tag = screenName };
                var contents = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                contents.Children.Add(new SymbolIcon { Symbol = Symbol.Remote, HorizontalAlignment = HorizontalAlignment.Center });
                contents.Children.Add(new TextBlock { Text = screenName, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 120 });
                card.Child = contents;
                card.DragStarting += Screen_DragStarting; card.DoubleTapped += Screen_DoubleTapped;
                cell.Child = card;
            }
            grid.Children.Add(cell);
        }
        ScreenGridHost.Child = grid;
    }

    private void NewScreen_DragStarting(UIElement sender, DragStartingEventArgs args) => args.Data.SetText("new-screen");
    private void Screen_DragStarting(UIElement sender, DragStartingEventArgs args) => args.Data.SetText($"screen:{((FrameworkElement)sender).Tag}");
    private void ScreenGrid_DragOver(object sender, DragEventArgs args) => args.AcceptedOperation = DataPackageOperation.Move;
    private async void ScreenCell_Drop(object sender, DragEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: ValueTuple<int, int> target } || !args.DataView.Contains(StandardDataFormats.Text)) return;
        var payload = await args.DataView.GetTextAsync();
        if (payload == "new-screen") { await EditScreenAsync(target.Item1, target.Item2); return; }
        if (!payload.StartsWith("screen:", StringComparison.Ordinal)) return;
        MoveScreen(payload[7..], target.Item1, target.Item2);
    }
    private async void ScreenTrash_Drop(object sender, DragEventArgs args)
    {
        if (!args.DataView.Contains(StandardDataFormats.Text)) return;
        var payload = await args.DataView.GetTextAsync();
        if (payload.StartsWith("screen:", StringComparison.Ordinal)) RemoveScreen(payload[7..]);
    }
    private async void Screen_DoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: string name }) return;
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++) if (string.Equals(_screenGrid[row][column], name, StringComparison.OrdinalIgnoreCase)) { await EditScreenAsync(row, column); return; }
    }
    private async Task EditScreenAsync(int row, int column)
    {
        var input = new TextBox { Text = _screenGrid[row][column] ?? "", PlaceholderText = "Screen name" };
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = _screenGrid[row][column] is null ? "New Screen" : "Edit Screen", Content = input, PrimaryButtonText = "OK", CloseButtonText = "Cancel" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var name = input.Text.Trim();
        if (name.Length == 0 || name.IndexOfAny(['\r', '\n', '\t', ':']) >= 0 || _screenGrid.SelectMany(items => items).Any(item => !string.Equals(item, _screenGrid[row][column], StringComparison.OrdinalIgnoreCase) && string.Equals(item, name, StringComparison.OrdinalIgnoreCase))) return;
        _screenGrid[row][column] = name; BuildScreenGrid();
    }
    private void MoveScreen(string name, int targetRow, int targetColumn)
    {
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++) if (string.Equals(_screenGrid[row][column], name, StringComparison.OrdinalIgnoreCase))
        {
            (_screenGrid[row][column], _screenGrid[targetRow][targetColumn]) = (_screenGrid[targetRow][targetColumn], _screenGrid[row][column]); BuildScreenGrid(); return;
        }
    }
    private void RemoveScreen(string name)
    {
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++) if (string.Equals(_screenGrid[row][column], name, StringComparison.OrdinalIgnoreCase)) _screenGrid[row][column] = null;
        BuildScreenGrid();
    }
    private async void AboutMenu_Click(object sender, RoutedEventArgs e) => await new ContentDialog { XamlRoot = XamlRoot, Title = "InputLeap", Content = T("Native Windows InputLeap peer"), CloseButtonText = T("Close") }.ShowAsync();
    private void ExitMenu_Click(object sender, RoutedEventArgs e) => Application.Current.Exit();

    private void WireSessions()
    {
        _server.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _client.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _server.ClipboardReceived += ApplyRemoteClipboard; _client.ClipboardReceived += ApplyRemoteClipboard; _client.InputReceived += ApplyRemoteInput;
        _server.FileClipboardReceived += ApplyRemoteFileClipboard; _server.FileClipboardReceivedFrom += (peer, message) => HandleServerFileClipboard(peer, message); _client.FileClipboardReceived += ApplyRemoteFileClipboard;
    }

    private void ConfigureTlsSessions(bool serverRole)
    {
        var clientName = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        if (!_settings.UseTls) { _tls = null; _server = new ControlServer(); _client = new ControlClient(clientName); WireSessions(); return; }
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "SSL");
        var trustedPath = Path.Combine(directory, "Fingerprints", serverRole ? "TrustedClients.txt" : "TrustedServers.txt");
        var trusted = File.Exists(trustedPath) ? InputLeapFingerprints.Read(trustedPath) : [];
        _tls = ControlTlsConfiguration.FromPem(Path.Combine(directory, "InputLeap.pem"), trusted, true, fingerprint => ConfirmTrust(trustedPath, fingerprint));
        _server = new ControlServer(_tls); _client = new ControlClient(clientName, _tls); WireSessions();
    }

    private bool ConfirmTrust(string path, byte[] fingerprint)
    {
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Trust InputLeap peer?", Content = $"Certificate fingerprint:\n{InputLeapFingerprints.Format(fingerprint)}", PrimaryButtonText = "Trust", CloseButtonText = "Reject", DefaultButton = ContentDialogButton.Close };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary) { InputLeapFingerprints.Trust(path, fingerprint); decision.TrySetResult(true); }
                else decision.TrySetResult(false);
            }
            catch { decision.TrySetResult(false); }
        })) return false;
        return decision.Task.GetAwaiter().GetResult();
    }

    private async void SendFileOfferAsync(IReadOnlyList<string> paths)
    {
        if (!_settings.FileTransferEnabled) return;
        try
        {
            _outgoingFiles = FileClipboardOfferSource.FromPaths(paths);
            var message = ControlMessages.FileClipboard(FileClipboardMessage.FromOffer(_outgoingFiles.Offer).Encode());
            if (RoleSelection.SelectedIndex == 0 && _server.State is SessionState.Connecting or SessionState.Handshaking or SessionState.Ready) await _server.BroadcastAsync(message);
            else if (RoleSelection.SelectedIndex == 1 && _client.State == SessionState.Ready) await _client.SendAsync(message);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private void HandleServerFileClipboard(ControlPeer peer, Message message)
    {
        if (ControlMessages.TryDecodeFileClipboard(message, out var fileClipboard) && fileClipboard?.Type == "request" && fileClipboard.Request is { } request) SendRequestedFilesAsync(request, peer.Host);
    }

    private async void SendRequestedFilesAsync(FileClipboardRequest request, string host)
    {
        if (_outgoingFiles is null || _tls is null) return;
        try { await new OutgoingFileTransferService(_outgoingFiles, new OutgoingFileTransferCache(Path.Combine(TransferCache, "outgoing")), _tls).SendRequestedAsync(request, host); }
        catch (InvalidDataException) { }
        catch { UpdateState(SessionState.Failed); }
    }

    private async Task StartFileReceiverAsync()
    {
        if (!_settings.FileTransferEnabled || _tls is null || _fileReceiver is not null) return;
        _fileReceiver = new QuicFileTransferReceiver(Path.Combine(TransferCache, "incoming"), _tls, CompleteIncomingFile);
        await _fileReceiver.StartAsync(24801);
    }

    private void CompleteIncomingFile(Guid? transferId, string path)
    {
        if (transferId is not { } itemId || !_incomingFiles.Remove(itemId, out var item)) return;
        try { _filePaste.Complete(itemId, new IncomingFileTransferService(Path.Combine(TransferCache, "expanded")).Complete(item, path)); }
        catch { _filePaste.CancelAll(); DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed)); }
    }

    private string T(string key) => UiStrings.Get(_settings.Language, key);

    private void ApplyLanguage()
    {
        ServerEnabled.Content = T("Server (share this computer's mouse and keyboard)"); ClientEnabled.Content = T("Client (use another computer's mouse and keyboard)"); ScreenNameLabel.Text = T("Screen name:"); ServerHostLabel.Text = T("Server IP:"); ConfigureServerButton.Content = T("Configure Server...");
        ConfigClipboardToggle.Content = T("Enable clipboard sharing"); FileTransferToggle.Content = T("Enable file transfers"); TlsToggle.Content = T("Enable SSL");
        StartButton.Content = T("Start"); StopButton.Content = T("Stop"); ReloadButton.Content = T("Reload"); UpdateState(RoleSelection.SelectedIndex == 0 ? _server.State : _client.State);
    }

    public void ShowSettings() { SaveSettings(); MainView.Visibility = Visibility.Collapsed; ServerConfigurationView.Visibility = Visibility.Collapsed; SettingsView.Visibility = Visibility.Visible; }
    public void ShowServerConfiguration() { SaveSettings(); _screenGrid = _settings.GetServerScreenGrid(LocalScreenName.Text); BuildScreenGrid(); MainView.Visibility = Visibility.Collapsed; SettingsView.Visibility = Visibility.Collapsed; ServerConfigurationView.Visibility = Visibility.Collapsed; ServerConfigurationEditor.Visibility = Visibility.Visible; ServerConfigurationVisibilityChanged?.Invoke(true); }
    public void Start() => StartButton_Click(this, new RoutedEventArgs());
    public void Stop() => StopButton_Click(this, new RoutedEventArgs());
    public void SaveConfiguration() => SaveMenu_Click(this, new RoutedEventArgs());
    public void ShowLog() { }

    private void UpdateState(SessionState state)
    {
        if (state is SessionState.Disconnected or SessionState.Failed) { try { _remoteInput.ReleaseModifiers(); } catch { } }
        SessionStateChanged?.Invoke(state);
        StatusTitle.Text = T(state.ToString());
        StatusMessage.Text = state switch
        {
            SessionState.Connecting when RoleSelection.SelectedIndex == 0 => string.Format(T("Listening for InputLeap clients on port {0}."), _settings.Port),
            SessionState.Connecting => T("Connecting to the InputLeap server."),
            SessionState.Handshaking => T("Negotiating InputLeap control channel."),
            SessionState.Ready => T("InputLeap control channel is ready."),
            SessionState.Failed => T("InputLeap could not start or connect."),
            _ => T("InputLeap is not running."),
        };
        StartButton.Visibility = state is SessionState.Disconnected or SessionState.Failed ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = state is SessionState.Disconnected or SessionState.Failed ? Visibility.Collapsed : Visibility.Visible;
    }
}
