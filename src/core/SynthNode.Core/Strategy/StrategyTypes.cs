namespace SynthNode.Core.Strategy;

/// <summary>Who decides the strategic direction. See docs/architecture/STRATEGY.md.</summary>
public enum ControlMode
{
    /// <summary>SynthNode chooses focus and objectives within the player's restrictions.</summary>
    Autonomous,
    /// <summary>The player chooses a focus or an objective queue; SynthNode decides how to pursue it.</summary>
    Directed,
    /// <summary>The player sets module enablement, priorities and the hacking emphasis; SynthNode only executes.</summary>
    Manual,
}

/// <summary>
/// The strategic vocabulary. Most entries describe future modules and are reported as not implemented;
/// <see cref="FocusCatalog"/> says which ones are operational in this version.
/// </summary>
public enum FocusId
{
    AutomaticProgression,
    BalancedProgression,
    MoneyGeneration,
    HackingExperience,
    InfrastructureExpansion,
    ProgramAcquisition,
    PlayerDevelopment,
    FactionReputation,
    AugmentationAcquisition,
    HacknetDevelopment,
    StockMarket,
    GangDevelopment,
    SleeveDevelopment,
    BladeburnerProgression,
    CorporationDevelopment,
    StanekDevelopment,
    IpvgoProgression,
    DarknetProgression,
    BitNodeCompletion,
    CustomObjectives,
}

/// <summary>What the game observations say about the runtime link and automation (core view; no UI types).</summary>
public enum OperationalState { Disconnected, Reconciling, Stopped, Paused, Running }

/// <summary>How the basic hacking module splits its work between money and hacking experience.</summary>
public enum HackingEmphasis { Money, Balanced, Experience }

/// <summary>
/// Strategic guidance for the hacking module. <see cref="MoneyShare"/> is the share of the worker pool
/// requested for money operations; the rest is requested for experience operations.
/// </summary>
public sealed record HackingProfile(HackingEmphasis Emphasis, double MoneyShare, string Rationale)
{
    public const double MoneyOnly = 1.0;
    public const double BalancedShare = 0.5;
    /// <summary>An experience focus keeps a small money share so that income does not stop entirely.</summary>
    public const double ExperienceShare = 0.1;

    public static readonly HackingProfile Default = new(HackingEmphasis.Money, MoneyOnly, "default: money generation");

    public static HackingEmphasis EmphasisFor(double moneyShare) =>
        moneyShare >= 0.9 ? HackingEmphasis.Money : moneyShare <= 0.2 ? HackingEmphasis.Experience : HackingEmphasis.Balanced;
}

/// <summary>A structured finding shown to the player (bottleneck, blocker or opportunity).</summary>
public sealed record Insight(string Code, InsightKind Kind, string Text);

public enum InsightKind { Limitation, Blocker, Opportunity, Information }

public enum ModulePriority { Low = 0, Normal = 1, High = 2 }

/// <summary>The player's per-module preferences. Modules are independently configurable.</summary>
public sealed record ModulePreference(bool Enabled = true, ModulePriority Priority = ModulePriority.Normal);

/// <summary>Financial policy configured by the player.</summary>
public sealed record BudgetPolicy
{
    /// <summary>Cash that automated spending must never touch.</summary>
    public double MinimumReserve { get; init; }
    /// <summary>Master switch for automated spending. No module in this version spends money.</summary>
    public bool AllowAutomatedSpending { get; init; }
    public IReadOnlyDictionary<string, ModuleSpendingPolicy> Modules { get; init; } = new Dictionary<string, ModuleSpendingPolicy>();

    public ModuleSpendingPolicy For(string moduleId) => Modules.TryGetValue(moduleId, out var p) ? p : ModuleSpendingPolicy.None;
}

/// <summary>Whether a module may spend, and how much per request and in total while commitments are open.</summary>
public sealed record ModuleSpendingPolicy(bool AllowSpending, double? MaxPerRequest = null, double? MaxOutstanding = null)
{
    public static readonly ModuleSpendingPolicy None = new(false);
}

/// <summary>
/// Persisted strategic configuration of one game installation. Values here are the player's choices;
/// the director's own decisions are not configuration.
/// </summary>
public sealed record StrategyConfiguration
{
    public ControlMode Mode { get; init; } = ControlMode.Autonomous;
    public FocusId PrimaryFocus { get; init; } = FocusId.AutomaticProgression;
    public FocusId? SecondaryFocus { get; init; }
    public IReadOnlyDictionary<string, ModulePreference> Modules { get; init; } = new Dictionary<string, ModulePreference>();
    public BudgetPolicy Budget { get; init; } = new();
    /// <summary>Minimum time between automatic (rule-driven) focus changes. User actions are never delayed.</summary>
    public TimeSpan MinimumFocusDwell { get; init; } = TimeSpan.FromMinutes(5);
    /// <summary>Share of rooted RAM kept free for the player's own scripts, on top of the home headroom (0–0.9).</summary>
    public double NetworkReserveShare { get; init; }

    public ModulePreference Module(string id) => Modules.TryGetValue(id, out var p) ? p : new ModulePreference();
}

public enum DecisionKind
{
    ModeChanged,
    FocusChanged,
    HackingEmphasisChanged,
    ObjectiveActivated,
    ObjectiveCompleted,
    ObjectiveBlocked,
    ObjectiveUnblocked,
    ObjectiveFailed,
    ObjectiveCreated,
    ObjectiveCancelled,
    ModuleStateChanged,
    ModulePreferenceChanged,
    BudgetPolicyChanged,
    AutomationSuspended,
    AutomationResumed,
    ProgressionReset,
}

/// <summary>
/// A significant strategic decision, recorded with the structured facts behind it. <see cref="Summary"/>
/// and <see cref="Reasons"/> are generated from templates (<see cref="Explain"/>); no text generation service is used.
/// </summary>
public sealed record StrategicDecision(
    string Id,
    DateTimeOffset At,
    DecisionKind Kind,
    string Summary,
    IReadOnlyList<string> Reasons,
    IReadOnlyDictionary<string, string> Conditions,
    IReadOnlyList<string> Objectives,
    IReadOnlyList<string> Modules,
    IReadOnlyList<string> Limitations,
    string? Previous,
    string? Current);
