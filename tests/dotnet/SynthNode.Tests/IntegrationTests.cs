using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SynthNode.Application.Automation;
using SynthNode.Application.Hosting;
using SynthNode.Application.Persistence;
using SynthNode.Application.Security;
using SynthNode.Protocol;

namespace SynthNode.Tests;

/// <summary>
/// Simulated (not live) integration: the real desktop service and loopback WebSocket host, with a
/// C# stand-in for the in-game runtime that follows protocol v1.
/// </summary>
public sealed class RuntimeEndpointIntegrationTests : IAsyncLifetime
{
    private readonly TempDir _dir = new();
    private SynthNodeService _svc = null!;
    private int _runtimePort;
    private const string GameInstall = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    public async Task InitializeAsync()
    {
        _runtimePort = FreePort();
        var options = new ServiceOptions { Endpoints = new EndpointOptions { RemoteApiPort = FreePort(), RuntimePort = _runtimePort } };
        _svc = new SynthNodeService(new AppPaths(_dir.Path), options, new FileCredentialStore(Path.Combine(_dir.Path, "credentials")));
        await _svc.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _svc.DisposeAsync();
        _dir.Dispose();
    }

    private sealed class SimRuntime(ClientWebSocket ws) : IAsyncDisposable
    {
        public ClientWebSocket Ws { get; } = ws;
        public SessionChannel? Channel;
        private long _seq;

        public async Task<string?> ReceiveAsync(TimeSpan? timeout = null)
        {
            using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(10));
            var buf = new byte[1 << 20];
            var sb = new StringBuilder();
            while (true)
            {
                WebSocketReceiveResult r;
                try { r = await Ws.ReceiveAsync(buf, cts.Token); }
                catch (Exception e) when (e is WebSocketException or OperationCanceledException) { return null; }
                if (r.MessageType == WebSocketMessageType.Close) return null;
                sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                if (r.EndOfMessage) return sb.ToString();
            }
        }

        public Task SendAsync(string text) => Ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
        public Task SendFrameAsync(string body) => SendAsync(Channel!.EncodeAsRuntime(body, ++_seq));

        public async ValueTask DisposeAsync()
        {
            try { if (Ws.State == WebSocketState.Open) await Ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); }
            catch (WebSocketException) { }
            Ws.Dispose();
        }
    }

    private async Task<(SimRuntime Rt, JsonElement Challenge)> ConnectAsync()
    {
        var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_runtimePort}/runtime"), CancellationToken.None);
        var rt = new SimRuntime(ws);
        var text = await rt.ReceiveAsync();
        Assert.NotNull(text);
        var challenge = JsonDocument.Parse(text!).RootElement.Clone();
        Assert.Equal("challenge", challenge.GetProperty("type").GetString());
        return (rt, challenge);
    }

    private static (string Hello, AuthFields Fields) MakeHello(JsonElement challenge, PairingKey key, PairingKey? macKey = null)
    {
        var desktop = challenge.GetProperty("desktop");
        var clientNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var f = new AuthFields(challenge.GetProperty("connectionId").GetString()!, challenge.GetProperty("nonce").GetString()!, clientNonce,
            desktop.GetProperty("installId").GetString()!, GameInstall, new string('c', 32), key.KeyId, 1);
        var hello = new
        {
            type = "hello",
            protocol = 1,
            runtime = new { gameInstallId = GameInstall, systemId = "GAME-SIM", instanceId = new string('c', 32), version = "0.1.0", pid = 7, startedAt = 0 },
            game = new { version = "3.0.2", platform = "Browser" },
            keyId = key.KeyId,
            clientNonce,
            mac = AuthCrypto.Mac(macKey ?? key, f.Transcript(ProtocolInfo.RuntimeAuthLabel)),
        };
        return (JsonSerializer.Serialize(hello), f);
    }

    private async Task<T> WaitFor<T>(Func<T?> probe, TimeSpan? timeout = null) where T : class
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < until)
        {
            if (probe() is { } v) return v;
            await Task.Delay(50);
        }
        throw new TimeoutException();
    }

    private async Task<(SimRuntime Rt, AuthFields Fields, PairingKey Key)> PairAndAuthenticateAsync()
    {
        var key = PairingKey.Generate();
        var (rt0, c0) = await ConnectAsync();
        await rt0.SendAsync(MakeHello(c0, key).Hello);
        Assert.Contains("pairing_required", await rt0.ReceiveAsync());
        await rt0.DisposeAsync();
        await WaitFor(() => _svc.Snapshot.PendingPairing);
        Assert.True((await _svc.EnterPairingCodeAsync(key.ToCode())).Success);

        var (rt, c) = await ConnectAsync();
        var (hello, f) = MakeHello(c, key);
        await rt.SendAsync(hello);
        var ok = JsonDocument.Parse((await rt.ReceiveAsync())!).RootElement;
        Assert.Equal("auth_ok", ok.GetProperty("type").GetString());
        // Mutual authentication: the runtime checks the desktop's proof.
        Assert.Equal(AuthCrypto.Mac(key, f.Transcript(ProtocolInfo.DesktopAuthLabel)), ok.GetProperty("proof").GetString());
        rt.Channel = new SessionChannel(AuthCrypto.DeriveSessionKey(key, f));
        return (rt, f, key);
    }

    [Fact]
    public async Task Command_before_authentication_is_refused_and_the_connection_closed()
    {
        var (rt, _) = await ConnectAsync();
        await rt.SendAsync("{\"type\":\"reply\",\"id\":\"x\",\"status\":\"ok\"}");
        var reply = await rt.ReceiveAsync();
        Assert.Contains("unauthenticated", reply);
        Assert.Null(await rt.ReceiveAsync());
        Assert.Equal((WebSocketCloseStatus)4003, rt.Ws.CloseStatus);
        await rt.DisposeAsync();
    }

    [Fact]
    public async Task Pairing_then_mutual_authentication_then_authenticated_frames()
    {
        var (rt, _, _) = await PairAndAuthenticateAsync();
        // The desktop reconciles first: its first commands arrive as authenticated frames.
        var frame = await rt.ReceiveAsync();
        Assert.NotNull(frame);
        Assert.True(rt.Channel!.VerifyAsRuntime(frame!, out var body));
        var type = JsonDocument.Parse(body).RootElement.GetProperty("type").GetString();
        Assert.True(type is "query" or "hb", type);
        await WaitFor(() => _svc.Snapshot.Runtime);
        Assert.Equal("GAME-SIM", _svc.Snapshot.Runtime!.GameSystemId);
        await rt.DisposeAsync();
    }

    [Fact]
    public async Task Strategy_is_loaded_for_the_authenticated_game_and_commands_persist_and_survive_loss()
    {
        // Before any game is known, strategy commands are refused rather than applied to an unknown game.
        Assert.False((await _svc.SetControlModeAsync(SynthNode.Core.Strategy.ControlMode.Manual)).Ok);

        var (rt, _, _) = await PairAndAuthenticateAsync();
        await WaitFor(() => _svc.Snapshot.Runtime);
        var config = await WaitFor(() => _svc.Snapshot.StrategyConfig);
        Assert.Equal(SynthNode.Core.Strategy.ControlMode.Autonomous, config.Mode); // defaults for a new game
        Assert.True(_svc.Snapshot.StrategyGameConnected);
        Assert.Contains(_svc.Snapshot.Activity, a => a.Category == "strategy" && a.Message.Contains("defaults"));

        Assert.True((await _svc.SetControlModeAsync(SynthNode.Core.Strategy.ControlMode.Directed)).Ok);
        Assert.True((await _svc.AddObjectiveAsync(SynthNode.Core.Strategy.ObjectiveType.HackingLevel, 50, null, 0)).Ok);
        Assert.False((await _svc.AddObjectiveAsync(SynthNode.Core.Strategy.ObjectiveType.HackingLevel, -5, null, 0)).Ok); // validated
        Assert.False((await _svc.SetModulePreferenceAsync("network", false, null)).Ok); // required module
        await WaitFor(() => _svc.Snapshot.StrategyConfig?.Mode == SynthNode.Core.Strategy.ControlMode.Directed ? "ok" : null);

        // Losing the runtime suspends strategy without discarding it.
        await rt.DisposeAsync();
        await WaitFor(() => _svc.Snapshot.Runtime is null ? "lost" : null, TimeSpan.FromSeconds(12));
        await WaitFor(() => _svc.Snapshot.StrategyGameConnected ? null : "disconnected");
        Assert.Equal(SynthNode.Core.Strategy.ControlMode.Directed, _svc.Snapshot.StrategyConfig!.Mode);

        // Stored against the game installation, not the session.
        using var db = new Database(Path.Combine(_dir.Path, "synthnode.db"));
        Assert.Equal(SynthNode.Core.Strategy.ControlMode.Directed, db.LoadStrategyConfiguration(GameInstall).Mode);
        Assert.Contains(db.LoadObjectives(GameInstall), o => o.Type == SynthNode.Core.Strategy.ObjectiveType.HackingLevel && o.TargetValue == 50);
        Assert.Equal(SynthNode.Core.Strategy.ControlMode.Autonomous, db.LoadStrategyConfiguration("dddddddddddddddddddddddddddddddd").Mode);
    }

    [Fact]
    public async Task Mode_change_made_by_the_objective_queue_is_persisted()
    {
        // Review finding: a "return to automatic progression" objective switches the mode during evaluation;
        // that configuration change must be saved like a player command.
        var (rt, _, _) = await PairAndAuthenticateAsync();
        await WaitFor(() => _svc.Snapshot.StrategyConfig);
        Assert.True((await _svc.SetControlModeAsync(SynthNode.Core.Strategy.ControlMode.Directed)).Ok);
        Assert.True((await _svc.AddObjectiveAsync(SynthNode.Core.Strategy.ObjectiveType.ReturnToAutomatic, null, null, 0)).Ok);
        await WaitFor(() => _svc.Snapshot.StrategyConfig?.Mode == SynthNode.Core.Strategy.ControlMode.Autonomous ? "auto" : null);
        await _svc.SetIntentAsync(AutomationIntent.Stopped); // a round trip through the loop: the evaluation has been persisted
        using (var db = new Database(Path.Combine(_dir.Path, "synthnode.db")))
            Assert.Equal(SynthNode.Core.Strategy.ControlMode.Autonomous, db.LoadStrategyConfiguration(GameInstall).Mode);
        await rt.DisposeAsync();
    }

    [Fact]
    public async Task Wrong_key_fails_authentication()
    {
        var (rt0, _, key) = await PairAndAuthenticateAsync();
        await rt0.DisposeAsync();
        await Task.Delay(200);
        var (rt, c) = await ConnectAsync();
        await rt.SendAsync(MakeHello(c, key, macKey: PairingKey.Generate()).Hello);
        Assert.Contains("auth_failed", await rt.ReceiveAsync());
        await rt.DisposeAsync();
    }

    [Fact]
    public async Task Tampered_frame_closes_the_session_and_the_runtime_is_marked_lost()
    {
        var (rt, _, _) = await PairAndAuthenticateAsync();
        await WaitFor(() => _svc.Snapshot.Runtime);
        var bad = rt.Channel!.EncodeAsRuntime("{\"type\":\"state\"}", 1).Replace("state", "stat3");
        await rt.SendAsync(bad);
        await WaitFor(() => _svc.Snapshot.Runtime is null ? "lost" : null);
        Assert.Contains(_svc.Snapshot.Activity, a => a.Message.Contains("integrity", StringComparison.OrdinalIgnoreCase) || a.Message.Contains("lost", StringComparison.OrdinalIgnoreCase));
        await rt.DisposeAsync();
    }

    [Fact]
    public async Task Silent_runtime_is_detected_by_heartbeat_timeout()
    {
        var (rt, _, _) = await PairAndAuthenticateAsync();
        await WaitFor(() => _svc.Snapshot.Runtime);
        // Send nothing: the desktop must declare the runtime lost within its heartbeat timeout (5 s).
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await WaitFor(() => _svc.Snapshot.Runtime is null ? "lost" : null, TimeSpan.FromSeconds(12));
        Assert.InRange(sw.Elapsed.TotalSeconds, 3, 12);
        await rt.DisposeAsync();
    }

    [Fact]
    public async Task Second_runtime_for_the_same_game_is_refused_while_one_is_active()
    {
        var (rt, _, key) = await PairAndAuthenticateAsync();
        await WaitFor(() => _svc.Snapshot.Runtime);
        // Keep the first session alive by answering heartbeats in the background.
        using var cts = new CancellationTokenSource();
        var keepAlive = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                var f = await rt.ReceiveAsync(TimeSpan.FromSeconds(2));
                if (f is null) continue;
                if (rt.Channel!.VerifyAsRuntime(f, out var b) && JsonDocument.Parse(b).RootElement.GetProperty("type").GetString() == "hb")
                    await rt.SendFrameAsync(JsonSerializer.Serialize(new { type = "hb_ack", t = JsonDocument.Parse(b).RootElement.GetProperty("t").GetDouble(), at = 0 }));
            }
        });
        var (rt2, c2) = await ConnectAsync();
        await rt2.SendAsync(MakeHello(c2, key).Hello);
        Assert.Contains("duplicate_runtime", await rt2.ReceiveAsync());
        Assert.Null(await rt2.ReceiveAsync());
        Assert.Equal((WebSocketCloseStatus)4009, rt2.Ws.CloseStatus);
        cts.Cancel();
        await keepAlive;
        await rt2.DisposeAsync();
        await rt.DisposeAsync();
    }

    [Fact]
    public async Task Disallowed_browser_origin_is_refused()
    {
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "https://evil.example");
        await Assert.ThrowsAnyAsync<WebSocketException>(() => ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_runtimePort}/runtime"), CancellationToken.None));
    }
}
