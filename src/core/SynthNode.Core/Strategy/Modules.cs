namespace SynthNode.Core.Strategy;

public static class ModuleIds
{
    public const string Network = "network";
    public const string Root = "root";
    public const string Hacking = "hacking";
}

/// <summary>Module lifecycle. "Active" does not imply a persistent in-game agent.</summary>
public enum ModuleLifecycle
{
    /// <summary>The connected game version or platform cannot support the module.</summary>
    Unsupported,
    /// <summary>The game has not unlocked what the module needs (programs, level, BitNode).</summary>
    Locked,
    /// <summary>Switched off by the player.</summary>
    Disabled,
    WaitingForDependencies,
    WaitingForResources,
    /// <summary>Ready; automation is not running.</summary>
    Eligible,
    Starting,
    Active,
    /// <summary>Paused by the player, or the runtime is disconnected.</summary>
    Suspended,
    Failed,
}

public enum ModuleHealth { Unknown, Healthy, Degraded, Failed }

/// <summary>Static description of a module: what it does, what it needs, which focuses it serves.</summary>
public sealed record ModuleDescriptor(
    string Id,
    string Name,
    string Functionality,
    IReadOnlyList<string> RequiredCapabilities,
    IReadOnlyList<string> Dependencies,
    string ResourceRequirements,
    IReadOnlyList<FocusId> Focuses,
    bool Required,
    bool UsesWorkerPool,
    bool Spends);

/// <summary>A module's current participation in strategic coordination.</summary>
public sealed record ModuleReport(
    string Id,
    string Name,
    ModuleLifecycle Lifecycle,
    ModuleHealth Health,
    bool Enabled,
    ModulePriority Priority,
    string Summary,
    IReadOnlyList<string> Blocking,
    ModuleDescriptor Descriptor,
    string Contribution = "")
{
    /// <summary>Implemented, enabled and not blocked by the game: it can serve a focus once automation runs.</summary>
    public bool CanContribute => Lifecycle is not (ModuleLifecycle.Unsupported or ModuleLifecycle.Locked or ModuleLifecycle.Disabled or ModuleLifecycle.Failed);
}

/// <summary>Observed facts the coordinator evaluates modules against. Built by the desktop service from game telemetry.</summary>
public sealed record ModuleFacts
{
    public OperationalState State { get; init; }
    public bool TelemetryAvailable { get; init; }
    public bool NetworkObserved { get; init; }
    public IReadOnlySet<string> Programs { get; init; } = new HashSet<string>();
    public IReadOnlyList<CapabilityView> Capabilities { get; init; } = [];
    public int HackingWorkerThreads { get; init; }
    public bool RootJobRunning { get; init; }
    public int RootCandidates { get; init; }
    public int PortLockedServers { get; init; }
    public double FreeWorkerRam { get; init; }
    public double MinWorkerRam { get; init; } = 1.75;
    /// <summary>Rooted hosts that cannot take workers until SynthNode's worker files are copied and verified there.</summary>
    public int HostsAwaitingWorkerFiles { get; init; }
    /// <summary>The game's Remote API is connected (needed to copy worker files).</summary>
    public bool RemoteApiConnected { get; init; } = true;
    /// <summary>Consecutive refused or failed operations per module id (reset by a success).</summary>
    public IReadOnlyDictionary<string, int> ConsecutiveFailures { get; init; } = new Dictionary<string, int>();
}

/// <summary>
/// Common coordination mechanism for automation modules. Each module is described once; its lifecycle
/// is derived from observed facts and the player's preferences. Future modules add a descriptor and an
/// evaluation rule here and receive the director's <see cref="StrategicDirective"/>; they do not make
/// global strategic decisions themselves.
/// </summary>
public static class ModuleCoordinator
{
    public const int FailureThreshold = 5;

    public static readonly IReadOnlyList<ModuleDescriptor> Descriptors =
    [
        new(ModuleIds.Network, "Network discovery", "Discovers reachable servers, their RAM, money, security and processes.",
            ["runtime.kernel"], [], "temporary probe, 3.00 GB, on the control reserve",
            Enum.GetValues<FocusId>(), Required: true, UsesWorkerPool: false, Spends: false),
        new(ModuleIds.Root, "Root management", "Opens ports with owned programs and runs NUKE on reachable servers.",
            ["program.nuke"], [ModuleIds.Network], "temporary agent, 2.00 GB, on the control reserve",
            [FocusId.AutomaticProgression, FocusId.InfrastructureExpansion, FocusId.MoneyGeneration, FocusId.HackingExperience, FocusId.BalancedProgression, FocusId.CustomObjectives],
            Required: false, UsesWorkerPool: false, Spends: false),
        new(ModuleIds.Hacking, "Basic hacking", "Weakens, grows and hacks targets with finite workers for money or hacking experience.",
            ["hacking.basic"], [ModuleIds.Network], "workers, 1.70–1.75 GB per thread, from the worker pool",
            [FocusId.AutomaticProgression, FocusId.MoneyGeneration, FocusId.HackingExperience, FocusId.BalancedProgression, FocusId.InfrastructureExpansion, FocusId.CustomObjectives],
            Required: false, UsesWorkerPool: true, Spends: false),
    ];

    public static ModuleDescriptor Descriptor(string id) => Descriptors.First(d => d.Id == id);

    public static IReadOnlyList<ModuleReport> Evaluate(ModuleFacts f, StrategyConfiguration config) =>
        Descriptors.Select(d => EvaluateOne(d, f, config.Module(d.Id), config.Module(ModuleIds.Root).Enabled)).ToList();

    private static ModuleReport EvaluateOne(ModuleDescriptor d, ModuleFacts f, ModulePreference pref, bool rootEnabled)
    {
        var enabled = d.Required || pref.Enabled;
        var failures = f.ConsecutiveFailures.GetValueOrDefault(d.Id);
        var blocking = new List<string>();
        ModuleLifecycle state;
        string summary;

        if (!enabled)
        {
            state = ModuleLifecycle.Disabled;
            summary = "disabled by you; SynthNode will not start it";
            blocking.Add("Disabled in your module settings; SynthNode will not enable it.");
        }
        else if (f.State == OperationalState.Disconnected)
        {
            state = ModuleLifecycle.Suspended;
            summary = "runtime disconnected; the runtime stopped all SynthNode work";
            blocking.Add("The runtime is not connected.");
        }
        else if (d.Id == ModuleIds.Network)
        {
            (state, summary) = f.State == OperationalState.Reconciling ? (ModuleLifecycle.Starting, "reconciling game state")
                : f.NetworkObserved ? (ModuleLifecycle.Active, "network observed by temporary probes")
                : (ModuleLifecycle.Starting, "waiting for the first network snapshot");
        }
        else if (!f.TelemetryAvailable || !f.NetworkObserved)
        {
            state = ModuleLifecycle.WaitingForDependencies;
            summary = "waiting for game telemetry (state and network probes)";
            blocking.Add("No game telemetry yet.");
        }
        else if (failures >= FailureThreshold)
        {
            state = ModuleLifecycle.Failed;
            summary = $"{failures} consecutive operations were refused or failed; it retries after the next successful network snapshot";
            blocking.Add(summary);
        }
        else if (d.Id == ModuleIds.Root)
            (state, summary) = Root(f, blocking);
        else
            (state, summary) = Hacking(f, blocking, rootEnabled);

        var health = state == ModuleLifecycle.Failed ? ModuleHealth.Failed
            : f.State == OperationalState.Disconnected ? ModuleHealth.Unknown
            : failures > 0 ? ModuleHealth.Degraded : ModuleHealth.Healthy;
        return new ModuleReport(d.Id, d.Name, state, health, enabled, pref.Priority, summary, blocking, d);
    }

    private static (ModuleLifecycle, string) Root(ModuleFacts f, List<string> blocking)
    {
        if (!f.Programs.Contains(Programs.Nuke))
        {
            blocking.Add("NUKE.exe is not owned.");
            return (ModuleLifecycle.Locked, "NUKE.exe is not owned");
        }
        if (Idle(f.State) is { } idle) return idle;
        if (f.RootJobRunning) return (ModuleLifecycle.Active, "rooting servers now");
        if (f.RootCandidates > 0) return (ModuleLifecycle.Starting, $"{f.RootCandidates} server(s) can be rooted now");
        var openers = Programs.OpenerCount(f.Programs);
        if (f.PortLockedServers > 0) blocking.Add($"{f.PortLockedServers} server(s) need more port openers than the {openers} you own.");
        return (ModuleLifecycle.Active, f.PortLockedServers > 0
            ? $"all servers reachable with {openers} port opener(s) are rooted; {f.PortLockedServers} need more openers"
            : "every reachable server is rooted");
    }

    private static (ModuleLifecycle, string) Hacking(ModuleFacts f, List<string> blocking, bool rootEnabled)
    {
        var cap = f.Capabilities.FirstOrDefault(c => c.Id == "hacking.basic");
        if (cap is { Status: CapabilityStatus.MissingPrerequisite } && f.HackingWorkerThreads == 0)
        {
            // Not a game lock when root management can provide a target with the programs already owned.
            if (rootEnabled && f.RootCandidates > 0)
            {
                blocking.Add($"No rooted target within hacking level yet; root management can root {f.RootCandidates} server(s) when automation runs.");
                return (ModuleLifecycle.WaitingForDependencies, "waiting for root management to provide a target");
            }
            blocking.Add(Capital(cap.Detail) + ".");
            return (ModuleLifecycle.Locked, cap.Detail);
        }
        if (Idle(f.State) is { } idle) return idle;
        if (f.HackingWorkerThreads > 0) return (ModuleLifecycle.Active, $"{f.HackingWorkerThreads} worker thread(s) running");
        if (f.FreeWorkerRam < f.MinWorkerRam)
        {
            blocking.Add($"Only {f.FreeWorkerRam:0.##} GB of worker RAM is free; a worker needs {f.MinWorkerRam:0.##} GB.");
            if (f.HostsAwaitingWorkerFiles > 0)
                blocking.Add(f.RemoteApiConnected
                    ? $"{f.HostsAwaitingWorkerFiles} rooted host(s) are waiting for worker files to be copied and verified."
                    : $"{f.HostsAwaitingWorkerFiles} rooted host(s) need worker files, which are copied through the game's Remote API. Connect it in the game (Options › Remote API › Connect).");
            return (ModuleLifecycle.WaitingForResources, "no free execution RAM for workers");
        }
        return (ModuleLifecycle.Starting, "planning the first operations");
    }

    private static (ModuleLifecycle, string)? Idle(OperationalState s) => s switch
    {
        OperationalState.Paused => (ModuleLifecycle.Suspended, "automation paused; running workers finish"),
        OperationalState.Stopped => (ModuleLifecycle.Eligible, "ready; automation is not running"),
        OperationalState.Reconciling => (ModuleLifecycle.WaitingForDependencies, "reconciling game state"),
        _ => null,
    };

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
