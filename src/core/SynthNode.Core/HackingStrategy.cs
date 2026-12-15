namespace SynthNode.Core;

public enum HackOp { Weaken, Grow, Hack }

/// <summary>What a worker's operation is for. Both purposes run the same three worker scripts.</summary>
public enum HackPurpose { Money, Experience }

public sealed record WorkerStep(string Script, string Host, int Threads, string Target, HackOp Op, HackPurpose Purpose = HackPurpose.Money);

public sealed record InFlight(string Target, HackOp Op, int Threads, HackPurpose Purpose = HackPurpose.Money);

/// <summary>
/// Strategic guidance from the coordination layer: how much worker-pool RAM the money and experience
/// operations may place now. RAM the money operations leave unused is offered to experience operations
/// when the emphasis includes experience. Without a directive the planner behaves as the original
/// money-only planner.
/// </summary>
public sealed record HackingDirective(Strategy.HackingEmphasis Emphasis, double MoneyRam, double ExperienceRam, string Rationale)
{
    public static readonly HackingDirective MoneyOnly = new(Strategy.HackingEmphasis.Money, double.PositiveInfinity, 0, "money generation");
}

/// <summary>Structured explanation of the current strategy (shown in the desktop, no free text generation).</summary>
public sealed record StrategyExplanation(string Objective, string NextAction, string Reason, IReadOnlyList<string> Constraints);

public sealed record HackingDecision(
    IReadOnlyList<string> RootCandidates,
    IReadOnlyList<string> Targets,
    IReadOnlyList<WorkerStep> Steps,
    IReadOnlyList<string> AnalysisNeeded,
    StrategyExplanation Explanation,
    string? ExperienceTarget = null,
    Strategy.HackingEmphasis Emphasis = Strategy.HackingEmphasis.Money);

public sealed record HackingSettings
{
    /// <summary>Hack at most this fraction of a target's money per wave.</summary>
    public double HackFraction { get; init; } = 0.5;
    /// <summary>Grow when money is below this fraction of maximum.</summary>
    public double MoneyThreshold { get; init; } = 0.9;
    /// <summary>Weaken when security exceeds minimum by more than this.</summary>
    public double SecurityTolerance { get; init; } = 1.0;
    public int MaxTargets { get; init; } = 3;
    /// <summary>Documented per-thread constants (Bitburner 3.0.2 ServerConstants; BitNode multipliers may differ and are corrected by observation).</summary>
    public double WeakenPerThread { get; init; } = 0.05;
    public double GrowSecurityPerThread { get; init; } = 0.004;
    public double HackSecurityPerThread { get; init; } = 0.002;
    public double TargetSwitchFactor { get; init; } = 1.5;
    /// <summary>An experience target is replaced only by a candidate at least this much better.</summary>
    public double ExperienceSwitchFactor { get; init; } = 1.25;
    /// <summary>
    /// While the primary target is still being prepared (weakened and grown), at most this share of the
    /// free worker capacity hacks it at its current money, so a fresh save earns income from the start
    /// instead of only after full preparation.
    /// </summary>
    public double EarlyIncomeShare { get; init; } = 0.25;
}

/// <summary>
/// Basic, deterministic hack/grow/weaken planning (not an HWGW batcher). For each target the planner
/// chooses the one operation the target needs now (weaken → grow → hack), subtracts threads already
/// in flight against it and spreads the remainder over free eligible capacity. Inputs are in-game
/// observations and the game's own analysis functions; no locked APIs or save data are used.
/// </summary>
public sealed class HackingPlanner(HackingSettings? settings = null)
{
    public HackingSettings Settings { get; } = settings ?? new HackingSettings();
    private string? _primary;
    private string? _experience;

    public static double Score(HostInfo h) => h.MinSecurity <= 0 ? 0 : h.MaxMoney / h.MinSecurity;

    /// <summary>
    /// Estimated hacking experience per thread-second of a grow on <paramref name="h"/>. In Bitburner 3.0.2
    /// every hack, grow and weaken thread earns (3 + 0.3 × base security) × multipliers experience
    /// (src/Hacking.ts, calculateHackingExpGain). Base security is not observed; the game sets minimum
    /// security to round(base / 3), so 3 × minimum is used as the estimate. Grow time is observed.
    /// The value only ranks targets; it is not a prediction of experience gained.
    /// </summary>
    public static double ExperienceScore(HostInfo h) =>
        h.GrowTime <= 0 ? 0 : (3 + 0.3 * Math.Min(100, 3 * h.MinSecurity)) / (h.GrowTime / 1000);

    /// <summary>Forget sticky target choices (after a strategy change that invalidates plans, or a reset).</summary>
    public void ResetTargets() { _primary = null; _experience = null; }

    public string? CurrentExperienceTarget => _experience;

    public IReadOnlyList<string> RootCandidates(NetworkSnapshot net, GameState game)
    {
        if (!game.Programs.Contains(Programs.Nuke)) return [];
        var openers = Programs.OpenerCount(game.Programs);
        return net.Hosts.Where(h => !h.IsHome && !h.Rooted && h.PortsRequired <= openers)
            .Select(h => h.Hostname).OrderBy(h => h, StringComparer.Ordinal).ToList();
    }

    private static List<HostInfo> Hackable(NetworkSnapshot net, GameState game) =>
        net.Hosts.Where(h => !h.IsHome && h.Rooted && h.MaxMoney > 0 && h.RequiredHackingLevel <= game.Player.Hacking).ToList();

    /// <summary>The experience target: best <see cref="ExperienceScore"/> among hackable servers, sticky.</summary>
    public string? ChooseExperienceTarget(NetworkSnapshot net, GameState game)
    {
        var pool = Hackable(net, game).OrderByDescending(ExperienceScore).ThenBy(h => h.Hostname, StringComparer.Ordinal).ToList();
        if (pool.Count == 0) { _experience = null; return null; }
        var current = _experience is null ? null : pool.FirstOrDefault(h => h.Hostname == _experience);
        if (current is null || ExperienceScore(pool[0]) > ExperienceScore(current) * Settings.ExperienceSwitchFactor) _experience = pool[0].Hostname;
        return _experience;
    }

    public IReadOnlyList<string> ChooseTargets(NetworkSnapshot net, GameState game, string? exclude = null)
    {
        var level = game.Player.Hacking;
        var candidates = Hackable(net, game).Where(h => h.Hostname != exclude).ToList();
        // Prefer targets at most half the player's level (faster, more reliable); fall back to any hackable target.
        var comfortable = candidates.Where(h => h.RequiredHackingLevel <= Math.Max(1, level / 2)).ToList();
        var pool = (comfortable.Count > 0 ? comfortable : candidates)
            .OrderByDescending(Score).ThenBy(h => h.Hostname, StringComparer.Ordinal).ToList();
        if (pool.Count == 0) { _primary = null; return []; }
        var best = pool[0];
        var current = _primary is null ? null : pool.FirstOrDefault(h => h.Hostname == _primary);
        if (current is null || Score(best) > Score(current) * Settings.TargetSwitchFactor) _primary = best.Hostname;
        var ordered = new List<string> { _primary! };
        ordered.AddRange(pool.Select(h => h.Hostname).Where(h => h != _primary));
        return ordered.Take(Settings.MaxTargets).ToList();
    }

    public HackingDecision Plan(
        NetworkSnapshot net,
        GameState game,
        IReadOnlyList<HostCapacity> capacity,
        IReadOnlyDictionary<string, double> scriptRam,
        IReadOnlyList<InFlight> inFlight,
        IReadOnlyDictionary<string, TargetAnalysis> analysis,
        HackingDirective? directive = null)
    {
        var dir = directive ?? HackingDirective.MoneyOnly;
        var constraints = new List<string>();
        var roots = RootCandidates(net, game);
        var steps = new List<WorkerStep>();
        var needAnalysis = new List<string>();

        // Experience operations get their own target so they never disturb a money target's preparation.
        string? xpTarget = dir.ExperienceRam > 0 || dir.Emphasis != Strategy.HackingEmphasis.Money ? ChooseExperienceTarget(net, game) : null;
        if (xpTarget is null) _experience = null;
        var targets = ChooseTargets(net, game, xpTarget);
        if (xpTarget is not null && targets.Count == 0 && dir.Emphasis != Strategy.HackingEmphasis.Experience)
        {
            // Only one hackable server: under a money or balanced emphasis it is used for money.
            targets = ChooseTargets(net, game);
            xpTarget = null;
            _experience = null;
            constraints.Add("Only one hackable server is available; it is used for money. Experience operations start when a second target is rooted and within level.");
        }
        if (targets.Count == 0 && xpTarget is null)
        {
            constraints.Add(roots.Count > 0 ? "Waiting for root access on newly reachable servers." : "No rooted server with money is within the current hacking level.");
            return new HackingDecision(roots, targets, steps, needAnalysis,
                new StrategyExplanation("Gain access to a hackable server", roots.Count > 0 ? $"Root {roots.Count} server(s)" : "Wait for hacking level or programs", constraints[^1], constraints),
                null, dir.Emphasis);
        }
        var ramW = scriptRam.GetValueOrDefault(Scripts.Weaken, 1.75);
        var ramG = scriptRam.GetValueOrDefault(Scripts.Grow, 1.75);
        var ramH = scriptRam.GetValueOrDefault(Scripts.Hack, 1.70);
        var consumed = new Dictionary<string, double>(StringComparer.Ordinal);
        if (Allocator.CapacityThreads(capacity, Math.Max(ramW, Math.Max(ramG, ramH)), consumed) == 0)
            constraints.Add("No free RAM on eligible hosts for another worker.");

        string? firstAction = null, firstReason = null;
        var moneyCapacity = double.IsPositiveInfinity(dir.MoneyRam) ? capacity : Strategy.ResourceCoordinator.Limit(capacity, dir.MoneyRam, consumed);
        if (targets.Count > 0)
            (firstAction, firstReason) = PlanMoney(net, game, moneyCapacity, consumed, ramW, ramG, ramH, inFlight, analysis, targets, steps, needAnalysis, constraints);
        else if (dir.Emphasis == Strategy.HackingEmphasis.Experience)
            constraints.Add("Only one hackable server is available; it is used for experience.");

        string? xpAction = null, xpReason = null;
        if (xpTarget is not null)
        {
            var moneyUsed = steps.Sum(st => st.Threads * (st.Op switch { HackOp.Hack => ramH, HackOp.Grow => ramG, _ => ramW }));
            var leftover = double.IsPositiveInfinity(dir.MoneyRam) ? 0 : Math.Max(0, dir.MoneyRam - moneyUsed);
            var xpRam = dir.ExperienceRam + leftover;
            var xpCapacity = Strategy.ResourceCoordinator.Limit(capacity, xpRam, consumed);
            (xpAction, xpReason) = PlanExperience(net.Find(xpTarget)!, xpCapacity, consumed, ramW, ramG, inFlight, steps);
        }

        var threads = steps.Sum(st => st.Threads);
        var hosts = steps.Select(st => st.Host).Distinct().Count();
        var moneyThreads = steps.Where(st => st.Purpose == HackPurpose.Money).Sum(st => st.Threads);
        var xpThreads = threads - moneyThreads;
        string objective, next, reason;
        if (xpTarget is null)
        {
            objective = $"Earn money by hacking {targets[0]}" + (targets.Count > 1 ? $" (+{targets.Count - 1} more)" : "");
            next = threads > 0 ? $"{firstAction}: {threads} thread(s) across {hosts} host(s)" : $"{firstAction}: operations in flight";
            reason = firstReason!;
        }
        else if (targets.Count == 0)
        {
            objective = $"Gain hacking experience on {xpTarget}";
            next = threads > 0 ? $"{xpAction}: {threads} thread(s) across {hosts} host(s)" : $"{xpAction}: operations in flight";
            reason = xpReason!;
        }
        else
        {
            objective = dir.Emphasis == Strategy.HackingEmphasis.Experience
                ? $"Gain hacking experience on {xpTarget}; money from {targets[0]}"
                : $"Balance money ({targets[0]}) and hacking experience ({xpTarget})";
            next = threads > 0
                ? $"{firstAction} ({moneyThreads} thread(s)); {Lower(xpAction!)} ({xpThreads} thread(s))"
                : $"{firstAction}; {Lower(xpAction!)}: operations in flight";
            reason = dir.Emphasis == Strategy.HackingEmphasis.Experience ? xpReason! : $"{firstReason}; {Lower(xpReason!)}";
        }
        return new HackingDecision(roots, targets, steps, needAnalysis, new StrategyExplanation(objective, next, reason, constraints), xpTarget, dir.Emphasis);
    }

    private (string Action, string Reason) PlanMoney(NetworkSnapshot net, GameState game, IReadOnlyList<HostCapacity> capacity, Dictionary<string, double> consumed,
        double ramW, double ramG, double ramH, IReadOnlyList<InFlight> allInFlight, IReadOnlyDictionary<string, TargetAnalysis> analysis,
        IReadOnlyList<string> targets, List<WorkerStep> steps, List<string> needAnalysis, List<string> constraints)
    {
        var inFlight = allInFlight.Where(f => f.Purpose == HackPurpose.Money).ToList();
        string? firstAction = null, firstReason = null;

        // Early income: hack the primary target at its current money while it is being prepared, with a
        // bounded share of capacity, when no hack is in flight anywhere.
        var primary = net.Find(targets[0])!;
        var primaryAnalysis = analysis.GetValueOrDefault(primary.Hostname);
        var primaryReady = primary.Security - primary.MinSecurity <= Settings.SecurityTolerance && primary.Money >= primary.MaxMoney * Settings.MoneyThreshold;
        var earlyHack = 0;
        if (!primaryReady && primary.Money > 0 && inFlight.All(f => f.Op != HackOp.Hack))
        {
            var share = (int)Math.Floor(Allocator.CapacityThreads(capacity, ramH, consumed) * Settings.EarlyIncomeShare);
            // Without the game's analysis yet, the share itself is the bound (on a fresh save one thread
            // takes well under 1 % of a server's money).
            var want = primaryAnalysis is { HackFractionPerThread: > 0 }
                ? Math.Max(1, (int)Math.Floor(Settings.HackFraction / primaryAnalysis.HackFractionPerThread))
                : share;
            if (share > 0) earlyHack = AddSteps(steps, capacity, consumed, Scripts.Hack, ramH, Math.Min(share, want), primary.Hostname, HackOp.Hack);
            if (earlyHack > 0) constraints.Add($"Hacking {primary.Hostname} at its current money with {earlyHack} thread(s) while it is prepared.");
        }

        foreach (var target in targets)
        {
            var h = net.Find(target)!;
            int Flying(HackOp op) => inFlight.Where(f => f.Target == target && f.Op == op).Sum(f => f.Threads);
            var a = analysis.GetValueOrDefault(target);
            if (a is null || game.At - a.At > 120_000) needAnalysis.Add(target);
            var secExcess = h.Security - h.MinSecurity;
            var flyingAny = Flying(HackOp.Weaken) + Flying(HackOp.Grow) + Flying(HackOp.Hack);
            string action, reason;
            if (secExcess > Settings.SecurityTolerance)
            {
                var need = (int)Math.Ceiling(secExcess / Settings.WeakenPerThread) - Flying(HackOp.Weaken);
                action = "weaken"; reason = $"security {h.Security:0.##} is above minimum {h.MinSecurity:0.##}";
                if (need > 0) AddSteps(steps, capacity, consumed, Scripts.Weaken, ramW, need, target, HackOp.Weaken);
            }
            else if (h.Money < h.MaxMoney * Settings.MoneyThreshold)
            {
                action = "grow"; reason = $"money is {Pct(h.Money, h.MaxMoney)} of maximum";
                // Without the game's analysis yet, grow with the capacity available. With it, estimate from the
                // threads needed to double money, applied to the money now: the cached GrowThreadsToMax was
                // measured at the money of the analysis and is stale once a hack has landed.
                var growNeed = GrowThreadsNeeded(a, h.Money, h.MaxMoney);
                var budget = Allocator.CapacityThreads(capacity, ramG, consumed);
                var g = Math.Min(growNeed - Flying(HackOp.Grow), (int)Math.Floor(budget * 0.85));
                if (g > 0)
                {
                    var placed = AddSteps(steps, capacity, consumed, Scripts.Grow, ramG, g, target, HackOp.Grow);
                    var w = (int)Math.Ceiling(placed * Settings.GrowSecurityPerThread / Settings.WeakenPerThread);
                    if (placed > 0 && w > 0) AddSteps(steps, capacity, consumed, Scripts.Weaken, ramW, w, target, HackOp.Weaken);
                }
            }
            else
            {
                action = "hack"; reason = $"money is {Pct(h.Money, h.MaxMoney)} of maximum and security is at minimum";
                if (a is null || a.HackFractionPerThread <= 0)
                {
                    constraints.Add($"Waiting for the game's hack analysis of {target}.");
                }
                else if (flyingAny == 0 || Flying(HackOp.Hack) > 0)
                {
                    var want = (int)Math.Floor(Settings.HackFraction / a.HackFractionPerThread);
                    var hThreads = Math.Max(1, want) - Flying(HackOp.Hack);
                    if (hThreads > 0)
                    {
                        var placed = AddSteps(steps, capacity, consumed, Scripts.Hack, ramH, hThreads, target, HackOp.Hack);
                        var w = (int)Math.Ceiling(placed * Settings.HackSecurityPerThread / Settings.WeakenPerThread);
                        if (placed > 0 && w > 0) AddSteps(steps, capacity, consumed, Scripts.Weaken, ramW, w, target, HackOp.Weaken);
                    }
                }
            }
            firstAction ??= $"{Capital(action)} {target}";
            firstReason ??= Capital(reason);
        }
        return (firstAction!, firstReason!);
    }

    /// <summary>
    /// Experience operations on one target: weaken it to minimum security first (weaken earns experience
    /// too), then fill the experience allowance with grow threads and the weaken threads that offset their
    /// security increase. Money on the target is irrelevant to experience.
    /// </summary>
    private (string Action, string Reason) PlanExperience(HostInfo h, IReadOnlyList<HostCapacity> capacity, Dictionary<string, double> consumed,
        double ramW, double ramG, IReadOnlyList<InFlight> allInFlight, List<WorkerStep> steps)
    {
        var inFlight = allInFlight.Where(f => f.Purpose == HackPurpose.Experience && f.Target == h.Hostname).ToList();
        var reason = $"{h.Hostname} gives the most estimated experience per second of worker time among hackable servers";
        var secExcess = h.Security - h.MinSecurity;
        if (secExcess > Settings.SecurityTolerance)
        {
            var need = (int)Math.Ceiling(secExcess / Settings.WeakenPerThread) - inFlight.Where(f => f.Op == HackOp.Weaken).Sum(f => f.Threads);
            if (need > 0) AddSteps(steps, capacity, consumed, Scripts.Weaken, ramW, need, h.Hostname, HackOp.Weaken, HackPurpose.Experience);
            return ($"Weaken {h.Hostname} for experience", $"{reason}; security {h.Security:0.##} is above minimum {h.MinSecurity:0.##}");
        }
        // g grow threads need ceil(g × 0.004 / 0.05) weaken threads: about 1 weaken per 12.5 grows.
        var perGrow = Settings.GrowSecurityPerThread / Settings.WeakenPerThread;
        var available = Allocator.CapacityThreads(capacity, Math.Max(ramG, ramW), consumed);
        var g = (int)Math.Floor(available / (1 + perGrow));
        if (g > 0)
        {
            var placed = AddSteps(steps, capacity, consumed, Scripts.Grow, ramG, g, h.Hostname, HackOp.Grow, HackPurpose.Experience);
            var w = (int)Math.Ceiling(placed * perGrow);
            if (placed > 0 && w > 0) AddSteps(steps, capacity, consumed, Scripts.Weaken, ramW, w, h.Hostname, HackOp.Weaken, HackPurpose.Experience);
        }
        return ($"Grow {h.Hostname} for experience", reason);
    }

    private static int AddSteps(List<WorkerStep> steps, IReadOnlyList<HostCapacity> capacity, Dictionary<string, double> consumed,
        string script, double ram, int threads, string target, HackOp op, HackPurpose purpose = HackPurpose.Money)
    {
        var placements = Allocator.Place(capacity, ram, threads, consumed);
        foreach (var p in placements) steps.Add(new WorkerStep(script, p.Host, p.Threads, target, op, purpose));
        return placements.Sum(p => p.Threads);
    }

    /// <summary>Grow threads needed to bring <paramref name="money"/> back to <paramref name="maxMoney"/>, with a 10 % margin.</summary>
    public static int GrowThreadsNeeded(TargetAnalysis? a, double money, double maxMoney)
    {
        if (a is null || a.GrowThreadsDouble <= 0 || money <= 0 || maxMoney <= 0) return int.MaxValue;
        if (money >= maxMoney) return 0;
        var threads = a.GrowThreadsDouble * Math.Log2(maxMoney / money) * 1.1;
        return threads >= int.MaxValue ? int.MaxValue : Math.Max(1, (int)Math.Ceiling(threads));
    }

    private static string Pct(double v, double max) => max <= 0 ? "—" : $"{100 * v / max:0}%";
    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string Lower(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
