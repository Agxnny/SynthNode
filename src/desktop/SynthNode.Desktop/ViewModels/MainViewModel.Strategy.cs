using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SynthNode.Core.Strategy;

namespace SynthNode.Desktop.ViewModels;

public sealed record ObjectiveRow(string Id, string Title, string State, IBrush StateBrush, double Progress, string ProgressText, string Origin,
    string Detail, bool HasDetail, bool CanMove, bool CanSuspend, bool CanResume, bool CanCancel, bool IsPlayer);
public sealed record ModuleRow(string Id, string Name, string State, IBrush Brush, string Summary, string Blocking, bool HasBlocking, string Contribution,
    string EnabledText, string ToggleText, bool CanToggle, string Priority, string Details);
public sealed record DecisionRow(string Time, string Kind, string Summary, string Details, IBrush Brush);
public sealed record FocusRow(string Name, string Availability, string Detail, IBrush Brush);
public sealed record InsightRow(string Kind, string Text, IBrush Brush);

/// <summary>Strategy, objective, module and financial controls. Values come from the service snapshot only.</summary>
public sealed partial class MainViewModel
{
    // Choices are fixed lists, so selections survive the periodic refresh.
    private static readonly FocusId[] PrimaryChoiceIds =
        [FocusId.AutomaticProgression, FocusId.BalancedProgression, FocusId.MoneyGeneration, FocusId.HackingExperience, FocusId.InfrastructureExpansion, FocusId.CustomObjectives];
    private static readonly FocusId[] SecondaryChoiceIds = [FocusId.MoneyGeneration, FocusId.HackingExperience, FocusId.BalancedProgression, FocusId.InfrastructureExpansion];
    private static readonly ObjectiveType[] ObjectiveChoiceIds =
        [ObjectiveType.HackingLevel, ObjectiveType.Money, ObjectiveType.ExecutionRam, ObjectiveType.Program, ObjectiveType.FactionMembership,
         ObjectiveType.FactionReputation, ObjectiveType.Augmentation, ObjectiveType.ReturnToAutomatic];

    public string[] PrimaryFocusChoices { get; } = PrimaryChoiceIds.Select(FocusCatalog.Name).ToArray();
    public string[] SecondaryFocusChoices { get; } = new[] { "None" }.Concat(SecondaryChoiceIds.Select(FocusCatalog.Name)).ToArray();
    public string[] ObjectiveTypeChoices { get; } = ObjectiveChoiceIds.Select(t =>
    {
        var i = ObjectiveCatalog.Get(t);
        return i.Name + i.Support switch { ObjectiveSupport.TrackedOnly => " (tracked only)", ObjectiveSupport.Unsupported => " (unsupported)", ObjectiveSupport.Partial => " (partly automated)", _ => "" };
    }).ToArray();

    [ObservableProperty] private string _primaryFocusInput = FocusCatalog.Name(FocusId.AutomaticProgression);
    [ObservableProperty] private string _secondaryFocusInput = "None";
    [ObservableProperty] private string _objectiveTypeInput = "";
    [ObservableProperty] private string _objectiveValueInput = "";
    [ObservableProperty] private string _objectiveNameInput = "";
    [ObservableProperty] private string _objectiveReserveInput = "";
    [ObservableProperty] private string _reserveInput = "0";
    [ObservableProperty] private bool _allowSpendingInput;
    [ObservableProperty] private string _dwellInput = "5";
    [ObservableProperty] private string _networkReserveInput = "0";
    [ObservableProperty] private string _strategyFeedback = "";
    private string? _syncedStrategyGame;

    partial void OnObjectiveTypeInputChanged(string value) => RaiseAll();

    /// <summary>Copy the stored configuration into the input fields when the strategy's game changes.</summary>
    private void SyncStrategyInputs()
    {
        var c = S.StrategyConfig;
        var key = S.StrategyGameName + "|" + (c is null ? "" : "c");
        if (c is null || key == _syncedStrategyGame) return;
        _syncedStrategyGame = key;
        PrimaryFocusInput = FocusCatalog.Name(c.PrimaryFocus);
        SecondaryFocusInput = c.SecondaryFocus is { } s ? FocusCatalog.Name(s) : "None";
        ReserveInput = c.Budget.MinimumReserve.ToString("0.##", CultureInfo.InvariantCulture);
        AllowSpendingInput = c.Budget.AllowAutomatedSpending;
        DwellInput = c.MinimumFocusDwell.TotalMinutes.ToString("0", CultureInfo.InvariantCulture);
        NetworkReserveInput = (c.NetworkReserveShare * 100).ToString("0", CultureInfo.InvariantCulture);
        if (ObjectiveTypeInput.Length == 0) ObjectiveTypeInput = ObjectiveTypeChoices[0];
    }

    private StrategyAssessment? A => S.Strategic;
    private bool HasStrategy => S.StrategyConfig is not null;

    // ------------------------------------------------------------------ mode
    public ControlMode? Mode => S.StrategyConfig?.Mode;
    public bool IsModeAutonomous => Mode == ControlMode.Autonomous;
    public bool IsModeDirected => Mode == ControlMode.Directed;
    public bool IsModeManual => Mode == ControlMode.Manual;
    public bool CanEditStrategy => HasStrategy;
    public bool CanChooseFocus => HasStrategy && Mode != ControlMode.Autonomous;
    public string ModeText => Mode is { } m ? m.ToString() : "—";
    public string ModeMeaning => Mode is { } m ? Explain.ModeMeaning(m) : "Strategy settings belong to a game installation. Connect a game to configure them.";
    public string StrategyGameText => !HasStrategy ? "No game installation known yet."
        : S.StrategyGameConnected ? $"Strategy for game {S.StrategyGameName} (connected)."
        : $"Strategy for game {S.StrategyGameName} (not connected: last known configuration; nothing runs until it reconnects).";
    public IBrush StrategyGameBrush => S.StrategyGameConnected ? Healthy : Warn;
    public string FocusChooserHint => !HasStrategy ? "Connect a game first."
        : Mode == ControlMode.Autonomous ? "In Autonomous mode SynthNode chooses the focus. Switch to Directed or Manual to choose one."
        : Mode == ControlMode.Manual ? "Manual mode uses a fixed hacking emphasis: money, experience, balanced or infrastructure."
        : "In Directed mode the first objective in your queue takes precedence; this focus applies when the queue is empty.";

    [RelayCommand] private Task SetModeAutonomous() => StrategyAction(s => s.SetControlModeAsync(ControlMode.Autonomous));
    [RelayCommand] private Task SetModeDirected() => StrategyAction(s => s.SetControlModeAsync(ControlMode.Directed));
    [RelayCommand] private Task SetModeManual() => StrategyAction(s => s.SetControlModeAsync(ControlMode.Manual));

    [RelayCommand]
    private Task ApplyFocus()
    {
        var p = PrimaryChoiceIds.FirstOrDefault(f => FocusCatalog.Name(f) == PrimaryFocusInput);
        FocusId? sec = SecondaryChoiceIds.Where(f => FocusCatalog.Name(f) == SecondaryFocusInput).Select(f => (FocusId?)f).FirstOrDefault();
        return StrategyAction(s => s.SetFocusAsync(p, sec));
    }

    // ------------------------------------------------------------------ direction
    public string EffectiveFocusText => A is { } a ? FocusCatalog.Name(a.EffectiveFocus) : "—";
    public string FocusLine => A is { } a ? $"{a.Mode} · {FocusCatalog.Name(a.EffectiveFocus)} · {a.Profile.Emphasis} emphasis" : "No strategy yet";
    public string ProfileText => A?.Profile.Rationale is { Length: > 0 } r ? Capital(r) + "." : "";
    public string DirectionText => A?.Direction ?? "Waiting for game telemetry";
    public string ReasonsText => A is { Reasons.Count: > 0 } a ? string.Join("\n", a.Reasons) : "—";
    public string PendingChangeText => A?.PendingChange ?? "";
    public bool HasPendingChange => !string.IsNullOrEmpty(A?.PendingChange);
    public string MeasurementsText => A is { Measurements.Count: > 0 } a ? string.Join(" · ", a.Measurements) : "No measurements yet.";
    public string LastChangeText => A?.LastChangeAt is { } t ? $"Focus last changed {Age(t)}" : "";

    public string CurrentObjectiveText => A?.CurrentObjective is { } o ? o.Description : "No current objective";
    public string CurrentObjectiveState => A?.CurrentObjective is { } o ? $"{o.State} · {(o.Origin == ObjectiveOrigin.Automatic ? "set automatically" : "your objective")}" : "";
    public double CurrentObjectiveProgress => A?.CurrentObjective?.Progress ?? 0;
    public bool HasCurrentObjective => A?.CurrentObjective is not null;
    public string CurrentObjectiveProgressText => A?.CurrentObjective is { } o ? $"{o.CurrentText ?? "—"} ({Fmt.Pct(o.Progress)})" : "";
    public string CurrentObjectiveBlockers => A?.CurrentObjective is { Blockers.Count: > 0 } o ? string.Join("\n", o.Blockers.Select(b => "• " + b)) : "";
    public bool HasObjectiveBlockers => CurrentObjectiveBlockers.Length > 0;

    public string TopIssuesText
    {
        get
        {
            var issues = A?.Insights.Where(i => i.Kind is InsightKind.Blocker or InsightKind.Limitation).Select(i => "• " + i.Text).Take(4).ToList() ?? [];
            return issues.Count == 0 ? "No significant blocking conditions." : string.Join("\n", issues);
        }
    }

    public string ActiveModulesText => A is { Modules.Count: > 0 } a
        ? string.Join("  ·  ", a.Modules.Select(m => $"{m.Name}: {Explain.Spaced(m.Lifecycle)}"))
        : "—";

    public IReadOnlyList<InsightRow> Insights => (A?.Insights ?? []).Select(i => new InsightRow(i.Kind switch
    {
        InsightKind.Blocker => "Blocked",
        InsightKind.Limitation => "Limit",
        InsightKind.Opportunity => "Opportunity",
        _ => "Note",
    }, i.Text, i.Kind switch { InsightKind.Blocker => Err, InsightKind.Limitation => Warn, InsightKind.Opportunity => Accent, _ => Inactive })).ToList();

    public IReadOnlyList<FocusRow> FocusRows => (A?.Focuses ?? FocusCatalog.Evaluate([], [])).Select(f => new FocusRow(f.Name, f.Availability switch
    {
        FocusAvailability.Available => "Available",
        FocusAvailability.Partial => "Partly automated",
        FocusAvailability.Unavailable => "Unavailable now",
        _ => "Not implemented",
    }, f.Detail, f.Availability switch
    {
        FocusAvailability.Available => Healthy,
        FocusAvailability.Partial => Accent,
        FocusAvailability.Unavailable => Warn,
        _ => Inactive,
    })).ToList();

    // ------------------------------------------------------------------ objectives
    private ObjectiveType SelectedObjectiveType => ObjectiveChoiceIds[Math.Max(0, Array.IndexOf(ObjectiveTypeChoices, ObjectiveTypeInput))];
    public string ObjectiveTargetHint => ObjectiveCatalog.Get(SelectedObjectiveType) is var i
        ? (i.TargetLabel.Length > 0 ? $"Target: {i.TargetLabel}. " : "") + i.Note
        : "";
    public bool ObjectiveNeedsValue => SelectedObjectiveType is ObjectiveType.HackingLevel or ObjectiveType.Money or ObjectiveType.ExecutionRam or ObjectiveType.FactionReputation;
    public bool ObjectiveNeedsName => SelectedObjectiveType is ObjectiveType.Program or ObjectiveType.FactionMembership or ObjectiveType.FactionReputation or ObjectiveType.Augmentation;

    public IReadOnlyList<ObjectiveRow> ObjectiveRows => (A?.Objectives ?? [])
        .OrderBy(o => o.IsTerminal).ThenBy(o => o.Origin).ThenBy(o => o.Position).ThenByDescending(o => o.UpdatedAt)
        .Take(60)
        .Select(o =>
        {
            var detail = string.Join("\n", new[] { o.CurrentText, o.Note }.Where(x => !string.IsNullOrEmpty(x)).Concat(o.Blockers.Select(b => "• " + b)));
            var player = o.Origin == ObjectiveOrigin.Player;
            return new ObjectiveRow(o.Id, o.Description + (o.Reserve > 0 ? $" · reserve {Fmt.Money(o.Reserve)}" : ""), o.State.ToString(), o.State switch
            {
                ObjectiveState.Active => Healthy,
                ObjectiveState.Completed => Accent,
                ObjectiveState.Blocked or ObjectiveState.Failed => Err,
                ObjectiveState.Suspended => Suspended,
                ObjectiveState.Cancelled => Inactive,
                _ => Processing,
            }, o.Progress, Fmt.Pct(o.Progress), player ? $"#{o.Position}" : "auto", detail, detail.Length > 0,
                player && !o.IsTerminal, player && !o.IsTerminal && o.State != ObjectiveState.Suspended, o.State == ObjectiveState.Suspended, !o.IsTerminal && player, player);
        }).ToList();

    [RelayCommand]
    private Task AddObjective()
    {
        var type = SelectedObjectiveType;
        double? value = null;
        if (ObjectiveNeedsValue)
        {
            if (ParseAmount(ObjectiveValueInput) is not { } v) { StrategyFeedback = "Enter a target value (for money you can use k, m, b or t, e.g. 10m)."; return Task.CompletedTask; }
            value = v;
        }
        var reserve = 0.0;
        if (!string.IsNullOrWhiteSpace(ObjectiveReserveInput))
        {
            if (ParseAmount(ObjectiveReserveInput) is not { } r) { StrategyFeedback = "Enter the reserve as an amount (e.g. 200k) or leave it empty."; return Task.CompletedTask; }
            reserve = r;
        }
        return StrategyAction(async s =>
        {
            var result = await s.AddObjectiveAsync(type, value, ObjectiveNeedsName ? ObjectiveNameInput : null, reserve);
            if (result.Ok) { ObjectiveValueInput = ""; ObjectiveNameInput = ""; ObjectiveReserveInput = ""; }
            return result;
        });
    }

    [RelayCommand] private Task ObjectiveUp(string id) => StrategyAction(s => s.MoveObjectiveAsync(id, -1));
    [RelayCommand] private Task ObjectiveDown(string id) => StrategyAction(s => s.MoveObjectiveAsync(id, 1));
    [RelayCommand] private Task ObjectiveSuspend(string id) => StrategyAction(s => s.SuspendObjectiveAsync(id));
    [RelayCommand] private Task ObjectiveResume(string id) => StrategyAction(s => s.ResumeObjectiveAsync(id));
    [RelayCommand] private Task ObjectiveCancel(string id) => StrategyAction(s => s.CancelObjectiveAsync(id));
    [RelayCommand] private Task ObjectiveRemove(string id) => StrategyAction(s => s.RemoveObjectiveAsync(id));

    // ------------------------------------------------------------------ modules
    public IReadOnlyList<ModuleRow> ModuleRows => (A?.Modules ?? []).Select(m =>
    {
        var d = m.Descriptor;
        return new ModuleRow(m.Id, m.Name, Explain.Spaced(m.Lifecycle), m.Lifecycle switch
        {
            ModuleLifecycle.Active => Healthy,
            ModuleLifecycle.Starting or ModuleLifecycle.Eligible => Accent,
            ModuleLifecycle.WaitingForDependencies or ModuleLifecycle.WaitingForResources => Warn,
            ModuleLifecycle.Suspended or ModuleLifecycle.Disabled => Suspended,
            ModuleLifecycle.Failed => Err,
            _ => Inactive,
        }, Capital(m.Summary), string.Join("\n", m.Blocking.Select(b => "• " + b)), m.Blocking.Count > 0, m.Contribution.Length > 0 ? "Contribution: " + m.Contribution : "",
            d.Required ? "required" : m.Enabled ? "enabled" : "disabled", m.Enabled ? "Disable" : "Enable", !d.Required, m.Priority.ToString(),
            $"{d.Functionality} Needs: {(d.RequiredCapabilities.Count > 0 ? string.Join(", ", d.RequiredCapabilities) : "—")}. Depends on: {(d.Dependencies.Count > 0 ? string.Join(", ", d.Dependencies) : "—")}. Resources: {d.ResourceRequirements}. Health: {m.Health}.");
    }).ToList();

    [RelayCommand]
    private Task ToggleModule(string id)
    {
        var m = A?.Modules.FirstOrDefault(x => x.Id == id);
        return m is null ? Task.CompletedTask : StrategyAction(s => s.SetModulePreferenceAsync(id, !m.Enabled, null));
    }

    [RelayCommand] private Task ModulePriorityUp(string id) => ChangePriority(id, +1);
    [RelayCommand] private Task ModulePriorityDown(string id) => ChangePriority(id, -1);

    private Task ChangePriority(string id, int delta)
    {
        var m = A?.Modules.FirstOrDefault(x => x.Id == id);
        if (m is null) return Task.CompletedTask;
        var p = (ModulePriority)Math.Clamp((int)m.Priority + delta, (int)ModulePriority.Low, (int)ModulePriority.High);
        return StrategyAction(s => s.SetModulePreferenceAsync(id, null, p));
    }

    // ------------------------------------------------------------------ budget and stability
    public string BudgetText
    {
        get
        {
            var b = A?.Directive.Budget;
            if (b is null || b.Actual is null) return "No money telemetry yet.";
            return $"Game-reported money {Money(b.Actual)}{(b.Fresh ? "" : " (stale)")} · reserved {Money(b.Reserved)} (minimum {Money(b.MinimumReserve)}, objectives {Money(b.ObjectiveReserves)}) · " +
                   $"pending commitments {Money(b.PendingCommitments)} · available for automated spending {Money(b.Discretionary)}";
        }
    }

    public string SpendingNote => "No module in this version spends money: hacking and root management are free. The policy applies to future spending modules, which must ask for authorisation and revalidate funds before every purchase.";

    [RelayCommand]
    private Task SaveBudget()
    {
        if (ParseAmount(ReserveInput) is not { } r) { StrategyFeedback = "Enter the minimum reserve as an amount (e.g. 1m)."; return Task.CompletedTask; }
        return StrategyAction(s => s.SetBudgetPolicyAsync(r, AllowSpendingInput));
    }

    [RelayCommand]
    private Task SaveStability()
    {
        if (!double.TryParse(DwellInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes)) { StrategyFeedback = "Enter minutes between 1 and 120."; return Task.CompletedTask; }
        if (!double.TryParse(NetworkReserveInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct)) { StrategyFeedback = "Enter a percentage between 0 and 90."; return Task.CompletedTask; }
        return StrategyAction(async s =>
        {
            var a = await s.SetStabilityAsync(minutes);
            if (!a.Ok) return a;
            var b = await s.SetNetworkReserveAsync(pct / 100);
            return b.Ok ? (true, a.Message + " " + b.Message) : b;
        });
    }

    public string ResourcePlanText
    {
        get
        {
            var p = A?.Directive.Resources;
            if (p is null || p.TotalRooted <= 0) return "No resource plan yet.";
            var grants = p.Grants.Select(g => $"{g.Purpose}: entitled {Gb(g.Entitlement)}, holding {Gb(g.CurrentUsage)}, may place {Gb(g.AvailableNow)} now");
            return $"Worker pool {Gb(p.Pool)} (free now {Gb(p.FreeNow)}; control reserve {Gb(p.ControlReserve)}; kept free for you {Gb(p.UserReserved)})." +
                   (p.Grants.Count > 0 ? "\n" + string.Join("\n", grants) : "\nNo module is requesting worker RAM.");
        }
    }

    // ------------------------------------------------------------------ history
    public IReadOnlyList<DecisionRow> DecisionRows => S.Decisions.Take(60).Select(d =>
    {
        var details = new List<string>();
        details.AddRange(d.Reasons);
        if (d.Previous is not null || d.Current is not null) details.Add($"Before: {d.Previous ?? "—"} → after: {d.Current ?? "—"}");
        if (d.Conditions.Count > 0) details.Add("Conditions: " + string.Join(", ", d.Conditions.Select(kv => $"{kv.Key} {kv.Value}")));
        if (d.Objectives.Count > 0) details.Add("Objectives: " + string.Join("; ", d.Objectives));
        if (d.Modules.Count > 0) details.Add("Modules: " + string.Join(", ", d.Modules));
        return new DecisionRow(d.At.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture), d.Kind.ToString(), d.Summary, string.Join("\n", details),
            d.Kind switch
            {
                DecisionKind.ObjectiveBlocked or DecisionKind.AutomationSuspended or DecisionKind.ObjectiveFailed => Warn,
                DecisionKind.ObjectiveCompleted => Healthy,
                DecisionKind.FocusChanged or DecisionKind.ModeChanged => Accent,
                _ => Inactive,
            });
    }).ToList();

    // ------------------------------------------------------------------ helpers
    private async Task StrategyAction(Func<Application.Automation.SynthNodeService, Task<(bool Ok, string Message)>> action)
    {
        if (_svc is null) return;
        try
        {
            var (_, message) = await action(_svc);
            StrategyFeedback = message;
        }
        catch (Exception e) { StrategyFeedback = e.Message; }
        Refresh();
    }

    /// <summary>Parses 1500, 1.5k, 10m, 2b, 1t (invariant culture).</summary>
    public static double? ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().Replace("$", "").Replace(",", "").ToLowerInvariant();
        var mult = 1.0;
        if (t.Length > 1 && char.IsLetter(t[^1]))
        {
            mult = t[^1] switch { 'k' => 1e3, 'm' => 1e6, 'b' => 1e9, 't' => 1e12, 'q' => 1e15, _ => double.NaN };
            t = t[..^1];
        }
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !double.IsNaN(mult) && double.IsFinite(v * mult) && v >= 0 ? v * mult : null;
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
