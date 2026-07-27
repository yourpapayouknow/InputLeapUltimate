using System.Threading.Channels;
using System.Runtime.InteropServices;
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
    private readonly HashSet<ushort> _pressedKeys = [];

    public ServerInputCaptureSession(ControlServer server)
    {
        _server = server;
        _capture.SuppressKey = QueueKey;
        _capture.SuppressMouse = QueueMouse;
    }

    public void Start()
    {
        if (_sender is not null) return;
        _modifierMask = (GetKeyState(0x14) & 1) != 0 ? (ushort)0x0001 : (ushort)0;
        _sender = SendAsync();
        _capture.Start();
    }

    private bool QueueKey(ushort virtualKey, bool down)
    {
        if (_server.IsInputRemote && virtualKey == 0x91 && down) { CenterCursor(VirtualDesktopBounds.Current); _messages.Writer.TryWrite(new CapturedInput(null, true)); return true; }
        var repeat = down && !_pressedKeys.Add(virtualKey); if (!down) _pressedKeys.Remove(virtualKey);
        _modifierMask = UpdateModifierMask(_modifierMask, virtualKey, down, repeat);
        return Queue(_mapper.Key(virtualKey, down, _modifierMask, repeat));
    }

    private bool QueueMouse(MouseInputEvent input)
    {
        var message = _mapper.Mouse(input);
        if (input.Message == 0x0200)
        {
            var bounds = VirtualDesktopBounds.Current;
            if (!_server.IsInputRemote)
            {
                if (bounds.EdgeAt(input.X, input.Y) is not { } direction || _server.EnterRemoteScreen(direction, input.X, input.Y, bounds.X, bounds.Y, bounds.Width, bounds.Height) is not { } entered) return false;
                _messages.Writer.TryWrite(new CapturedInput(ControlMessages.Enter((ushort)entered.X, (ushort)entered.Y, unchecked(++_enterSequence), _modifierMask), false, entered.ScreenName));
                CenterCursor(bounds); return true;
            }
            if (message is null || _server.MoveRemotePointer(_mapper.LastDeltaX, _mapper.LastDeltaY, bounds.X, bounds.Y, bounds.Width, bounds.Height) is not { } route) return true;
            if (route.LeaveScreen is not null) _messages.Writer.TryWrite(new CapturedInput(new Message("COUT", []), false, route.LeaveScreen));
            if (route.ReturnedLocal) { WarpCursor(route.X, route.Y); return true; }
            var routed = route.Enter
                ? ControlMessages.Enter((ushort)route.X, (ushort)route.Y, unchecked(++_enterSequence), _modifierMask)
                : ControlMessages.MouseMove((ushort)route.X, (ushort)route.Y);
            _messages.Writer.TryWrite(new CapturedInput(routed, false, route.ScreenName));
            CenterCursor(bounds); return true;
        }
        return Queue(message);
    }

    private bool Queue(Message? message)
    {
        if (!_server.IsInputRemote) return false;
        if (message is not null) _messages.Writer.TryWrite(new CapturedInput(message, false, _server.ActiveScreenName));
        return true;
    }

    private async Task SendAsync()
    {
        try
        {
            await foreach (var input in _messages.Reader.ReadAllAsync(_cancel.Token))
                if (input.ReturnToLocal) await _server.ReturnInputToLocalAsync(_cancel.Token);
                else if (input.Message is not null && input.Target is not null) await _server.SendToClientAsync(input.Target, input.Message, _cancel.Token);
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

    private void CenterCursor(VirtualDesktopBounds bounds) => WarpCursor(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
    private void WarpCursor(int x, int y) { _mapper.ResetMouse(x, y); _capture.WarpCursor(x, y); }

    private sealed record CapturedInput(Message? Message, bool ReturnToLocal, string? Target = null);

    internal static ushort UpdateModifierMask(ushort current, ushort virtualKey, bool down, bool repeat)
    {
        if (virtualKey == 0x14 && down && !repeat) current ^= 0x0001;
        var bit = ModifierBit(virtualKey); return down ? (ushort)(current | bit) : (ushort)(current & ~bit);
    }
    private static ushort ModifierBit(ushort virtualKey) => virtualKey switch { 0x10 or 0xA0 or 0xA1 => 0x0002, 0x11 or 0xA2 or 0xA3 => 0x0004, 0x12 or 0xA4 or 0xA5 => 0x0008, 0x5B or 0x5C => 0x0010, _ => 0 };
    [DllImport("user32.dll")] private static extern short GetKeyState(int virtualKey);
}
