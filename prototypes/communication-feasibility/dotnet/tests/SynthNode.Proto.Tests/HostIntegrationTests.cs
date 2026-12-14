using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Auth;
using SynthNode.Proto.Core.Commands;
using SynthNode.Proto.Core.Diagnostics;
using SynthNode.Proto.Host;

namespace SynthNode.Proto.Tests;

/// <summary>
/// Simulated integration tests: the real Kestrel host and controller over real loopback WebSockets,
/// with test clients standing in for the game (Remote API) and the in-game runtime.
/// </summary>
public sealed class HostIntegrationTests : IAsyncLifetime
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snproto").FullName;
    private PrototypeOptions _options = null!;
    private PrototypeController _controller = null!;
    private WebApplication _app = null!;
    private readonly CancellationTokenSource _shutdown = new();
    private Timer? _ticker;

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public async Task InitializeAsync()
    {
        _options = PrototypeOptions.Parse(new[]
        {
            "--remote-api-port", FreePort().ToString(), "--runtime-port", FreePort().ToString(),
            "--pairing-file", Path.Combine(_dir, "pairing.key"),
            "--netscript-dir", Path.Combine(FindRepoPrototypeDir(), "netscript"),
        });
        _controller = new PrototypeController(_options, new EventLog());
        _app = PrototypeHost.Build(_options, _controller, _controller.Log, _shutdown.Token);
        await _app.StartAsync();
        _ticker = new Timer(_ => _controller.Tick(), null, 100, 100);
    }

    public async Task DisposeAsync()
    {
        _ticker?.Dispose();
        _shutdown.Cancel();
        await _app.StopAsync();
        await _app.DisposeAsync();
        Directory.Delete(_dir, true);
    }

    private static string FindRepoPrototypeDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "netscript", "synthnode-proto"))) return d.FullName;
        throw new DirectoryNotFoundException("prototype directory not found");
    }

    private PairingCredential Credential() => PairingCredential.FromBase64(File.ReadAllText(_options.PairingFile).Trim());

    private async Task<ClientWebSocket> ConnectRuntimeAsync(string? origin = null)
    {
        var ws = new ClientWebSocket();
        if (origin is not null) ws.Options.SetRequestHeader("Origin", origin);
        await ws.ConnectAsync(new Uri(_options.RuntimeUrl), CancellationToken.None);
        return ws;
    }

    private static async Task SendAsync(ClientWebSocket ws, string text) =>
        await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonObject?> ReceiveAsync(ClientWebSocket ws, int timeoutMs = 3000)
    {
        var buf = new byte[65536];
        using var cts = new CancellationTokenSource(timeoutMs);
        var r = await ws.ReceiveAsync(buf, cts.Token);
        if (r.MessageType == WebSocketMessageType.Close) return null;
        return JsonNode.Parse(Encoding.UTF8.GetString(buf, 0, r.Count))!.AsObject();
    }

    private static async Task<JsonObject> ReceiveTypeAsync(ClientWebSocket ws, string type)
    {
        while (true)
        {
            var m = await ReceiveAsync(ws) ?? throw new InvalidOperationException($"closed while waiting for {type}");
            if ((string?)m["type"] == type) return m;
        }
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task AuthorisedRuntimeAuthenticatesAndExecutesCorrelatedCommand()
    {
        using var ws = await ConnectRuntimeAsync("https://bitburner-official.github.io");
        var challenge = await ReceiveTypeAsync(ws, "challenge");
        await SendAsync(ws, RuntimeSimulator.Hello(Credential(), challenge));
        var ok = await ReceiveTypeAsync(ws, "auth_ok");
        Assert.False(string.IsNullOrEmpty((string?)ok["serverProof"]));
        await WaitUntil(() => _controller.RuntimeAuthenticated);

        var cmd = _controller.SendCommand("ping", null, TimeSpan.FromSeconds(3));
        var received = await ReceiveTypeAsync(ws, "cmd");
        Assert.Equal(cmd.Id, (string?)received["id"]);
        await SendAsync(ws, $$$"""{"type":"result","id":"{{{cmd.Id}}}","status":"ok","data":{"pong":true}}""");
        var outcome = await cmd.Outcome.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(CommandStatus.Ok, outcome.Status);

        await SendAsync(ws, """{"type":"telemetry","seq":1,"data":{"money":5}}""");
        await WaitUntil(() => _controller.TelemetryCount == 1);
    }

    [Fact]
    public async Task ReplayedHelloOnNewConnectionIsRejected()
    {
        using var first = await ConnectRuntimeAsync();
        var hello = RuntimeSimulator.Hello(Credential(), await ReceiveTypeAsync(first, "challenge"));
        await SendAsync(first, hello);
        await ReceiveTypeAsync(first, "auth_ok");

        using var attacker = await ConnectRuntimeAsync();
        await ReceiveTypeAsync(attacker, "challenge");
        await SendAsync(attacker, hello);
        Assert.NotNull(await ReceiveTypeAsync(attacker, "auth_failed"));
        Assert.Null(await ReceiveAsync(attacker));
        Assert.Equal(4001, (int?)attacker.CloseStatus);
    }

    [Fact]
    public async Task WrongCredentialIsRejected()
    {
        using var ws = await ConnectRuntimeAsync();
        await SendAsync(ws, RuntimeSimulator.Hello(PairingCredential.Generate(), await ReceiveTypeAsync(ws, "challenge")));
        await ReceiveTypeAsync(ws, "auth_failed");
        Assert.False(_controller.RuntimeAuthenticated);
    }

    [Fact]
    public async Task UnauthenticatedClientCannotSubmitTelemetryOrReceiveCommands()
    {
        using var ws = await ConnectRuntimeAsync();
        await ReceiveTypeAsync(ws, "challenge");
        await SendAsync(ws, """{"type":"telemetry","seq":1,"data":{"money":1e300}}""");
        var err = await ReceiveTypeAsync(ws, "error");
        Assert.Equal("unauthenticated", (string?)err["code"]);
        Assert.Null(await ReceiveAsync(ws));
        Assert.Equal(4003, (int?)ws.CloseStatus);
        Assert.Equal(0, _controller.TelemetryCount);
        var cmd = _controller.SendCommand("ping", null, TimeSpan.FromMilliseconds(300));
        Assert.Equal(CommandStatus.TimedOut, (await cmd.Outcome.WaitAsync(TimeSpan.FromSeconds(3))).Status);
    }

    [Fact]
    public async Task DisallowedBrowserOriginIsRefusedBeforeHandshake()
    {
        var ex = await Assert.ThrowsAsync<WebSocketException>(() => ConnectRuntimeAsync("https://evil.example"));
        Assert.Contains("403", ex.Message);
    }

    [Fact]
    public async Task OversizedFrameClosesConnection()
    {
        using var ws = await ConnectRuntimeAsync();
        await SendAsync(ws, RuntimeSimulator.Hello(Credential(), await ReceiveTypeAsync(ws, "challenge")));
        await ReceiveTypeAsync(ws, "auth_ok");
        await SendAsync(ws, """{"type":"telemetry","pad":" """ + new string('a', 70000) + "\"}");
        JsonObject? m;
        do { m = await ReceiveAsync(ws); } while (m is not null);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, ws.CloseStatus);
    }

    [Fact]
    public async Task ReconnectionAfterDesktopDropIsRecognisedAsSameInstance()
    {
        using (var ws = await ConnectRuntimeAsync())
        {
            await SendAsync(ws, RuntimeSimulator.Hello(Credential(), await ReceiveTypeAsync(ws, "challenge"), instanceId: "stable"));
            await ReceiveTypeAsync(ws, "auth_ok");
            await WaitUntil(() => _controller.RuntimeAuthenticated);
            _controller.DropRuntime();
            Assert.Null(await ReceiveAsync(ws));
        }
        await WaitUntil(() => !_controller.RuntimeAuthenticated);
        using var again = await ConnectRuntimeAsync();
        await SendAsync(again, RuntimeSimulator.Hello(Credential(), await ReceiveTypeAsync(again, "challenge"), instanceId: "stable"));
        await ReceiveTypeAsync(again, "auth_ok");
        await WaitUntil(() => _controller.Evidence["recovery"] is JsonArray { Count: 1 });
        Assert.True((bool)_controller.Evidence["recovery"]![0]!["sameInstance"]!);
    }

    [Fact]
    public async Task RotatedKeyRevokesPreviousCredential()
    {
        var old = Credential();
        _controller.RotateKey();
        using var ws = await ConnectRuntimeAsync();
        await SendAsync(ws, RuntimeSimulator.Hello(old, await ReceiveTypeAsync(ws, "challenge")));
        await ReceiveTypeAsync(ws, "auth_failed");
    }

    [Fact]
    public async Task RemoteApiDeployVerifyRamRemoveAgainstSimulatedGame()
    {
        var game = new FakeGameFiles();
        game.Files["player.js"] = "player";
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_options.RemoteApiPort}/"), CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var gameLoop = Task.Run(async () =>
        {
            var buf = new byte[1 << 20];
            while (!cts.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(buf, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                await SendAsync(ws, game.Handle(Encoding.UTF8.GetString(buf, 0, r.Count)));
            }
        });
        await WaitUntil(() => _controller.RemoteConnected);
        await _controller.DeployAsync();
        Assert.Equal(7, (int)_controller.Evidence["deploy"]!["verified"]!);
        Assert.Contains("synthnode-proto/pairing.txt", game.Files.Keys);
        await _controller.RamAsync();
        Assert.Equal(6, _controller.Evidence["ram"]!.AsObject().Count);
        await _controller.RemoveAsync();
        Assert.Equal(new[] { "player.js" }, game.Files.Keys);
        await _controller.PreservationCheckAsync();
        Assert.True((bool)_controller.Evidence["unrelatedCheck"]!["contentUnchanged"]!);
        cts.Cancel();
    }
}
