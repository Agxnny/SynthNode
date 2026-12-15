namespace SynthNode.Core;

public enum HackOp { Weaken, Grow, Hack }

public sealed record WorkerStep(string Script, string Host, int Threads, string Target, HackOp Op);

public sealed record InFlight(string Target, HackOp Op, int Threads);

/// <summary>Structured explanation of the current strategy (shown in the desktop, no free text generation).</summary>
public sealed record StrategyExplanation(string Objective, string NextAction, string Reason, IReadOnlyList<string> Constraints);

public sealed record HackingDecision(
    IReadOnlyList<string> RootCandidates,
    IReadOnlyList<string> Targets,
    IReadOnlyList<WorkerStep> Steps,
    IReadOnlyList<string> AnalysisNeeded,
    StrategyExplanation Explanation);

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

    public static double Score(HostInfo h) => h.MinSecurity <= 0 ? 0 : h.MaxMoney / h.MinSecurity;

    public IReadOnlyList<string> RootCandidates(NetworkSnapshot net, GameState game)
    {
        if (!game.Programs.Contains(Programs.Nuke)) return [];
        var openers = Programs.OpenerCount(game.Programs);
        return net.Hosts.Where(h => !h.IsHome && !h.Rooted && h.PortsRequired <= openers)
            .Select(h => h.Hostname).OrderBy(h => h, StringComparer.Ordinal).ToList();
    }

    public IReadOnlyList<string> ChooseTargets(NetworkSnapshot net, GameState game)
    {
        var level = game.Player.Hacking;
        var candidates = net.Hosts.Where(h => !h.IsHome && h.Rooted && h.MaxMoney > 0 && h.RequiredHackingLevel <= level).ToList();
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
        IReadOnlyDictionary<string, TargetAnalysis> analysis)
    {
        var constraints = new List<string>();
        var roots = RootCandidates(net, game);
        var targets = ChooseTargets(net, game);
        var steps = new List<WorkerStep>();
        var needAnalysis = new List<string>();
        if (targets.Count == 0)
        {
            constraints.Add(roots.Count > 0 ? "Waiting for root access on newly reachable servers." : "No rooted server with money is within the current hacking level.");
            return new HackingDecision(roots, targets, steps, needAnalysis,
                new StrategyExplanation("Gain access to a hackable server", roots.Count > 0 ? $"Root {roots.Count} server(s)" : "Wait for hacking level or programs", constraints[0], constraints));
        }
        var ramW = scriptRam.GetValueOrDefault(Scripts.Weaken, 1.75);
        var ramG = scriptRam.GetValueOrDefault(Scripts.Grow, 1.75);
        var ramH = scriptRam.GetValueOrDefault(Scripts.Hack, 1.70);
        var consumed = new Dictionary<string, double>(StringComparer.Ordinal);
        if (Allocator.CapacityThreads(capacity, Math.Max(ramW, Math.Max(ramG, ramH)), consumed) == 0)
            constraints.Add("No free RAM on eligible hosts for another worker.");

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
        var threads = steps.Sum(s => s.Threads);
        return new HackingDecision(roots, targets, steps, needAnalysis,
            new StrategyExplanation(
                $"Earn money by hacking {targets[0]}" + (targets.Count > 1 ? $" (+{targets.Count - 1} more)" : ""),
                threads > 0 ? $"{firstAction}: {threads} thread(s) across {steps.Select(s => s.Host).Distinct().Count()} host(s)" : $"{firstAction}: operations in flight",
                firstReason!,
                constraints));
    }

    private static int AddSteps(List<WorkerStep> steps, IReadOnlyList<HostCapacity> capacity, Dictionary<string, double> consumed,
        string script, double ram, int threads, string target, HackOp op)
    {
        var placements = Allocator.Place(capacity, ram, threads, consumed);
        foreach (var p in placements) steps.Add(new WorkerStep(script, p.Host, p.Threads, target, op));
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
}
