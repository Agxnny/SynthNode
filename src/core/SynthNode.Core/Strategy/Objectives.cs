using System.Globalization;

namespace SynthNode.Core.Strategy;

public enum ObjectiveType
{
    HackingLevel,
    Money,
    ExecutionRam,
    Program,
    FactionMembership,
    FactionReputation,
    Augmentation,
    /// <summary>Queue control entry: when reached, the control mode returns to Autonomous.</summary>
    ReturnToAutomatic,
}

/// <summary>How far SynthNode can pursue an objective type in this version.</summary>
public enum ObjectiveSupport
{
    /// <summary>An implemented module works towards it.</summary>
    Automated,
    /// <summary>Partly automated; the rest needs the player.</summary>
    Partial,
    /// <summary>Progress is measured from telemetry, but no module can achieve it.</summary>
    TrackedOnly,
    /// <summary>Neither measurable nor automated in this version.</summary>
    Unsupported,
    Control,
}

public enum ObjectiveState
{
    /// <summary>Queued behind another objective.</summary>
    Pending,
    Active,
    /// <summary>Cannot progress now; the blockers say why. It is not abandoned.</summary>
    Blocked,
    /// <summary>Set aside by the player; skipped by the queue until resumed.</summary>
    Suspended,
    Completed,
    Cancelled,
    /// <summary>Permanently invalid (for example a stored objective this version cannot interpret).</summary>
    Failed,
}

public enum ObjectiveOrigin { Player, Automatic }

public sealed record ObjectiveTypeInfo(ObjectiveType Type, string Name, ObjectiveSupport Support, FocusId SupportingFocus, IReadOnlyList<string> RequiredCapabilities, string Note, string TargetLabel);

/// <summary>A measurable strategic outcome, associated with one game installation.</summary>
public sealed record Objective
{
    public required string Id { get; init; }
    public required string GameInstallId { get; init; }
    public required ObjectiveType Type { get; init; }
    public double? TargetValue { get; init; }
    public string? TargetName { get; init; }
    public required string Description { get; init; }
    /// <summary>Queue position for player objectives (lower runs first).</summary>
    public int Position { get; init; }
    public ObjectiveOrigin Origin { get; init; } = ObjectiveOrigin.Player;
    public ObjectiveState State { get; init; } = ObjectiveState.Pending;
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    /// <summary>BitNode when the objective was created (progression context); 0 when unknown.</summary>
    public int BitNode { get; init; }
    /// <summary>Money set aside for this objective; automated spending cannot use it.</summary>
    public double Reserve { get; init; }
    public double Progress { get; init; }
    public string? CurrentText { get; init; }
    public IReadOnlyList<string> Blockers { get; init; } = [];
    public string? Note { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsTerminal => State is ObjectiveState.Completed or ObjectiveState.Cancelled or ObjectiveState.Failed;
    [System.Text.Json.Serialization.JsonIgnore]
    public ObjectiveTypeInfo Info => ObjectiveCatalog.Get(Type);
}

/// <summary>
/// Result of evaluating one objective. <see cref="Blocked"/> means it cannot progress now (a missing module,
/// a manual step or an unsupported type); waiting for telemetry is not blocked.
/// </summary>
public sealed record ObjectiveEvaluation(double Progress, string CurrentText, bool Complete, IReadOnlyList<string> Blockers, bool Measurable, bool Blocked);

/// <summary>Facts an objective is evaluated against. Telemetry must be fresh for completion to count as verified.</summary>
public sealed record ObjectiveFacts
{
    public GameState? Game { get; init; }
    public bool TelemetryFresh { get; init; }
    public NetworkSnapshot? Network { get; init; }
    public IReadOnlyList<ModuleReport> Modules { get; init; } = [];
    public int RootCandidates { get; init; }
}

public static class ObjectiveCatalog
{
    public static readonly IReadOnlyList<ObjectiveTypeInfo> All =
    [
        new(ObjectiveType.HackingLevel, "Reach hacking level", ObjectiveSupport.Automated, FocusId.HackingExperience, ["hacking.basic"],
            "Basic hacking prioritises experience.", "level"),
        new(ObjectiveType.Money, "Accumulate money", ObjectiveSupport.Automated, FocusId.MoneyGeneration, ["hacking.basic"],
            "Basic hacking prioritises money.", "amount ($)"),
        new(ObjectiveType.ExecutionRam, "Reach execution RAM", ObjectiveSupport.Partial, FocusId.InfrastructureExpansion, ["hacking.root"],
            "Rooting reachable servers is automated; buying servers and home upgrades are not.", "GB on rooted servers"),
        new(ObjectiveType.Program, "Acquire program", ObjectiveSupport.TrackedOnly, FocusId.MoneyGeneration, [],
            "Tracked only: buy or create the program in game. SynthNode prioritises money meanwhile.", "program name"),
        new(ObjectiveType.FactionMembership, "Join faction", ObjectiveSupport.TrackedOnly, FocusId.BalancedProgression, [],
            "Tracked only: faction invitations and joining are not automated.", "faction name"),
        new(ObjectiveType.FactionReputation, "Reach faction reputation", ObjectiveSupport.Unsupported, FocusId.BalancedProgression, ["game.singularity"],
            "Unsupported: reputation is not observed by this version (it needs the Singularity API).", "faction name and reputation"),
        new(ObjectiveType.Augmentation, "Acquire augmentation", ObjectiveSupport.Unsupported, FocusId.MoneyGeneration, ["game.singularity"],
            "Unsupported: owned augmentations are not observed by this version (it needs the Singularity API).", "augmentation name"),
        new(ObjectiveType.ReturnToAutomatic, "Return to automatic progression", ObjectiveSupport.Control, FocusId.AutomaticProgression, [],
            "When reached, the control mode changes to Autonomous.", ""),
    ];

    public static ObjectiveTypeInfo Get(ObjectiveType t) => All.First(x => x.Type == t);

    /// <summary>Validate player input and build an objective. Returns an error message for invalid input.</summary>
    public static (Objective? Objective, string? Error) Create(ObjectiveType type, double? value, string? name, string gameInstallId,
        int bitNode, DateTimeOffset now, ObjectiveOrigin origin = ObjectiveOrigin.Player, double reserve = 0, int position = 0)
    {
        name = name?.Trim();
        if (reserve < 0 || reserve > 1e30 || double.IsNaN(reserve)) return (null, "The reserve must be a non-negative amount.");
        string? error = type switch
        {
            ObjectiveType.HackingLevel when value is not { } v || v < 1 || v > 100_000 || Math.Abs(v - Math.Round(v)) > 1e-9 => "Enter a whole hacking level between 1 and 100000.",
            ObjectiveType.Money when value is not { } v || !(v > 0) || v > 1e30 => "Enter an amount of money above 0.",
            ObjectiveType.ExecutionRam when value is not { } v || !(v > 0) || v > 1e9 => "Enter an amount of RAM in GB above 0.",
            ObjectiveType.Program when name is null || !Programs.Observable.Contains(name, StringComparer.Ordinal) => $"Choose one of: {string.Join(", ", Programs.Observable)}.",
            ObjectiveType.FactionMembership or ObjectiveType.Augmentation when !ValidName(name) => "Enter a name (1–64 printable characters).",
            ObjectiveType.FactionReputation when !ValidName(name) || value is not { } v || !(v > 0) || v > 1e30 => "Enter a faction name and a reputation above 0.",
            _ => null,
        };
        if (error is not null) return (null, error);
        var o = new Objective
        {
            Id = Guid.NewGuid().ToString("n"),
            GameInstallId = gameInstallId,
            Type = type,
            TargetValue = type is ObjectiveType.HackingLevel or ObjectiveType.Money or ObjectiveType.ExecutionRam or ObjectiveType.FactionReputation ? value : null,
            TargetName = type is ObjectiveType.Program or ObjectiveType.FactionMembership or ObjectiveType.FactionReputation or ObjectiveType.Augmentation ? name : null,
            Description = "",
            Origin = origin,
            CreatedAt = now,
            UpdatedAt = now,
            BitNode = bitNode,
            Reserve = reserve,
            Position = position,
        };
        return (o with { Description = Describe(o) }, null);
    }

    private static bool ValidName(string? s) => s is { Length: >= 1 and <= 64 } && s.All(c => !char.IsControl(c));

    public static string Describe(Objective o) => o.Type switch
    {
        ObjectiveType.HackingLevel => $"Reach hacking level {o.TargetValue:0}",
        ObjectiveType.Money => $"Accumulate {Fmt.Money(o.TargetValue)}",
        ObjectiveType.ExecutionRam => $"Reach {Fmt.Gb(o.TargetValue ?? 0)} of execution RAM",
        ObjectiveType.Program => $"Acquire {o.TargetName}",
        ObjectiveType.FactionMembership => $"Join {o.TargetName}",
        ObjectiveType.FactionReputation => $"Reach {o.TargetValue:0} reputation with {o.TargetName}",
        ObjectiveType.Augmentation => $"Acquire augmentation {o.TargetName}",
        ObjectiveType.ReturnToAutomatic => "Return to automatic progression",
        _ => o.Type.ToString(),
    };

    /// <summary>Evaluate progress and completion against legitimate game telemetry only.</summary>
    public static ObjectiveEvaluation Evaluate(Objective o, ObjectiveFacts f)
    {
        var info = o.Info;
        if (info.Support == ObjectiveSupport.Unsupported)
            return new(0, "not observable", false, [info.Note], false, true);
        if (info.Support == ObjectiveSupport.Control)
            return new(0, "", false, [], true, false);
        if (f.Game is null)
            return new(o.Progress, o.CurrentText ?? "waiting for telemetry", false, ["Waiting for game telemetry."], true, false);

        var g = f.Game;
        var hacking = f.Modules.FirstOrDefault(m => m.Id == ModuleIds.Hacking);
        var root = f.Modules.FirstOrDefault(m => m.Id == ModuleIds.Root);
        var blockers = new List<string>();
        double progress;
        string current;
        bool complete;
        switch (o.Type)
        {
            case ObjectiveType.HackingLevel:
                var target = o.TargetValue ?? 1;
                complete = g.Player.Hacking >= target;
                progress = Ratio(g.Player.Hacking, target);
                current = $"level {g.Player.Hacking} of {target:0}";
                if (!complete) AddModuleBlocker(hacking, blockers, "your hacking level only rises from your own activity");
                break;
            case ObjectiveType.Money:
                complete = g.Player.Money >= (o.TargetValue ?? 0);
                progress = Ratio(g.Player.Money, o.TargetValue ?? 1);
                current = $"{Fmt.Money(g.Player.Money)} of {Fmt.Money(o.TargetValue)}";
                if (!complete) AddModuleBlocker(hacking, blockers, "money only changes from your own activity");
                break;
            case ObjectiveType.ExecutionRam:
                var ram = f.Network?.Hosts.Where(h => h.Rooted).Sum(h => h.MaxRam) ?? 0;
                complete = f.Network is not null && ram >= (o.TargetValue ?? 0);
                progress = Ratio(ram, o.TargetValue ?? 1);
                current = f.Network is null ? "waiting for the network probe" : $"{Fmt.Gb(ram)} of {Fmt.Gb(o.TargetValue ?? 0)}";
                if (!complete && f.Network is not null)
                {
                    if (f.RootCandidates == 0 || root is { CanContribute: false })
                        blockers.Add(root is { CanContribute: false }
                            ? $"Root management cannot contribute ({root.Summary}). Buying servers and home upgrades are not automated."
                            : $"No more servers can be rooted with your {Programs.OpenerCount(g.Programs)} port opener(s). Buying servers, upgrading home and buying port openers are not automated; do them in game and progress is detected.");
                }
                break;
            case ObjectiveType.Program:
                complete = o.TargetName is not null && g.Programs.Contains(o.TargetName);
                progress = complete ? 1 : 0;
                current = complete ? "owned" : "not owned";
                if (!complete)
                {
                    var price = o.TargetName is not null && Programs.DarkwebPrice.TryGetValue(o.TargetName, out var p) ? p : (double?)null;
                    blockers.Add("SynthNode does not buy or create programs. " + (price is { } pr
                        ? $"Buy it in game from the darkweb for {Fmt.Money(pr)} (needs the TOR router, {Fmt.Money(Programs.TorRouterPrice)}) or create it; ownership is detected automatically."
                        : "Obtain it in game; ownership is detected automatically."));
                }
                break;
            case ObjectiveType.FactionMembership:
                complete = o.TargetName is not null && g.Player.JoinedFactions.Contains(o.TargetName, StringComparer.OrdinalIgnoreCase);
                progress = complete ? 1 : 0;
                current = complete ? "joined" : "not joined";
                if (!complete) blockers.Add("Faction invitations and joining are not automated. Join it in game; membership is detected automatically.");
                break;
            default:
                return new(0, "not observable", false, [info.Note], false, true);
        }
        var blocked = !complete && blockers.Count > 0;
        if (complete && !f.TelemetryFresh)
        {
            // Completion must be verified with fresh telemetry.
            complete = false;
            blockers.Add("Waiting for fresh telemetry to verify completion.");
        }
        return new(Math.Clamp(progress, 0, 1), current, complete, blockers, true, blocked);
    }

    private static void AddModuleBlocker(ModuleReport? m, List<string> blockers, string consequence)
    {
        if (m is null) return;
        if (m.Lifecycle is ModuleLifecycle.Disabled or ModuleLifecycle.Locked or ModuleLifecycle.Failed or ModuleLifecycle.Unsupported)
            blockers.Add($"{m.Name} cannot contribute ({m.Summary}); {consequence}.");
    }

    private static double Ratio(double v, double target) => target <= 0 ? 1 : v / target;
}

/// <summary>Formatting shared by explanations (invariant culture, game-style suffixes).</summary>
public static class Fmt
{
    public static string Money(double? v)
    {
        if (v is null) return "—";
        var x = v.Value;
        var abs = Math.Abs(x);
        string[] units = ["", "k", "m", "b", "t", "q"];
        var i = 0;
        while (abs >= 1000 && i < units.Length - 1) { abs /= 1000; x /= 1000; i++; }
        return "$" + x.ToString(i == 0 ? "0.##" : "0.##", CultureInfo.InvariantCulture) + units[i];
    }

    public static string Gb(double v) => v.ToString(v >= 100 ? "0" : "0.##", CultureInfo.InvariantCulture) + " GB";

    public static string Pct(double fraction) => (100 * fraction).ToString("0", CultureInfo.InvariantCulture) + "%";

    public static string Duration(TimeSpan t) =>
        t.TotalSeconds < 90 ? $"{t.TotalSeconds:0} s" : t.TotalMinutes < 90 ? $"{t.TotalMinutes:0} min" : $"{t.TotalHours:0.#} h";
}
