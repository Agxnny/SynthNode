using System.Text.Json;
using SynthNode.Protocol;

namespace SynthNode.Tests;

/// <summary>Shared vectors generated from the runtime's JavaScript (tools/gen-protocol-vectors.mjs).</summary>
internal sealed class Vectors
{
    public static readonly JsonElement V = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", "protocol-v1.json"))).RootElement;
    public static byte[] Key => Convert.FromHexString(V.GetProperty("keyHex").GetString()!);
    public static string S(string name) => V.GetProperty(name).GetString()!;
    public static AuthFields Fields
    {
        get
        {
            var f = V.GetProperty("fields");
            string F(string n) => f.GetProperty(n).GetString()!;
            return new AuthFields(F("connectionId"), F("serverNonce"), F("clientNonce"), F("desktopInstallId"), F("gameInstallId"), F("instanceId"), F("keyId"), f.GetProperty("protocol").GetInt32());
        }
    }
}

public class InteropVectorTests
{
    [Fact]
    public void Base32_matches_rfc4648_vectors()
    {
        foreach (var v in Vectors.V.GetProperty("base32").EnumerateArray())
        {
            var bytes = Convert.FromHexString(v.GetProperty("hex").GetString()!);
            Assert.Equal(v.GetProperty("text").GetString(), Base32.Encode(bytes));
            Assert.Equal(bytes, Base32.Decode(v.GetProperty("text").GetString()!));
        }
    }

    [Fact]
    public void Pairing_code_and_key_id_match_javascript()
    {
        var key = PairingKey.FromBytes(Vectors.Key);
        Assert.Equal(Vectors.S("pairingCode"), key.ToCode());
        Assert.Equal(Vectors.S("keyId"), key.KeyId);
        Assert.True(PairingKey.TryParseCode(Vectors.S("pairingCode").ToLowerInvariant(), out var parsed, out _));
        Assert.Equal(key.KeyId, parsed!.KeyId);
    }

    [Fact]
    public void Transcript_macs_session_key_and_frame_mac_match_javascript()
    {
        var key = PairingKey.FromBytes(Vectors.Key);
        var f = Vectors.Fields;
        Assert.Equal(Vectors.S("runtimeTranscript"), f.Transcript(ProtocolInfo.RuntimeAuthLabel));
        Assert.Equal(Vectors.S("runtimeMac"), AuthCrypto.Mac(key, f.Transcript(ProtocolInfo.RuntimeAuthLabel)));
        Assert.Equal(Vectors.S("desktopProof"), AuthCrypto.Mac(key, f.Transcript(ProtocolInfo.DesktopAuthLabel)));
        var sk = AuthCrypto.DeriveSessionKey(key, f);
        Assert.Equal(Vectors.S("sessionKeyHex"), Convert.ToHexString(sk).ToLowerInvariant());
        var frame = Vectors.V.GetProperty("frame");
        Assert.Equal(frame.GetProperty("mac").GetString(),
            AuthCrypto.Mac(sk, AuthCrypto.FrameMacText(frame.GetProperty("direction").GetString()!, frame.GetProperty("seq").GetInt64(), frame.GetProperty("body").GetString()!)));
    }
}

public class PairingCodeTests
{
    [Fact]
    public void Generated_keys_are_unique_and_round_trip()
    {
        var a = PairingKey.Generate();
        var b = PairingKey.Generate();
        Assert.NotEqual(a.KeyId, b.KeyId);
        Assert.Equal(52 + 12, a.ToCode().Length);
        Assert.True(PairingKey.TryParseCode(a.ToCode(), out var back, out _));
        Assert.Equal(a.KeyId, back!.KeyId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ABCD-EFGH")]
    [InlineData("ABCD-EFGH-1234")]
    public void Invalid_codes_are_refused_with_a_message(string code)
    {
        Assert.False(PairingKey.TryParseCode(code, out var key, out var error));
        Assert.Null(key);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Non_canonical_padding_bits_are_refused()
    {
        // The last base32 character carries 1 data bit and 4 padding bits; a typo there must not
        // silently decode to the same key.
        var code = Vectors.S("pairingCode");
        var last = code[^1];
        var typo = code[..^1] + (last == 'A' ? 'B' : 'A');
        Assert.False(PairingKey.TryParseCode(typo, out _, out _));
    }

    [Fact]
    public void Key_never_appears_in_its_string_form()
    {
        var key = PairingKey.Generate();
        Assert.DoesNotContain(key.ToCode().Replace("-", ""), key.ToString());
        Assert.Contains(key.KeyId, key.ToString());
    }
}

public class AuthenticationTests
{
    private const string DesktopInstall = "dddddddddddddddddddddddddddddddd";
    private const string GameInstall = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string Instance = "cccccccccccccccccccccccccccccccc";

    internal static HelloMessage Hello(Challenge c, PairingKey key, string? clientNonce = null, string gameInstall = GameInstall, int protocol = 1, PairingKey? macKey = null)
    {
        clientNonce ??= Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var f = new AuthFields(c.ConnectionId, c.Nonce, clientNonce, DesktopInstall, gameInstall, Instance, key.KeyId, protocol);
        return new HelloMessage(protocol, new RuntimeIdentityInfo(gameInstall, "GAME-TEST", Instance, "0.1.0", 1, 0), new GameInfo("3.0.2", null, "Browser"),
            key.KeyId, clientNonce, AuthCrypto.Mac(macKey ?? key, f.Transcript(ProtocolInfo.RuntimeAuthLabel)), null);
    }

    [Fact]
    public void Correct_key_authenticates_mutually_and_derives_matching_session_keys()
    {
        var key = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var c = auth.Issue();
        var hello = Hello(c, key);
        var r = auth.Verify(c.ConnectionId, hello, DesktopInstall, (_, _) => key);
        Assert.Equal(AuthResultKind.Authenticated, r.Kind);
        // The runtime verifies the desktop proof with the same key and fields.
        var f = new AuthFields(c.ConnectionId, c.Nonce, hello.ClientNonce!, DesktopInstall, GameInstall, Instance, key.KeyId, 1);
        Assert.Equal(AuthCrypto.Mac(key, f.Transcript(ProtocolInfo.DesktopAuthLabel)), r.Proof);
        Assert.Equal(AuthCrypto.DeriveSessionKey(key, f), r.SessionKey);
    }

    [Fact]
    public void Wrong_key_is_rejected()
    {
        var stored = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var c = auth.Issue();
        // Same key id claimed, but the MAC is made with another key.
        var hello = Hello(c, stored, macKey: PairingKey.Generate());
        var r = auth.Verify(c.ConnectionId, hello, DesktopInstall, (_, _) => stored);
        Assert.Equal(AuthResultKind.Rejected, r.Kind);
        Assert.Equal("invalid_credential", r.Code);
        Assert.Null(r.SessionKey);
    }

    [Fact]
    public void Different_key_id_asks_for_pairing_instead_of_authenticating()
    {
        var stored = PairingKey.Generate();
        var presented = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var c = auth.Issue();
        var r = auth.Verify(c.ConnectionId, Hello(c, presented), DesktopInstall, (_, _) => stored);
        Assert.Equal(AuthResultKind.PairingRequired, r.Kind);
        Assert.Equal("key_changed", r.Code);
    }

    [Fact]
    public void Unknown_installation_requires_pairing()
    {
        var auth = new ChallengeAuthenticator();
        var c = auth.Issue();
        var r = auth.Verify(c.ConnectionId, Hello(c, PairingKey.Generate()), DesktopInstall, (_, _) => null);
        Assert.Equal(AuthResultKind.PairingRequired, r.Kind);
    }

    [Fact]
    public void Revoked_key_is_rejected_even_with_a_valid_mac()
    {
        var key = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var c = auth.Issue();
        var r = auth.Verify(c.ConnectionId, Hello(c, key), DesktopInstall, (_, _) => key, (_, id) => id == key.KeyId);
        Assert.Equal("pairing_revoked", r.Code);
    }

    [Fact]
    public void Challenge_is_single_use()
    {
        var key = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var c = auth.Issue();
        var hello = Hello(c, key);
        Assert.Equal(AuthResultKind.Authenticated, auth.Verify(c.ConnectionId, hello, DesktopInstall, (_, _) => key).Kind);
        var again = auth.Verify(c.ConnectionId, hello, DesktopInstall, (_, _) => key);
        Assert.Equal("no_challenge", again.Code);
    }

    [Fact]
    public void Replayed_client_nonce_on_a_new_challenge_is_rejected()
    {
        var key = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var nonce = Convert.ToBase64String(new byte[32]);
        var c1 = auth.Issue();
        Assert.Equal(AuthResultKind.Authenticated, auth.Verify(c1.ConnectionId, Hello(c1, key, nonce), DesktopInstall, (_, _) => key).Kind);
        var c2 = auth.Issue();
        Assert.Equal("replay", auth.Verify(c2.ConnectionId, Hello(c2, key, nonce), DesktopInstall, (_, _) => key).Code);
    }

    [Fact]
    public void Hello_bound_to_one_challenge_does_not_verify_against_another()
    {
        var key = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var c1 = auth.Issue();
        var c2 = auth.Issue();
        var r = auth.Verify(c2.ConnectionId, Hello(c1, key), DesktopInstall, (_, _) => key);
        Assert.Equal("invalid_credential", r.Code);
    }

    [Fact]
    public void Expired_challenge_is_rejected()
    {
        var key = PairingKey.Generate();
        var time = new ManualTime(DateTimeOffset.UtcNow);
        var auth = new ChallengeAuthenticator(time, TimeSpan.FromSeconds(15));
        var c = auth.Issue();
        time.Advance(TimeSpan.FromSeconds(16));
        Assert.Equal("challenge_expired", auth.Verify(c.ConnectionId, Hello(c, key), DesktopInstall, (_, _) => key).Code);
    }

    [Fact]
    public void Unsupported_protocol_is_rejected()
    {
        var key = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var c = auth.Issue();
        Assert.Equal("protocol_unsupported", auth.Verify(c.ConnectionId, Hello(c, key, protocol: 2), DesktopInstall, (_, _) => key).Code);
    }

    [Theory]
    [InlineData("not-hex")]
    [InlineData("BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB")]
    [InlineData("")]
    public void Malformed_identities_are_rejected(string gameInstall)
    {
        var key = PairingKey.Generate();
        var auth = new ChallengeAuthenticator();
        var c = auth.Issue();
        Assert.Equal("malformed_hello", auth.Verify(c.ConnectionId, Hello(c, key, gameInstall: gameInstall), DesktopInstall, (_, _) => key).Code);
    }
}

public class SessionChannelTests
{
    private static (SessionChannel Desktop, SessionChannel Runtime) Pair()
    {
        var k = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        return (new SessionChannel(k), new SessionChannel(k));
    }

    [Fact]
    public void Frames_verify_in_both_directions()
    {
        var (d, r) = Pair();
        var frame = d.Encode(new QueryMessage("q-1"));
        Assert.True(r.VerifyAsRuntime(frame, out var body));
        Assert.Contains("\"type\":\"query\"", body);
        Assert.True(d.TryDecode(r.EncodeAsRuntime("{\"type\":\"hb_ack\",\"t\":1,\"at\":2}", 1), out var parsed, out _));
        Assert.Equal("hb_ack", parsed.GetProperty("type").GetString());
    }

    [Fact]
    public void Replayed_or_reordered_frames_are_rejected()
    {
        var (d, r) = Pair();
        var f1 = r.EncodeAsRuntime("{\"type\":\"state\"}", 1);
        var f2 = r.EncodeAsRuntime("{\"type\":\"state\"}", 2);
        Assert.True(d.TryDecode(f2, out _, out _));
        Assert.False(d.TryDecode(f1, out _, out var e1));
        Assert.Equal("frame replayed or reordered", e1);
        Assert.False(d.TryDecode(f2, out _, out _));
    }

    [Fact]
    public void Tampered_body_or_wrong_key_is_rejected()
    {
        var (d, r) = Pair();
        var frame = r.EncodeAsRuntime("{\"type\":\"job\",\"ok\":true}", 1).Replace("true", "false");
        Assert.False(d.TryDecode(frame, out _, out var e));
        Assert.Equal("frame MAC invalid", e);
        var other = new SessionChannel(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        Assert.False(d.TryDecode(other.EncodeAsRuntime("{\"type\":\"state\"}", 1), out _, out _));
    }

    [Fact]
    public void Direction_is_bound_into_the_mac()
    {
        var (d, _) = Pair();
        // A desktop frame reflected back to the desktop must not verify as a runtime frame.
        var frame = d.Encode(new QueryMessage("q-1"));
        Assert.False(d.TryDecode(frame, out _, out _));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"v\":2,\"s\":1,\"m\":\"x\",\"b\":\"{}\"}")]
    [InlineData("[1,2,3]")]
    public void Malformed_frames_are_rejected(string frame)
    {
        var (d, _) = Pair();
        Assert.False(d.TryDecode(frame, out _, out _));
    }
}

public class ValidationTests
{
    [Theory]
    [InlineData("MAIN-PC", true)]
    [InlineData("Desk 2", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData(" leading", false)]
    [InlineData("<script>", false)]
    [InlineData("0123456789012345678901234567890123", false)]
    public void System_ids(string id, bool ok) => Assert.Equal(ok, Validate.SystemId(id));

    [Fact]
    public void Display_strips_control_characters_and_clips()
    {
        Assert.Equal("ab", Validate.Display("a\u001b\nb"));
        Assert.Equal(5, Validate.Display(new string('x', 100), 5).Length);
    }

    [Fact]
    public void Plan_message_serialises_with_the_expected_shape()
    {
        var json = Json.Serialize(new PlanMessage("plan-1", "conn", 123, [new PlanStep("s0", "w.weaken", "n00dles", 3, "n00dles")]));
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        Assert.Equal("plan", r.GetProperty("type").GetString());
        var step = r.GetProperty("steps")[0];
        Assert.Equal("w.weaken", step.GetProperty("script").GetString());
        Assert.False(step.TryGetProperty("hosts", out _));
    }
}

internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}
