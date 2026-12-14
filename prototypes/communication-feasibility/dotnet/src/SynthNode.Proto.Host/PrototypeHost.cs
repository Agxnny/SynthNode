using System.Net;
using SynthNode.Proto.Core.Diagnostics;

namespace SynthNode.Proto.Host;

/// <summary>Builds the loopback-only Kestrel host that serves both WebSocket endpoints.</summary>
public static class PrototypeHost
{
    public static WebApplication Build(PrototypeOptions options, PrototypeController controller, EventLog log, CancellationToken shutdown)
    {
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
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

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
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, shutdown);
            if (port == options.RuntimePort && context.Request.Path == "/runtime")
            {
                if (!origins.Allowed(originOrNull))
                {
                    log.Error("runtime", $"rejected WebSocket upgrade from disallowed origin '{origin}'");
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                using var ws = await context.WebSockets.AcceptWebSocketAsync();
                await controller.HandleRuntimeSocketAsync(ws, originOrNull, linked.Token);
            }
            else if (port == options.RemoteApiPort)
            {
                using var ws = await context.WebSockets.AcceptWebSocketAsync();
                await controller.HandleRemoteApiSocketAsync(ws, originOrNull, linked.Token);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        });
        return app;
    }
}
