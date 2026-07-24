using InputLeap.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InputLeap.WinUI;

public sealed partial class MainPage : Page
{
    private readonly ControlServer _server = new();
    private readonly ControlClient _client = new(Environment.MachineName);

    public MainPage()
    {
        InitializeComponent();
        _server.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _client.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (RoleSelection.SelectedIndex == 0) await _server.StartAsync(24800);
        else await _client.ConnectAsync(ServerHost.Text.Trim(), 24800);
    }

    private async void StopButton_Click(object sender, RoutedEventArgs e) { await _client.DisconnectAsync(); await _server.StopAsync(); }

    private void UpdateState(SessionState state)
    {
        StatusBar.Title = state.ToString();
        StatusBar.Message = state switch
        {
            SessionState.Connecting => "Listening for InputLeap clients on port 24800.",
            SessionState.Handshaking => "Negotiating InputLeap control channel.",
            SessionState.Ready => "InputLeap control channel is ready.",
            SessionState.Failed => "InputLeap could not start or connect.",
            _ => "InputLeap is not running.",
        };
        StatusBar.Severity = state is SessionState.Ready ? InfoBarSeverity.Success : state is SessionState.Failed ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        StartButton.IsEnabled = state is SessionState.Disconnected or SessionState.Failed;
    }
}
