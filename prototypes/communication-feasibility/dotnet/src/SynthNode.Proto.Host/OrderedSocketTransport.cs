using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using SynthNode.Proto.Core.Runtime;

namespace SynthNode.Proto.Host;

/// <summary>Ordered, non-blocking outbound queue for one WebSocket.</summary>
public sealed class OrderedSocketTransport : ISessionTransport
{
    private readonly WebSocket _ws;
    private readonly Channel<(string? Text, int Code, string Reason)> _out =
        Channel.CreateUnbounded<(string?, int, string)>(new UnboundedChannelOptions { SingleReader = true });

    public OrderedSocketTransport(WebSocket ws)
    {
        _ws = ws;
        Completion = Task.Run(PumpAsync);
    }

    public Task Completion { get; }

    public void Send(string text) => _out.Writer.TryWrite((text, 0, ""));

    public void Close(int code, string reason)
    {
        _out.Writer.TryWrite((null, code, reason));
        _out.Writer.TryComplete();
    }

    public Task SendAsync(string text, CancellationToken ct)
    {
        Send(text);
        return Task.CompletedTask;
    }

    private async Task PumpAsync()
    {
        await foreach (var (text, code, reason) in _out.Reader.ReadAllAsync())
        {
            try
            {
                if (text is not null)
                {
                    if (_ws.State == WebSocketState.Open)
                        await _ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
                }
                else if (_ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    await _ws.CloseOutputAsync((WebSocketCloseStatus)code, reason, CancellationToken.None);
                }
            }
            catch (Exception) { /* connection already gone; receive loop reports closure */ }
        }
    }
}
