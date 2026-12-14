using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SynthNode.Application.Hosting;

public sealed record EndpointOptions
{
    /// <summary>Loopback by default. Non-loopback binding is not offered in this prototype.</summary>
    public IPAddress Bind { get; init; } = IPAddress.Loopback;
    public int RemoteApiPort { get; init; } = 12525;
    public int RuntimePort { get; init; } = 12526;
    public IReadOnlyList<string> ExtraAllowedOrigins { get; init; } = [];
}

/// <summary>
/// Browser Origin allowlist for the runtime endpoint. Blocks unrelated web pages from attempting a
/// handshake; it is not authentication (non-browser clients can send any Origin).
/// </summary>
public sealed class OriginPolicy(EndpointOptions options)
{
    private static readonly string[] Defaults = ["https://bitburner-official.github.io", "file://", "null"];

    public bool Allowed(string? origin)
    {
        if (origin is null) return true; // non-browser client; authentication still required
        if (Defaults.Contains(origin, StringComparer.OrdinalIgnoreCase)) return true;
        if (options.ExtraAllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)) return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" &&
               (u.Host == "localhost" || u.Host == "127.0.0.1" || u.Host == "[::1]");
    }

    /// <summary>Human description of the game environment from the connecting Origin.</summary>
    public static string DescribeEnvironment(string? origin) => origin switch
    {
        null or "" => "Unknown (no Origin header)",
        "file://" or "null" => "Steam / desktop (Electron) build",
        var o when o.StartsWith("https://bitburner-official.github.io", StringComparison.OrdinalIgnoreCase) => "Official web build",
        var o => $"Browser build ({o})",
    };
}

/// <summary>Ordered outbound queue and size-limited receive loop for one WebSocket.</summary>
public sealed class SocketPump
{
    private readonly WebSocket _ws;
    private readonly Channel<(string? Text, int Code, string Reason)> _out =
        Channel.CreateUnbounded<(string?, int, string)>(new UnboundedChannelOptions { SingleReader = true });

    public SocketPump(WebSocket ws)
    {
        _ws = ws;
        SendCompletion = Task.Run(PumpAsync);
    }

    public Task SendCompletion { get; }

    public void Send(string text) => _out.Writer.TryWrite((text, 0, ""));

    public void Close(int code, string reason)
    {
        _out.Writer.TryWrite((null, code, reason));
        _out.Writer.TryComplete();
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
                        await _ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);
                }
                else if (_ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    await _ws.CloseOutputAsync((WebSocketCloseStatus)code, reason, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception) { /* connection already gone; the receive loop reports closure */ }
        }
    }

    public async Task ReceiveAsync(int maxChars, Func<string, Task> onText, Action<int, string> onClosed, CancellationToken ct)
    {
        var buffer = new byte[16384];
        using var message = new MemoryStream();
        var closeCode = 1006;
        var closeReason = "connection lost";
        try
        {
            while (_ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var r = await _ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    closeCode = (int?)r.CloseStatus ?? 1005;
                    closeReason = r.CloseStatusDescription ?? "";
                    break;
                }
                message.Write(buffer, 0, r.Count);
                if (message.Length > maxChars * 4L)
                {
                    closeCode = 1009;
                    closeReason = "message too large";
                    Close(1009, "message too large");
                    break;
                }
                if (!r.EndOfMessage) continue;
                if (r.MessageType == WebSocketMessageType.Text)
                    await onText(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)).ConfigureAwait(false);
                message.SetLength(0);
            }
        }
        catch (WebSocketException) { }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        finally
        {
            onClosed(closeCode, closeReason);
        }
    }
}

/// <summary>
/// Loopback-only Kestrel host with the two endpoints: the official Remote API endpoint (the game
/// connects to it) and the runtime endpoint (the SynthNode kernel connects to it).
/// </summary>
public sealed class LoopbackServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private LoopbackServer(WebApplication app) => _app = app;

    public static async Task<LoopbackServer> StartAsync(EndpointOptions options,
        Func<WebSocket, string?, CancellationToken, Task> onRemoteApi,
        Func<WebSocket, string?, CancellationToken, Task> onRuntime,
        Action<string> onRejected,
        CancellationToken ct)
    {
        if (!IPAddress.IsLoopback(options.Bind)) throw new InvalidOperationException("SynthNode endpoints bind to loopback only.");
        var origins = new OriginPolicy(options);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(options.Bind, options.RemoteApiPort);
            k.Listen(options.Bind, options.RuntimePort);
            k.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        app.Run(async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
                return;
            }
            if (context.Connection.RemoteIpAddress is { } remote && !IPAddress.IsLoopback(remote))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            var origin = context.Request.Headers.Origin.ToString();
            var originOrNull = origin.Length == 0 ? null : origin;
            var port = context.Connection.LocalPort;
            if (port == options.RuntimePort && context.Request.Path == "/runtime")
            {
                if (!origins.Allowed(originOrNull))
                {
                    onRejected($"Rejected a runtime connection from a disallowed browser origin '{Protocol.Validate.Display(origin, 80)}'.");
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                using var ws = await context.WebSockets.AcceptWebSocketAsync();
                await onRuntime(ws, originOrNull, context.RequestAborted);
            }
            else if (port == options.RemoteApiPort)
            {
                using var ws = await context.WebSockets.AcceptWebSocketAsync();
                await onRemoteApi(ws, originOrNull, context.RequestAborted);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        });
        await app.StartAsync(ct).ConfigureAwait(false);
        return new LoopbackServer(app);
    }

    public async ValueTask DisposeAsync()
    {
        try { await _app.StopAsync().ConfigureAwait(false); } catch (Exception) { /* shutting down */ }
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
