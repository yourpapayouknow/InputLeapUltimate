using System.Threading.Channels;
using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Windows;

/// <summary>Forwards captured local input after the server's screen router selects a remote screen.</summary>
public sealed class ServerInputCaptureSession : IDisposable
{
    private readonly ControlServer _server;
    private readonly WindowsInputCapture _capture = new();
    private readonly CapturedInputMessageMapper _mapper = new();
    private readonly Channel<CapturedInput> _messages = Channel.CreateUnbounded<CapturedInput>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly CancellationTokenSource _cancel = new();
    private Task? _sender;
    private uint _enterSequence;
    private ushort _modifierMask;

    public ServerInputCaptureSession(ControlServer server)
    {
        _server = server;
        _capture.SuppressKey = QueueKey;
        _capture.SuppressMouse = QueueMouse;
    }

    public void Start()
    {
        if (_sender is not null) return;
        _sender = SendAsync();
        _capture.Start();
    }

    private bool QueueKey(ushort virtualKey, bool down)
    {
        if (_server.IsInputRemote && virtualKey == 0x91 && down) { _messages.Writer.TryWrite(new CapturedInput(null, true)); return true; }
        var bit = ModifierBit(virtualKey); if (down) _modifierMask |= bit;
        var queued = Queue(_mapper.Key(virtualKey, down, _modifierMask)); if (!down) _modifierMask &= unchecked((ushort)~bit);
        return queued;
    }

    private bool QueueMouse(MouseInputEvent input)
    {
        if (input.Message == 0x0200 && !_server.IsInputRemote && VirtualDesktopBounds.Current.EdgeAt(input.X, input.Y) is { } direction && _server.SwitchActiveScreen(direction))
        {
            var bounds = VirtualDesktopBounds.Current;
            if (_server.ActiveScreenName is { } name && _server.TryGetClientSize(name, out var width, out var height))
            {
                _mapper.Mouse(input); var point = ScreenEntryPoint.Map(direction, input.X, input.Y, bounds, width, height); _messages.Writer.TryWrite(new CapturedInput(ControlMessages.Enter(point.X, point.Y, unchecked(++_enterSequence), _modifierMask), false)); return true;
            }
            _server.ReturnInputToLocal();
        }
        return Queue(_mapper.Mouse(input));
    }

    private bool Queue(Message? message)
    {
        if (!_server.IsInputRemote) return false;
        if (message is not null) _messages.Writer.TryWrite(new CapturedInput(message, false));
        return true;
    }

    private async Task SendAsync()
    {
        try
        {
            await foreach (var input in _messages.Reader.ReadAllAsync(_cancel.Token))
                if (input.ReturnToLocal) await _server.ReturnInputToLocalAsync(_cancel.Token);
                else if (input.Message is not null) await _server.SendToActiveClientAsync(input.Message, _cancel.Token);
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        _capture.Dispose();
        _messages.Writer.TryComplete();
        _cancel.Cancel();
        try { _sender?.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        _cancel.Dispose();
    }

    private sealed record CapturedInput(Message? Message, bool ReturnToLocal);

    private static ushort ModifierBit(ushort virtualKey) => virtualKey switch { 0x10 or 0xA0 or 0xA1 => 0x0002, 0x11 or 0xA2 or 0xA3 => 0x0004, 0x12 or 0xA4 or 0xA5 => 0x0008, 0x5B or 0x5C => 0x0010, _ => 0 };
}
