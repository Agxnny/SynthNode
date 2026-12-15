using System.Net.WebSockets;
using SynthNode.Application.Hosting;

namespace SynthNode.Application.RemoteApi;

/// <summary>
/// Holds the game's official Remote API connection. The Remote API is unauthenticated: it is treated
/// as trusted local infrastructure on loopback. It cannot start scripts; it is used for deployment,
/// verification and RAM measurement only. getSaveFile and getAllServers are never called.
/// </summary>
public sealed class RemoteApiHub
{
    private readonly object _gate = new();
    private RemoteApiClient? _client;
    private SocketPump? _pump;

    public event Action? Changed;

    private IRemoteApi? _attached;

    public bool IsConnected { get { lock (_gate) return _attached?.IsConnected == true || _client?.IsConnected == true; } }
    public string? Origin { get; private set; }
    public string Environment => OriginPolicy.DescribeEnvironment(Origin);
    public DateTimeOffset? ConnectedAt { get; private set; }
    public DateTimeOffset? DisconnectedAt { get; private set; }
    public int Connections { get; private set; }

    /// <summary>The connected client, or null.</summary>
    public IRemoteApi? Client { get { lock (_gate) return _attached?.IsConnected == true ? _attached : _client?.IsConnected == true ? _client : null; } }

    /// <summary>Test seam: use an in-memory Remote API instead of a game connection.</summary>
    internal void AttachForTesting(IRemoteApi api)
    {
        lock (_gate) _attached = api;
        Changed?.Invoke();
    }

    public IRemoteApi Require() => Client ?? throw new InvalidOperationException("The Bitburner Remote API is not connected. In Bitburner open Options › Remote API and press Connect.");

    public async Task HandleSocketAsync(WebSocket ws, string? origin, CancellationToken ct)
    {
        var pump = new SocketPump(ws);
        var client = new RemoteApiClient((text, _) => { pump.Send(text); return Task.CompletedTask; }, TimeSpan.FromSeconds(15));
        RemoteApiClient? previous;
        SocketPump? previousPump;
        lock (_gate)
        {
            previous = _client;
            previousPump = _pump;
            _client = client;
            _pump = pump;
            Origin = origin;
            ConnectedAt = DateTimeOffset.UtcNow;
            Connections++;
        }
        previous?.MarkDisconnected();
        previousPump?.Close(1000, "replaced by a newer Remote API connection");
        Changed?.Invoke();
        await pump.ReceiveAsync(64 * 1024 * 1024 / 4, text => { client.HandleText(text); return Task.CompletedTask; },
            (_, _) =>
            {
                client.MarkDisconnected();
                lock (_gate)
                {
                    if (_client == client)
                    {
                        _client = null;
                        _pump = null;
                        DisconnectedAt = DateTimeOffset.UtcNow;
                    }
                }
                Changed?.Invoke();
            }, ct).ConfigureAwait(false);
        pump.Close(1000, "closing");
        await pump.SendCompletion.ConfigureAwait(false);
    }
}
