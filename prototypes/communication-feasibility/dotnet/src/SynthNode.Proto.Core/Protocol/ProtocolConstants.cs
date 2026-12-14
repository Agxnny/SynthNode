namespace SynthNode.Proto.Core.Protocol;

/// <summary>Prototype-only runtime protocol constants. Not a production protocol commitment.</summary>
public static class ProtocolConstants
{
    public const int ProtocolVersion = 1;
    public const int MaxMessageChars = 16384;
    public const string ClientAuthLabel = "SNPROTO-AUTH-V1";
    public const string ServerAuthLabel = "SNPROTO-SRV-V1";

    /// <summary>WebSocket close codes used by the prototype (4000-4999 is the application range).</summary>
    public static class CloseCodes
    {
        public const int AuthFailed = 4001;
        public const int ProtocolUnsupported = 4002;
        public const int Unauthenticated = 4003;
        public const int TooManyErrors = 4004;
        public const int Superseded = 4005;
        public const int AuthTimeout = 4006;
        public const int HeartbeatTimeout = 4008;
        public const int MessageTooLarge = 1009;
    }

    public static readonly IReadOnlySet<string> Commands =
        new HashSet<string>(StringComparer.Ordinal) { "ping", "telemetry.now", "log.write", "worker.start" };
}
