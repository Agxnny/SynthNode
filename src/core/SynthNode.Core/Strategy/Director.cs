using System.Globalization;

namespace SynthNode.Core.Strategy;

/// <summary>Everything the director looks at in one evaluation. Built by the desktop service from game telemetry.</summary>
public sealed record StrategyInputs
{
    public required DateTimeOffset Now { get; init; }
    public OperationalState State { get; init; }
    public GameState? Game { get; init; }
    /// <summary>The player-state telemetry is recent enough to verify objective completion.</summary>
    public bool TelemetryFresh { get; init; }
    public NetworkSnapshot? Network { get; init; }
    public IReadOnlyList<CapabilityView> Capabilities { get; init; } = [];
    public ModuleFacts ModuleFacts { get; init; } = new();
    /// <summary>Host capacities for workers (control reserve already removed), from the resource ledger.</summary>
    public IReadOnlyList<HostCapacity> WorkerCapacity { get; init; } = [];
    public double ControlReserve { get; init; }
    /// <summary>RAM held by running hacking workers, by purpose (from the resource ledger).</summary>
    public IReadOnlyDictionary<HackPurpose, double> HackingUsage { get; init; } = new Dictionary<HackPurpose, double>();
    public double? IncomePerSec { get; init; }
    public double? ExperiencePerSec { get; init; }
    public IReadOnlyList<string> MoneyTargets { get; init; } = [];
    public string? ExperienceTarget { get; init; }
}

/// <summary>What the director tells the modules: emphasis, enablement, RAM grants and the money picture.</summary>
public sealed record StrategicDirective(
    HackingProfile Profile,
    HackingDirective Hacking,
    IReadOnlySet<string> EnabledModules,
    ResourcePlan Resources,
    BudgetView Budget,
    long Epoch)
{
    public bool IsEnabled(string moduleId) => EnabledModules.Contains(moduleId);
}

/// <summary>The current strategic picture shown in the desktop.</summary>
public sealed record StrategyAssessment
{
    public ControlMode Mode { get; init; }
    public FocusId PrimaryFocus { get; init; }
    public FocusId? SecondaryFocus { get; init; }
    public FocusId EffectiveFocus { get; init; }
    public HackingProfile Profile { get; init; } = HackingProfile.Default;
    public string Direction { get; init; } = "";
    public IReadOnlyList<string> Reasons { get; init; } = [];
    public Objective? CurrentObjective { get; init; }
    public IReadOnlyList<Objective> Objectives { get; init; } = [];
    public IReadOnlyList<ModuleReport> Modules { get; init; } = [];
    public IReadOnlyList<FocusStatus> Focuses { get; init; } = [];
    public IReadOnlyList<Insight> Insights { get; init; } = [];
    public IReadOnlyList<string> Measurements { get; init; } = [];
    public string? PendingChange { get; init; }
    public DateTimeOffset? LastChangeAt { get; init; }
    public required StrategicDirective Directive { get; init; }
    public bool HasTelemetry { get; init; }
}

/// <summary>
/// The strategic coordination layer for one game installation: Strategic Director, Focus Manager,
/// Objective Manager, Module Coordinator, Budget Manager and Resource Coordinator responsibilities in one
/// deterministic, rule-based engine. It has no I/O: the desktop service supplies observations, persists
/// what changed (<see cref="TakeDecisions"/>, <see cref="TakeDirtyObjectives"/>) and passes the
/// <see cref="StrategicDirective"/> to the modules. It never executes game actions.
/// </summary>
public sealed class StrategyEngine
{
    /// <summary>A rule-driven focus change must hold this long before it is applied.</summary>
    public static readonly TimeSpan ConfirmationWindow = TimeSpan.FromSeconds(30);
    /// <summary>A module state must persist this long before the change is recorded as a decision.</summary>
    public static readonly TimeSpan ModuleDebounce = TimeSpan.FromSeconds(30);
    public const int MaxAutomaticHistory = 20;

    private readonly List<Objective> _objectives;
    private readonly List<StrategicDecision> _newDecisions = [];
    private readonly HashSet<string> _dirty = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (ModuleLifecycle Logged, ModuleLifecycle Seen, DateTimeOffset Since)> _moduleMemo = new(StringComparer.Ordinal);
    private readonly BudgetManager _budget = new();

    private Candidate? _current;
    private (FocusId Focus, DateTimeOffset Since)? _pending;
    private DateTimeOffset? _lastChange;
    private string? _forceReason;
    private string? _lastProgramsSignature;
    private bool? _lastHackingUsable;
    private string? _lastHeadId;
    private bool _suspendedLogged;
    private int _lastBitNode;
    private long _decisionSeq;

    public StrategyEngine(string gameInstallId, StrategyConfiguration config, IEnumerable<Objective> objectives, IEnumerable<StrategicDecision>? recentDecisions = null)
    {
        GameInstallId = gameInstallId;
        Config = config;
        _objectives = objectives.Where(o => o.GameInstallId == gameInstallId).ToList();
        _budget.Policy = config.Budget;
        if (recentDecisions?.FirstOrDefault(d => d.Kind == DecisionKind.FocusChanged) is { } last) _lastChange = last.At;
        Current = Initial();
        _forceReason = "SynthNode Desktop started";
    }

    public string GameInstallId { get; }
    public StrategyConfiguration Config { get; private set; }
    public StrategyAssessment Current { get; private set; }
    public BudgetManager Budget => _budget;
    public long Epoch { get; private set; }

    public IReadOnlyList<Objective> Objectives => _objectives.OrderBy(o => o.Origin).ThenBy(o => o.Position).ThenBy(o => o.CreatedAt).ToList();

    public IReadOnlyList<StrategicDecision> TakeDecisions()
    {
        var d = _newDecisions.ToList();
        _newDecisions.Clear();
        return d;
    }

    public (IReadOnlyList<Objective> Changed, IReadOnlyList<string> Deleted) TakeDirtyObjectives()
    {
        var changed = _objectives.Where(o => _dirty.Contains(o.Id)).ToList();
        var deleted = _deleted.ToList();
        _dirty.Clear();
        _deleted.Clear();
        return (changed, deleted);
    }

    private StrategyAssessment Initial() => new()
    {
        Mode = Config.Mode,
        PrimaryFocus = Config.PrimaryFocus,
        SecondaryFocus = Config.SecondaryFocus,
        EffectiveFocus = Config.PrimaryFocus,
        Direction = "Waiting for game telemetry",
        Objectives = Objectives,
        Directive = new StrategicDirective(HackingProfile.Default, HackingDirective.MoneyOnly,
            ModuleCoordinator.Descriptors.Where(d => d.Required || Config.Module(d.Id).Enabled).Select(d => d.Id).ToHashSet(), ResourcePlan.Empty, _budget.View(), Epoch),
    };

    // ================================================================== player commands

    public (bool Ok, string Message) SetMode(ControlMode mode, DateTimeOffset now)
    {
        if (mode == Config.Mode) return (true, $"Already in {mode} mode.");
        var previous = Config.Mode;
        Config = Config with { Mode = mode };
        Epoch++;
        _pending = null;
        // Directed mode with automatic progression keeps rule-based direction, so its automatic objective stays valid.
        var keepsRules = mode == ControlMode.Autonomous || (mode == ControlMode.Directed && Config.PrimaryFocus == FocusId.AutomaticProgression);
        if (!keepsRules) CancelAutomatic(now, $"control mode changed to {mode}");
        Record(now, DecisionKind.ModeChanged, Explain.ModeChanged(previous, mode), [Explain.ModeMeaning(mode), "Module enablement and priorities are unchanged; workers already running finish their current operation."],
            previous: previous.ToString(), current: mode.ToString(), modules: [ModuleIds.Hacking]);
        Force("control mode changed by you");
        return (true, $"Control mode set to {mode}.");
    }

    public (bool Ok, string Message) SetFocus(FocusId primary, FocusId? secondary, DateTimeOffset now)
    {
        if (Config.Mode == ControlMode.Autonomous)
            return (false, "In Autonomous mode SynthNode chooses the focus. Switch to Directed or Manual to choose one.");
        var statuses = Current.Focuses.Count > 0 ? Current.Focuses : FocusCatalog.Evaluate([], []);
        var p = statuses.First(f => f.Id == primary);
        if (!p.Selectable && !(Current.Focuses.Count == 0 && FocusCatalog.Get(primary).Implemented))
            return (false, $"{p.Name} cannot be selected: {p.Detail}");
        if (Config.Mode == ControlMode.Manual && FocusCatalog.MoneyShare(primary) is null)
            return (false, "Manual mode needs a fixed emphasis: choose money, experience, balanced or infrastructure.");
        if (secondary is { } s)
        {
            if (s == primary) return (false, "Choose a secondary priority different from the primary focus.");
            if (FocusCatalog.MoneyShare(s) is null) return (false, $"{FocusCatalog.Name(s)} cannot be a secondary priority; choose money, experience, balanced or infrastructure.");
        }
        if (primary == Config.PrimaryFocus && secondary == Config.SecondaryFocus) return (true, "Unchanged.");
        Config = Config with { PrimaryFocus = primary, SecondaryFocus = secondary };
        _pending = null;
        Force("focus selected by you");
        return (true, $"Focus set to {FocusCatalog.Name(primary)}" + (secondary is { } s2 ? $" with {FocusCatalog.Name(s2)} as secondary priority." : "."));
    }

    public (bool Ok, string Message, Objective? Objective) AddObjective(ObjectiveType type, double? value, string? name, double reserve, int bitNode, DateTimeOffset now)
    {
        var position = _objectives.Where(o => o.Origin == ObjectiveOrigin.Player).Select(o => o.Position).DefaultIfEmpty(0).Max() + 1;
        var (o, error) = ObjectiveCatalog.Create(type, value, name, GameInstallId, bitNode, now, ObjectiveOrigin.Player, reserve, position);
        if (o is null) return (false, error!, null);
        _objectives.Add(o);
        _dirty.Add(o.Id);
        var info = o.Info;
        Record(now, DecisionKind.ObjectiveCreated, $"Objective added: {o.Description}.",
            [info.Support switch
            {
                ObjectiveSupport.Automated => $"Supported by {ModuleCoordinator.Descriptor(ModuleIds.Hacking).Name}. {info.Note}",
                ObjectiveSupport.Partial => "Partly automated. " + info.Note,
                ObjectiveSupport.TrackedOnly => info.Note,
                ObjectiveSupport.Unsupported => info.Note,
                _ => info.Note,
            }], objectives: [o.Description]);
        Force("objective queue changed");
        return (true, $"Added: {o.Description}.", o);
    }

    public (bool Ok, string Message) MoveObjective(string id, int delta)
    {
        var queue = _objectives.Where(o => o.Origin == ObjectiveOrigin.Player && !o.IsTerminal).OrderBy(o => o.Position).ToList();
        var i = queue.FindIndex(o => o.Id == id);
        if (i < 0) return (false, "Only queued objectives can be moved.");
        var j = Math.Clamp(i + delta, 0, queue.Count - 1);
        if (i == j) return (true, "Unchanged.");
        var item = queue[i];
        queue.RemoveAt(i);
        queue.Insert(j, item);
        for (var k = 0; k < queue.Count; k++) Replace(queue[k] with { Position = k + 1 });
        Force("objective queue reordered");
        return (true, "Queue reordered.");
    }

    public (bool Ok, string Message) SuspendObjective(string id, DateTimeOffset now) => Transition(id, now, o => !o.IsTerminal && o.State != ObjectiveState.Suspended,
        o => o with { State = ObjectiveState.Suspended, Note = "suspended by you" }, "Suspended");

    public (bool Ok, string Message) ResumeObjective(string id, DateTimeOffset now) => Transition(id, now, o => o.State == ObjectiveState.Suspended,
        o => o with { State = ObjectiveState.Pending, Note = null }, "Resumed");

    public (bool Ok, string Message) CancelObjective(string id, DateTimeOffset now)
    {
        var r = Transition(id, now, o => !o.IsTerminal, o => o with { State = ObjectiveState.Cancelled, Note = "cancelled by you" }, "Cancelled");
        if (r.Ok && Find(id) is { } o) Record(now, DecisionKind.ObjectiveCancelled, $"Objective cancelled: {o.Description}.", ["Cancelled by you."], objectives: [o.Description]);
        return r;
    }

    public (bool Ok, string Message) RemoveObjective(string id)
    {
        var o = Find(id);
        if (o is null) return (false, "Unknown objective.");
        _objectives.Remove(o);
        _dirty.Remove(id);
        _deleted.Add(id);
        Force("objective removed");
        return (true, $"Removed: {o.Description}.");
    }

    public (bool Ok, string Message) SetModulePreference(string moduleId, bool? enabled, ModulePriority? priority, DateTimeOffset now)
    {
        var d = ModuleCoordinator.Descriptors.FirstOrDefault(x => x.Id == moduleId);
        if (d is null) return (false, "Unknown module.");
        if (d.Required && enabled == false) return (false, $"{d.Name} is required: every decision depends on its observations.");
        var old = Config.Module(moduleId);
        var pref = old with { Enabled = enabled ?? old.Enabled, Priority = priority ?? old.Priority };
        if (pref == old) return (true, "Unchanged.");
        var modules = new Dictionary<string, ModulePreference>(Config.Modules) { [moduleId] = pref };
        Config = Config with { Modules = modules };
        var what = enabled is { } e && e != old.Enabled ? (e ? "enabled" : "disabled") : $"priority set to {pref.Priority}";
        Record(now, DecisionKind.ModulePreferenceChanged, $"{d.Name} {what} by you.",
            [enabled == false ? "SynthNode starts no new work for this module; running workers finish their current operation." : "Applied from the next planning cycle."],
            modules: [d.Name], previous: Describe(old), current: Describe(pref));
        Force("module preferences changed");
        return (true, $"{d.Name} {what}.");
    }

    public (bool Ok, string Message) SetBudgetPolicy(double minimumReserve, bool allowSpending, DateTimeOffset now)
    {
        if (!(minimumReserve >= 0) || minimumReserve > 1e30) return (false, "The minimum cash reserve must be a non-negative amount.");
        var old = Config.Budget;
        var policy = old with { MinimumReserve = minimumReserve, AllowAutomatedSpending = allowSpending };
        if (policy.MinimumReserve == old.MinimumReserve && policy.AllowAutomatedSpending == old.AllowAutomatedSpending) return (true, "Unchanged.");
        Config = Config with { Budget = policy };
        _budget.Policy = policy;
        Record(now, DecisionKind.BudgetPolicyChanged, $"Financial policy changed: minimum reserve {Fmt.Money(minimumReserve)}, automated spending {(allowSpending ? "allowed" : "off")}.",
            ["No module in this version spends money; the policy applies to future spending modules."],
            previous: $"reserve {Fmt.Money(old.MinimumReserve)}, spending {(old.AllowAutomatedSpending ? "allowed" : "off")}",
            current: $"reserve {Fmt.Money(minimumReserve)}, spending {(allowSpending ? "allowed" : "off")}");
        return (true, "Financial policy saved.");
    }

    public (bool Ok, string Message) SetStability(TimeSpan minimumDwell)
    {
        if (minimumDwell < TimeSpan.FromMinutes(1) || minimumDwell > TimeSpan.FromHours(2)) return (false, "Choose between 1 and 120 minutes.");
        Config = Config with { MinimumFocusDwell = minimumDwell };
        return (true, $"Automatic focus changes are at least {minimumDwell.TotalMinutes:0} minute(s) apart.");
    }

    public (bool Ok, string Message) SetNetworkReserve(double share)
    {
        if (!(share >= 0) || share > 0.9) return (false, "Choose a share between 0 % and 90 %.");
        Config = Config with { NetworkReserveShare = share };
        return (true, $"{share * 100:0} % of rooted RAM is kept free for your own scripts.");
    }

    // ================================================================== events

    /// <summary>The authenticated runtime connection was lost: pending plans and commitments are invalid.</summary>
    public void OnDisconnected(DateTimeOffset now, bool desktopClosing = false)
    {
        _pending = null;
        _budget.ReleaseAll();
        _budget.MarkStale();
        Epoch++;
        if (_suspendedLogged) return;
        _suspendedLogged = true;
        Record(now, DecisionKind.AutomationSuspended, desktopClosing
                ? "Automation suspended because SynthNode Desktop closed."
                : "Automation suspended because the runtime connection was lost.",
            ["The runtime stops all SynthNode work when the connection is lost. Strategy is reassessed from fresh telemetry after reconnection."],
            modules: ModuleCoordinator.Descriptors.Select(d => d.Name).ToList());
        Force("runtime reconnected");
    }

    /// <summary>An augmentation installation or a BitNode change was detected by the reset probe.</summary>
    public void OnProgressionReset(bool bitNodeChanged, int bitNode, DateTimeOffset now)
    {
        Epoch++;
        _pending = null;
        CancelAutomatic(now, "progression reset");
        foreach (var o in _objectives.Where(o => o.Origin == ObjectiveOrigin.Player && !o.IsTerminal).ToList())
            Replace(o with { Note = bitNodeChanged ? $"re-evaluated after the change to BitNode {bitNode}" : "re-evaluated after an augmentation installation", UpdatedAt = now });
        Record(now, DecisionKind.ProgressionReset,
            bitNodeChanged ? $"Strategy reset for BitNode {bitNode}." : "Strategy reassessed after an augmentation installation.",
            ["Session assumptions (targets, analysis, automatic objectives) were discarded. Your objectives and configuration are kept and re-evaluated against fresh telemetry."],
            conditions: new Dictionary<string, string> { ["BitNode"] = bitNode.ToString(CultureInfo.InvariantCulture) },
            objectives: _objectives.Where(o => !o.IsTerminal).Select(o => o.Description).ToList());
        Force(bitNodeChanged ? "BitNode changed" : "augmentations installed");
    }

    // ================================================================== evaluation

    public StrategyAssessment Evaluate(StrategyInputs inp)
    {
        var now = inp.Now;
        var modules = ModuleCoordinator.Evaluate(inp.ModuleFacts, Config);
        var focuses = FocusCatalog.Evaluate(modules, inp.Capabilities);
        var hackingModule = modules.First(m => m.Id == ModuleIds.Hacking);
        var game = inp.Game;
        var insights = new List<Insight>();

        if (inp.State != OperationalState.Disconnected && _suspendedLogged && game is not null)
        {
            _suspendedLogged = false;
            Record(now, DecisionKind.AutomationResumed, "Strategy reassessed after the runtime reconnected.", ["Game state was reconciled from fresh probes before any new plan."]);
        }

        // Capability or progression changes force a reassessment (they are not "minor fluctuations").
        if (game is not null)
        {
            var sig = string.Join(",", game.Programs.OrderBy(x => x, StringComparer.Ordinal));
            if (_lastProgramsSignature is not null && sig != _lastProgramsSignature) Force("new programs available");
            _lastProgramsSignature = sig;
            if (game.Reset.IsKnown) _lastBitNode = game.Reset.CurrentNode;
        }
        if (_lastHackingUsable is { } wasUsable && wasUsable != hackingModule.CanContribute) Force("hacking availability changed");
        _lastHackingUsable = hackingModule.CanContribute;

        // ---------------------------------------------------------- objectives
        var objectiveFacts = new ObjectiveFacts
        {
            Game = inp.State == OperationalState.Disconnected ? null : game,
            TelemetryFresh = inp.TelemetryFresh && inp.State != OperationalState.Disconnected,
            Network = inp.Network,
            Modules = modules,
            RootCandidates = inp.ModuleFacts.RootCandidates,
        };
        var head = ProcessQueue(objectiveFacts, now);
        var automatic = _objectives.FirstOrDefault(o => o.Origin == ObjectiveOrigin.Automatic && !o.IsTerminal);

        // ---------------------------------------------------------- direction
        string? pendingText = null;
        if (inp.State != OperationalState.Disconnected || _current is null)
            ApplyStability(Determine(inp, modules, head, insights), now, out pendingText);
        var current = _current!;

        // Automatic objective (Autonomous only), from the applied direction.
        if (Config.Mode == ControlMode.Autonomous || (Config.Mode == ControlMode.Directed && head is null && Config.PrimaryFocus == FocusId.AutomaticProgression))
            automatic = SyncAutomatic(current, now, objectiveFacts);
        else if (automatic is not null)
        {
            CancelAutomatic(now, "the objective queue or your focus directs strategy");
            automatic = null;
        }
        var currentObjective = Config.Mode == ControlMode.Directed && head is not null ? Find(head.Id) : automatic is not null ? Find(automatic.Id) : head is not null ? Find(head.Id) : null;

        // ---------------------------------------------------------- directive: profile, resources, budget
        var profile = current.Profile;
        var hackingEnabled = hackingModule.Enabled;
        var requests = new List<ResourceRequest>();
        if (hackingEnabled)
        {
            requests.Add(new ResourceRequest(ModuleIds.Hacking, "money", hackingModule.Priority, profile.MoneyShare, inp.HackingUsage.GetValueOrDefault(HackPurpose.Money)));
            if (profile.MoneyShare < 1)
                requests.Add(new ResourceRequest(ModuleIds.Hacking, "experience", hackingModule.Priority, 1 - profile.MoneyShare, inp.HackingUsage.GetValueOrDefault(HackPurpose.Experience)));
        }
        var plan = ResourceCoordinator.Allocate(inp.WorkerCapacity, inp.ControlReserve, requests, Config.NetworkReserveShare);
        var money = plan.Grant(ModuleIds.Hacking, "money");
        var xp = plan.Grant(ModuleIds.Hacking, "experience");
        var hackingDirective = profile.MoneyShare >= 1 && Config.NetworkReserveShare <= 0
            ? HackingDirective.MoneyOnly
            : new HackingDirective(profile.Emphasis, money?.AvailableNow ?? 0, xp?.AvailableNow ?? 0, profile.Rationale);

        _budget.SetObjectiveReserves(_objectives.Where(o => !o.IsTerminal && o.Reserve > 0).Select(o => (o.Id, o.Reserve)));
        if (game is not null && inp.State != OperationalState.Disconnected) _budget.Observe(game.Player.Money, game.At, inp.TelemetryFresh);
        else _budget.MarkStale();
        var enabled = modules.Where(m => m.Enabled && m.CanContribute).Select(m => m.Id).ToHashSet();
        var directive = new StrategicDirective(profile, hackingDirective, enabled, plan, _budget.View(), Epoch);

        // ---------------------------------------------------------- insights, contributions, measurements
        AddInsights(inp, modules, insights, currentObjective);
        modules = modules.Select(m => m with { Contribution = Contribution(m, profile, inp, currentObjective) }).ToList();
        TrackModules(modules, now);

        var measurements = new List<string>();
        if (inp.IncomePerSec is { } inc) measurements.Add($"Income {Fmt.Money(inc)}/s (observed hacks, 60 s)");
        if (inp.ExperiencePerSec is { } exp) measurements.Add($"Hacking experience {exp.ToString("0.##", CultureInfo.InvariantCulture)}/s (player telemetry)");
        if (game is not null) measurements.Add($"Hacking level {game.Player.Hacking}");

        Current = new StrategyAssessment
        {
            Mode = Config.Mode,
            PrimaryFocus = Config.PrimaryFocus,
            SecondaryFocus = Config.SecondaryFocus,
            EffectiveFocus = current.Focus,
            Profile = profile,
            Direction = current.Headline,
            Reasons = current.Reasons,
            CurrentObjective = currentObjective,
            Objectives = Objectives,
            Modules = modules,
            Focuses = focuses,
            Insights = insights,
            Measurements = measurements,
            PendingChange = pendingText,
            LastChangeAt = _lastChange,
            Directive = directive,
            HasTelemetry = game is not null,
        };
        return Current;
    }

    // ------------------------------------------------------------------ objective queue

    private Objective? ProcessQueue(ObjectiveFacts f, DateTimeOffset now)
    {
        Objective? head = null;
        for (var guard = 0; guard < 64; guard++)
        {
            head = _objectives.Where(o => o.Origin == ObjectiveOrigin.Player && !o.IsTerminal && o.State != ObjectiveState.Suspended)
                .OrderBy(o => o.Position).ThenBy(o => o.CreatedAt).FirstOrDefault();
            if (head is null) break;
            if (head.Type == ObjectiveType.ReturnToAutomatic)
            {
                if (Config.Mode != ControlMode.Directed)
                {
                    SetState(head, Config.Mode == ControlMode.Autonomous ? ObjectiveState.Completed : ObjectiveState.Pending, now,
                        note: Config.Mode == ControlMode.Autonomous ? "already in Autonomous mode" : "acts only in Directed mode");
                    if (Config.Mode == ControlMode.Autonomous) continue;
                    break;
                }
                SetState(head, ObjectiveState.Completed, now, note: "control mode changed to Autonomous");
                Record(now, DecisionKind.ObjectiveCompleted, "Objective queue reached 'Return to automatic progression'.", ["SynthNode now chooses the focus and objectives itself."], objectives: [head.Description]);
                SetMode(ControlMode.Autonomous, now);
                continue;
            }
            if (f.Game is null) break;
            var ev = ObjectiveCatalog.Evaluate(head, f);
            if (ev.Complete)
            {
                Replace(head with { State = ObjectiveState.Completed, CompletedAt = now, Progress = 1, CurrentText = ev.CurrentText, Blockers = [], UpdatedAt = now, Note = null });
                Record(now, DecisionKind.ObjectiveCompleted, Explain.ObjectiveCompleted(head), [$"Verified from game telemetry: {ev.CurrentText}."],
                    conditions: Conditions(f.Game), objectives: [head.Description]);
                Force("objective completed");
                continue;
            }
            var directed = Config.Mode == ControlMode.Directed;
            var state = !directed ? ObjectiveState.Pending : ev.Blocked ? ObjectiveState.Blocked : ObjectiveState.Active;
            var note = directed ? null : $"tracked; your queue directs strategy in Directed mode (now {Config.Mode})";
            var before = head.State;
            UpdateProgress(head, ev, state, note, now);
            if (directed && before != state)
            {
                if (state == ObjectiveState.Blocked)
                    Record(now, DecisionKind.ObjectiveBlocked, Explain.ObjectiveBlocked(head), ev.Blockers.Append("It stays at the head of the queue; move or suspend it to continue with the next objective.").ToList(),
                        conditions: Conditions(f.Game), objectives: [head.Description], limitations: ev.Blockers);
                else if (before == ObjectiveState.Blocked)
                    Record(now, DecisionKind.ObjectiveUnblocked, $"Objective can progress again: {head.Description}.", [ev.CurrentText], objectives: [head.Description]);
                else
                    Record(now, DecisionKind.ObjectiveActivated, $"Objective activated: {head.Description}.", [$"First in your queue; current progress {ev.CurrentText}."], objectives: [head.Description]);
            }
            break;
        }
        if (head?.Id != _lastHeadId)
        {
            if (_lastHeadId is not null) Force("current objective changed");
            _lastHeadId = head?.Id;
        }
        // Queued objectives behind the head: progress only, never completion out of order.
        foreach (var o in _objectives.Where(o => o.Origin == ObjectiveOrigin.Player && !o.IsTerminal && o.State != ObjectiveState.Suspended && o.Id != head?.Id).ToList())
        {
            if (f.Game is null) break;
            var ev = ObjectiveCatalog.Evaluate(o, f);
            UpdateProgress(o, ev, ObjectiveState.Pending, null, now);
        }
        return head is null ? null : Find(head.Id);
    }

    private void UpdateProgress(Objective o, ObjectiveEvaluation ev, ObjectiveState state, string? note, DateTimeOffset now)
    {
        var changed = o.State != state || Math.Abs(o.Progress - ev.Progress) >= 0.01 || o.CurrentText != ev.CurrentText || o.Note != note
                      || !o.Blockers.SequenceEqual(ev.Blockers);
        if (!changed) return;
        var updated = o with { State = state, Progress = ev.Progress, CurrentText = ev.CurrentText, Blockers = ev.Blockers, Note = note, UpdatedAt = now };
        var index = _objectives.FindIndex(x => x.Id == o.Id);
        _objectives[index] = updated;
        // Persist on state changes and on progress steps of 1 %; text-only changes are kept in memory.
        if (o.State != state || Math.Abs(o.Progress - ev.Progress) >= 0.01 || o.Note != note) _dirty.Add(o.Id);
    }

    private Objective? SyncAutomatic(Candidate c, DateTimeOffset now, ObjectiveFacts f)
    {
        var existing = _objectives.FirstOrDefault(o => o.Origin == ObjectiveOrigin.Automatic && !o.IsTerminal);
        if (c.AutoType is not { } type)
        {
            if (existing is not null) SetState(existing, ObjectiveState.Cancelled, now, note: "no longer the strategic bottleneck");
            return null;
        }
        if (existing is not null && (existing.Type != type || existing.TargetValue != c.AutoValue))
        {
            SetState(existing, ObjectiveState.Cancelled, now, note: "superseded by a new strategic direction");
            existing = null;
        }
        if (existing is null)
        {
            var (o, _) = ObjectiveCatalog.Create(type, c.AutoValue, null, GameInstallId, _lastBitNode, now, ObjectiveOrigin.Automatic);
            if (o is null) return null;
            existing = o with { State = ObjectiveState.Active, Note = c.Headline };
            _objectives.Add(existing);
            _dirty.Add(existing.Id);
            Record(now, DecisionKind.ObjectiveActivated, $"Objective set automatically: {existing.Description}.", c.Reasons, conditions: c.Conditions, objectives: [existing.Description]);
            PruneAutomatic();
        }
        if (f.Game is null) return existing;
        var ev = ObjectiveCatalog.Evaluate(existing, f);
        if (ev.Complete)
        {
            Replace(existing with { State = ObjectiveState.Completed, CompletedAt = now, Progress = 1, CurrentText = ev.CurrentText, Blockers = [], UpdatedAt = now });
            Record(now, DecisionKind.ObjectiveCompleted, Explain.ObjectiveCompleted(existing), [$"Verified from game telemetry: {ev.CurrentText}."],
                conditions: Conditions(f.Game), objectives: [existing.Description]);
            Force("objective completed");
            return null;
        }
        UpdateProgress(existing, ev, ev.Blocked ? ObjectiveState.Blocked : ObjectiveState.Active, existing.Note, now);
        return Find(existing.Id);
    }

    private void PruneAutomatic()
    {
        foreach (var o in _objectives.Where(o => o.Origin == ObjectiveOrigin.Automatic && o.IsTerminal).OrderByDescending(o => o.UpdatedAt).Skip(MaxAutomaticHistory).ToList())
        {
            _objectives.Remove(o);
            _dirty.Remove(o.Id);
            _deleted.Add(o.Id);
        }
    }

    private void CancelAutomatic(DateTimeOffset now, string why)
    {
        foreach (var o in _objectives.Where(o => o.Origin == ObjectiveOrigin.Automatic && !o.IsTerminal).ToList())
            SetState(o, ObjectiveState.Cancelled, now, note: why);
    }

    // ------------------------------------------------------------------ direction rules

    private sealed record Candidate(
        FocusId Focus,
        string Code,
        string Headline,
        IReadOnlyList<string> Reasons,
        HackingProfile Profile,
        IReadOnlyDictionary<string, string> Conditions,
        ObjectiveType? AutoType = null,
        double? AutoValue = null,
        bool RuleDriven = false);

    private Candidate Determine(StrategyInputs inp, IReadOnlyList<ModuleReport> modules, Objective? head, List<Insight> insights)
    {
        var game = inp.Game;
        var cond = Conditions(game);
        var hacking = modules.First(m => m.Id == ModuleIds.Hacking);
        switch (Config.Mode)
        {
            case ControlMode.Manual:
            {
                var primary = FocusCatalog.MoneyShare(Config.PrimaryFocus) is null ? FocusId.BalancedProgression : Config.PrimaryFocus;
                return new Candidate(primary, "manual", $"Manual: {FocusCatalog.Name(primary)}",
                    [$"Manual mode: you set the emphasis ({FocusCatalog.Name(primary)}{Secondary()}) and module settings; SynthNode does not change them."],
                    Profile(primary, Config.SecondaryFocus, "manual"), cond);
            }
            case ControlMode.Directed when head is not null && head.Type != ObjectiveType.ReturnToAutomatic:
            {
                var info = head.Info;
                var focus = info.SupportingFocus is FocusId.AutomaticProgression ? FocusId.BalancedProgression : info.SupportingFocus;
                var reasons = new List<string> { $"Directed: pursuing your objective '{head.Description}'." };
                reasons.Add(info.Support switch
                {
                    ObjectiveSupport.Automated => $"{FocusCatalog.Name(focus)} serves it directly.",
                    ObjectiveSupport.Partial => $"{info.Note} {FocusCatalog.Name(focus)} supports the rest.",
                    _ => $"SynthNode cannot complete it automatically ({info.Note.TrimEnd('.')}). {FocusCatalog.Name(focus)} continues in support until you complete it in game.",
                });
                if (!hacking.CanContribute) reasons.Add($"{hacking.Name} cannot contribute: {hacking.Summary}.");
                return new Candidate(focus, $"objective:{head.Id}", $"Objective: {head.Description}", reasons, Profile(focus, null, "objective"), cond);
            }
            case ControlMode.Directed when Config.PrimaryFocus is not (FocusId.AutomaticProgression or FocusId.CustomObjectives):
            {
                var p = Config.PrimaryFocus;
                return new Candidate(p, "directed", $"Directed: {FocusCatalog.Name(p)}",
                    [$"Directed: you selected {FocusCatalog.Name(p)}{Secondary()}.", FocusCatalog.Get(p).Implemented && FocusCatalog.Get(p).Note.Length > 0 ? FocusCatalog.Get(p).Note : FocusCatalog.Get(p).Description],
                    Profile(p, Config.SecondaryFocus, "selected"), cond);
            }
            case ControlMode.Directed when Config.PrimaryFocus == FocusId.CustomObjectives:
                return new Candidate(FocusId.BalancedProgression, "queue-empty", "Directed: objective queue is empty",
                    ["Your objective queue has nothing to pursue, so SynthNode uses balanced progression until you add an objective."],
                    Profile(FocusId.BalancedProgression, null, "queue empty"), cond);
        }
        return Autonomous(inp, hacking, insights, cond);
    }

    private string Secondary() => Config.SecondaryFocus is { } s ? $", then {FocusCatalog.Name(s)}" : "";

    /// <summary>
    /// Rule-based focus selection (first matching rule wins); see docs/architecture/STRATEGY.md §5.
    /// R1 no hackable target → experience; R2 a much better target is level-gated within reach → experience;
    /// R3 port openers are needed and unaffordable → money; R4 otherwise → balanced.
    /// </summary>
    private Candidate Autonomous(StrategyInputs inp, ModuleReport hacking, List<Insight> insights, IReadOnlyDictionary<string, string> cond)
    {
        var game = inp.Game;
        var net = inp.Network;
        if (game is null || net is null)
            return _current ?? new Candidate(FocusId.BalancedProgression, "no-telemetry", "Waiting for game telemetry",
                ["SynthNode decides after the first state and network probes."], Profile(FocusId.BalancedProgression, null, "no telemetry"), cond);
        if (!hacking.CanContribute)
            return new Candidate(_current?.Focus ?? FocusId.BalancedProgression, "hacking-unavailable", "No automation can contribute",
                [$"{hacking.Name} cannot contribute: {hacking.Summary}. The focus is kept until it can."],
                _current?.Profile ?? Profile(FocusId.BalancedProgression, null, "hacking unavailable"), cond, RuleDriven: true);

        var level = game.Player.Hacking;
        var openers = Programs.OpenerCount(game.Programs);
        var nuke = game.Programs.Contains(Programs.Nuke);
        bool Accessible(HostInfo h) => !h.IsHome && h.MaxMoney > 0 && (h.Rooted || (nuke && h.PortsRequired <= openers));
        var accessible = net.Hosts.Where(Accessible).ToList();
        // Rooted, or rootable now with owned programs (root management roots them when automation runs).
        var hackable = accessible.Where(h => h.RequiredHackingLevel <= level).ToList();

        // R1: nothing to hack within the current level.
        if (hackable.Count == 0)
        {
            var next = accessible.Where(h => h.RequiredHackingLevel > level).OrderBy(h => h.RequiredHackingLevel).ThenBy(h => h.Hostname, StringComparer.Ordinal).FirstOrDefault();
            if (next is not null)
                return new Candidate(FocusId.HackingExperience, "r1-level", "Gain hacking experience to reach a first target",
                    [$"Hacking experience prioritised because no rooted server with money is within hacking level {level}.", $"{next.Hostname} becomes hackable at level {next.RequiredHackingLevel}."],
                    Profile(FocusId.HackingExperience, null, "no target within level"), With(cond, ("first target", $"{next.Hostname} (level {next.RequiredHackingLevel})")),
                    ObjectiveType.HackingLevel, next.RequiredHackingLevel, true);
        }

        // R2: a much more profitable target is gated by level, and the gap is within reach.
        var comfortable = hackable.Where(h => h.RequiredHackingLevel <= Math.Max(1, level / 2)).ToList();
        var bestNow = (comfortable.Count > 0 ? comfortable : hackable).Select(HackingPlanner.Score).DefaultIfEmpty(0).Max();
        var reach = Math.Max(10, level / 2);
        var gated = accessible
            .Where(h => h.RequiredHackingLevel * 2 > level && h.RequiredHackingLevel * 2 - level <= reach && HackingPlanner.Score(h) >= 2 * bestNow && bestNow > 0)
            .OrderBy(h => h.RequiredHackingLevel).ThenByDescending(HackingPlanner.Score).ThenBy(h => h.Hostname, StringComparer.Ordinal).FirstOrDefault();
        if (gated is not null)
        {
            var needed = gated.RequiredHackingLevel * 2;
            var ratio = HackingPlanner.Score(gated) / bestNow;
            return new Candidate(FocusId.HackingExperience, "r2-better-target", "Gain hacking experience to unlock a better target",
                [$"Hacking experience prioritised because more profitable targets require a higher hacking level: {gated.Hostname} scores {ratio.ToString("0.#", CultureInfo.InvariantCulture)}× the best current target and becomes a preferred target at level {needed} (now {level}).",
                 "Money operations continue with a small share of capacity."],
                Profile(FocusId.HackingExperience, null, "better target needs level"), With(cond, ("gated target", $"{gated.Hostname} (preferred from level {needed})")),
                ObjectiveType.HackingLevel, needed, true);
        }

        // R3: progression is gated by port openers that the player cannot afford yet.
        var portLocked = net.Hosts.Count(h => !h.IsHome && !h.Rooted && h.PortsRequired > openers);
        var nextOpener = Programs.NextOpener(game.Programs);
        if (portLocked > 0 && nextOpener is not null && Programs.DarkwebPrice.TryGetValue(nextOpener, out var price))
        {
            if (game.Player.Money < price)
                return new Candidate(FocusId.MoneyGeneration, "r3-openers", "Generate money for the next port opener",
                    [$"Money generation prioritised because insufficient funds are limiting progression: {portLocked} server(s) need more port openers than the {openers} you own.",
                     $"The next opener, {nextOpener}, costs {Fmt.Money(price)} on the darkweb (the TOR router costs {Fmt.Money(Programs.TorRouterPrice)} if you do not own it). SynthNode does not buy programs; buy it in game."],
                    Profile(FocusId.MoneyGeneration, null, "port openers need money"), With(cond, ("next port opener", $"{nextOpener} ({Fmt.Money(price)})")),
                    ObjectiveType.Money, price, true);
        }

        // R4: no single bottleneck.
        return new Candidate(FocusId.BalancedProgression, "r4-balanced", "Balanced progression",
            ["No single bottleneck identified: money and hacking experience both advance progression, so capacity is split between them."],
            Profile(FocusId.BalancedProgression, null, "no single bottleneck"), cond, RuleDriven: true);
    }

    private static HackingProfile Profile(FocusId primary, FocusId? secondary, string why)
    {
        var p = FocusCatalog.MoneyShare(primary) ?? HackingProfile.BalancedShare;
        var share = secondary is { } s && FocusCatalog.MoneyShare(s) is { } ss ? 0.75 * p + 0.25 * ss : p;
        var emphasis = HackingProfile.EmphasisFor(share);
        return new HackingProfile(emphasis, share, $"{FocusCatalog.Name(primary)}{(secondary is { } s2 ? " + " + FocusCatalog.Name(s2) : "")} ({why}): {Fmt.Pct(share)} of hacking capacity for money, {Fmt.Pct(1 - share)} for experience");
    }

    private void ApplyStability(Candidate c, DateTimeOffset now, out string? pendingText)
    {
        pendingText = null;
        var forced = _forceReason;
        _forceReason = null;
        if (_current is null)
        {
            Switch(c, now, forced ?? "first assessment");
            return;
        }
        if (c.Focus == _current.Focus && Math.Abs(c.Profile.MoneyShare - _current.Profile.MoneyShare) < 1e-9)
        {
            // Same direction: refresh the explanation without recording a decision.
            _current = c;
            _pending = null;
            return;
        }
        if (forced is not null || !c.RuleDriven || !_current.RuleDriven)
        {
            Switch(c, now, forced ?? "your selection");
            return;
        }
        // Rule-driven change: must persist for the confirmation window and respect the minimum dwell time.
        if (_pending?.Focus != c.Focus) _pending = (c.Focus, now);
        var confirmAt = _pending.Value.Since + ConfirmationWindow;
        var dwellAt = (_lastChange ?? DateTimeOffset.MinValue) + Config.MinimumFocusDwell;
        var at = confirmAt > dwellAt ? confirmAt : dwellAt;
        if (now >= at)
        {
            Switch(c, now, "conditions persisted");
            return;
        }
        pendingText = $"Considering {FocusCatalog.Name(c.Focus)}: {c.Reasons.FirstOrDefault()} The current focus is kept for {Fmt.Duration(at - now)} to avoid churn.";
    }

    private void Switch(Candidate c, DateTimeOffset now, string trigger)
    {
        var previous = _current;
        _current = c;
        _pending = null;
        _lastChange = now;
        var reasons = c.Reasons.ToList();
        reasons.Add($"Hacking emphasis: {c.Profile.Rationale}.");
        if (previous is not null && trigger is not ("first assessment" or "conditions persisted" or "your selection")) reasons.Add($"Reassessed because: {trigger}.");
        Record(now, DecisionKind.FocusChanged, Explain.FocusChanged(previous?.Focus, c.Focus, c.Headline), reasons, conditions: c.Conditions,
            modules: [ModuleCoordinator.Descriptor(ModuleIds.Hacking).Name],
            previous: previous is null ? null : $"{FocusCatalog.Name(previous.Focus)} ({Fmt.Pct(previous.Profile.MoneyShare)} money)",
            current: $"{FocusCatalog.Name(c.Focus)} ({Fmt.Pct(c.Profile.MoneyShare)} money)");
    }

    // ------------------------------------------------------------------ insights and modules

    private void AddInsights(StrategyInputs inp, IReadOnlyList<ModuleReport> modules, List<Insight> insights, Objective? currentObjective)
    {
        var game = inp.Game;
        if (inp.State == OperationalState.Disconnected) insights.Add(new("disconnected", InsightKind.Limitation, "The runtime is disconnected; nothing runs until it reconnects and the game state is reconciled."));
        else if (inp.State == OperationalState.Stopped) insights.Add(new("stopped", InsightKind.Information, "Automation is stopped. Press Run to carry out this strategy."));
        else if (inp.State == OperationalState.Paused) insights.Add(new("paused", InsightKind.Information, "Automation is paused: no new operations start."));
        if (game is not null && !inp.TelemetryFresh && inp.State != OperationalState.Disconnected) insights.Add(new("stale", InsightKind.Limitation, "Player telemetry is stale; objective completion is not verified until fresh data arrives."));
        foreach (var m in modules.Where(m => m.Id != ModuleIds.Network))
            foreach (var b in m.Blocking.Where(b => !b.StartsWith("The runtime is not connected", StringComparison.Ordinal)))
                insights.Add(new($"module:{m.Id}", m.Lifecycle is ModuleLifecycle.Locked or ModuleLifecycle.Failed or ModuleLifecycle.Disabled ? InsightKind.Blocker : InsightKind.Limitation, $"{m.Name}: {b}"));
        if (currentObjective is not null)
            foreach (var b in currentObjective.Blockers)
                insights.Add(new("objective", currentObjective.State == ObjectiveState.Blocked ? InsightKind.Blocker : InsightKind.Limitation, $"{currentObjective.Description}: {b}"));
        foreach (var o in _objectives.Where(o => o.Origin == ObjectiveOrigin.Player && !o.IsTerminal && o.Info.Support == ObjectiveSupport.Unsupported && o.Id != currentObjective?.Id))
            insights.Add(new("unsupported", InsightKind.Blocker, $"{o.Description}: {o.Info.Note}"));
        if (game is null) return;

        var root = modules.First(m => m.Id == ModuleIds.Root);
        if (inp.ModuleFacts.RootCandidates > 0)
            insights.Add(new("rootable", InsightKind.Opportunity, root.Enabled
                ? $"{inp.ModuleFacts.RootCandidates} server(s) can be rooted with owned programs{(inp.State == OperationalState.Running ? "; root management handles them" : "; press Run")}."
                : $"{inp.ModuleFacts.RootCandidates} server(s) can be rooted, but root management is disabled."));
        var next = Programs.NextOpener(game.Programs);
        if (next is not null && inp.ModuleFacts.PortLockedServers > 0 && Programs.DarkwebPrice.TryGetValue(next, out var price) && game.Player.Money >= price)
            insights.Add(new("afford-opener", InsightKind.Opportunity, $"You can afford {next} ({Fmt.Money(price)}). Buying it in game lets SynthNode root more of the {inp.ModuleFacts.PortLockedServers} port-locked server(s)."));
        if (game.Programs.Contains(Programs.Formulas))
            insights.Add(new("formulas", InsightKind.Information, "Formulas.exe is owned but not used by basic hacking (advanced hacking is a later development block)."));
        if (inp.Network is { } net)
        {
            var level = game.Player.Hacking;
            var soon = net.Hosts.Where(h => !h.IsHome && h.Rooted && h.MaxMoney > 0 && h.RequiredHackingLevel > level)
                .OrderBy(h => h.RequiredHackingLevel).ThenBy(h => h.Hostname, StringComparer.Ordinal).FirstOrDefault();
            if (soon is not null) insights.Add(new("next-target", InsightKind.Opportunity, $"{soon.Hostname} becomes hackable at hacking level {soon.RequiredHackingLevel} (now {level})."));
        }
    }

    private static string Contribution(ModuleReport m, HackingProfile profile, StrategyInputs inp, Objective? objective)
    {
        if (!m.CanContribute) return "none: " + m.Summary;
        string? obj = objective is null ? null : $"'{objective.Description}'";
        switch (m.Id)
        {
            case ModuleIds.Network:
                return "provides the observations every decision uses";
            case ModuleIds.Root:
                return "expands execution capacity by rooting servers" + (objective?.Type == ObjectiveType.ExecutionRam ? $"; directly serves {obj}" : "");
            default:
                var work = profile.Emphasis switch
                {
                    HackingEmphasis.Money => $"money from {(inp.MoneyTargets.Count > 0 ? inp.MoneyTargets[0] : "the best target")}",
                    HackingEmphasis.Experience => $"hacking experience on {inp.ExperienceTarget ?? "the best experience target"}",
                    _ => $"money from {(inp.MoneyTargets.Count > 0 ? inp.MoneyTargets[0] : "the best target")} and experience on {inp.ExperienceTarget ?? "a second target"}",
                };
                if (obj is null) return work;
                return objective!.Type switch
                {
                    ObjectiveType.HackingLevel or ObjectiveType.Money => $"{work}; directly serves {obj}",
                    _ => $"{work}; supports {obj}, which needs you to act in game",
                };
        }
    }

    private void TrackModules(IReadOnlyList<ModuleReport> modules, DateTimeOffset now)
    {
        static bool Notable(ModuleLifecycle s) => s is ModuleLifecycle.Locked or ModuleLifecycle.Failed or ModuleLifecycle.WaitingForResources or ModuleLifecycle.Unsupported;
        foreach (var m in modules)
        {
            if (!_moduleMemo.TryGetValue(m.Id, out var memo))
            {
                _moduleMemo[m.Id] = (m.Lifecycle, m.Lifecycle, now);
                continue;
            }
            if (m.Lifecycle != memo.Seen) memo = (memo.Logged, m.Lifecycle, now);
            var immediate = m.Lifecycle is ModuleLifecycle.Locked or ModuleLifecycle.Failed;
            if (m.Lifecycle != memo.Logged && (Notable(m.Lifecycle) || Notable(memo.Logged)) && (immediate || now - memo.Since >= ModuleDebounce))
            {
                Record(now, DecisionKind.ModuleStateChanged, Explain.ModuleState(m), m.Blocking.Count > 0 ? m.Blocking : [Capital(m.Summary) + "."],
                    modules: [m.Name], previous: memo.Logged.ToString(), current: m.Lifecycle.ToString(), limitations: m.Blocking);
                memo = (m.Lifecycle, m.Lifecycle, memo.Since);
            }
            else if (m.Lifecycle != memo.Logged && !Notable(m.Lifecycle) && !Notable(memo.Logged))
                memo = (m.Lifecycle, m.Lifecycle, memo.Since);
            _moduleMemo[m.Id] = memo;
        }
    }

    // ------------------------------------------------------------------ helpers

    private void Force(string reason) => _forceReason ??= reason;

    private Objective? Find(string id) => _objectives.FirstOrDefault(o => o.Id == id);

    private void Replace(Objective o)
    {
        var i = _objectives.FindIndex(x => x.Id == o.Id);
        if (i >= 0) _objectives[i] = o;
        _dirty.Add(o.Id);
    }

    private void SetState(Objective o, ObjectiveState state, DateTimeOffset now, string? note = null)
    {
        if (o.State == state && o.Note == note) return;
        Replace(o with
        {
            State = state,
            Note = note,
            UpdatedAt = now,
            CompletedAt = state == ObjectiveState.Completed ? now : o.CompletedAt,
            Progress = state == ObjectiveState.Completed ? 1 : o.Progress,
        });
    }

    private (bool Ok, string Message) Transition(string id, DateTimeOffset now, Func<Objective, bool> allowed, Func<Objective, Objective> change, string verb)
    {
        var o = Find(id);
        if (o is null) return (false, "Unknown objective.");
        if (!allowed(o)) return (false, $"{verb} is not possible for an objective that is {o.State}.");
        Replace(change(o) with { UpdatedAt = now });
        Force("objective queue changed");
        return (true, $"{verb}: {o.Description}.");
    }

    private static string Describe(ModulePreference p) => $"{(p.Enabled ? "enabled" : "disabled")}, {p.Priority} priority";

    private static IReadOnlyDictionary<string, string> Conditions(GameState? g)
    {
        var d = new Dictionary<string, string>();
        if (g is null) return d;
        d["hacking level"] = g.Player.Hacking.ToString(CultureInfo.InvariantCulture);
        d["money"] = Fmt.Money(g.Player.Money);
        d["port openers"] = $"{Programs.OpenerCount(g.Programs)}/5";
        if (g.Reset.IsKnown) d["BitNode"] = g.Reset.CurrentNode.ToString(CultureInfo.InvariantCulture);
        return d;
    }

    private static IReadOnlyDictionary<string, string> With(IReadOnlyDictionary<string, string> d, params (string Key, string Value)[] extra)
    {
        var copy = new Dictionary<string, string>(d);
        foreach (var (k, v) in extra) copy[k] = v;
        return copy;
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private void Record(DateTimeOffset now, DecisionKind kind, string summary, IReadOnlyList<string> reasons,
        IReadOnlyDictionary<string, string>? conditions = null, IReadOnlyList<string>? objectives = null, IReadOnlyList<string>? modules = null,
        IReadOnlyList<string>? limitations = null, string? previous = null, string? current = null)
    {
        _newDecisions.Add(new StrategicDecision($"{now.ToUnixTimeMilliseconds():x}-{++_decisionSeq}", now, kind, summary, reasons,
            conditions ?? new Dictionary<string, string>(), objectives ?? [], modules ?? [], limitations ?? [], previous, current));
    }
}

/// <summary>Explanation templates. Every sentence is built from structured decision data.</summary>
public static class Explain
{
    public static string ModeChanged(ControlMode from, ControlMode to) => $"Control mode changed from {from} to {to}.";

    public static string ModeMeaning(ControlMode m) => m switch
    {
        ControlMode.Autonomous => "Autonomous: SynthNode chooses focus and objectives from game conditions, within your module and budget settings.",
        ControlMode.Directed => "Directed: SynthNode pursues your focus or objective queue and reports blockers instead of replacing them.",
        _ => "Manual: SynthNode runs enabled modules with the emphasis and priorities you set, and makes no strategic changes.",
    };

    public static string FocusChanged(FocusId? from, FocusId to, string headline) => from is null
        ? $"Strategic focus: {FocusCatalog.Name(to)}. {headline}."
        : from == to ? $"Hacking emphasis adjusted within {FocusCatalog.Name(to)}. {headline}."
        : $"{FocusCatalog.Name(to)} prioritised (was {FocusCatalog.Name(from.Value)}). {headline}.";

    public static string ObjectiveCompleted(Objective o) => o.Type switch
    {
        ObjectiveType.HackingLevel => $"Objective completed because the required hacking level was reached: {o.Description}.",
        ObjectiveType.Money => $"Objective completed because the money target was reached: {o.Description}.",
        ObjectiveType.ExecutionRam => $"Objective completed because rooted execution RAM reached the target: {o.Description}.",
        ObjectiveType.Program => $"Objective completed because {o.TargetName} is now owned.",
        ObjectiveType.FactionMembership => $"Objective completed because you joined {o.TargetName}.",
        _ => $"Objective completed: {o.Description}.",
    };

    public static string ObjectiveBlocked(Objective o) => o.Info.Support switch
    {
        ObjectiveSupport.Unsupported => $"Objective blocked because it is not supported in this version: {o.Description}.",
        ObjectiveSupport.TrackedOnly => $"Objective blocked because no SynthNode module can achieve it: {o.Description}.",
        ObjectiveSupport.Partial => $"Objective blocked because its automated part is exhausted: {o.Description}.",
        _ => $"Objective blocked because its module cannot contribute: {o.Description}.",
    };

    public static string ModuleState(ModuleReport m) => m.Lifecycle switch
    {
        ModuleLifecycle.WaitingForResources => $"{m.Name} waiting because execution resources are unavailable.",
        ModuleLifecycle.Locked => $"{m.Name} locked: {m.Summary}.",
        ModuleLifecycle.Failed => $"{m.Name} failed: {m.Summary}.",
        ModuleLifecycle.Unsupported => $"{m.Name} unsupported: {m.Summary}.",
        _ => $"{m.Name} is {Spaced(m.Lifecycle)} again: {m.Summary}.",
    };

    public static string Spaced(ModuleLifecycle s) => s switch
    {
        ModuleLifecycle.WaitingForDependencies => "waiting for dependencies",
        ModuleLifecycle.WaitingForResources => "waiting for resources",
        _ => s.ToString().ToLowerInvariant(),
    };
}
