using System.Security.Cryptography;
using System.Text;
using SynthNode.Proto.Core.Protocol;

namespace SynthNode.Proto.Core.Auth;

public sealed record Challenge(string ConnectionId, string Nonce, DateTimeOffset IssuedAt);

public sealed record AuthOutcome(bool Success, string? ServerProof, string? FailureReason);

/// <summary>
/// HMAC-SHA256 challenge-response. The desktop issues a fresh random nonce per connection; the
/// runtime answers with HMAC(key, transcript) over the connection id, both nonces, its instance id
/// and protocol version. A challenge can be answered once only, so a captured hello cannot be
/// replayed on a new connection (new connection id and nonce) nor re-used on the same connection.
/// The desktop returns its own proof so the runtime can reject a desktop impostor.
/// This proves possession of the pairing key, not that the game client is genuine.
/// </summary>
public sealed class ChallengeAuthenticator
{
    private readonly Func<PairingCredential> _credential;
    private readonly TimeProvider _time;
    private readonly TimeSpan _challengeLifetime;
    private readonly Dictionary<string, Challenge> _open = new(StringComparer.Ordinal);
    private readonly HashSet<string> _usedClientNonces = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ChallengeAuthenticator(Func<PairingCredential> credential, TimeProvider? time = null, TimeSpan? challengeLifetime = null)
    {
        _credential = credential;
        _time = time ?? TimeProvider.System;
        _challengeLifetime = challengeLifetime ?? TimeSpan.FromSeconds(10);
    }

    public Challenge Issue()
    {
        var c = new Challenge(
            Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            _time.GetUtcNow());
        lock (_gate) _open[c.ConnectionId] = c;
        return c;
    }

    public static string Transcript(string label, string connectionId, string serverNonce, string clientNonce, string instanceId, int protocol) =>
        string.Join('\n', label, connectionId, serverNonce, clientNonce, instanceId, protocol.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static string Mac(PairingCredential cred, string transcript) =>
        Convert.ToBase64String(HMACSHA256.HashData(cred.Key, Encoding.UTF8.GetBytes(transcript)));

    /// <summary>Verify a hello. The challenge is consumed whether or not verification succeeds.</summary>
    public AuthOutcome Verify(string connectionId, string? clientNonce, string? instanceId, int protocol, string? mac)
    {
        Challenge? challenge;
        lock (_gate)
        {
            if (!_open.Remove(connectionId, out challenge))
                return new AuthOutcome(false, null, "no open challenge for this connection (replayed or already answered)");
            if (clientNonce is null || instanceId is null || mac is null)
                return new AuthOutcome(false, null, "hello missing authentication fields");
            if (!_usedClientNonces.Add(clientNonce))
                return new AuthOutcome(false, null, "client nonce reused");
            if (_usedClientNonces.Count > 10000) _usedClientNonces.Clear();
        }
        if (_time.GetUtcNow() - challenge.IssuedAt > _challengeLifetime)
            return new AuthOutcome(false, null, "challenge expired");
        if (protocol != ProtocolConstants.ProtocolVersion)
            return new AuthOutcome(false, null, "protocol mismatch");

        var cred = _credential();
        var expected = Mac(cred, Transcript(ProtocolConstants.ClientAuthLabel, connectionId, challenge.Nonce, clientNonce, instanceId, protocol));
        byte[] presented;
        try { presented = Convert.FromBase64String(mac); }
        catch (FormatException) { return new AuthOutcome(false, null, "mac is not base64"); }
        if (!CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(expected), presented))
            return new AuthOutcome(false, null, "invalid credential");

        var proof = Mac(cred, Transcript(ProtocolConstants.ServerAuthLabel, connectionId, challenge.Nonce, clientNonce, instanceId, protocol));
        return new AuthOutcome(true, proof, null);
    }

    /// <summary>Discard the challenge for a connection that closed before answering.</summary>
    public void Abandon(string connectionId)
    {
        lock (_gate) _open.Remove(connectionId);
    }
}
