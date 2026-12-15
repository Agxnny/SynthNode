using SynthNode.Application.Deployment;
using SynthNode.Application.Persistence;
using SynthNode.Application.Runtime;
using SynthNode.Core;
using SynthNode.Core.Strategy;
using SynthNode.Protocol;

namespace SynthNode.Application.Automation;

public enum RuntimeLinkState { NotConnected, WaitingForPairing, Authenticated, Disconnected, Rejected }

public enum AutomationIntent { Stopped, Running, Paused }

public enum AutomationPhase { Offline, Reconciling, Running, Paused, Stopped, Disconnected }

/// <summary>A value with the time it was observed, so the UI can label live, stale and unavailable data.</summary>
public sealed record Observed<T>(T Value, DateTimeOffset At)
{
    public TimeSpan Age => DateTimeOffset.UtcNow - At;
}

public sealed record ActivityEntry(DateTimeOffset At, string Severity, string Category, string Message);

public sealed record RuntimeView(
    string GameInstallId,
    string GameSystemId,
    string InstanceId,
    string RuntimeVersion,
    string? GameVersion,
    string? GamePlatform,
    string? Environment,
    DateTimeOffset AuthenticatedAt,
    double? LatencyMs,
    double? KernelRam,
    string KeyId);

public sealed record JobView(string JobId, string Script, string Host, int Threads, string? Target, HackOp? Op, double LaunchedAt, HackPurpose? Purpose = null);

/// <summary>Immutable snapshot of everything the desktop interface displays.</summary>
public sealed record AppSnapshot
{
    public DateTimeOffset At { get; init; } = DateTimeOffset.UtcNow;
    public required DesktopIdentityInfo Desktop { get; init; }
    public bool DesktopIdentityConfigured { get; init; }
    public bool OnboardingComplete { get; init; }
    public bool RemoteApiConnected { get; init; }
    public string RemoteApiEnvironment { get; init; } = "";
    public DateTimeOffset? RemoteApiSince { get; init; }
    public int RemoteApiPort { get; init; }
    public int RuntimePort { get; init; }
    public RuntimeLinkState RuntimeState { get; init; }
    public RuntimeView? Runtime { get; init; }
    public RuntimeView? LastRuntime { get; init; }
    public string? RuntimeStateDetail { get; init; }
    public PendingPairing? PendingPairing { get; init; }
    public PairingRecord? ActivePairing { get; init; }
    public InstallationReport? Installation { get; init; }
    public DeploymentResult? LastDeployment { get; init; }
    public IReadOnlyList<RamMeasurement> RamMeasurements { get; init; } = [];
    public AutomationIntent Intent { get; init; }
    public AutomationPhase Phase { get; init; }
    public string PhaseDetail { get; init; } = "";
    public StrategyExplanation? Strategy { get; init; }
    public Observed<PlayerState>? Player { get; init; }
    public Observed<GameState>? Game { get; init; }
    public Observed<NetworkSnapshot>? Network { get; init; }
    public double? IncomePerSec { get; init; }
    public double IncomeWindowSec { get; init; }
    public double HackedTotal { get; init; }
    public ResourceSummary? Resources { get; init; }
    public IReadOnlyList<HostCapacity> Hosts { get; init; } = [];
    public IReadOnlyList<JobView> Jobs { get; init; } = [];
    public IReadOnlyList<CapabilityView> Capabilities { get; init; } = [];
    public IReadOnlyList<ActivityEntry> Activity { get; init; } = [];
    public ShutdownReport? LastShutdown { get; init; }
    public IReadOnlyDictionary<string, string> HostDeployState { get; init; } = new Dictionary<string, string>();
    public bool PanelEnabled { get; init; }
    public bool ResumeAfterReconnect { get; init; }
    public string CredentialStore { get; init; } = "";
    public string DataDirectory { get; init; } = "";

    // Strategic coordination (null until a game installation is known).
    public StrategyAssessment? Strategic { get; init; }
    public StrategyConfiguration? StrategyConfig { get; init; }
    /// <summary>Display name of the game installation the strategy belongs to.</summary>
    public string? StrategyGameName { get; init; }
    /// <summary>The strategy's game is the one connected now (otherwise it is the last known game's).</summary>
    public bool StrategyGameConnected { get; init; }
    public IReadOnlyList<StrategicDecision> Decisions { get; init; } = [];
    public double? ExperiencePerSec { get; init; }
    public double HomeHeadroom { get; init; }
}
