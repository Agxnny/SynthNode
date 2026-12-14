using System.Text.Json;
using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Auth;
using SynthNode.Proto.Core.Commands;
using SynthNode.Proto.Core.Protocol;
using SynthNode.Proto.Core.Runtime;

namespace SynthNode.Proto.Tests;

public sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

public sealed class FakeTransport : ISessionTransport
{
    public List<JsonObject> Sent { get; } = new();
    public (int Code, string Reason)? Closed { get; private set; }
    public void Send(string text) => Sent.Add(JsonNode.Parse(text)!.AsObject());
    public void Close(int code, string reason) => Closed ??= (code, reason);
    public JsonObject Last(string type) => Sent.Last(m => (string?)m["type"] == type);
    public bool Any(string type) => Sent.Any(m => (string?)m["type"] == type);
}

public sealed class RecordingObserver : ISessionObserver
{
    public List<RuntimeIdentity> Authenticated { get; } = new();
    public List<string> AuthFailures { get; } = new();
    public List<long> Telemetry { get; } = new();
    public List<ResultDisposition> Results { get; } = new();
    public List<string> Violations { get; } = new();
    public List<int> Closes { get; } = new();
    public void OnAuthenticated(RuntimeSession s, RuntimeIdentity id) => Authenticated.Add(id);
    public void OnAuthFailed(RuntimeSession s, string reason) => AuthFailures.Add(reason);
    public void OnTelemetry(RuntimeSession s, long seq, JsonElement data) => Telemetry.Add(seq);
    public void OnResult(RuntimeSession s, ResultDisposition d, JsonElement msg) => Results.Add(d);
    public void OnRuntimeError(RuntimeSession s, string code, string message) { }
    public void OnProtocolViolation(RuntimeSession s, string description) => Violations.Add(description);
    public void OnClosed(RuntimeSession s, int code, string reason) => Closes.Add(code);
}

/// <summary>Plays the in-game runtime's side of the handshake (mirrors lib.js).</summary>
public static class RuntimeSimulator
{
    public static string Hello(PairingCredential cred, JsonObject challenge, string instanceId = "inst-1",
        string? clientNonce = null, int protocol = ProtocolConstants.ProtocolVersion, int? min = null, int? max = null)
    {
        clientNonce ??= Convert.ToBase64String(Guid.NewGuid().ToByteArray());
        var connectionId = (string)challenge["connectionId"]!;
        var nonce = (string)challenge["nonce"]!;
        var mac = ChallengeAuthenticator.Mac(cred, ChallengeAuthenticator.Transcript(
            ProtocolConstants.ClientAuthLabel, connectionId, nonce, clientNonce, instanceId, protocol));
        return new JsonObject
        {
            ["type"] = "hello", ["protocol"] = protocol, ["minProtocol"] = min ?? protocol, ["maxProtocol"] = max ?? protocol,
            ["runtime"] = new JsonObject { ["name"] = "sim", ["version"] = "0.0.0", ["configuration"] = "A", ["instanceId"] = instanceId, ["pid"] = 1 },
            ["game"] = new JsonObject { ["version"] = "3.0.2", ["commit"] = "test", ["platform"] = "Browser" },
            ["deploymentId"] = "dep", ["clientNonce"] = clientNonce, ["mac"] = mac,
        }.ToJsonString();
    }

    public static string ExpectedServerProof(PairingCredential cred, JsonObject challenge, string hello)
    {
        var h = JsonNode.Parse(hello)!;
        return ChallengeAuthenticator.Mac(cred, ChallengeAuthenticator.Transcript(ProtocolConstants.ServerAuthLabel,
            (string)challenge["connectionId"]!, (string)challenge["nonce"]!, (string)h["clientNonce"]!,
            (string)h["runtime"]!["instanceId"]!, (int)h["protocol"]!));
    }
}
