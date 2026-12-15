using SynthNode.Core;
using SynthNode.Core.Strategy;

namespace SynthNode.Application.Automation;

/// <summary>
/// Strategic coordination in the desktop service: loads the strategy of the connected game installation,
/// feeds it observations, persists its configuration, objectives and decisions, and hands its directive to
/// the modules. All of it runs on the service's serial work loop.
/// </summary>
public sealed partial class SynthNodeService
{
    private static readonly TimeSpan TelemetryFreshFor = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan StrategyInterval = TimeSpan.FromSeconds(1);

    private StrategyEngine? _engine;
    private string? _engineGameName;
    private readonly List<StrategicDecision> _decisions = [];
    private readonly Queue<(DateTimeOffset At, double Exp)> _expSamples = new();
    private readonly Dictionary<string, int> _moduleFailures = new(StringComparer.Ordinal);
    private DateTimeOffset _nextStrategy;
    private long _plannerEpoch;
    private HackingDecision? _lastHacking;

    /// <summary>The strategy of the game installation it belongs to (the connected game, or the last one seen).</summary>
    internal StrategyEngine? Engine => _engine;

    private void LoadStrategy(string gameInstallId, string gameName)
    {
        if (_engine?.GameInstallId == gameInstallId) { _engineGameName = gameName; return; }
        PersistStrategy();
        var known = Db.HasStrategyConfiguration(gameInstallId);
        var config = Db.LoadStrategyConfiguration(gameInstallId);
        var recent = Db.RecentDecisions(gameInstallId, 200);
        _engine = new StrategyEngine(gameInstallId, config, Db.LoadObjectives(gameInstallId), recent);
        _engineGameName = gameName;
        _savedConfig = _engine.Config;
        _decisions.Clear();
        _decisions.AddRange(recent);
        _plannerEpoch = -1;
        if (!known)
        {
            Db.SaveStrategyConfiguration(gameInstallId, config);
            var others = Db.GamesWithStrategy().Count(g => g != gameInstallId);
            Log("info", "strategy", others > 0
                ? $"No strategy configuration for game {gameName} yet: defaults applied (Autonomous). The configurations of {others} other game installation(s) are kept separately and were not applied."
                : $"Strategy configuration created for game {gameName} with defaults (Autonomous).");
        }
    }

    private static bool IsWarning(StrategicDecision d) => d.Kind switch
    {
        DecisionKind.ObjectiveBlocked or DecisionKind.ObjectiveFailed or DecisionKind.AutomationSuspended => true,
        DecisionKind.ModuleStateChanged => d.Current is not (nameof(ModuleLifecycle.Active) or nameof(ModuleLifecycle.Starting) or nameof(ModuleLifecycle.Eligible)),
        _ => false,
    };

    /// <summary>The configuration last written to the database (the engine replaces it on every change).</summary>
    private StrategyConfiguration? _savedConfig;

    private void PersistStrategy()
    {
        var e = _engine;
        if (e is null) return;
        try
        {
            // Evaluation can change the configuration itself (a "return to automatic progression" objective
            // switches the mode), so changes are saved here as well as after player commands.
            if (!ReferenceEquals(e.Config, _savedConfig))
            {
                Db.SaveStrategyConfiguration(e.GameInstallId, e.Config);
                _savedConfig = e.Config;
            }
            var decisions = e.TakeDecisions();
            var (changed, deleted) = e.TakeDirtyObjectives();
            if (changed.Count > 0 || deleted.Count > 0) Db.SaveObjectives(changed, deleted);
            if (decisions.Count > 0)
            {
                Db.AddDecisions(e.GameInstallId, decisions);
                foreach (var d in decisions)
                {
                    _decisions.Insert(0, d);
                    Log(IsWarning(d) ? "warning" : "info", "strategy", d.Summary);
                }
                if (_decisions.Count > 200) _decisions.RemoveRange(200, _decisions.Count - 200);
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            Log("error", "strategy", $"Could not save strategy state: {ex.Message}");
        }
    }

    private OperationalState Operational => _session?.IsAuthenticated != true ? OperationalState.Disconnected : _phase switch
    {
        AutomationPhase.Running => OperationalState.Running,
        AutomationPhase.Paused => OperationalState.Paused,
        AutomationPhase.Reconciling => OperationalState.Reconciling,
        AutomationPhase.Stopped => OperationalState.Stopped,
        _ => OperationalState.Disconnected,
    };

    private double KernelRam => _runtime?.KernelRam ?? 0;

    private double ControlReserveRam() => _scriptRam.Where(kv => Scripts.IsProbe(kv.Key) || kv.Key == Scripts.Root).Select(kv => kv.Value)
        .OrderDescending().Take(2).DefaultIfEmpty(3.8).Sum();

    /// <summary>Evaluate the strategy now. <paramref name="workerCapacity"/> is the planning capacity when called from planning.</summary>
    private StrategyAssessment? EvaluateStrategy(IReadOnlyList<HostCapacity>? workerCapacity = null)
    {
        var e = _engine;
        if (e is null) return null;
        var now = DateTimeOffset.UtcNow;
        _nextStrategy = now + StrategyInterval;
        var game = _game?.Value;
        var net = _network?.Value;
        var capacity = workerCapacity ?? (net is null ? [] : Allocator.WithoutControlReserve(_ledger.AllCapacities(KernelRam), ControlReserveRam()));
        var minWorker = _scriptRam.Where(kv => Scripts.IsWorker(kv.Key)).Select(kv => kv.Value).DefaultIfEmpty(1.75).Min();
        var openers = game is null ? 0 : Programs.OpenerCount(game.Programs);
        var usage = _jobs.Values.Where(j => j.Purpose is not null)
            .GroupBy(j => j.Purpose!.Value).ToDictionary(g => g.Key, g => g.Sum(j => j.Threads * _scriptRam.GetValueOrDefault(j.Script, 1.75)));
        var inputs = new StrategyInputs
        {
            Now = now,
            State = Operational,
            Game = game,
            TelemetryFresh = _game is not null && _game.Age < TelemetryFreshFor,
            Network = net,
            Capabilities = CapabilityRegistry.Evaluate(CapabilityFactsNow()),
            ModuleFacts = new ModuleFacts
            {
                State = Operational,
                TelemetryAvailable = game is not null,
                NetworkObserved = net is not null,
                Programs = game?.Programs ?? new HashSet<string>(),
                Capabilities = CapabilityRegistry.Evaluate(CapabilityFactsNow()),
                HackingWorkerThreads = _jobs.Values.Where(j => Scripts.IsWorker(j.Script)).Sum(j => j.Threads),
                RootJobRunning = _rootJob is not null,
                RootCandidates = net is null || game is null ? 0 : _planner.RootCandidates(net, game).Count,
                PortLockedServers = net?.Hosts.Count(h => !h.IsHome && !h.Rooted && h.PortsRequired > openers) ?? 0,
                FreeWorkerRam = capacity.Where(c => c.Eligibility == HostEligibility.Eligible).Sum(c => c.Free),
                MinWorkerRam = minWorker,
                HostsAwaitingWorkerFiles = capacity.Count(c => c.Eligibility == HostEligibility.NotDeployed),
                RemoteApiConnected = RemoteApi.IsConnected,
                ConsecutiveFailures = new Dictionary<string, int>(_moduleFailures),
            },
            WorkerCapacity = capacity,
            ControlReserve = ControlReserveRam(),
            HackingUsage = usage,
            IncomePerSec = IncomeRate(),
            ExperiencePerSec = ExperienceRate(),
            MoneyTargets = _lastHacking?.Targets ?? [],
            ExperienceTarget = _lastHacking?.ExperienceTarget,
        };
        var a = e.Evaluate(inputs);
        PersistStrategy();
        return a;
    }

    private void RecordExperience(double? exp)
    {
        if (exp is not { } x) return;
        var now = DateTimeOffset.UtcNow;
        if (_expSamples.Count > 0 && x < _expSamples.Last().Exp) _expSamples.Clear(); // reset: experience went down
        _expSamples.Enqueue((now, x));
        while (_expSamples.Count > 2 && now - _expSamples.Peek().At > TimeSpan.FromSeconds(60)) _expSamples.Dequeue();
    }

    private double? ExperienceRate()
    {
        if (_expSamples.Count < 2 || _phase != AutomationPhase.Running) return null;
        var first = _expSamples.Peek();
        var last = _expSamples.Last();
        var seconds = (last.At - first.At).TotalSeconds;
        return seconds < 10 ? null : (last.Exp - first.Exp) / seconds;
    }

    private void ModuleSucceeded(string module) => _moduleFailures.Remove(module);

    private void ModuleFailed(string module) => _moduleFailures[module] = _moduleFailures.GetValueOrDefault(module) + 1;

    /// <summary>A fresh network snapshot gives a failed module one more attempt.</summary>
    private void RetryFailedModules()
    {
        foreach (var k in _moduleFailures.Keys.ToList())
            if (_moduleFailures[k] >= ModuleCoordinator.FailureThreshold) _moduleFailures[k] = ModuleCoordinator.FailureThreshold - 1;
    }

    // ===================================================================== commands from the interface

    private Task<(bool Ok, string Message)> StrategyCommand(Func<StrategyEngine, DateTimeOffset, (bool Ok, string Message)> action) => InvokeAsync(() =>
    {
        if (_engine is null) return Task.FromResult((false, "Connect a game first: strategy settings belong to a game installation."));
        var r = action(_engine, DateTimeOffset.UtcNow);
        if (r.Ok)
        {
            Db.SaveStrategyConfiguration(_engine.GameInstallId, _engine.Config);
            _savedConfig = _engine.Config;
        }
        EvaluateStrategy();
        return Task.FromResult(r);
    });

    public Task<(bool Ok, string Message)> SetControlModeAsync(ControlMode mode) => StrategyCommand((e, now) => e.SetMode(mode, now));

    public Task<(bool Ok, string Message)> SetFocusAsync(FocusId primary, FocusId? secondary) => StrategyCommand((e, now) => e.SetFocus(primary, secondary, now));

    public Task<(bool Ok, string Message)> AddObjectiveAsync(ObjectiveType type, double? value, string? name, double reserve) =>
        StrategyCommand((e, now) =>
        {
            var r = e.AddObjective(type, value, name, reserve, _reset.IsKnown ? _reset.CurrentNode : 0, now);
            return (r.Ok, r.Message);
        });

    public Task<(bool Ok, string Message)> MoveObjectiveAsync(string id, int delta) => StrategyCommand((e, _) => e.MoveObjective(id, delta));
    public Task<(bool Ok, string Message)> SuspendObjectiveAsync(string id) => StrategyCommand((e, now) => e.SuspendObjective(id, now));
    public Task<(bool Ok, string Message)> ResumeObjectiveAsync(string id) => StrategyCommand((e, now) => e.ResumeObjective(id, now));
    public Task<(bool Ok, string Message)> CancelObjectiveAsync(string id) => StrategyCommand((e, now) => e.CancelObjective(id, now));
    public Task<(bool Ok, string Message)> RemoveObjectiveAsync(string id) => StrategyCommand((e, _) => e.RemoveObjective(id));

    public Task<(bool Ok, string Message)> SetModulePreferenceAsync(string moduleId, bool? enabled, ModulePriority? priority) =>
        StrategyCommand((e, now) => e.SetModulePreference(moduleId, enabled, priority, now));

    public Task<(bool Ok, string Message)> SetBudgetPolicyAsync(double minimumReserve, bool allowSpending) =>
        StrategyCommand((e, now) => e.SetBudgetPolicy(minimumReserve, allowSpending, now));

    public Task<(bool Ok, string Message)> SetStabilityAsync(double minutes) => StrategyCommand((e, _) => e.SetStability(TimeSpan.FromMinutes(minutes)));

    public Task<(bool Ok, string Message)> SetNetworkReserveAsync(double share) => StrategyCommand((e, _) => e.SetNetworkReserve(share));

    /// <summary>Home RAM kept free of workers (GB), persisted as a desktop setting.</summary>
    public Task<(bool Ok, string Message)> SetHomeHeadroomAsync(double gb) => InvokeAsync(() =>
    {
        if (!(gb >= 0) || gb > 1024) return Task.FromResult((false, "Enter a number of GB between 0 and 1024."));
        _ledger.HomeHeadroom = gb;
        Db.SetSetting("resources.homeHeadroom", gb.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        return Task.FromResult((true, $"Home headroom set to {gb:0.##} GB."));
    });
}
