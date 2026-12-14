using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using SynthNode.Application.Hosting;
using SynthNode.Protocol;

namespace SynthNode.Application.Runtime;

/// <summary>Pairing lookups used during authentication. Implemented by PairingService.</summary>
public interface IAuthDirectory
{
    PairingKey? LookupKey(string gameInstallId, string keyId);
    bool IsRevoked(string gameInstallId, string keyId);
    void PairingRequired(HelloMessage hello, string? origin, string code, string message);
    void Rejected(HelloMessage? hello, string code, string message);
    DesktopIdentityInfo DesktopIdentity { get; }
}

public sealed class CommandRejectedException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>One runtime WebSocket connection: handshake, authenticated frames, heartbeats.</summary>
public sealed class RuntimeSession
{
    private readonly SocketPump _pump;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ReplyMessage>> _pending = new(StringComparer.Ordinal);
    private readonly object _sendGate = new();
    private SessionChannel? _channel;
    private long _ids;

    internal RuntimeSession(SocketPump pump, string? origin, Challenge challenge)
    {
        _pump = pump;
        Origin = origin;
        Challenge = challenge;
        ConnectedAt = DateTimeOffset.UtcNow;
        LastRx = DateTimeOffset.UtcNow;
    }

    public string ConnectionId => Challenge.ConnectionId;
    public Challenge Challenge { get; }
    public string? Origin { get; }
    public DateTimeOffset ConnectedAt { get; }
    public DateTimeOffset? AuthenticatedAt { get; private set; }
    public DateTimeOffset LastRx { get; internal set; }
    public HelloMessage? Hello { get; private set; }
    public bool IsAuthenticated => _channel is not null && !IsClosed;
    public bool IsClosed { get; private set; }
    public string? CloseReason { get; private set; }
    public double? LatencyMs { get; internal set; }
    public StateMessage? LastState { get; internal set; }

    internal void MarkAuthenticated(HelloMessage hello, byte[] sessionKey)
    {
        Hello = hello;
        _channel = new SessionChannel(sessionKey);
        AuthenticatedAt = DateTimeOffset.UtcNow;
    }

    internal void SendRaw(object message) => _pump.Send(Json.Serialize(message));

    internal void Close(int code, string reason)
    {
        if (IsClosed) return;
        IsClosed = true;
        CloseReason = reason;
        _pump.Close(code, reason);
        foreach (var p in _pending.Values) p.TrySetException(new IOException($"runtime connection closed ({reason})"));
        _pending.Clear();
    }

    internal void SendBody(object body)
    {
        if (_channel is null || IsClosed) throw new InvalidOperationException("runtime session is not authenticated");
        lock (_sendGate) _pump.Send(_channel.Encode(body)); // encode + enqueue under one lock keeps sequence order
    }

    internal bool TryDecode(string frame, out JsonElement body, out string? error) => _channel!.TryDecode(frame, out body, out error);

    internal void CompleteReply(ReplyMessage reply)
    {
        if (_pending.TryRemove(reply.Id, out var tcs)) tcs.TrySetResult(reply);
    }

    public string NewId(string prefix) => $"{prefix}-{Interlocked.Increment(ref _ids)}-{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3)).ToLowerInvariant()}";

    /// <summary>Send an authenticated command and wait for the runtime's correlated reply.</summary>
    public async Task<ReplyMessage> SendCommandAsync(string id, object body, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<ReplyMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            SendBody(body);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));
            await using (cts.Token.Register(() => tcs.TrySetException(new TimeoutException($"no reply to {id}"))))
                return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }
}

/// <summary>
/// Accepts runtime connections, authenticates them and keeps at most one active authenticated
/// session. No command is sent to, or accepted from, a connection before mutual authentication.
/// </summary>
public sealed class RuntimeHub(IAuthDirectory directory, ChallengeAuthenticator? authenticator = null, TimeProvider? time = null)
{
    private readonly ChallengeAuthenticator _auth = authenticator ?? new ChallengeAuthenticator(time);
    private readonly object _gate = new();
    private int _unauthenticated;

    public TimeSpan HelloTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan HeartbeatTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public int MaxUnauthenticated { get; init; } = 8;

    public RuntimeSession? Active { get; private set; }

    public event Action<RuntimeSession>? Authenticated;
    public event Action<RuntimeSession, string>? Lost;
    public event Action<RuntimeSession, StateMessage>? StateReceived;
    public event Action<RuntimeSession, JobMessage>? JobReceived;
    public event Action<string>? Notice;

    public async Task HandleSocketAsync(WebSocket ws, string? origin, CancellationToken ct)
    {
        var pump = new SocketPump(ws);
        lock (_gate)
        {
            if (_unauthenticated >= MaxUnauthenticated)
            {
                pump.Close(1013, "too many pending connections");
                return;
            }
            _unauthenticated++;
        }
        var challenge = _auth.Issue();
        var session = new RuntimeSession(pump, origin, challenge);
        var counted = true;
        void Uncount() { if (counted) { counted = false; lock (_gate) _unauthenticated--; } }

        session.SendRaw(new ChallengeMessage(challenge.ConnectionId, challenge.Nonce, directory.DesktopIdentity));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var watchdog = Task.Run(async () =>
        {
            try
            {
                var helloDeadline = DateTimeOffset.UtcNow + HelloTimeout;
                while (!lifetime.IsCancellationRequested && !session.IsClosed)
                {
                    await Task.Delay(HeartbeatInterval, lifetime.Token).ConfigureAwait(false);
                    if (!session.IsAuthenticated)
                    {
                        if (DateTimeOffset.UtcNow > helloDeadline) session.Close(4001, "authentication timeout");
                        continue;
                    }
                    if (DateTimeOffset.UtcNow - session.LastRx > HeartbeatTimeout)
                    {
                        session.Close(4008, "heartbeat timeout");
                        break;
                    }
                    session.SendBody(new HeartbeatMessage(NowMs(), session.LatencyMs));
                }
            }
            catch (OperationCanceledException) { }
            catch (InvalidOperationException) { }
        });

        var closeReason = "connection lost";
        await pump.ReceiveAsync(ProtocolInfo.MaxMessageChars, async text =>
        {
            session.LastRx = DateTimeOffset.UtcNow;
            if (session.IsClosed) return;
            if (!session.IsAuthenticated)
            {
                await HandleHandshake(session, text).ConfigureAwait(false);
                if (session.IsAuthenticated) Uncount();
                return;
            }
            if (!session.TryDecode(text, out var body, out var error))
            {
                Notice?.Invoke($"Runtime connection closed: {error}.");
                closeReason = $"integrity failure ({error})";
                session.Close(4003, "integrity failure");
                return;
            }
            Dispatch(session, body);
        }, (code, reason) => { if (closeReason == "connection lost") closeReason = $"closed ({code}{(reason.Length > 0 ? " " + reason : "")})"; }, lifetime.Token).ConfigureAwait(false);

        Uncount();
        _auth.Abandon(challenge.ConnectionId);
        var wasActive = false;
        lock (_gate)
        {
            if (Active == session)
            {
                Active = null;
                wasActive = true;
            }
        }
        var why = session.CloseReason ?? closeReason;
        session.Close(1000, why);
        await lifetime.CancelAsync().ConfigureAwait(false);
        await watchdog.ConfigureAwait(false);
        await pump.SendCompletion.ConfigureAwait(false);
        if (wasActive) Lost?.Invoke(session, why);
    }

    private Task HandleHandshake(RuntimeSession session, string text)
    {
        HelloMessage? hello;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var t) || t.GetString() != "hello")
            {
                // Anything but a hello before authentication: never acted upon.
                session.SendRaw(new ErrorMessage("unauthenticated", "authenticate first"));
                session.Close(4003, "unauthenticated message");
                return Task.CompletedTask;
            }
            hello = root.Deserialize<HelloMessage>(Json.Options);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            session.SendRaw(new ErrorMessage("malformed", "hello is not valid JSON"));
            session.Close(4003, "malformed hello");
            return Task.CompletedTask;
        }
        if (hello is null) { session.Close(4003, "malformed hello"); return Task.CompletedTask; }

        var result = _auth.Verify(session.ConnectionId, hello, directory.DesktopIdentity.InstallId, directory.LookupKey, directory.IsRevoked);
        switch (result.Kind)
        {
            case AuthResultKind.PairingRequired:
                directory.PairingRequired(hello, session.Origin, result.Code, result.Message);
                session.SendRaw(new PairingRequiredMessage(result.Message));
                session.Close(1000, "pairing required");
                return Task.CompletedTask;
            case AuthResultKind.Rejected:
                directory.Rejected(hello, result.Code, result.Message);
                if (result.Code == "protocol_unsupported")
                {
                    session.SendRaw(new ErrorMessage("protocol_unsupported", result.Message));
                    session.Close(4002, "protocol unsupported");
                }
                else
                {
                    session.SendRaw(new AuthFailedMessage(result.Code, "authentication failed"));
                    session.Close(4001, "authentication failed");
                }
                return Task.CompletedTask;
        }

        // Duplicate or cloned installations: only one authenticated runtime at a time.
        lock (_gate)
        {
            var current = Active;
            if (current is not null && !current.IsClosed && DateTimeOffset.UtcNow - current.LastRx < HeartbeatTimeout)
            {
                var same = current.Hello?.Runtime?.GameInstallId == hello.Runtime!.GameInstallId;
                directory.Rejected(hello, "duplicate", same
                    ? "A second runtime with the same game installation ID connected while one is active (two browser tabs, or a copied save). It was refused."
                    : "Another game is already connected. This prototype manages one game at a time; the new connection was refused.");
                session.SendRaw(new ErrorMessage("duplicate_runtime", "another runtime is active"));
                session.Close(4009, "duplicate runtime");
                return Task.CompletedTask;
            }
            session.MarkAuthenticated(hello, result.SessionKey!);
            Active = session;
        }
        session.SendRaw(new AuthOkMessage(result.Proof!));
        Authenticated?.Invoke(session);
        return Task.CompletedTask;
    }

    private void Dispatch(RuntimeSession session, JsonElement body)
    {
        try
        {
            switch (body.GetProperty("type").GetString())
            {
                case "reply":
                    session.CompleteReply(body.Deserialize<ReplyMessage>(Json.Options)!);
                    break;
                case "hb_ack":
                    var ack = body.Deserialize<HeartbeatAckMessage>(Json.Options)!;
                    session.LatencyMs = Math.Max(0, Math.Round(NowMs() - ack.T));
                    break;
                case "state":
                    var st = body.Deserialize<StateMessage>(Json.Options)!;
                    session.LastState = st;
                    StateReceived?.Invoke(session, st);
                    break;
                case "job":
                    JobReceived?.Invoke(session, body.Deserialize<JobMessage>(Json.Options)!);
                    break;
                case "error":
                    Notice?.Invoke($"Runtime reported an error: {Validate.Display(body.TryGetProperty("message", out var m) ? m.GetString() : "", 160)}");
                    break;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Notice?.Invoke("Ignored a malformed message from the runtime.");
        }
    }

    public static double NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
