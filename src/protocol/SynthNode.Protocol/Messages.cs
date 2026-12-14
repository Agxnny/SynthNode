using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SynthNode.Protocol;

// ---------------------------------------------------------------------------- handshake (unauthenticated)

public sealed record DesktopIdentityInfo(string InstallId, string SystemId, string Version);

public sealed record ChallengeMessage(string ConnectionId, string Nonce, DesktopIdentityInfo Desktop)
{
    public string Type => "challenge";
    public int Protocol => ProtocolInfo.Version;
    public int MinProtocol => ProtocolInfo.MinVersion;
    public int MaxProtocol => ProtocolInfo.MaxVersion;
}

public sealed record RuntimeIdentityInfo(string GameInstallId, string SystemId, string InstanceId, string Version, int Pid, double StartedAt);

public sealed record GameInfo(string? Version, string? Commit, string? Platform);

public sealed record ShutdownReport(string? Reason, double LastRxAt, double DetectedAt, double CompletedAt, double SilenceMs, double ShutdownMs, string? AutomationBefore, int Killed, int AlreadyEnded);

public sealed record HelloMessage(
    int Protocol,
    RuntimeIdentityInfo? Runtime,
    GameInfo? Game,
    string? KeyId,
    string? ClientNonce,
    string? Mac,
    ShutdownReport? LastShutdown);

public sealed record AuthOkMessage(string Proof) { public string Type => "auth_ok"; }
public sealed record AuthFailedMessage(string Code, string Message) { public string Type => "auth_failed"; }
public sealed record PairingRequiredMessage(string Message) { public string Type => "pairing_required"; }
public sealed record ErrorMessage(string Code, string Message) { public string Type => "error"; }

// ---------------------------------------------------------------------------- authenticated desktop -> runtime

public sealed record PlanStep(
    string Id,
    string Script,
    string Host,
    int Threads,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Target = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Hosts = null,
    int DelayMs = 0,
    int MaxMs = 60000);

public sealed record PlanMessage(string Id, string Session, double ExpiresAt, IReadOnlyList<PlanStep> Steps, string OnFailure = "continue")
{
    public string Type => "plan";
}

public sealed record ControlMessage(string Id, string Action) { public string Type => "control"; }
public sealed record CancelMessage(string Id, IReadOnlyList<string> JobIds) { public string Type => "cancel"; }
public sealed record ReapMessage(string Id, IReadOnlyList<int> Pids) { public string Type => "reap"; }
public sealed record QueryMessage(string Id) { public string Type => "query"; }
public sealed record IdentitySetMessage(string Id, string SystemId) { public string Type => "identity.set"; }
public sealed record PanelMessage(string Id, bool Show) { public string Type => "panel"; }
public sealed record PairingRotateMessage(string Id) { public string Type => "pairing.rotate"; }
public sealed record HeartbeatMessage(double T, double? Rtt) { public string Type => "hb"; }

// ---------------------------------------------------------------------------- authenticated runtime -> desktop

public sealed record ReplyError(string? Code, string? Message);

public sealed record ReplyMessage(string Id, string Status, double At, JsonElement? Data, ReplyError? Error, bool Duplicate);

public sealed record StateMessage(double At, string? Automation, int Jobs, Dictionary<string, int>? JobsByKind, double? KernelRam, double UptimeMs, int PanelPid);

public sealed record JobMessage(string JobId, string Script, string Host, int Threads, string? PlanId, string? StepId, string Kind, bool Ok, JsonElement? Data, string? Error, double At);

public sealed record HeartbeatAckMessage(double T, double At);

public sealed record StepResult(string Id, bool Ok, string? JobId, int Pid, string? Error, double LaunchedAt);

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        NumberHandling = JsonNumberHandling.Strict,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Deserialize<T>(JsonElement e) => e.Deserialize<T>(Options);
}

/// <summary>Validation of values received from the runtime. Everything from the game is untrusted input.</summary>
public static partial class Validate
{
    [GeneratedRegex("^[0-9a-f]{32}$")] private static partial Regex Hex32();
    [GeneratedRegex("^[0-9a-f]{16}$")] private static partial Regex Hex16();
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9 _.-]{0,31}$")] private static partial Regex SystemIdRx();
    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")] private static partial Regex HostRx();
    [GeneratedRegex("^[A-Za-z0-9_.:-]{1,80}$")] private static partial Regex IdRx();

    public static bool InstallId(string? s) => s is not null && Hex32().IsMatch(s);
    public static bool KeyId(string? s) => s is not null && Hex16().IsMatch(s);
    public static bool SystemId(string? s) => s is not null && SystemIdRx().IsMatch(s);
    public static bool Host(string? s) => s is not null && HostRx().IsMatch(s);
    public static bool MessageId(string? s) => s is not null && IdRx().IsMatch(s);

    public static bool Base64OfLength(string? s, int bytes)
    {
        if (s is null || s.Length > 128) return false;
        try { return Convert.FromBase64String(s).Length == bytes; }
        catch (FormatException) { return false; }
    }

    /// <summary>Returns null when the hello is structurally valid, otherwise a reason.</summary>
    public static string? Hello(HelloMessage h)
    {
        if (h.Runtime is null) return "runtime identity missing";
        if (!InstallId(h.Runtime.GameInstallId)) return "game installation id malformed";
        if (!InstallId(h.Runtime.InstanceId)) return "runtime instance id malformed";
        if (!SystemId(h.Runtime.SystemId)) return "game system id malformed";
        if (h.Runtime.Version is null || h.Runtime.Version.Length > 32) return "runtime version malformed";
        if (!KeyId(h.KeyId)) return "key id malformed";
        if (!Base64OfLength(h.ClientNonce, 32)) return "client nonce malformed";
        if (!Base64OfLength(h.Mac, 32)) return "mac malformed";
        return null;
    }

    /// <summary>Clip untrusted display strings from the game before showing or storing them.</summary>
    public static string Display(string? s, int max = 64)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var clean = new string(s.Where(c => !char.IsControl(c)).Take(max).ToArray());
        return clean;
    }
}
