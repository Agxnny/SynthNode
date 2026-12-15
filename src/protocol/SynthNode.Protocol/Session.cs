using System.Security.Cryptography;
using System.Text.Json;

namespace SynthNode.Protocol;

/// <summary>
/// Per-session message integrity: each frame is {v, s, m, b} where b is the exact JSON body string,
/// s a strictly increasing sequence number per direction and m = HMAC-SHA256(sessionKey,
/// direction "\n" s "\n" b). The session key is derived with HKDF from the pairing key and both
/// nonces, so frames cannot be replayed into another session. Not encryption: confidentiality relies
/// on the loopback connection.
/// </summary>
public sealed class SessionChannel
{
    private readonly byte[] _key;
    private readonly object _gate = new();
    private long _tx;
    private long _rx;

    public SessionChannel(byte[] sessionKey) => _key = sessionKey;

    public long SentCount { get { lock (_gate) return _tx; } }

    /// <summary>Encode a body object. Thread-safe; the caller must send frames in the returned order.</summary>
    public string Encode(object body)
    {
        var text = JsonSerializer.Serialize(body, body.GetType(), Json.Options);
        lock (_gate)
        {
            _tx++;
            var mac = AuthCrypto.Mac(_key, AuthCrypto.FrameMacText("d2r", _tx, text));
            return JsonSerializer.Serialize(new { v = 1, s = _tx, m = mac, b = text });
        }
    }

    /// <summary>Verify and unwrap a runtime frame. Returns false for malformed, tampered or replayed frames.</summary>
    public bool TryDecode(string frame, out JsonElement body, out string? error)
    {
        body = default;
        try
        {
            using var doc = JsonDocument.Parse(frame);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("v", out var v) || v.ValueKind != JsonValueKind.Number || v.GetInt32() != 1 ||
                !root.TryGetProperty("s", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var seq) ||
                !root.TryGetProperty("m", out var m) || m.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("b", out var b) || b.ValueKind != JsonValueKind.String)
            {
                error = "frame malformed";
                return false;
            }
            var text = b.GetString()!;
            var expected = AuthCrypto.Mac(_key, AuthCrypto.FrameMacText("r2d", seq, text));
            if (!AuthCrypto.FixedTimeEqualsB64(expected, m.GetString()))
            {
                error = "frame MAC invalid";
                return false;
            }
            lock (_gate)
            {
                if (seq <= _rx) { error = "frame replayed or reordered"; return false; }
                _rx = seq;
            }
            using var inner = JsonDocument.Parse(text);
            body = inner.RootElement.Clone();
            if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("type", out var t) || t.ValueKind != JsonValueKind.String)
            {
                error = "body has no type";
                return false;
            }
            error = null;
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            error = "frame malformed";
            return false;
        }
    }

    /// <summary>Encode as the runtime would (tests and simulations only).</summary>
    public string EncodeAsRuntime(string bodyText, long seq) =>
        JsonSerializer.Serialize(new { v = 1, s = seq, m = AuthCrypto.Mac(_key, AuthCrypto.FrameMacText("r2d", seq, bodyText)), b = bodyText });

    /// <summary>Verify a desktop frame as the runtime would (tests and simulations only).</summary>
    public bool VerifyAsRuntime(string frame, out string body)
    {
        using var doc = JsonDocument.Parse(frame);
        var r = doc.RootElement;
        body = r.GetProperty("b").GetString()!;
        var expected = AuthCrypto.Mac(_key, AuthCrypto.FrameMacText("d2r", r.GetProperty("s").GetInt64(), body));
        return AuthCrypto.FixedTimeEqualsB64(expected, r.GetProperty("m").GetString());
    }
}

public sealed record Challenge(string ConnectionId, string Nonce, DateTimeOffset IssuedAt);

public enum AuthResultKind { Authenticated, PairingRequired, Rejected }

public sealed record AuthResult(AuthResultKind Kind, string Code, string Message, string? Proof = null, byte[]? SessionKey = null, AuthFields? Fields = null);

/// <summary>
/// Desktop side of the mutual challenge-response (reuses the validated HMAC-SHA256 design of the
/// feasibility prototype, extended with identity binding and a derived session key). A challenge is
/// single-use and short-lived; client nonces are remembered to reject replays.
/// This proves possession of the pairing key, not that the game client is genuine or unmodified.
/// </summary>
public sealed class ChallengeAuthenticator(TimeProvider? time = null, TimeSpan? lifetime = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _lifetime = lifetime ?? TimeSpan.FromSeconds(15);
    private readonly Dictionary<string, Challenge> _open = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenClientNonces = new(StringComparer.Ordinal);
    private readonly Queue<string> _nonceOrder = new();
    private readonly object _gate = new();

    public Challenge Issue()
    {
        var c = new Challenge(Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), _time.GetUtcNow());
        lock (_gate) _open[c.ConnectionId] = c;
        return c;
    }

    public void Abandon(string connectionId)
    {
        lock (_gate) _open.Remove(connectionId);
    }

    /// <param name="lookup">Returns the stored pairing key for a game installation id (and presented key id), or null when unpaired.</param>
    /// <param name="isRevoked">True when the presented key id was revoked for that installation.</param>
    public AuthResult Verify(string connectionId, HelloMessage hello, string desktopInstallId,
        Func<string, string, PairingKey?> lookup, Func<string, string, bool>? isRevoked = null)
    {
        Challenge? challenge;
        lock (_gate)
        {
            if (!_open.Remove(connectionId, out challenge))
                return new AuthResult(AuthResultKind.Rejected, "no_challenge", "no open challenge for this connection (replayed or already answered)");
        }
        if (hello.Protocol != ProtocolInfo.Version)
            return new AuthResult(AuthResultKind.Rejected, "protocol_unsupported", $"runtime speaks protocol {hello.Protocol}");
        var invalid = Validate.Hello(hello);
        if (invalid is not null) return new AuthResult(AuthResultKind.Rejected, "malformed_hello", invalid);
        lock (_gate)
        {
            if (!_seenClientNonces.Add(hello.ClientNonce!))
                return new AuthResult(AuthResultKind.Rejected, "replay", "client nonce reused");
            _nonceOrder.Enqueue(hello.ClientNonce!);
            while (_nonceOrder.Count > 10000) _seenClientNonces.Remove(_nonceOrder.Dequeue());
        }
        if (_time.GetUtcNow() - challenge.IssuedAt > _lifetime)
            return new AuthResult(AuthResultKind.Rejected, "challenge_expired", "challenge expired");

        var rt = hello.Runtime!;
        if (isRevoked?.Invoke(rt.GameInstallId, hello.KeyId!) == true)
            return new AuthResult(AuthResultKind.Rejected, "pairing_revoked", "this pairing key was revoked on the desktop");
        var key = lookup(rt.GameInstallId, hello.KeyId!);
        if (key is null)
            return new AuthResult(AuthResultKind.PairingRequired, "pairing_required", "no pairing for this game installation and key");
        if (!string.Equals(key.KeyId, hello.KeyId, StringComparison.Ordinal))
            return new AuthResult(AuthResultKind.PairingRequired, "key_changed", "the runtime presents a different pairing key than the one stored on this desktop");

        var fields = new AuthFields(connectionId, challenge.Nonce, hello.ClientNonce!, desktopInstallId, rt.GameInstallId, rt.InstanceId, hello.KeyId!, hello.Protocol);
        var expected = AuthCrypto.Mac(key, fields.Transcript(ProtocolInfo.RuntimeAuthLabel));
        if (!AuthCrypto.FixedTimeEqualsB64(expected, hello.Mac))
            return new AuthResult(AuthResultKind.Rejected, "invalid_credential", "runtime proof invalid");

        var proof = AuthCrypto.Mac(key, fields.Transcript(ProtocolInfo.DesktopAuthLabel));
        return new AuthResult(AuthResultKind.Authenticated, "ok", "authenticated", proof, AuthCrypto.DeriveSessionKey(key, fields), fields);
    }
}
