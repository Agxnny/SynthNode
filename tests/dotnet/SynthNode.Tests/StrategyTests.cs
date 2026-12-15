using SynthNode.Application.Persistence;
using SynthNode.Core;
using SynthNode.Core.Strategy;

namespace SynthNode.Tests;

/// <summary>Fixtures for the strategic layer: a small early-game network and inputs built like the desktop service builds them.</summary>
internal static class S
{
    public const string Game = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    public static readonly DateTimeOffset T0 = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    public static GameState G(int level = 1, double money = 1000, IEnumerable<string>? programs = null, double? exp = null, IReadOnlyList<string>? factions = null, int node = 1) =>
        new(0, new PlayerState(money, level, "Sector-12", exp, factions), new ResetState(node, 0, 0, new Dictionary<int, int>()),
            new HashSet<string>(programs ?? ["NUKE.exe"]));

    /// <summary>Early game: n00dles and foodnstuff rooted, sigma-cosmetics (5) and joesguns (10) rooted, neo-net needs a port.</summary>
    public static NetworkSnapshot EarlyNet(params HostInfo[] extra) => Net.Snapshot(0,
        new[]
        {
            Net.Host("home", 64),
            Net.Host("n00dles", 4, maxMoney: 1_750_000, money: 1_750_000, minSec: 1, sec: 1),
            Net.Host("foodnstuff", 16, maxMoney: 1_250_000, money: 1_250_000, minSec: 3, sec: 3),
            Net.Host("sigma-cosmetics", 16, level: 5, maxMoney: 1_750_000, money: 1_750_000, minSec: 3, sec: 3),
            Net.Host("joesguns", 16, level: 10, maxMoney: 2_500_000, money: 2_500_000, minSec: 5, sec: 5),
            Net.Host("neo-net", 32, rooted: false, ports: 1, level: 50, maxMoney: 12_500_000, minSec: 8, sec: 8),
        }.Concat(extra).ToArray());

    public static List<HostCapacity> Caps(NetworkSnapshot n)
    {
        var l = new ResourceLedger { HomeHeadroom = 4 };
        l.ApplySnapshot(n);
        return l.AllCapacities().ToList();
    }

    public static StrategyInputs In(GameState? game, NetworkSnapshot? net, DateTimeOffset now, OperationalState state = OperationalState.Running,
        bool fresh = true, int workerThreads = 5, IReadOnlyDictionary<string, int>? failures = null)
    {
        var caps = net is null ? [] : Caps(net);
        var openers = game is null ? 0 : Programs.OpenerCount(game.Programs);
        var capabilities = CapabilityRegistry.Evaluate(new CapabilityFacts
        {
            RuntimeAuthenticated = state != OperationalState.Disconnected, Game = game, Network = net, AutomationRunning = state == OperationalState.Running,
            ActiveWorkers = state == OperationalState.Running ? workerThreads : 0,
            Resources = new ResourceSummary(0, 0, 0, 0, caps.Sum(c => c.Free), 0, 0, 0, 0),
        });
        return new StrategyInputs
        {
            Now = now,
            State = state,
            Game = game,
            TelemetryFresh = fresh,
            Network = net,
            Capabilities = capabilities,
            WorkerCapacity = caps,
            ControlReserve = 6,
            ModuleFacts = new ModuleFacts
            {
                State = state,
                TelemetryAvailable = game is not null,
                NetworkObserved = net is not null,
                Programs = game?.Programs ?? new HashSet<string>(),
                Capabilities = capabilities,
                HackingWorkerThreads = state == OperationalState.Running ? workerThreads : 0,
                RootCandidates = net is null || game is null ? 0 : new HackingPlanner().RootCandidates(net, game).Count,
                PortLockedServers = net?.Hosts.Count(h => !h.IsHome && !h.Rooted && h.PortsRequired > openers) ?? 0,
                FreeWorkerRam = caps.Sum(c => c.Free),
                ConsecutiveFailures = failures ?? new Dictionary<string, int>(),
            },
        };
    }

    public static StrategyEngine Engine(StrategyConfiguration? config = null, IEnumerable<Objective>? objectives = null) =>
        new(Game, config ?? new StrategyConfiguration(), objectives ?? []);

    public static StrategyConfiguration Directed(FocusId focus = FocusId.AutomaticProgression) => new() { Mode = ControlMode.Directed, PrimaryFocus = focus };
}

public class AutonomousDirectorTests
{
    [Fact]
    public void Fresh_save_before_rooting_counts_rootable_targets_and_hacking_waits_for_root_management()
    {
        // Live finding: before Run, nothing but home is rooted. Rootable level-1 servers are still targets.
        var unrooted = Net.Snapshot(0, S.EarlyNet().Hosts.Select(h => h.IsHome || h.PortsRequired > 0 ? h : h with { Rooted = false }).ToArray());
        var a = S.Engine().Evaluate(S.In(S.G(1, 1000), unrooted, S.T0, OperationalState.Stopped));
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus); // R3, not "no automation can contribute" or R1
        var hacking = a.Modules.Single(m => m.Id == ModuleIds.Hacking);
        Assert.Equal(ModuleLifecycle.WaitingForDependencies, hacking.Lifecycle);
        Assert.Contains(hacking.Blocking, b => b.Contains("root management can root"));

        // With root management disabled the lack of a target is a real lock.
        var e = S.Engine(new StrategyConfiguration { Modules = new Dictionary<string, ModulePreference> { [ModuleIds.Root] = new(false) } });
        Assert.Equal(ModuleLifecycle.Locked, e.Evaluate(S.In(S.G(1, 1000), unrooted, S.T0, OperationalState.Stopped)).Modules.Single(m => m.Id == ModuleIds.Hacking).Lifecycle);
    }

    [Fact]
    public void Fresh_save_prioritises_money_because_port_openers_are_unaffordable()
    {
        var e = S.Engine();
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus);
        Assert.Equal(HackingEmphasis.Money, a.Profile.Emphasis);
        Assert.Contains(a.Reasons, r => r.StartsWith("Money generation prioritised because insufficient funds are limiting progression", StringComparison.Ordinal));
        Assert.Contains(a.Reasons, r => r.Contains("BruteSSH.exe") && r.Contains("$500k"));
        Assert.Equal(ObjectiveType.Money, a.CurrentObjective?.Type);
        Assert.Equal(500_000, a.CurrentObjective?.TargetValue);
        Assert.Equal(ObjectiveOrigin.Automatic, a.CurrentObjective?.Origin);
    }

    [Fact]
    public void No_target_within_level_prioritises_experience_towards_the_first_target()
    {
        var net = Net.Snapshot(0, Net.Host("home", 64), Net.Host("joesguns", 16, level: 10, maxMoney: 2_500_000, money: 2_500_000, minSec: 5, sec: 5));
        var a = S.Engine().Evaluate(S.In(S.G(3, 1000), net, S.T0));
        Assert.Equal(FocusId.HackingExperience, a.EffectiveFocus);
        Assert.Equal(HackingEmphasis.Experience, a.Profile.Emphasis);
        Assert.Contains(a.Reasons, r => r.Contains("no rooted server with money is within hacking level 3"));
        Assert.Equal(ObjectiveType.HackingLevel, a.CurrentObjective?.Type);
        Assert.Equal(10, a.CurrentObjective?.TargetValue);
    }

    [Fact]
    public void Much_better_target_gated_by_level_prioritises_experience()
    {
        var net = S.EarlyNet(Net.Host("phantasy", 32, level: 15, maxMoney: 60_000_000, money: 60_000_000, minSec: 10, sec: 10));
        var a = S.Engine().Evaluate(S.In(S.G(20, 10_000_000, ["NUKE.exe", "BruteSSH.exe"]), net, S.T0));
        Assert.Equal(FocusId.HackingExperience, a.EffectiveFocus);
        Assert.Contains(a.Reasons, r => r.StartsWith("Hacking experience prioritised because more profitable targets require a higher hacking level: phantasy", StringComparison.Ordinal));
        Assert.Equal(30, a.CurrentObjective?.TargetValue); // preferred (≤ half the level) from level 2 × 15
    }

    [Fact]
    public void Without_a_single_bottleneck_progression_is_balanced()
    {
        var a = S.Engine().Evaluate(S.In(S.G(1, 1_000_000), S.EarlyNet(), S.T0));
        Assert.Equal(FocusId.BalancedProgression, a.EffectiveFocus);
        Assert.Equal(HackingEmphasis.Balanced, a.Profile.Emphasis);
        Assert.Null(a.CurrentObjective);
        Assert.Contains(a.Insights, i => i.Kind == InsightKind.Opportunity && i.Text.Contains("You can afford BruteSSH.exe"));
    }

    [Fact]
    public void Unavailable_hacking_keeps_the_focus_and_reports_why()
    {
        var e = S.Engine(new StrategyConfiguration { Modules = new Dictionary<string, ModulePreference> { [ModuleIds.Hacking] = new(false) } });
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Equal("No automation can contribute", a.Direction);
        Assert.Contains(a.Insights, i => i.Kind == InsightKind.Blocker && i.Text.StartsWith("Basic hacking", StringComparison.Ordinal));
        Assert.DoesNotContain(ModuleIds.Hacking, a.Directive.EnabledModules);
    }
}

public class StabilityTests
{
    [Fact]
    public void Rule_driven_change_waits_for_confirmation_and_minimum_dwell()
    {
        var e = S.Engine();
        e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Single(e.TakeDecisions(), d => d.Kind == DecisionKind.FocusChanged);

        // The port-locked server was rooted by the player: the rules prefer balanced, but the change is held back.
        // (Completing the automatic money objective would instead force an immediate reassessment.)
        var rooted = Net.Snapshot(0, S.EarlyNet().Hosts.Select(h => h.Hostname == "neo-net" ? h with { Rooted = true } : h).ToArray());
        var a = e.Evaluate(S.In(S.G(1, 1000), rooted, S.T0.AddSeconds(5)));
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus);
        Assert.NotNull(a.PendingChange);
        a = e.Evaluate(S.In(S.G(1, 1000), rooted, S.T0.AddSeconds(60)));
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus); // confirmed, but the 5 minute dwell is not over
        Assert.DoesNotContain(e.TakeDecisions(), d => d.Kind == DecisionKind.FocusChanged);

        a = e.Evaluate(S.In(S.G(1, 1000), rooted, S.T0.AddMinutes(5).AddSeconds(1)));
        Assert.Equal(FocusId.BalancedProgression, a.EffectiveFocus);
        var d = Assert.Single(e.TakeDecisions(), x => x.Kind == DecisionKind.FocusChanged);
        Assert.Equal("Balanced progression prioritised (was Money generation). Balanced progression.", d.Summary);
        Assert.Contains("Money generation", d.Previous);
    }

    [Fact]
    public void A_brief_fluctuation_does_not_change_the_focus()
    {
        var e = S.Engine(new StrategyConfiguration { MinimumFocusDwell = TimeSpan.FromMinutes(1) });
        e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        e.Evaluate(S.In(S.G(1, 600_000), S.EarlyNet(), S.T0.AddMinutes(2)));        // candidate: balanced
        e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddMinutes(2).AddSeconds(10))); // back to money: pending cleared
        var a = e.Evaluate(S.In(S.G(1, 600_000), S.EarlyNet(), S.T0.AddMinutes(2).AddSeconds(35))); // new candidate window starts again
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus);
    }

    [Fact]
    public void Repeated_evaluations_without_change_record_nothing()
    {
        var e = S.Engine();
        e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        e.TakeDecisions();
        for (var i = 1; i <= 50; i++) e.Evaluate(S.In(S.G(1, 1000 + i), S.EarlyNet(), S.T0.AddSeconds(i)));
        Assert.Empty(e.TakeDecisions());
    }

    [Fact]
    public void New_programs_force_an_immediate_reassessment()
    {
        var e = S.Engine();
        e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        // BruteSSH bought in game: the opener bottleneck is gone; capability changes bypass the dwell.
        var a = e.Evaluate(S.In(S.G(1, 1000, ["NUKE.exe", "BruteSSH.exe"]), S.EarlyNet(), S.T0.AddSeconds(10)));
        Assert.NotEqual(FocusId.MoneyGeneration, a.EffectiveFocus == FocusId.MoneyGeneration && a.Reasons.Any(r => r.Contains("BruteSSH")) ? FocusId.MoneyGeneration : FocusId.BalancedProgression);
        var d = e.TakeDecisions().Last(x => x.Kind == DecisionKind.FocusChanged);
        Assert.Contains(d.Reasons, r => r.Contains("new programs available"));
    }
}

public class ControlModeTests
{
    [Fact]
    public void Directed_focus_is_applied_immediately_and_explained()
    {
        var e = S.Engine(S.Directed());
        e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        e.TakeDecisions();
        Assert.True(e.SetFocus(FocusId.HackingExperience, null, S.T0).Ok);
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddSeconds(1)));
        Assert.Equal(FocusId.HackingExperience, a.EffectiveFocus);
        Assert.Equal(HackingProfile.ExperienceShare, a.Profile.MoneyShare);
        Assert.Contains(e.TakeDecisions(), d => d.Kind == DecisionKind.FocusChanged && d.Reasons.Any(r => r.Contains("you selected Hacking experience")));
    }

    [Fact]
    public void Directed_automatic_progression_keeps_the_automatic_objective_without_churn()
    {
        var e = S.Engine();
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        var auto = a.CurrentObjective!;
        Assert.Equal(ObjectiveOrigin.Automatic, auto.Origin);
        e.TakeDecisions();
        Assert.True(e.SetMode(ControlMode.Directed, S.T0.AddSeconds(1)).Ok);
        a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddSeconds(2)));
        Assert.Equal(auto.Id, a.CurrentObjective!.Id); // the same objective, not cancelled and re-created
        Assert.DoesNotContain(e.TakeDecisions(), d => d.Kind == DecisionKind.ObjectiveActivated);

        // A fixed focus replaces rule-based direction, so the automatic objective is withdrawn.
        Assert.True(e.SetFocus(FocusId.HackingExperience, null, S.T0.AddSeconds(3)).Ok);
        a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddSeconds(4)));
        Assert.Null(a.CurrentObjective);
        Assert.Equal(ObjectiveState.Cancelled, e.Objectives.Single(o => o.Id == auto.Id).State);
    }

    [Fact]
    public void Secondary_priority_blends_the_emphasis()
    {
        var e = S.Engine(S.Directed());
        e.SetFocus(FocusId.MoneyGeneration, FocusId.HackingExperience, S.T0);
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Equal(0.75 * 1 + 0.25 * 0.1, a.Profile.MoneyShare, 6);
        Assert.Equal(HackingEmphasis.Balanced, a.Profile.Emphasis);
    }

    [Fact]
    public void Focus_cannot_be_chosen_in_autonomous_mode_and_unimplemented_focuses_are_refused()
    {
        var auto = S.Engine();
        Assert.False(auto.SetFocus(FocusId.MoneyGeneration, null, S.T0).Ok);
        var directed = S.Engine(S.Directed());
        directed.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        var r = directed.SetFocus(FocusId.GangDevelopment, null, S.T0);
        Assert.False(r.Ok);
        Assert.Contains("not implemented", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(directed.SetFocus(FocusId.MoneyGeneration, FocusId.MoneyGeneration, S.T0).Ok);
    }

    [Fact]
    public void Manual_mode_keeps_the_players_emphasis_whatever_the_rules_say()
    {
        var e = S.Engine(new StrategyConfiguration { Mode = ControlMode.Manual, PrimaryFocus = FocusId.MoneyGeneration });
        var net = Net.Snapshot(0, Net.Host("home", 64), Net.Host("joesguns", 16, level: 10, maxMoney: 2_500_000, money: 2_500_000, minSec: 5, sec: 5));
        var a = e.Evaluate(S.In(S.G(3, 1000), net, S.T0)); // autonomous rules would choose experience here
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus);
        Assert.Null(a.CurrentObjective);
        Assert.False(e.SetFocus(FocusId.CustomObjectives, null, S.T0).Ok);
    }

    [Fact]
    public void Mode_change_reevaluates_invalidates_plans_and_never_enables_disabled_modules()
    {
        var config = new StrategyConfiguration { Modules = new Dictionary<string, ModulePreference> { [ModuleIds.Root] = new(false, ModulePriority.Low) } };
        var e = S.Engine(config);
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Equal(ObjectiveOrigin.Automatic, a.CurrentObjective?.Origin);
        var epoch = e.Epoch;
        e.TakeDecisions();

        Assert.True(e.SetMode(ControlMode.Manual, S.T0.AddSeconds(1)).Ok);
        a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddSeconds(2)));
        Assert.True(e.Epoch > epoch);
        Assert.False(e.Config.Module(ModuleIds.Root).Enabled);
        Assert.Equal(ModulePriority.Low, e.Config.Module(ModuleIds.Root).Priority);
        Assert.Equal(ModuleLifecycle.Disabled, a.Modules.First(m => m.Id == ModuleIds.Root).Lifecycle);
        Assert.Null(a.CurrentObjective);
        Assert.Contains(e.Objectives, o => o.Origin == ObjectiveOrigin.Automatic && o.State == ObjectiveState.Cancelled);
        var d = e.TakeDecisions();
        Assert.Contains(d, x => x.Kind == DecisionKind.ModeChanged && x.Previous == "Autonomous" && x.Current == "Manual");

        e.SetMode(ControlMode.Autonomous, S.T0.AddSeconds(3));
        Assert.False(e.Config.Module(ModuleIds.Root).Enabled);
    }

    [Fact]
    public void Network_discovery_cannot_be_disabled_but_other_modules_can()
    {
        var e = S.Engine();
        Assert.False(e.SetModulePreference(ModuleIds.Network, false, null, S.T0).Ok);
        Assert.True(e.SetModulePreference(ModuleIds.Hacking, false, null, S.T0).Ok);
        Assert.True(e.SetModulePreference(ModuleIds.Hacking, null, ModulePriority.High, S.T0).Ok);
        Assert.Equal(new ModulePreference(false, ModulePriority.High), e.Config.Module(ModuleIds.Hacking));
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.DoesNotContain(ModuleIds.Hacking, a.Directive.EnabledModules);
        Assert.Empty(a.Directive.Resources.Grants);
    }
}

public class ObjectiveTests
{
    [Theory]
    [InlineData(ObjectiveType.HackingLevel, 0.0, null)]
    [InlineData(ObjectiveType.HackingLevel, 10.5, null)]
    [InlineData(ObjectiveType.Money, -1.0, null)]
    [InlineData(ObjectiveType.ExecutionRam, null, null)]
    [InlineData(ObjectiveType.Program, null, "rm -rf.exe")]
    [InlineData(ObjectiveType.FactionMembership, null, "")]
    public void Invalid_objectives_are_rejected(ObjectiveType type, double? value, string? name)
    {
        var (o, error) = ObjectiveCatalog.Create(type, value, name, S.Game, 1, S.T0);
        Assert.Null(o);
        Assert.NotNull(error);
    }

    [Fact]
    public void Objectives_describe_their_target_and_support()
    {
        var (o, _) = ObjectiveCatalog.Create(ObjectiveType.Money, 10_000_000, null, S.Game, 1, S.T0);
        Assert.Equal("Accumulate $10m", o!.Description);
        Assert.Equal(ObjectiveSupport.Automated, o.Info.Support);
        Assert.Equal(ObjectiveSupport.Unsupported, ObjectiveCatalog.Get(ObjectiveType.Augmentation).Support);
        Assert.Equal(ObjectiveSupport.TrackedOnly, ObjectiveCatalog.Get(ObjectiveType.Program).Support);
    }

    [Fact]
    public void Progress_is_measured_from_telemetry_and_completion_needs_fresh_data()
    {
        var e = S.Engine(S.Directed());
        e.AddObjective(ObjectiveType.HackingLevel, 50, null, 0, 1, S.T0);
        var a = e.Evaluate(S.In(S.G(25, 1000), S.EarlyNet(), S.T0));
        Assert.Equal(ObjectiveState.Active, a.CurrentObjective!.State);
        Assert.Equal(0.5, a.CurrentObjective.Progress, 6);
        Assert.Equal(FocusId.HackingExperience, a.EffectiveFocus);
        Assert.Contains(e.TakeDecisions(), d => d.Kind == DecisionKind.ObjectiveActivated);

        a = e.Evaluate(S.In(S.G(50, 1000), S.EarlyNet(), S.T0.AddSeconds(5), fresh: false));
        Assert.NotEqual(ObjectiveState.Completed, a.CurrentObjective!.State);
        Assert.Contains(a.CurrentObjective.Blockers, b => b.Contains("fresh telemetry"));

        e.Evaluate(S.In(S.G(50, 1000), S.EarlyNet(), S.T0.AddSeconds(10)));
        var done = e.Objectives.Single(o => o.Origin == ObjectiveOrigin.Player);
        Assert.Equal(ObjectiveState.Completed, done.State);
        Assert.Equal(S.T0.AddSeconds(10), done.CompletedAt);
        var d = Assert.Single(e.TakeDecisions(), x => x.Kind == DecisionKind.ObjectiveCompleted);
        Assert.Equal("Objective completed because the required hacking level was reached: Reach hacking level 50.", d.Summary);
    }

    [Fact]
    public void Queue_advances_in_order_and_can_return_to_automatic_progression()
    {
        var e = S.Engine(S.Directed());
        e.AddObjective(ObjectiveType.HackingLevel, 100, null, 0, 1, S.T0);
        e.AddObjective(ObjectiveType.Money, 10_000_000, null, 0, 1, S.T0);
        e.AddObjective(ObjectiveType.ExecutionRam, 64, null, 0, 1, S.T0);
        e.AddObjective(ObjectiveType.ReturnToAutomatic, null, null, 0, 1, S.T0);

        // Money is met first, but the queue is ordered: it is not completed out of order.
        var a = e.Evaluate(S.In(S.G(40, 20_000_000), S.EarlyNet(), S.T0));
        Assert.Equal("Reach hacking level 100", a.CurrentObjective!.Description);
        Assert.Equal(ObjectiveState.Pending, e.Objectives.Single(o => o.Type == ObjectiveType.Money).State);

        a = e.Evaluate(S.In(S.G(100, 20_000_000), S.EarlyNet(), S.T0.AddSeconds(5)));
        Assert.Equal(ObjectiveState.Completed, e.Objectives.Single(o => o.Type == ObjectiveType.Money).State);
        // 64 GB of execution RAM: the early network has 4+16+16+16+64 = 116 GB rooted, so it completes too.
        Assert.Equal(ObjectiveState.Completed, e.Objectives.Single(o => o.Type == ObjectiveType.ExecutionRam).State);
        Assert.Equal(ControlMode.Autonomous, e.Config.Mode);
        Assert.All(e.Objectives, o => Assert.Equal(ObjectiveState.Completed, o.State));
        var decisions = e.TakeDecisions();
        Assert.Contains(decisions, d => d.Kind == DecisionKind.ModeChanged && d.Current == "Autonomous");
        Assert.Equal(4, decisions.Count(d => d.Kind == DecisionKind.ObjectiveCompleted)); // three outcomes + the return-to-automatic entry
    }

    [Fact]
    public void Blocked_objective_is_reported_not_abandoned_and_completes_when_the_player_acts()
    {
        var e = S.Engine(S.Directed());
        e.AddObjective(ObjectiveType.Program, null, "BruteSSH.exe", 0, 1, S.T0);
        e.AddObjective(ObjectiveType.Money, 1_000_000, null, 0, 1, S.T0);
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Equal(ObjectiveState.Blocked, a.CurrentObjective!.State);
        Assert.Equal("Acquire BruteSSH.exe", a.CurrentObjective.Description);
        Assert.Contains(a.CurrentObjective.Blockers, b => b.Contains("does not buy or create programs") && b.Contains("$500k"));
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus); // supporting focus, not an unrelated one
        Assert.Contains(a.Reasons, r => r.Contains("cannot complete it automatically"));
        var blocked = Assert.Single(e.TakeDecisions(), d => d.Kind == DecisionKind.ObjectiveBlocked);
        Assert.StartsWith("Objective blocked because no SynthNode module can achieve it", blocked.Summary);

        // Still blocked later: it stays at the head.
        a = e.Evaluate(S.In(S.G(1, 2_000_000), S.EarlyNet(), S.T0.AddMinutes(10)));
        Assert.Equal("Acquire BruteSSH.exe", a.CurrentObjective!.Description);

        a = e.Evaluate(S.In(S.G(1, 2_000_000, ["NUKE.exe", "BruteSSH.exe"]), S.EarlyNet(), S.T0.AddMinutes(11)));
        Assert.Equal(ObjectiveState.Completed, e.Objectives.First(o => o.Type == ObjectiveType.Program).State);
        Assert.Equal(ObjectiveState.Completed, e.Objectives.First(o => o.Type == ObjectiveType.Money).State);
    }

    [Fact]
    public void Unsupported_objectives_are_blocked_with_a_reason()
    {
        var e = S.Engine(S.Directed());
        e.AddObjective(ObjectiveType.Augmentation, null, "CashRoot Starter Kit", 0, 1, S.T0);
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Equal(ObjectiveState.Blocked, a.CurrentObjective!.State);
        Assert.Contains(a.CurrentObjective.Blockers, b => b.StartsWith("Unsupported", StringComparison.Ordinal));
        Assert.StartsWith("Objective blocked because it is not supported in this version", e.TakeDecisions().Single(d => d.Kind == DecisionKind.ObjectiveBlocked).Summary);
    }

    [Fact]
    public void Faction_membership_is_tracked_from_telemetry()
    {
        var e = S.Engine(S.Directed());
        e.AddObjective(ObjectiveType.FactionMembership, null, "CyberSec", 0, 1, S.T0);
        Assert.Equal(ObjectiveState.Blocked, e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0)).CurrentObjective!.State);
        e.Evaluate(S.In(S.G(1, 1000, factions: ["CyberSec"]), S.EarlyNet(), S.T0.AddSeconds(1)));
        Assert.Equal(ObjectiveState.Completed, e.Objectives.Single(o => o.Origin == ObjectiveOrigin.Player).State);
    }

    [Fact]
    public void Suspend_resume_move_cancel_and_remove()
    {
        var e = S.Engine(S.Directed());
        var first = e.AddObjective(ObjectiveType.HackingLevel, 100, null, 0, 1, S.T0).Objective!;
        var second = e.AddObjective(ObjectiveType.Money, 1e9, null, 0, 1, S.T0).Objective!;
        Assert.Equal(first.Id, e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0)).CurrentObjective!.Id);

        Assert.True(e.SuspendObjective(first.Id, S.T0).Ok);
        Assert.Equal(second.Id, e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddSeconds(1))).CurrentObjective!.Id);
        Assert.True(e.ResumeObjective(first.Id, S.T0).Ok);
        Assert.True(e.MoveObjective(second.Id, -1).Ok);
        Assert.Equal(second.Id, e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddSeconds(2))).CurrentObjective!.Id);

        Assert.True(e.CancelObjective(second.Id, S.T0).Ok);
        Assert.False(e.CancelObjective(second.Id, S.T0).Ok);
        Assert.Equal(first.Id, e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddSeconds(3))).CurrentObjective!.Id);
        Assert.True(e.RemoveObjective(second.Id).Ok);
        var (_, deleted) = e.TakeDirtyObjectives();
        Assert.Contains(second.Id, deleted);
    }

    [Fact]
    public void Queue_is_tracked_but_does_not_direct_strategy_outside_directed_mode()
    {
        var e = S.Engine();
        e.AddObjective(ObjectiveType.HackingLevel, 100, null, 0, 1, S.T0);
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        var o = e.Objectives.Single(x => x.Origin == ObjectiveOrigin.Player);
        Assert.Equal(ObjectiveState.Pending, o.State);
        Assert.Contains("Directed mode", o.Note);
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus);
        // Completion is still recognised.
        e.Evaluate(S.In(S.G(100, 1000), S.EarlyNet(), S.T0.AddSeconds(1)));
        Assert.Equal(ObjectiveState.Completed, e.Objectives.Single(x => x.Origin == ObjectiveOrigin.Player).State);
    }

    [Fact]
    public void Execution_ram_objective_is_blocked_when_nothing_more_can_be_rooted()
    {
        var e = S.Engine(S.Directed());
        e.AddObjective(ObjectiveType.ExecutionRam, 1024, null, 0, 1, S.T0);
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Equal(ObjectiveState.Blocked, a.CurrentObjective!.State);
        Assert.Contains(a.CurrentObjective.Blockers, b => b.Contains("Buying servers, upgrading home and buying port openers are not automated"));
        Assert.Equal(FocusId.InfrastructureExpansion, a.EffectiveFocus);
    }
}

public class ModuleCoordinatorTests
{
    private static ModuleReport M(ModuleFacts f, string id, StrategyConfiguration? c = null) =>
        ModuleCoordinator.Evaluate(f, c ?? new StrategyConfiguration()).Single(m => m.Id == id);

    private static ModuleFacts Facts(OperationalState state = OperationalState.Running, int threads = 0, double free = 100, bool nuke = true, int roots = 0, int failures = 0) => new()
    {
        State = state, TelemetryAvailable = true, NetworkObserved = true, HackingWorkerThreads = threads, FreeWorkerRam = free,
        Programs = new HashSet<string>(nuke ? ["NUKE.exe"] : []), RootCandidates = roots,
        ConsecutiveFailures = new Dictionary<string, int> { [ModuleIds.Hacking] = failures },
    };

    [Fact]
    public void Lifecycle_follows_preferences_game_state_and_resources()
    {
        Assert.Equal(ModuleLifecycle.Active, M(Facts(threads: 4), ModuleIds.Hacking).Lifecycle);
        Assert.Equal(ModuleLifecycle.Starting, M(Facts(), ModuleIds.Hacking).Lifecycle);
        Assert.Equal(ModuleLifecycle.WaitingForResources, M(Facts(free: 1), ModuleIds.Hacking).Lifecycle);
        Assert.Equal(ModuleLifecycle.Eligible, M(Facts(OperationalState.Stopped), ModuleIds.Hacking).Lifecycle);
        Assert.Equal(ModuleLifecycle.Suspended, M(Facts(OperationalState.Paused), ModuleIds.Hacking).Lifecycle);
        Assert.Equal(ModuleLifecycle.Suspended, M(Facts(OperationalState.Disconnected), ModuleIds.Hacking).Lifecycle);
        Assert.Equal(ModuleLifecycle.Failed, M(Facts(failures: ModuleCoordinator.FailureThreshold), ModuleIds.Hacking).Lifecycle);
        Assert.Equal(ModuleLifecycle.Locked, M(Facts(nuke: false), ModuleIds.Root).Lifecycle);
        Assert.Equal(ModuleLifecycle.Starting, M(Facts(roots: 3), ModuleIds.Root).Lifecycle);
        Assert.Equal(ModuleLifecycle.WaitingForDependencies, M(Facts() with { TelemetryAvailable = false }, ModuleIds.Hacking).Lifecycle);
        var disabled = new StrategyConfiguration { Modules = new Dictionary<string, ModulePreference> { [ModuleIds.Hacking] = new(false) } };
        Assert.Equal(ModuleLifecycle.Disabled, M(Facts(threads: 4), ModuleIds.Hacking, disabled).Lifecycle);
        Assert.Equal(ModuleLifecycle.Active, M(Facts(), ModuleIds.Network, new StrategyConfiguration { Modules = new Dictionary<string, ModulePreference> { [ModuleIds.Network] = new(false) } }).Lifecycle);
    }

    [Fact]
    public void Waiting_for_resources_names_hosts_that_need_worker_files_and_the_remote_api()
    {
        var m = M(Facts(free: 0) with { HostsAwaitingWorkerFiles = 7, RemoteApiConnected = false }, ModuleIds.Hacking);
        Assert.Equal(ModuleLifecycle.WaitingForResources, m.Lifecycle);
        Assert.Contains(m.Blocking, b => b.StartsWith("7 rooted host(s) need worker files", StringComparison.Ordinal) && b.Contains("Remote API"));
        Assert.Contains(M(Facts(free: 0) with { HostsAwaitingWorkerFiles = 2 }, ModuleIds.Hacking).Blocking, b => b.Contains("waiting for worker files"));
    }

    [Fact]
    public void Locked_hacking_reports_the_capability_reason()
    {
        var f = Facts() with { Capabilities = [new CapabilityView("hacking.basic", "Basic hacking", "Hacking", CapabilityStatus.MissingPrerequisite, "no rooted target within hacking level")] };
        var m = M(f, ModuleIds.Hacking);
        Assert.Equal(ModuleLifecycle.Locked, m.Lifecycle);
        Assert.Contains("No rooted target within hacking level.", m.Blocking);
        Assert.False(m.CanContribute);
    }

    [Fact]
    public void Every_module_describes_its_participation()
    {
        foreach (var d in ModuleCoordinator.Descriptors)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Functionality));
            Assert.False(string.IsNullOrWhiteSpace(d.ResourceRequirements));
            Assert.NotEmpty(d.Focuses);
            Assert.False(d.Spends);
        }
        Assert.True(ModuleCoordinator.Descriptor(ModuleIds.Network).Required);
    }

    [Fact]
    public void Waiting_for_resources_is_recorded_once_it_persists()
    {
        var e = S.Engine();
        var full = Net.Snapshot(0, Net.Host("home", 8, used: 8), Net.Host("n00dles", 4, used: 4, maxMoney: 1_750_000, money: 1_750_000), Net.Host("neo-net", 32, rooted: false, ports: 1));
        e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0, workerThreads: 0));
        e.TakeDecisions();
        e.Evaluate(S.In(S.G(1, 1000), full, S.T0.AddSeconds(1), workerThreads: 0));
        Assert.DoesNotContain(e.TakeDecisions(), d => d.Kind == DecisionKind.ModuleStateChanged);
        e.Evaluate(S.In(S.G(1, 1000), full, S.T0.AddSeconds(40), workerThreads: 0));
        var d = Assert.Single(e.TakeDecisions(), x => x.Kind == DecisionKind.ModuleStateChanged);
        Assert.Equal("Basic hacking waiting because execution resources are unavailable.", d.Summary);
    }
}

public class FocusAvailabilityTests
{
    [Fact]
    public void Only_implemented_focuses_are_selectable_and_game_locks_are_explained()
    {
        var modules = ModuleCoordinator.Evaluate(new ModuleFacts { State = OperationalState.Running, TelemetryAvailable = true, NetworkObserved = true, Programs = new HashSet<string> { "NUKE.exe" }, FreeWorkerRam = 10 }, new StrategyConfiguration());
        var caps = new[] { new CapabilityView("game.gang", "Gang", "Game systems", CapabilityStatus.MissingPrerequisite, "requires BitNode 2 or Source-File 2") };
        var f = FocusCatalog.Evaluate(modules, caps);
        Assert.Equal(20, f.Count);
        Assert.Equal(FocusAvailability.Available, f.Single(x => x.Id == FocusId.MoneyGeneration).Availability);
        Assert.Equal(FocusAvailability.Partial, f.Single(x => x.Id == FocusId.InfrastructureExpansion).Availability);
        var gang = f.Single(x => x.Id == FocusId.GangDevelopment);
        Assert.Equal(FocusAvailability.NotImplemented, gang.Availability);
        Assert.False(gang.Selectable);
        Assert.Contains("locked (requires BitNode 2", gang.Detail);
        Assert.All(f.Where(x => !FocusCatalog.Get(x.Id).Implemented), x => Assert.False(x.Selectable));
    }

    [Fact]
    public void Hacking_focuses_are_unavailable_when_hacking_cannot_contribute()
    {
        var modules = ModuleCoordinator.Evaluate(new ModuleFacts { State = OperationalState.Running, TelemetryAvailable = true, NetworkObserved = true },
            new StrategyConfiguration { Modules = new Dictionary<string, ModulePreference> { [ModuleIds.Hacking] = new(false) } });
        var f = FocusCatalog.Evaluate(modules, []);
        Assert.Equal(FocusAvailability.Unavailable, f.Single(x => x.Id == FocusId.HackingExperience).Availability);
        Assert.Contains("disabled by you", f.Single(x => x.Id == FocusId.HackingExperience).Detail);
        Assert.Equal(FocusAvailability.Available, f.Single(x => x.Id == FocusId.CustomObjectives).Availability);
    }
}

public class BudgetManagerTests
{
    private static BudgetManager Budget(double money = 10_000_000, double reserve = 1_000_000, bool allow = true, ModuleSpendingPolicy? policy = null)
    {
        var b = new BudgetManager
        {
            Policy = new BudgetPolicy
            {
                MinimumReserve = reserve, AllowAutomatedSpending = allow,
                Modules = new Dictionary<string, ModuleSpendingPolicy> { ["servers"] = policy ?? new ModuleSpendingPolicy(true, 5_000_000, 8_000_000) },
            },
        };
        b.Observe(money, 1000, fresh: true);
        return b;
    }

    [Fact]
    public void Objective_reserve_never_creates_purchasing_power()
    {
        // Review finding: $100 observed, $50 minimum reserve, $1,000 objective reserve.
        var b = Budget(money: 100, reserve: 50, policy: new ModuleSpendingPolicy(true, null, null));
        b.SetObjectiveReserves([("o1", 1000)]);
        var big = b.Authorize("servers", 1000, "server", S.T0, "o1");
        Assert.False(big.Approved);
        Assert.Equal(BudgetRejection.InsufficientFunds, big.Rejection);
        var ok = b.Authorize("servers", 50, "server", S.T0, "o1"); // cash 100 − minimum 50
        Assert.True(ok.Approved);
        Assert.False(b.Authorize("servers", 1, "server", S.T0, "o1").Approved);

        // Revalidation applies the same bound after the money drops.
        b.Observe(60, 2000, fresh: true);
        Assert.False(b.Revalidate(ok.CommitmentId!).Approved);
    }

    [Fact]
    public void View_distinguishes_actual_reserved_pending_and_discretionary()
    {
        var b = Budget();
        b.SetObjectiveReserves([("o1", 2_000_000)]);
        Assert.True(b.Authorize("servers", 1_500_000, "server", S.T0).Approved);
        var v = b.View();
        Assert.Equal(10_000_000, v.Actual);
        Assert.Equal(3_000_000, v.Reserved);
        Assert.Equal(1_500_000, v.PendingCommitments);
        Assert.Equal(5_500_000, v.Discretionary);
    }

    [Theory]
    [InlineData(false, "servers", 1_000.0, BudgetRejection.SpendingDisabled)]
    [InlineData(true, "hacking", 1_000.0, BudgetRejection.ModuleNotPermitted)]
    [InlineData(true, "servers", 6_000_000.0, BudgetRejection.ExceedsModuleLimit)]
    [InlineData(true, "servers", 0.0, BudgetRejection.InvalidAmount)]
    public void Requests_are_rejected_with_a_reason(bool allow, string module, double amount, BudgetRejection expected)
    {
        var r = Budget(allow: allow).Authorize(module, amount, "test", S.T0);
        Assert.False(r.Approved);
        Assert.Equal(expected, r.Rejection);
        Assert.False(string.IsNullOrWhiteSpace(r.Reason));
    }

    [Fact]
    public void Pending_commitments_are_counted_once_and_limit_further_spending()
    {
        var b = Budget(money: 10_000_000, reserve: 1_000_000, policy: new ModuleSpendingPolicy(true));
        Assert.True(b.Authorize("servers", 5_000_000, "a", S.T0).Approved);
        var second = b.Authorize("servers", 5_000_000, "b", S.T0);
        Assert.False(second.Approved);
        Assert.Equal(BudgetRejection.InsufficientFunds, second.Rejection);
        Assert.Equal(4_000_000, b.View().Discretionary);
    }

    [Fact]
    public void Module_outstanding_limit_applies_across_requests()
    {
        var b = Budget();
        Assert.True(b.Authorize("servers", 4_000_000, "a", S.T0).Approved);
        Assert.Equal(BudgetRejection.ExceedsModuleOutstanding, b.Authorize("servers", 4_500_000, "b", S.T0).Rejection);
    }

    [Fact]
    public void Commitment_for_an_objective_draws_from_its_reserve_without_double_counting()
    {
        var b = Budget(money: 3_000_000, reserve: 0, policy: new ModuleSpendingPolicy(true));
        b.SetObjectiveReserves([("tor", 2_000_000)]);
        Assert.Equal(1_000_000, b.View().Discretionary);
        Assert.True(b.Authorize("servers", 1_500_000, "TOR", S.T0, objectiveId: "tor").Approved);
        Assert.Equal(1_000_000, b.View().Discretionary); // drawn from the objective reserve
        Assert.False(b.Authorize("servers", 1_500_000, "other", S.T0).Approved);
    }

    [Fact]
    public void Settled_spending_is_dropped_once_telemetry_reflects_it_and_revalidation_uses_fresh_money()
    {
        var b = Budget(money: 10_000_000, reserve: 0, policy: new ModuleSpendingPolicy(true));
        var c = b.Authorize("servers", 4_000_000, "a", S.T0).CommitmentId!;
        b.Settle(c, 2000);
        b.Observe(10_000_000, 1500, true); // older than the purchase: still counted
        Assert.Equal(6_000_000, b.View().Discretionary);
        b.Observe(6_000_000, 2500, true);  // newer: the game's money reflects it
        Assert.Equal(6_000_000, b.View().Discretionary);
        Assert.Equal(0, b.View().OpenCommitments);

        var pending = b.Authorize("servers", 5_000_000, "b", S.T0).CommitmentId!;
        b.Observe(2_000_000, 3000, true); // the player spent money meanwhile
        var re = b.Revalidate(pending);
        Assert.False(re.Approved);
        Assert.Equal(BudgetRejection.InsufficientFunds, re.Rejection);
        Assert.Equal(BudgetRejection.UnknownCommitment, b.Revalidate(pending).Rejection);
    }

    [Fact]
    public void Stale_or_missing_telemetry_and_disconnects_block_spending()
    {
        var none = new BudgetManager { Policy = new BudgetPolicy { AllowAutomatedSpending = true, Modules = new Dictionary<string, ModuleSpendingPolicy> { ["servers"] = new(true) } } };
        Assert.Equal(BudgetRejection.NoTelemetry, none.Authorize("servers", 1, "x", S.T0).Rejection);
        var b = Budget(policy: new ModuleSpendingPolicy(true));
        b.Authorize("servers", 1000, "x", S.T0);
        b.ReleaseAll();
        Assert.Equal(0, b.View().PendingCommitments);
        b.MarkStale();
        Assert.Equal(BudgetRejection.StaleTelemetry, b.Authorize("servers", 1000, "x", S.T0).Rejection);
    }

    [Fact]
    public void Engine_budget_uses_game_money_and_objective_reserves()
    {
        var e = S.Engine(S.Directed() with { Budget = new BudgetPolicy { MinimumReserve = 100_000 } });
        e.AddObjective(ObjectiveType.Program, null, "BruteSSH.exe", 500_000, 1, S.T0);
        var a = e.Evaluate(S.In(S.G(1, 2_000_000), S.EarlyNet(), S.T0));
        var b = a.Directive.Budget;
        Assert.Equal(2_000_000, b.Actual);
        Assert.Equal(600_000, b.Reserved);
        Assert.Equal(1_400_000, b.Discretionary);
        Assert.Equal(BudgetRejection.SpendingDisabled, e.Budget.Authorize(ModuleIds.Hacking, 10, "x", S.T0).Rejection);
        Assert.False(e.SetBudgetPolicy(-1, false, S.T0).Ok);
        Assert.True(e.SetBudgetPolicy(250_000, true, S.T0).Ok);
        Assert.Contains(e.TakeDecisions(), d => d.Kind == DecisionKind.BudgetPolicyChanged);
    }
}

public class ResourceCoordinatorTests
{
    private static List<HostCapacity> Pool(params (string Host, double Free)[] hosts) =>
        hosts.Select(h => new HostCapacity(h.Host, h.Free, 0, 0, 0, 0, 0, 0, 0, h.Free, HostEligibility.Eligible, "ready")).ToList();

    [Fact]
    public void Pool_is_split_by_weight_and_current_usage_is_subtracted()
    {
        var plan = ResourceCoordinator.Allocate(Pool(("a", 60), ("b", 40)), 6,
            [new("hacking", "money", ModulePriority.Normal, 0.5, 20), new("hacking", "experience", ModulePriority.Normal, 0.5, 0)], 0);
        Assert.Equal(120, plan.Pool, 6); // 100 free + 20 held
        Assert.Equal(60, plan.Grant("hacking", "money")!.Entitlement, 6);
        Assert.Equal(40, plan.Grant("hacking", "money")!.AvailableNow, 6);
        Assert.Equal(60, plan.Grant("hacking", "experience")!.AvailableNow, 6);
    }

    [Fact]
    public void Higher_priority_is_served_first_and_caps_are_redistributed()
    {
        var plan = ResourceCoordinator.Allocate(Pool(("a", 100)), 0,
        [
            new("low", "x", ModulePriority.Low, 1, 0),
            new("high", "x", ModulePriority.High, 1, 0, MaxRam: 30),
            new("normal", "x", ModulePriority.Normal, 1, 0),
        ], 0);
        Assert.Equal(30, plan.Grant("high", "x")!.AvailableNow, 6);
        Assert.Equal(70, plan.Grant("normal", "x")!.AvailableNow, 6);
        Assert.Equal(0, plan.Grant("low", "x")!.AvailableNow, 6);
    }

    [Fact]
    public void User_reserve_and_unsupported_resources()
    {
        var plan = ResourceCoordinator.Allocate(Pool(("a", 100)), 0,
            [new("hacking", "money", ModulePriority.Normal, 1, 0), new("sleeves", "x", ModulePriority.High, 1, 0, Kind: ResourceKind.SleeveActivity)], 0.25);
        Assert.Equal(25, plan.UserReserved, 6);
        Assert.Equal(75, plan.Grant("hacking", "money")!.AvailableNow, 6);
        Assert.Equal(0, plan.Grant("sleeves", "x")!.AvailableNow);
        Assert.Contains("not coordinated", plan.Grant("sleeves", "x")!.Note);
    }

    [Fact]
    public void Limit_fills_largest_free_first_and_respects_consumed_ram()
    {
        var caps = Pool(("big", 64), ("small", 8));
        var limited = ResourceCoordinator.Limit(caps, 70, new Dictionary<string, double> { ["big"] = 4 });
        Assert.Equal(64, limited.Single(c => c.Host == "big").Free, 6);   // 4 consumed + 60 available
        Assert.Equal(8, limited.Single(c => c.Host == "small").Free, 6);
        var tight = ResourceCoordinator.Limit(caps, 10);
        Assert.Equal(10, tight.Sum(c => c.Free), 6);
        Assert.Equal(10, tight.Single(c => c.Host == "big").Free, 6);
    }

    [Fact]
    public void Engine_grants_follow_the_hacking_emphasis()
    {
        var e = S.Engine(S.Directed(FocusId.BalancedProgression));
        var a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        var money = a.Directive.Resources.Grant(ModuleIds.Hacking, "money")!;
        var xp = a.Directive.Resources.Grant(ModuleIds.Hacking, "experience")!;
        Assert.Equal(money.Entitlement, xp.Entitlement, 6);
        Assert.Equal(money.AvailableNow, a.Directive.Hacking.MoneyRam, 6);
        Assert.Equal(xp.AvailableNow, a.Directive.Hacking.ExperienceRam, 6);
        var moneyOnly = S.Engine(S.Directed(FocusId.MoneyGeneration)).Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0));
        Assert.Same(HackingDirective.MoneyOnly, moneyOnly.Directive.Hacking); // the original planner behaviour
    }
}

public class HackingStrategyIntegrationTests
{
    private static readonly Dictionary<string, double> Ram = new() { [Scripts.Hack] = 1.7, [Scripts.Grow] = 1.75, [Scripts.Weaken] = 1.75 };

    private static NetworkSnapshot Net2() => Net.Snapshot(0,
        Net.Host("home", 8),
        Net.Host("big", 512),
        Net.Host("n00dles", 4, maxMoney: 1_750_000, money: 1_750_000, minSec: 1, sec: 1) with { GrowTime = 10_000 },
        Net.Host("joesguns", 16, level: 10, maxMoney: 2_500_000, money: 2_500_000, minSec: 5, sec: 5) with { GrowTime = 12_000 });

    [Fact]
    public void Experience_score_prefers_more_experience_per_second()
    {
        var n = Net2();
        Assert.True(HackingPlanner.ExperienceScore(n.Find("joesguns")!) > HackingPlanner.ExperienceScore(n.Find("n00dles")!));
    }

    [Fact]
    public void Money_and_experience_emphasis_produce_different_operations()
    {
        var n = Net2();
        var game = S.G(20, 1000);
        var analysis = new Dictionary<string, TargetAnalysis> { ["n00dles"] = new(0, "n00dles", 0.01, 0, 5), ["joesguns"] = new(0, "joesguns", 0.01, 0, 5) };
        var caps = S.Caps(n);

        var money = new HackingPlanner().Plan(n, game, caps, Ram, [], analysis, HackingDirective.MoneyOnly);
        Assert.Null(money.ExperienceTarget);
        Assert.All(money.Steps, s => Assert.Equal(HackPurpose.Money, s.Purpose));
        Assert.StartsWith("Earn money", money.Explanation.Objective);

        var free = caps.Sum(c => c.Free);
        var xp = new HackingPlanner().Plan(n, game, caps, Ram, [], analysis, new HackingDirective(HackingEmphasis.Experience, free * 0.1, free * 0.9, "test"));
        Assert.Equal("joesguns", xp.ExperienceTarget);
        Assert.DoesNotContain("joesguns", xp.Targets); // money operations use another target
        var xpThreads = xp.Steps.Where(s => s.Purpose == HackPurpose.Experience).Sum(s => s.Threads);
        var moneyThreads = xp.Steps.Where(s => s.Purpose == HackPurpose.Money).Sum(s => s.Threads);
        Assert.True(xpThreads > 5 * moneyThreads, $"{xpThreads} experience vs {moneyThreads} money threads");
        Assert.Contains(xp.Steps, s => s.Purpose == HackPurpose.Experience && s.Op == HackOp.Grow && s.Target == "joesguns");
        Assert.StartsWith("Gain hacking experience on joesguns", xp.Explanation.Objective);
        Assert.Contains("most estimated experience", xp.Explanation.Reason);

        var balanced = new HackingPlanner().Plan(n, game, caps, Ram, [], analysis, new HackingDirective(HackingEmphasis.Balanced, free * 0.5, free * 0.5, "test"));
        Assert.StartsWith("Balance money (n00dles) and hacking experience (joesguns)", balanced.Explanation.Objective);
        Assert.Contains(balanced.Steps, s => s.Purpose == HackPurpose.Money);
        Assert.Contains(balanced.Steps, s => s.Purpose == HackPurpose.Experience);
    }

    [Fact]
    public void Experience_weakens_first_and_subtracts_its_own_flights_only()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("big", 512),
            Net.Host("n00dles", 4, maxMoney: 1_750_000, money: 1_750_000, minSec: 1, sec: 1),
            Net.Host("joesguns", 16, level: 10, maxMoney: 2_500_000, money: 2_500_000, minSec: 5, sec: 7));
        var dir = new HackingDirective(HackingEmphasis.Experience, 0, 1000, "test");
        var p = new HackingPlanner();
        var d = p.Plan(n, S.G(20), S.Caps(n), Ram, [new InFlight("joesguns", HackOp.Weaken, 10, HackPurpose.Money)], new Dictionary<string, TargetAnalysis>(), dir);
        Assert.Equal(40, d.Steps.Where(s => s.Purpose == HackPurpose.Experience && s.Op == HackOp.Weaken).Sum(s => s.Threads)); // (7-5)/0.05
        var again = p.Plan(n, S.G(20), S.Caps(n), Ram, [new InFlight("joesguns", HackOp.Weaken, 40, HackPurpose.Experience)], new Dictionary<string, TargetAnalysis>(), dir);
        Assert.DoesNotContain(again.Steps, s => s.Purpose == HackPurpose.Experience);
    }

    [Fact]
    public void A_single_target_is_used_for_money_unless_the_emphasis_is_experience()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("big", 64), Net.Host("n00dles", 4, maxMoney: 1_750_000, money: 1_750_000, minSec: 1, sec: 1));
        var balanced = new HackingPlanner().Plan(n, S.G(5), S.Caps(n), Ram, [], new Dictionary<string, TargetAnalysis>(), new HackingDirective(HackingEmphasis.Balanced, 30, 30, "t"));
        Assert.Null(balanced.ExperienceTarget);
        Assert.Equal(["n00dles"], balanced.Targets);
        Assert.Contains(balanced.Explanation.Constraints, c => c.Contains("Only one hackable server"));
        var xp = new HackingPlanner().Plan(n, S.G(5), S.Caps(n), Ram, [], new Dictionary<string, TargetAnalysis>(), new HackingDirective(HackingEmphasis.Experience, 6, 54, "t"));
        Assert.Equal("n00dles", xp.ExperienceTarget);
        Assert.Empty(xp.Targets);
    }

    [Fact]
    public void Money_grant_limits_money_operations_and_unused_ram_goes_to_experience()
    {
        var n = Net2();
        var caps = S.Caps(n);
        var analysis = new Dictionary<string, TargetAnalysis> { ["n00dles"] = new(0, "n00dles", 0.01, 0, 5) };
        var d = new HackingPlanner().Plan(n, S.G(20), caps, Ram, [], analysis, new HackingDirective(HackingEmphasis.Balanced, 200, 200, "t"));
        var moneyRam = d.Steps.Where(s => s.Purpose == HackPurpose.Money).Sum(s => s.Threads * Ram[s.Script]);
        var xpRam = d.Steps.Where(s => s.Purpose == HackPurpose.Experience).Sum(s => s.Threads * Ram[s.Script]);
        Assert.InRange(moneyRam, 1, 200);
        Assert.InRange(xpRam, 200, 400 - moneyRam + 1e-6); // its own grant plus what money did not use
    }
}

public class ResetAndDisconnectTests
{
    [Fact]
    public void Disconnect_suspends_modules_releases_commitments_and_records_once()
    {
        var e = S.Engine(S.Directed() with { Budget = new BudgetPolicy { AllowAutomatedSpending = true, Modules = new Dictionary<string, ModuleSpendingPolicy> { ["x"] = new(true) } } });
        e.AddObjective(ObjectiveType.HackingLevel, 50, null, 0, 1, S.T0);
        e.Evaluate(S.In(S.G(1, 1_000_000), S.EarlyNet(), S.T0));
        Assert.True(e.Budget.Authorize("x", 1000, "test", S.T0).Approved);
        e.TakeDecisions();
        var epoch = e.Epoch;

        e.OnDisconnected(S.T0.AddSeconds(1));
        e.OnDisconnected(S.T0.AddSeconds(2));
        var a = e.Evaluate(S.In(S.G(50, 1_000_000), S.EarlyNet(), S.T0.AddSeconds(3), OperationalState.Disconnected));
        Assert.True(e.Epoch > epoch);
        Assert.Equal(0, a.Directive.Budget.PendingCommitments);
        Assert.All(a.Modules, m => Assert.Equal(ModuleLifecycle.Suspended, m.Lifecycle));
        Assert.NotEqual(ObjectiveState.Completed, e.Objectives.Single().State); // never completed from stale data while disconnected
        Assert.Single(e.TakeDecisions(), d => d.Kind == DecisionKind.AutomationSuspended);

        a = e.Evaluate(S.In(S.G(50, 1_000_000), S.EarlyNet(), S.T0.AddSeconds(30)));
        Assert.Equal(ObjectiveState.Completed, e.Objectives.Single().State);
        Assert.Contains(e.TakeDecisions(), d => d.Kind == DecisionKind.AutomationResumed);
    }

    [Fact]
    public void Progression_reset_keeps_player_objectives_and_reevaluates_them()
    {
        var e = S.Engine();
        e.AddObjective(ObjectiveType.Money, 1e9, null, 0, 1, S.T0);
        var a = e.Evaluate(S.In(S.G(80, 50_000_000), S.EarlyNet(), S.T0));
        Assert.Equal(ObjectiveOrigin.Player, a.CurrentObjective!.Origin); // no automatic bottleneck at this point, so your objective is shown
        var epoch = e.Epoch;
        e.OnProgressionReset(bitNodeChanged: false, 1, S.T0.AddMinutes(1));
        Assert.True(e.Epoch > epoch);
        a = e.Evaluate(S.In(S.G(1, 1000), S.EarlyNet(), S.T0.AddMinutes(1).AddSeconds(1)));
        var mine = e.Objectives.Single(o => o.Origin == ObjectiveOrigin.Player);
        Assert.False(mine.IsTerminal);
        Assert.True(mine.Progress < 0.01);
        Assert.Contains(e.TakeDecisions(), d => d.Kind == DecisionKind.ProgressionReset && d.Summary.Contains("augmentation"));
        Assert.Equal(FocusId.MoneyGeneration, a.EffectiveFocus); // reassessed immediately from fresh telemetry
    }
}

public class StrategyPersistenceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string DbPath => Path.Combine(_dir.Path, "s.db");
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Configuration_objectives_and_decisions_survive_a_restart()
    {
        using (var db = new Database(DbPath))
        {
            var e = S.Engine(S.Directed());
            e.SetFocus(FocusId.HackingExperience, FocusId.MoneyGeneration, S.T0);
            e.SetModulePreference(ModuleIds.Root, false, ModulePriority.High, S.T0);
            e.SetBudgetPolicy(2_500_000, true, S.T0);
            e.SetStability(TimeSpan.FromMinutes(12));
            e.SetNetworkReserve(0.2);
            e.AddObjective(ObjectiveType.HackingLevel, 100, null, 50_000, 1, S.T0);
            e.AddObjective(ObjectiveType.Program, null, "FTPCrack.exe", 0, 1, S.T0);
            e.Evaluate(S.In(S.G(10, 1000), S.EarlyNet(), S.T0));
            db.SaveStrategyConfiguration(S.Game, e.Config);
            var (changed, deleted) = e.TakeDirtyObjectives();
            db.SaveObjectives(changed, deleted);
            db.AddDecisions(S.Game, e.TakeDecisions());
        }
        using (var db = new Database(DbPath))
        {
            var c = db.LoadStrategyConfiguration(S.Game);
            Assert.Equal(ControlMode.Directed, c.Mode);
            Assert.Equal(FocusId.HackingExperience, c.PrimaryFocus);
            Assert.Equal(FocusId.MoneyGeneration, c.SecondaryFocus);
            Assert.Equal(new ModulePreference(false, ModulePriority.High), c.Module(ModuleIds.Root));
            Assert.Equal(2_500_000, c.Budget.MinimumReserve);
            Assert.True(c.Budget.AllowAutomatedSpending);
            Assert.Equal(TimeSpan.FromMinutes(12), c.MinimumFocusDwell);
            Assert.Equal(0.2, c.NetworkReserveShare, 6);
            var objectives = db.LoadObjectives(S.Game);
            Assert.Equal(2, objectives.Count);
            var level = objectives.Single(o => o.Type == ObjectiveType.HackingLevel);
            Assert.Equal(ObjectiveState.Active, level.State);
            Assert.Equal(0.1, level.Progress, 6);
            Assert.Equal(50_000, level.Reserve);
            Assert.Equal(1, level.Position);
            var decisions = db.RecentDecisions(S.Game, 50);
            Assert.Contains(decisions, d => d.Kind == DecisionKind.ObjectiveCreated);
            Assert.All(decisions, d => Assert.False(string.IsNullOrWhiteSpace(d.Summary)));

            // A restarted engine continues the queue from the stored state.
            var e2 = new StrategyEngine(S.Game, c, objectives, decisions);
            Assert.Equal("Reach hacking level 100", e2.Evaluate(S.In(S.G(10, 1000), S.EarlyNet(), S.T0.AddHours(1))).CurrentObjective!.Description);
        }
    }

    [Fact]
    public void Strategy_of_one_game_is_never_applied_to_another()
    {
        using var db = new Database(DbPath);
        db.SaveStrategyConfiguration(S.Game, new StrategyConfiguration { Mode = ControlMode.Manual, PrimaryFocus = FocusId.MoneyGeneration });
        var (o, _) = ObjectiveCatalog.Create(ObjectiveType.Money, 1e6, null, S.Game, 1, S.T0);
        db.SaveObjectives([o!], []);
        const string other = "cccccccccccccccccccccccccccccccc";
        Assert.False(db.HasStrategyConfiguration(other));
        var c = db.LoadStrategyConfiguration(other);
        Assert.Equal(ControlMode.Autonomous, c.Mode);
        Assert.Empty(db.LoadObjectives(other));
        // Even if handed the wrong list, an engine keeps only its own game's objectives.
        Assert.Empty(new StrategyEngine(other, c, db.LoadObjectives(S.Game)).Objectives);
    }

    [Fact]
    public void Schema_1_database_is_migrated_without_losing_data()
    {
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE pairings (id INTEGER PRIMARY KEY AUTOINCREMENT, game_install_id TEXT NOT NULL, key_id TEXT NOT NULL, game_system_id TEXT NOT NULL, status TEXT NOT NULL, created_at TEXT NOT NULL, last_auth_at TEXT);
                CREATE TABLE games (game_install_id TEXT PRIMARY KEY, system_id TEXT NOT NULL, game_version TEXT, platform TEXT, runtime_version TEXT, last_seen TEXT NOT NULL, last_aug_reset REAL, last_node_reset REAL, bitnode INTEGER);
                CREATE TABLE installations (host TEXT PRIMARY KEY, runtime_version TEXT NOT NULL, files_json TEXT NOT NULL, deployed_at TEXT NOT NULL, deployment_id TEXT NOT NULL);
                CREATE TABLE activity (id INTEGER PRIMARY KEY AUTOINCREMENT, at TEXT NOT NULL, severity TEXT NOT NULL, category TEXT NOT NULL, message TEXT NOT NULL);
                CREATE TABLE stats (at TEXT NOT NULL, money REAL, hacking INTEGER, income REAL, managed_ram REAL, workers INTEGER NOT NULL);
                INSERT INTO meta(key, value) VALUES ('schema', '1');
                INSERT INTO settings(key, value) VALUES ('automation.intent', 'Running');
                """;
            cmd.ExecuteNonQuery();
        }
        using (var db = new Database(DbPath))
        {
            Assert.Equal("Running", db.GetSetting("automation.intent"));
            db.SaveStrategyConfiguration(S.Game, new StrategyConfiguration());
            Assert.True(db.HasStrategyConfiguration(S.Game));
        }
        using (var db = new Database(DbPath)) Assert.True(db.HasStrategyConfiguration(S.Game)); // reopening is idempotent
    }

    [Fact]
    public void Unreadable_objective_is_shown_as_failed_not_dropped()
    {
        using (var db = new Database(DbPath))
        {
            var (o, _) = ObjectiveCatalog.Create(ObjectiveType.Money, 1e6, null, S.Game, 1, S.T0);
            db.SaveObjectives([o!], []);
        }
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE objectives SET json = replace(json, '\"Money\"', '\"FutureType\"')";
            cmd.ExecuteNonQuery();
        }
        using (var db = new Database(DbPath))
        {
            var o = Assert.Single(db.LoadObjectives(S.Game));
            Assert.Equal(ObjectiveState.Failed, o.State);
            Assert.Contains("cannot read", o.Note);
        }
    }
}
