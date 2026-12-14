using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Auth;
using SynthNode.Proto.Core.Commands;
using SynthNode.Proto.Core.Diagnostics;
using SynthNode.Proto.Core.Protocol;
using SynthNode.Proto.Core.RemoteApi;
using SynthNode.Proto.Core.Runtime;

namespace SynthNode.Proto.Host;

/// <summary>
/// Owns both prototype interfaces (official Remote API and the runtime channel), the evidence
/// gathered during a run, and the console commands that drive them.
/// </summary>
public sealed class PrototypeController : ISessionObserver
{
    private readonly PrototypeOptions _options;
    private readonly EventLog _log;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private PairingCredential _credential;
    private readonly ChallengeAuthenticator _auth;
    private readonly CommandTracker _commands;

    private RemoteApiClient? _remote;
    private DateTimeOffset? _remoteConnectedAt;
    private RuntimeSession? _session;
    private readonly HashSet<RuntimeSession> _allSessions = new();
    private string? _deploymentId;
    private PendingCommand? _lastCommand;
    private readonly List<(long Seq, DateTimeOffset At, JsonElement Data)> _telemetry = new();
    private string? _gameSessionKey;
    private string? _lastInstanceId;
    private DateTimeOffset? _runtimeLostAt;

    /// <summary>Structured evidence written by the <c>report</c> command.</summary>
    public JsonObject Evidence { get; } = new();

    public PrototypeController(PrototypeOptions options, EventLog log, TimeProvider? time = null)
    {
        _options = options;
        _log = log;
        _time = time ?? TimeProvider.System;
        _credential = PairingCredential.LoadOrCreate(options.PairingFile, options.RotateKey, out var created);
        _log.Info("pairing", $"{(created ? "generated new" : "loaded")} pairing key fp={_credential.Fingerprint} (key itself is never logged)");
        _auth = new ChallengeAuthenticator(() => _credential, _time);
        _commands = new CommandTracker(_time);
        Evidence["startedAt"] = _time.GetUtcNow().ToString("o");
        Evidence["hostOs"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        Evidence["dotnet"] = Environment.Version.ToString();
    }

    public EventLog Log => _log;
    public bool RemoteConnected => _remote?.IsConnected == true;
    public bool RuntimeAuthenticated => _session?.State == SessionState.Authenticated;
    public int TelemetryCount { get { lock (_gate) return _telemetry.Count; } }

    // ------------------------------------------------------------------------------------------
    // Connection handling
    // ------------------------------------------------------------------------------------------

    public async Task HandleRemoteApiSocketAsync(WebSocket ws, string? origin, CancellationToken ct)
    {
        var transport = new OrderedSocketTransport(ws);
        var client = new RemoteApiClient(transport.SendAsync);
        RemoteApiClient? previous;
        lock (_gate)
        {
            previous = _remote;
            _remote = client;
            _remoteConnectedAt = _time.GetUtcNow();
        }
        previous?.MarkDisconnected();
        _log.Info("remoteapi", $"game connected to Remote API endpoint (origin {origin ?? "<none>"})");
        Record("remoteApi.connected", true);
        await WebSocketReceiver.RunAsync(ws, 64 * 1024 * 1024, client.HandleText, (code, reason) =>
        {
            client.MarkDisconnected();
            _log.Info("remoteapi", $"game disconnected from Remote API (code {code}{(reason.Length > 0 ? ", " + reason : "")})");
            Record("remoteApi.disconnectObserved", true);
        }, ct);
        transport.Close(1000, "closing");
        await Task.WhenAny(transport.Completion, Task.Delay(1000)); // flush queued frames and the close frame
    }

    public async Task HandleRuntimeSocketAsync(WebSocket ws, string? origin, CancellationToken ct)
    {
        var transport = new OrderedSocketTransport(ws);
        var session = new RuntimeSession(transport, this, _auth, _commands, _time, origin);
        lock (_gate) _allSessions.Add(session);
        _log.Info("runtime", $"transport connected (origin {origin ?? "<none>"}); challenge issued");
        session.Start();
        await WebSocketReceiver.RunAsync(ws, ProtocolConstants.MaxMessageChars * 4, session.HandleText,
            (code, reason) => session.OnTransportClosed(code, reason), ct);
        transport.Close(1000, "closing");
        await Task.WhenAny(transport.Completion, Task.Delay(1000)); // flush queued frames and the close frame
    }

    /// <summary>Called every 500 ms by the host.</summary>
    public void Tick()
    {
        RuntimeSession[] sessions;
        lock (_gate) sessions = _allSessions.ToArray();
        foreach (var s in sessions) s.Tick(); // includes unauthenticated sessions (auth timeout)
        foreach (var p in _commands.Sweep())
            _log.Error("cmd", $"{p.Name} id={p.Id} TIMED OUT after {(p.Deadline - p.IssuedAt).TotalSeconds:0.#} s");
    }

    // ISessionObserver -----------------------------------------------------------------------

    public void OnAuthenticated(RuntimeSession session, RuntimeIdentity id)
    {
        RuntimeSession? old;
        lock (_gate)
        {
            old = _session;
            _session = session;
        }
        if (old is not null && old != session && old.State != SessionState.Closed)
            old.Close(ProtocolConstants.CloseCodes.Superseded, "superseded by a newer runtime connection");

        var association = _deploymentId is null ? "unknown (no deployment in this desktop run)"
            : id.DeploymentId == _deploymentId ? "MATCH" : "MISMATCH";
        _log.Info("auth", $"runtime AUTHENTICATED: {id.RuntimeName} {id.RuntimeVersion} config {id.Configuration} instance {id.InstanceId} pid {id.Pid}");
        _log.Info("auth", $"game {id.GameVersion} commit {id.GameCommit} platform {id.GamePlatform}; protocol {ProtocolConstants.ProtocolVersion}; deployment association {association}");
        if (_runtimeLostAt is { } lost)
        {
            var sameInstance = id.InstanceId == _lastInstanceId;
            _log.Info("recovery", $"runtime re-authenticated {(_time.GetUtcNow() - lost).TotalSeconds:0.0} s after connection loss ({(sameInstance ? "same runtime instance: reconnection" : "new runtime instance: runtime restart")})");
            Append("recovery", new JsonObject { ["afterSeconds"] = Math.Round((_time.GetUtcNow() - lost).TotalSeconds, 2), ["sameInstance"] = sameInstance });
            _runtimeLostAt = null;
            if (sameInstance) ResendPending(session);
        }
        _lastInstanceId = id.InstanceId;
        Append("authSuccess", new JsonObject
        {
            ["at"] = _time.GetUtcNow().ToString("o"), ["runtimeVersion"] = id.RuntimeVersion, ["configuration"] = id.Configuration,
            ["instanceId"] = id.InstanceId, ["gameVersion"] = id.GameVersion, ["gameCommit"] = id.GameCommit,
            ["platform"] = id.GamePlatform, ["origin"] = id.Origin, ["deploymentAssociation"] = association,
        });
    }

    public void OnAuthFailed(RuntimeSession session, string reason)
    {
        _log.Error("auth", $"runtime authentication REJECTED on connection {session.ConnectionId}: {reason}");
        Append("authFailure", new JsonObject { ["at"] = _time.GetUtcNow().ToString("o"), ["reason"] = reason });
    }

    public void OnTelemetry(RuntimeSession session, long seq, JsonElement data)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            _telemetry.Add((seq, now, data.Clone()));
            if (_telemetry.Count > 500) _telemetry.RemoveAt(0);
        }
        string N(string name, string fmt = "0") =>
            data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble().ToString(fmt, CultureInfo.InvariantCulture) : "?";
        _log.Info("telemetry", $"#{seq} by {data.GetString("collectedBy") ?? "?"}: money {N("money", "0.00")} hack {N("hackingLevel")} home RAM {N("homeUsedRam", "0.00")}/{N("homeMaxRam", "0.00")} GB BN {N("bitNode")} uptime {N("runtimeUptimeMs")} ms collect {N("collectionMs")} ms");

        if (data.TryGetProperty("lastNodeReset", out var ln) && data.TryGetProperty("lastAugReset", out var la) && data.TryGetProperty("bitNode", out var bn))
        {
            var key = $"{bn.GetRawText()}:{ln.GetRawText()}:{la.GetRawText()}";
            if (_gameSessionKey is not null && key != _gameSessionKey)
            {
                _log.Info("reset", $"GAME RESET / SESSION CHANGE detected: {_gameSessionKey} -> {key}");
                Append("resetDetected", new JsonObject { ["from"] = _gameSessionKey, ["to"] = key });
            }
            _gameSessionKey = key;
        }
    }

    public void OnResult(RuntimeSession session, ResultDisposition disposition, JsonElement msg)
    {
        var id = msg.GetString("id", 64);
        switch (disposition)
        {
            case ResultDisposition.Late when msg.TryGetProperty("duplicate", out var d) && d.ValueKind == JsonValueKind.True:
                _log.Info("cmd", $"duplicate acknowledged for completed command {id}: runtime returned its cached result (status {msg.GetString("status")}) without re-executing");
                Append("duplicateResults", new JsonObject { ["id"] = id, ["status"] = msg.GetString("status") });
                break;
            case ResultDisposition.Late:
                _log.Info("cmd", $"late result for already timed-out/completed command {id} (status {msg.GetString("status")}) ignored");
                Append("lateResults", new JsonObject { ["id"] = id, ["status"] = msg.GetString("status") });
                break;
            case ResultDisposition.Unknown:
                _log.Error("cmd", $"uncorrelated result id {id} ignored");
                break;
            case ResultDisposition.IgnoredInFlightDuplicate:
                _log.Info("cmd", $"runtime reports duplicate of in-flight command {id}; still waiting for the original");
                break;
            case ResultDisposition.Invalid:
                _log.Error("cmd", "invalid result message ignored");
                break;
        }
    }

    public void OnRuntimeError(RuntimeSession session, string code, string message) =>
        _log.Error("runtime", $"runtime reported error {code}: {message}");

    public void OnProtocolViolation(RuntimeSession session, string description)
    {
        _log.Error("protocol", $"connection {session.ConnectionId}: {description}");
        Append("protocolViolations", JsonValue.Create(description));
    }

    public void OnClosed(RuntimeSession session, int code, string reason)
    {
        var wasCurrent = false;
        lock (_gate)
        {
            _allSessions.Remove(session);
            if (_session == session) { wasCurrent = true; _session = null; }
        }
        _log.Info("runtime", $"connection {session.ConnectionId} closed (code {code}{(reason.Length > 0 ? ", " + reason : "")})");
        if (wasCurrent && session.Identity is not null)
        {
            _runtimeLostAt = _time.GetUtcNow();
            _log.Info("recovery", "authenticated runtime connection lost; waiting for the runtime to reconnect");
        }
    }

    // ------------------------------------------------------------------------------------------
    // Remote API operations
    // ------------------------------------------------------------------------------------------

    private PrototypeDeployer Deployer()
    {
        var r = _remote;
        if (r is null || !r.IsConnected) throw new InvalidOperationException("the game is not connected to the Remote API (Options > Remote API > Connect)");
        return new PrototypeDeployer(r, _log);
    }

    private string NetscriptDir() => _options.NetscriptDir ?? FindNetscriptDir()
        ?? throw new InvalidOperationException("netscript directory not found; pass --netscript-dir");

    private static string? FindNetscriptDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "prototypes", "communication-feasibility", "netscript");
            if (Directory.Exists(candidate)) return candidate;
            candidate = Path.Combine(d.FullName, "netscript");
            if (Directory.Exists(Path.Combine(candidate, "synthnode-proto"))) return candidate;
        }
        return null;
    }

    private IReadOnlyList<PrototypeFile> Manifest()
    {
        var files = PrototypeDeployer.LoadScripts(NetscriptDir()).ToList();
        _deploymentId ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        files.Add(PrototypeDeployer.BuildPairingFile(_credential, _options.RuntimeUrl, _options.ResultPort, _deploymentId));
        return files;
    }

    public async Task DeployAsync()
    {
        var d = Deployer();
        var before = await d.SnapshotUnrelatedAsync();
        Evidence["unrelatedBefore"] ??= Snap(before);
        _log.Info("deploy", $"unrelated files on home before deploy: {before.Count} (content digest {before.ContentDigest}, metadata digest {before.MetadataDigest})");
        var report = await d.DeployAsync(Manifest());
        _log.Info("deploy", $"deployment {_deploymentId}: pushed {report.Pushed}, verified {report.Verified}, mismatched {report.Mismatched.Count}, refused {report.Refused.Count}");
        Evidence["deploy"] = new JsonObject
        {
            ["deploymentId"] = _deploymentId, ["pushed"] = report.Pushed, ["verified"] = report.Verified,
            ["mismatched"] = new JsonArray(report.Mismatched.Select(m => (JsonNode)JsonValue.Create(m)!).ToArray()),
            ["refused"] = new JsonArray(report.Refused.Select(m => (JsonNode)JsonValue.Create(m)!).ToArray()),
        };
    }

    public async Task VerifyAsync()
    {
        var (verified, mismatched) = await Deployer().VerifyAsync(Manifest());
        Evidence["verify"] = new JsonObject { ["verified"] = verified, ["mismatched"] = mismatched.Count };
    }

    public async Task ListAsync()
    {
        var owned = await Deployer().ListOwnedAsync();
        _log.Info("list", $"prototype-owned files on home ({owned.Count}): {string.Join(", ", owned)}");
        Evidence["list"] = new JsonArray(owned.Select(o => (JsonNode)JsonValue.Create(o)!).ToArray());
    }

    public async Task RamAsync()
    {
        var d = Deployer();
        var ram = await d.MeasureRamAsync(await d.ListOwnedAsync());
        var obj = new JsonObject();
        foreach (var (k, v) in ram) obj[k] = v;
        Evidence["ram"] = obj;
    }

    public async Task UpdateAsync()
    {
        var worker = Manifest().First(f => f.GamePath.EndsWith("/worker.js", StringComparison.Ordinal));
        var stamped = worker with { Content = worker.Content + $"// update-demo {_time.GetUtcNow():o}\n" };
        var d = Deployer();
        var (ok, mBefore, mAfter) = await d.UpdateAsync(stamped);
        var ramAfter = (await d.MeasureRamAsync(new[] { worker.GamePath }))[worker.GamePath];
        var (restored, _, _) = await d.UpdateAsync(worker);
        Evidence["update"] = new JsonObject
        {
            ["verified"] = ok, ["mtimeBefore"] = mBefore, ["mtimeAfter"] = mAfter, ["ramAfterUpdate"] = ramAfter, ["restored"] = restored,
        };
    }

    public async Task RemoveAsync()
    {
        var d = Deployer();
        var (removed, kept) = await d.RemoveAsync();
        var after = await d.SnapshotUnrelatedAsync();
        _log.Info("remove", $"removed {removed.Count}, kept {kept.Count}; unrelated files now {after.Count} (content digest {after.ContentDigest})");
        Evidence["remove"] = new JsonObject { ["removed"] = removed.Count, ["kept"] = kept.Count };
        Evidence["unrelatedAfter"] = Snap(after);
    }

    public async Task PreservationCheckAsync()
    {
        var after = await Deployer().SnapshotUnrelatedAsync();
        var baseline = Evidence["unrelatedBefore"];
        var contentSame = baseline?["contentDigest"]?.GetValue<string>() == after.ContentDigest;
        var metaSame = baseline?["metadataDigest"]?.GetValue<string>() == after.MetadataDigest;
        _log.Info("preserve", baseline is null
            ? $"unrelated files: {after.Count}; no baseline (run deploy first)"
            : $"unrelated files: {after.Count}; contents {(contentSame ? "UNCHANGED" : "CHANGED")}, metadata {(metaSame ? "unchanged" : "changed (mtime/size; Bitburner bumps mtime on any write)")} since first deploy");
        var o = Snap(after);
        o["contentUnchanged"] = baseline is null ? null : contentSame;
        o["metadataUnchanged"] = baseline is null ? null : metaSame;
        Evidence["unrelatedCheck"] = o;
    }

    private static JsonObject Snap(UnrelatedSnapshot s) =>
        new() { ["count"] = s.Count, ["contentDigest"] = s.ContentDigest, ["metadataDigest"] = s.MetadataDigest };

    public async Task RemoteProbeAsync()
    {
        // Documented-vs-observed checks: unknown method and invalid params.
        var r = _remote ?? throw new InvalidOperationException("Remote API not connected");
        var probes = new JsonObject();
        try { await r.CallRawAsync("synthnodeUnknownMethod", null); probes["unknownMethod"] = "unexpected success"; }
        catch (RemoteApiException e) { probes["unknownMethod"] = e.GameError; }
        try { await r.CallRawAsync("getFile", new JsonObject { ["server"] = "home" }); probes["missingFilename"] = "unexpected success"; }
        catch (RemoteApiException e) { probes["missingFilename"] = e.GameError; }
        try { await r.CallRawAsync("pushFile", new JsonObject { ["server"] = "home", ["filename"] = "synthnode-proto/x.exe", ["content"] = "" }); probes["badExtension"] = "unexpected success"; }
        catch (RemoteApiException e) { probes["badExtension"] = e.GameError; }
        try { await r.CallRawAsync("getFile", new JsonObject { ["server"] = "home", ["filename"] = "synthnode-proto/does-not-exist.js" }); probes["missingFile"] = "unexpected success"; }
        catch (RemoteApiException e) { probes["missingFile"] = e.GameError; }
        foreach (var (k, v) in probes) _log.Info("remoteapi", $"probe {k}: {v}");
        Evidence["remoteApiProbes"] = probes;
    }

    // ------------------------------------------------------------------------------------------
    // Runtime commands
    // ------------------------------------------------------------------------------------------

    public PendingCommand SendCommand(string name, JsonObject? args, TimeSpan timeout)
    {
        var p = _commands.Issue(name, args, timeout);
        var s = _session;
        if (s is null || !s.TrySendCommand(p))
        {
            _log.Error("cmd", $"{name} id={p.Id} not sent: no authenticated runtime (will time out)");
        }
        else
        {
            _log.Info("cmd", $"-> {name} id={p.Id} args={args?.ToJsonString() ?? "{}"} timeout {timeout.TotalSeconds:0.#} s");
        }
        _lastCommand = p;
        _ = p.Outcome.ContinueWith(t => ReportOutcome(t.Result), TaskScheduler.Default);
        return p;
    }

    /// <summary>Re-send the previous command envelope with the same id to exercise duplicate protection.</summary>
    public void ResendLast()
    {
        var p = _lastCommand ?? throw new InvalidOperationException("no command sent yet");
        if (_session is { } s && s.TrySendCommand(p)) _log.Info("cmd", $"-> RESEND of {p.Name} id={p.Id} (duplicate)");
        else _log.Error("cmd", "resend failed: no authenticated runtime");
    }

    private void ResendPending(RuntimeSession s)
    {
        foreach (var p in _commands.Pending())
            if (s.TrySendCommand(p)) _log.Info("cmd", $"-> re-sent pending {p.Name} id={p.Id} after reconnection");
    }

    private void ReportOutcome(CommandOutcome o)
    {
        var detail = o.Status == CommandStatus.Ok ? o.Data?.GetRawText() ?? "" : $"{o.ErrorCode}: {o.ErrorMessage}";
        var line = $"<- {o.Name} id={o.Id} {o.Status.ToString().ToUpperInvariant()}{(o.Duplicate ? " (duplicate, cached result)" : "")} in {o.Elapsed.TotalMilliseconds:0} ms {detail}";
        if (o.Status == CommandStatus.Ok) _log.Info("cmd", line); else _log.Error("cmd", line);
        Append("commands", new JsonObject
        {
            ["name"] = o.Name, ["id"] = o.Id, ["status"] = o.Status.ToString(), ["duplicate"] = o.Duplicate,
            ["elapsedMs"] = Math.Round(o.Elapsed.TotalMilliseconds), ["errorCode"] = o.ErrorCode,
        });
    }

    /// <summary>Close both interfaces cleanly before the process exits.</summary>
    public void Shutdown()
    {
        _log.Info("host", "shutting down: closing runtime and Remote API connections");
        RuntimeSession[] sessions;
        lock (_gate) sessions = _allSessions.ToArray();
        foreach (var s in sessions) s.Close(1001, "desktop shutting down");
        _remote?.MarkDisconnected();
    }

    /// <summary>Server-side drop of the runtime connection, to exercise detection and reconnection.</summary>
    public void DropRuntime()
    {
        var s = _session ?? throw new InvalidOperationException("no authenticated runtime");
        _log.Info("recovery", "dropping runtime connection from the desktop side");
        s.Close(1012, "desktop-initiated drop for reconnection test");
    }

    /// <summary>Replace the pairing key. Existing sessions are closed; the runtime must be re-deployed and restarted.</summary>
    public void RotateKey()
    {
        _credential = PairingCredential.LoadOrCreate(_options.PairingFile, rotate: true, out _);
        _deploymentId = null;
        _log.Info("pairing", $"pairing key rotated; new fp={_credential.Fingerprint}. Old credential is now rejected.");
        _session?.Close(ProtocolConstants.CloseCodes.AuthFailed, "pairing key rotated");
    }

    // ------------------------------------------------------------------------------------------
    // Status and evidence
    // ------------------------------------------------------------------------------------------

    public string Status()
    {
        var s = _session;
        var id = s?.Identity;
        JsonElement? last;
        lock (_gate) last = _telemetry.Count > 0 ? _telemetry[^1].Data : null;
        return string.Join('\n',
            $"Remote API     : {(RemoteConnected ? $"connected since {_remoteConnectedAt:HH:mm:ss}" : "not connected")}",
            $"Runtime        : {(s is null ? "not connected" : s.State.ToString())}{(s?.LastHeartbeatRoundTrip is { } rtt ? $", heartbeat RTT {rtt.TotalMilliseconds:0} ms" : "")}",
            $"Authentication : {(id is null ? "none" : $"authenticated, connection {id.ConnectionId}")}",
            $"Runtime ident  : {(id is null ? "-" : $"{id.RuntimeName} {id.RuntimeVersion} config {id.Configuration} instance {id.InstanceId}")}",
            $"Game           : {(id is null ? "-" : $"{id.GameVersion} ({id.GamePlatform}, commit {id.GameCommit})")}",
            $"Pairing key    : fp={_credential.Fingerprint}",
            $"Deployment     : {_deploymentId ?? "-"}",
            $"Pending cmds   : {_commands.PendingCount}",
            $"Last telemetry : {(last is null ? "-" : last.Value.GetRawText())}");
    }

    public JsonObject BuildReport()
    {
        var report = JsonNode.Parse(Evidence.ToJsonString())!.AsObject();
        lock (_gate)
        {
            report["telemetryCount"] = _telemetry.Count;
            if (_telemetry.Count > 0)
            {
                report["telemetryFirst"] = JsonNode.Parse(_telemetry[0].Data.GetRawText());
                report["telemetryLast"] = JsonNode.Parse(_telemetry[^1].Data.GetRawText());
            }
        }
        report["eventLog"] = new JsonArray(_log.Snapshot().Select(e => (JsonNode)JsonValue.Create($"{e.At:o} [{e.Category}] {(e.IsError ? "ERROR " : "")}{e.Message}")!).ToArray());
        return report;
    }

    private void Record(string key, JsonNode? value)
    {
        lock (_gate) Evidence[key] = value;
    }

    private void Append(string key, JsonNode? value)
    {
        lock (_gate)
        {
            if (Evidence[key] is not JsonArray arr) Evidence[key] = arr = new JsonArray();
            arr.Add(value);
        }
    }
}
