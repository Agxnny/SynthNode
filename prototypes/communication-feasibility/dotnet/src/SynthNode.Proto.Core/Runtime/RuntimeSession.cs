using System.Text.Json;
using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Auth;
using SynthNode.Proto.Core.Commands;
using SynthNode.Proto.Core.Protocol;

namespace SynthNode.Proto.Core.Runtime;

public enum SessionState { AwaitingHello, Authenticated, Closed }

/// <summary>Identity reported by an authenticated runtime.</summary>
public sealed record RuntimeIdentity(
    string ConnectionId, string InstanceId, string RuntimeName, string RuntimeVersion, string Configuration,
    int? Pid, string? GameVersion, string? GameCommit, string? GamePlatform, string? DeploymentId, string? Origin);

/// <summary>Transport operations the session needs; implemented over a WebSocket by the host and by fakes in tests.</summary>
public interface ISessionTransport
{
    void Send(string text);
    void Close(int code, string reason);
}

public interface ISessionObserver
{
    void OnAuthenticated(RuntimeSession session, RuntimeIdentity identity);
    void OnAuthFailed(RuntimeSession session, string reason);
    void OnTelemetry(RuntimeSession session, long seq, JsonElement data);
    void OnResult(RuntimeSession session, ResultDisposition disposition, JsonElement msg);
    void OnRuntimeError(RuntimeSession session, string code, string message);
    void OnProtocolViolation(RuntimeSession session, string description);
    void OnClosed(RuntimeSession session, int code, string reason);
}

/// <summary>
/// Desktop-side state machine for one runtime WebSocket connection. Pure logic: all I/O goes through
/// <see cref="ISessionTransport"/>, time through <see cref="TimeProvider"/>.
/// </summary>
public sealed class RuntimeSession
{
    public static readonly TimeSpan AuthTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(15);
    public const int MaxProtocolErrors = 5;

    private readonly ISessionTransport _transport;
    private readonly ISessionObserver _observer;
    private readonly ChallengeAuthenticator _auth;
    private readonly CommandTracker _commands;
    private readonly TimeProvider _time;
    private readonly string? _origin;
    private readonly object _gate = new();
    private Challenge? _challenge;
    private DateTimeOffset _openedAt;
    private DateTimeOffset _lastRx;
    private DateTimeOffset _lastHeartbeatSent;
    private long _hbSeq;
    private int _errors;
    private long _lastTelemetrySeq;

    public RuntimeSession(ISessionTransport transport, ISessionObserver observer, ChallengeAuthenticator auth,
        CommandTracker commands, TimeProvider? time = null, string? origin = null)
    {
        _transport = transport; _observer = observer; _auth = auth; _commands = commands;
        _time = time ?? TimeProvider.System; _origin = origin;
    }

    public SessionState State { get; private set; } = SessionState.AwaitingHello;
    public RuntimeIdentity? Identity { get; private set; }
    public string ConnectionId => _challenge?.ConnectionId ?? "";
    public DateTimeOffset LastReceived => _lastRx;
    public TimeSpan? LastHeartbeatRoundTrip { get; private set; }

    public void Start()
    {
        lock (_gate)
        {
            _openedAt = _lastRx = _time.GetUtcNow();
            _challenge = _auth.Issue();
            _transport.Send(new JsonObject
            {
                ["type"] = "challenge",
                ["protocol"] = ProtocolConstants.ProtocolVersion,
                ["connectionId"] = _challenge.ConnectionId,
                ["nonce"] = _challenge.Nonce,
                ["serverTime"] = _openedAt.ToUnixTimeMilliseconds(),
            }.ToJsonString());
        }
    }

    /// <summary>Send a command envelope. Refused unless the runtime is authenticated.</summary>
    public bool TrySendCommand(PendingCommand command)
    {
        lock (_gate)
        {
            if (State != SessionState.Authenticated) return false;
            _transport.Send(command.Envelope);
            return true;
        }
    }

    public void HandleText(string? text)
    {
        lock (_gate)
        {
            if (State == SessionState.Closed) return;
            _lastRx = _time.GetUtcNow();
            var parsed = MessageParser.Parse(text);
            if (!parsed.Ok)
            {
                if (parsed.ErrorCode == "message_too_large")
                {
                    Violation($"oversized message ({text?.Length} chars)");
                    CloseLocked(ProtocolConstants.CloseCodes.MessageTooLarge, "message too large");
                    return;
                }
                CountError(parsed.ErrorCode!, parsed.ErrorMessage!);
                return;
            }

            var msg = parsed.Message!;
            if (State == SessionState.AwaitingHello)
            {
                if (msg.Type == "hello") { HandleHello(msg.Root); return; }
                if (msg.Type == "error") { ReportRuntimeError(msg.Root); return; }
                Violation($"unauthenticated '{msg.Type}' rejected");
                Reply("error", "unauthenticated", "authenticate first");
                CloseLocked(ProtocolConstants.CloseCodes.Unauthenticated, "unauthenticated");
                return;
            }

            switch (msg.Type)
            {
                case "hello":
                    CountError("already_authenticated", "duplicate hello ignored");
                    break;
                case "hb_ack":
                    if (msg.Root.TryGetProperty("seq", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var seq) && seq == _hbSeq)
                        LastHeartbeatRoundTrip = _time.GetUtcNow() - _lastHeartbeatSent;
                    break;
                case "telemetry":
                    HandleTelemetry(msg.Root);
                    break;
                case "result":
                    _observer.OnResult(this, _commands.OnResult(msg.Root), msg.Root);
                    break;
                case "error":
                    ReportRuntimeError(msg.Root);
                    break;
            }
        }
    }

    /// <summary>Periodic maintenance: auth timeout, heartbeat send and heartbeat timeout.</summary>
    public void Tick()
    {
        lock (_gate)
        {
            if (State == SessionState.Closed) return;
            var now = _time.GetUtcNow();
            if (State == SessionState.AwaitingHello && now - _openedAt > AuthTimeout)
            {
                _observer.OnAuthFailed(this, "authentication timeout");
                CloseLocked(ProtocolConstants.CloseCodes.AuthTimeout, "authentication timeout");
                return;
            }
            if (State != SessionState.Authenticated) return;
            if (now - _lastRx > HeartbeatTimeout)
            {
                CloseLocked(ProtocolConstants.CloseCodes.HeartbeatTimeout, "heartbeat timeout");
                return;
            }
            if (now - _lastHeartbeatSent >= HeartbeatInterval)
            {
                _hbSeq++;
                _lastHeartbeatSent = now;
                _transport.Send(new JsonObject { ["type"] = "hb", ["seq"] = _hbSeq, ["t"] = now.ToUnixTimeMilliseconds() }.ToJsonString());
            }
        }
    }

    /// <summary>Called by the host when the transport closed remotely.</summary>
    public void OnTransportClosed(int code, string reason)
    {
        lock (_gate)
        {
            if (State == SessionState.Closed) return;
            State = SessionState.Closed;
            if (_challenge is not null) _auth.Abandon(_challenge.ConnectionId);
            _observer.OnClosed(this, code, reason);
        }
    }

    public void Close(int code, string reason)
    {
        lock (_gate) CloseLocked(code, reason);
    }

    private void CloseLocked(int code, string reason)
    {
        if (State == SessionState.Closed) return;
        State = SessionState.Closed;
        if (_challenge is not null) _auth.Abandon(_challenge.ConnectionId);
        _transport.Close(code, reason);
        _observer.OnClosed(this, code, reason);
    }

    private void HandleHello(JsonElement root)
    {
        var protocol = root.GetInt("protocol");
        var min = root.GetInt("minProtocol") ?? protocol;
        var max = root.GetInt("maxProtocol") ?? protocol;
        if (protocol is null || min is null || max is null ||
            ProtocolConstants.ProtocolVersion < min || ProtocolConstants.ProtocolVersion > max)
        {
            _transport.Send(new JsonObject
            {
                ["type"] = "error", ["code"] = "protocol_unsupported",
                ["message"] = $"desktop supports protocol {ProtocolConstants.ProtocolVersion} only",
            }.ToJsonString());
            _observer.OnAuthFailed(this, $"protocol mismatch (runtime {min}-{max})");
            CloseLocked(ProtocolConstants.CloseCodes.ProtocolUnsupported, "protocol unsupported");
            return;
        }

        var runtime = root.GetObject("runtime");
        var instanceId = runtime?.GetString("instanceId", 64);
        var outcome = _auth.Verify(_challenge!.ConnectionId, root.GetString("clientNonce", 128), instanceId,
            protocol.Value, root.GetString("mac", 128));
        if (!outcome.Success)
        {
            // The runtime learns only that authentication failed; the reason stays in the desktop log.
            _transport.Send(new JsonObject { ["type"] = "auth_failed", ["reason"] = "authentication failed" }.ToJsonString());
            _observer.OnAuthFailed(this, outcome.FailureReason!);
            CloseLocked(ProtocolConstants.CloseCodes.AuthFailed, "authentication failed");
            return;
        }

        var game = root.GetObject("game");
        Identity = new RuntimeIdentity(
            _challenge.ConnectionId, instanceId!,
            runtime?.GetString("name", 64) ?? "?", runtime?.GetString("version", 32) ?? "?",
            runtime?.GetString("configuration", 8) ?? "?", runtime?.GetInt("pid"),
            game?.GetString("version", 32), game?.GetString("commit", 64), game?.GetString("platform", 32),
            root.GetString("deploymentId", 64), _origin);
        State = SessionState.Authenticated;
        _lastHeartbeatSent = _time.GetUtcNow();
        _transport.Send(new JsonObject
        {
            ["type"] = "auth_ok", ["serverProof"] = outcome.ServerProof, ["connectionId"] = _challenge.ConnectionId,
        }.ToJsonString());
        _observer.OnAuthenticated(this, Identity);
    }

    private void HandleTelemetry(JsonElement root)
    {
        if (!root.TryGetProperty("seq", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var seq) || root.GetObject("data") is not { } data)
        {
            CountError("malformed", "telemetry missing seq or data");
            return;
        }
        if (seq <= _lastTelemetrySeq)
        {
            Violation($"stale or replayed telemetry seq {seq} (last {_lastTelemetrySeq}) ignored");
            return;
        }
        _lastTelemetrySeq = seq;
        _observer.OnTelemetry(this, seq, data);
    }

    private void ReportRuntimeError(JsonElement root) =>
        _observer.OnRuntimeError(this, root.GetString("code", 64) ?? "?", root.GetString("message", 512) ?? "");

    private void CountError(string code, string message)
    {
        _errors++;
        Violation($"{code}: {message}");
        Reply("error", code, message);
        if (_errors >= MaxProtocolErrors) CloseLocked(ProtocolConstants.CloseCodes.TooManyErrors, "too many protocol errors");
    }

    private void Violation(string description) => _observer.OnProtocolViolation(this, description);

    private void Reply(string type, string code, string message) =>
        _transport.Send(new JsonObject { ["type"] = type, ["code"] = code, ["message"] = message }.ToJsonString());
}
