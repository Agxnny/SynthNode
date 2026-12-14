using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Auth;
using SynthNode.Proto.Core.Protocol;

namespace SynthNode.Proto.Tests;

public class AuthenticationTests
{
    private readonly PairingCredential _cred = PairingCredential.Generate();
    private readonly ManualTimeProvider _time = new();

    private ChallengeAuthenticator Auth() => new(() => _cred, _time);

    private (string Nonce, string Mac) Answer(PairingCredential cred, Challenge c, string instance = "i1", int protocol = 1)
    {
        var clientNonce = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
        var mac = ChallengeAuthenticator.Mac(cred, ChallengeAuthenticator.Transcript(ProtocolConstants.ClientAuthLabel, c.ConnectionId, c.Nonce, clientNonce, instance, protocol));
        return (clientNonce, mac);
    }

    [Fact]
    public void ValidCredentialIsAccepted_AndServerProofIsReturned()
    {
        var auth = Auth();
        var c = auth.Issue();
        var (n, mac) = Answer(_cred, c);
        var r = auth.Verify(c.ConnectionId, n, "i1", 1, mac);
        Assert.True(r.Success);
        var expectedProof = ChallengeAuthenticator.Mac(_cred, ChallengeAuthenticator.Transcript(ProtocolConstants.ServerAuthLabel, c.ConnectionId, c.Nonce, n, "i1", 1));
        Assert.Equal(expectedProof, r.ServerProof);
    }

    [Fact]
    public void WrongCredentialIsRejected()
    {
        var auth = Auth();
        var c = auth.Issue();
        var (n, mac) = Answer(PairingCredential.Generate(), c);
        var r = auth.Verify(c.ConnectionId, n, "i1", 1, mac);
        Assert.False(r.Success);
        Assert.Equal("invalid credential", r.FailureReason);
        Assert.Null(r.ServerProof);
    }

    [Fact]
    public void ReplayedHelloOnNewConnectionIsRejected()
    {
        var auth = Auth();
        var first = auth.Issue();
        var (n, mac) = Answer(_cred, first);
        Assert.True(auth.Verify(first.ConnectionId, n, "i1", 1, mac).Success);

        // Attacker replays the captured hello against a new connection (new challenge).
        var second = auth.Issue();
        var replay = auth.Verify(second.ConnectionId, n, "i1", 1, mac);
        Assert.False(replay.Success);
    }

    [Fact]
    public void ReplayedHelloOnSameConnectionIsRejected()
    {
        var auth = Auth();
        var c = auth.Issue();
        var (n, mac) = Answer(_cred, c);
        Assert.True(auth.Verify(c.ConnectionId, n, "i1", 1, mac).Success);
        Assert.False(auth.Verify(c.ConnectionId, n, "i1", 1, mac).Success);
    }

    [Fact]
    public void ChallengeIsConsumedByAFailedAttempt()
    {
        var auth = Auth();
        var c = auth.Issue();
        Assert.False(auth.Verify(c.ConnectionId, "x", "i1", 1, Convert.ToBase64String(new byte[32])).Success);
        var (n, mac) = Answer(_cred, c);
        Assert.False(auth.Verify(c.ConnectionId, n, "i1", 1, mac).Success); // no second guess
    }

    [Fact]
    public void ReusedClientNonceIsRejected()
    {
        var auth = Auth();
        var c1 = auth.Issue();
        var (n, mac1) = Answer(_cred, c1);
        Assert.True(auth.Verify(c1.ConnectionId, n, "i1", 1, mac1).Success);
        var c2 = auth.Issue();
        var mac2 = ChallengeAuthenticator.Mac(_cred, ChallengeAuthenticator.Transcript(ProtocolConstants.ClientAuthLabel, c2.ConnectionId, c2.Nonce, n, "i1", 1));
        Assert.Equal("client nonce reused", auth.Verify(c2.ConnectionId, n, "i1", 1, mac2).FailureReason);
    }

    [Fact]
    public void ExpiredChallengeIsRejected()
    {
        var auth = Auth();
        var c = auth.Issue();
        var (n, mac) = Answer(_cred, c);
        _time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal("challenge expired", auth.Verify(c.ConnectionId, n, "i1", 1, mac).FailureReason);
    }

    [Fact]
    public void TamperedTranscriptFieldsAreRejected()
    {
        var auth = Auth();
        var c = auth.Issue();
        var (n, mac) = Answer(_cred, c, instance: "i1");
        Assert.False(auth.Verify(c.ConnectionId, n, "different-instance", 1, mac).Success);
    }

    [Fact]
    public void ProtocolMismatchIsRejected()
    {
        var auth = Auth();
        var c = auth.Issue();
        var (n, mac) = Answer(_cred, c, protocol: 2);
        Assert.Equal("protocol mismatch", auth.Verify(c.ConnectionId, n, "i1", 2, mac).FailureReason);
    }

    [Theory]
    [InlineData(null, "i", "AAAA")]
    [InlineData("n", null, "AAAA")]
    [InlineData("n", "i", null)]
    public void MissingFieldsAreRejected(string? nonce, string? instance, string? mac)
    {
        var auth = Auth();
        var c = auth.Issue();
        Assert.False(auth.Verify(c.ConnectionId, nonce, instance, 1, mac).Success);
    }

    [Fact]
    public void NonBase64MacIsRejected()
    {
        var auth = Auth();
        var c = auth.Issue();
        Assert.Equal("mac is not base64", auth.Verify(c.ConnectionId, "n", "i", 1, "!!!").FailureReason);
    }

    [Fact]
    public void ChallengesAreUnique()
    {
        var auth = Auth();
        var a = auth.Issue();
        var b = auth.Issue();
        Assert.NotEqual(a.ConnectionId, b.ConnectionId);
        Assert.NotEqual(a.Nonce, b.Nonce);
        Assert.Equal(32, Convert.FromBase64String(a.Nonce).Length);
    }

    /// <summary>
    /// Fixed interoperability vector. The same constants are asserted by the JavaScript tests
    /// (netscript-tests/lib.test.mjs) so the C# and Netscript HMAC transcripts cannot drift.
    /// </summary>
    [Fact]
    public void InteropVectorMatchesNetscriptImplementation()
    {
        var key = PairingCredential.FromBase64(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray()));
        var transcript = ChallengeAuthenticator.Transcript(ProtocolConstants.ClientAuthLabel, "conn", "c2VydmVy", "Y2xpZW50", "inst", 1);
        Assert.Equal("SNPROTO-AUTH-V1\nconn\nc2VydmVy\nY2xpZW50\ninst\n1", transcript);
        Assert.Equal(InteropVector.ClientMac, ChallengeAuthenticator.Mac(key, transcript));
    }
}

public static class InteropVector
{
    // Independently computed with Python hmac: HMAC-SHA256(key = bytes 0..31, "SNPROTO-AUTH-V1\nconn\nc2VydmVy\nY2xpZW50\ninst\n1"), base64.
    public const string ClientMac = "Kyf3q4utKNC5PHbn5URFpEDag9i453AkmIzmJ/t7jeg=";
}

public class PairingCredentialTests
{
    [Fact]
    public void GeneratesDistinct256BitKeys()
    {
        var a = PairingCredential.Generate();
        var b = PairingCredential.Generate();
        Assert.Equal(32, Convert.FromBase64String(a.ToBase64()).Length);
        Assert.NotEqual(a.ToBase64(), b.ToBase64());
    }

    [Fact]
    public void ToStringAndFingerprintDoNotRevealKey()
    {
        var c = PairingCredential.Generate();
        Assert.DoesNotContain(c.ToBase64(), c.ToString());
        Assert.Equal(16, c.Fingerprint.Length);
    }

    [Fact]
    public void RejectsShortKeys() =>
        Assert.Throws<ArgumentException>(() => PairingCredential.FromBase64(Convert.ToBase64String(new byte[16])));

    [Fact]
    public void LoadOrCreatePersistsAndRotates()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "sub", "pairing.key");
            var a = PairingCredential.LoadOrCreate(path, false, out var created1);
            var b = PairingCredential.LoadOrCreate(path, false, out var created2);
            var c = PairingCredential.LoadOrCreate(path, true, out var created3);
            Assert.True(created1);
            Assert.False(created2);
            Assert.True(created3);
            Assert.Equal(a.Fingerprint, b.Fingerprint);
            Assert.NotEqual(a.Fingerprint, c.Fingerprint);
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
        finally { dir.Delete(true); }
    }
}
