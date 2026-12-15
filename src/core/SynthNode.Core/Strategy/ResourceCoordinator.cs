namespace SynthNode.Core.Strategy;

/// <summary>
/// Shared resources a module can ask for. Only execution RAM is coordinated here; money goes through
/// <see cref="BudgetManager"/>. The others are vocabulary for future modules and are refused.
/// </summary>
public enum ResourceKind { ExecutionRam, Money, PlayerActivity, SleeveActivity, Hashes }

/// <summary>
/// A module's request for worker-pool RAM. <see cref="Weight"/> splits a priority tier;
/// <see cref="CurrentUsage"/> is RAM its running jobs already hold (from the resource ledger).
/// </summary>
public sealed record ResourceRequest(
    string ModuleId,
    string Purpose,
    ModulePriority Priority,
    double Weight,
    double CurrentUsage,
    double MaxRam = double.PositiveInfinity,
    ResourceKind Kind = ResourceKind.ExecutionRam);

/// <summary>
/// The strategic share of the pool for one request. <see cref="AvailableNow"/> is what it may place now:
/// its entitlement minus what it already uses, limited to RAM that is free now. The game's admission
/// at exec remains final.
/// </summary>
public sealed record ResourceGrant(string ModuleId, string Purpose, double Entitlement, double CurrentUsage, double AvailableNow, string Note);

public sealed record ResourcePlan(
    double TotalRooted,
    double FreeNow,
    double UserReserved,
    double ControlReserve,
    double Pool,
    IReadOnlyList<ResourceGrant> Grants,
    IReadOnlyList<string> Notes)
{
    public static readonly ResourcePlan Empty = new(0, 0, 0, 0, 0, [], []);
    public ResourceGrant? Grant(string moduleId, string purpose) => Grants.FirstOrDefault(g => g.ModuleId == moduleId && g.Purpose == purpose);
}

/// <summary>
/// Strategic allocation of the worker pool on top of the per-host <see cref="ResourceLedger"/>. It does not
/// keep its own inventory: free RAM comes from the ledger's host capacities (which already exclude home
/// headroom, player scripts, pending reservations and, via <see cref="Allocator.WithoutControlReserve"/>,
/// the control reserve). Higher priority tiers are served first; within a tier the pool is split by weight.
/// </summary>
public static class ResourceCoordinator
{
    public static ResourcePlan Allocate(
        IReadOnlyList<HostCapacity> capacity,
        double controlReserve,
        IReadOnlyList<ResourceRequest> requests,
        double networkReserveShare)
    {
        var eligible = capacity.Where(c => c.Eligibility == HostEligibility.Eligible).ToList();
        var total = capacity.Where(c => c.Eligibility != HostEligibility.NotRooted && c.MaxRam > 0).Sum(c => c.MaxRam);
        var free = eligible.Sum(c => c.Free);
        var userReserved = Math.Clamp(networkReserveShare, 0, 0.9) * total;
        var freeAfterReserve = Math.Max(0, free - userReserved);
        var notes = new List<string>();
        if (userReserved > 0) notes.Add($"{Fmt.Gb(userReserved)} of rooted RAM is kept free for your own scripts ({Fmt.Pct(networkReserveShare)}).");

        var ram = requests.Where(r => r.Kind == ResourceKind.ExecutionRam).ToList();
        var grants = new List<ResourceGrant>();
        foreach (var r in requests.Where(r => r.Kind != ResourceKind.ExecutionRam))
            grants.Add(new ResourceGrant(r.ModuleId, r.Purpose, 0, 0, 0, $"{r.Kind} is not coordinated in this version."));

        // The pool is what managed work could use: free RAM plus what the requesters already hold.
        var pool = freeAfterReserve + ram.Sum(r => Math.Max(0, r.CurrentUsage));
        var remainingPool = pool;
        var remainingFree = freeAfterReserve;
        foreach (var tier in ram.GroupBy(r => r.Priority).OrderByDescending(g => g.Key))
        {
            var entitlement = WaterFill(tier.ToList(), remainingPool);
            foreach (var r in tier)
            {
                var e = entitlement[r];
                var now = Math.Clamp(e - r.CurrentUsage, 0, remainingFree);
                remainingFree -= now;
                grants.Add(new ResourceGrant(r.ModuleId, r.Purpose, e, r.CurrentUsage, now,
                    $"{tier.Key} priority, weight {r.Weight:0.##}: entitled to {Fmt.Gb(e)}, holding {Fmt.Gb(r.CurrentUsage)}"));
            }
            remainingPool = Math.Max(0, remainingPool - entitlement.Values.Sum());
        }
        return new ResourcePlan(total, free, userReserved, controlReserve, pool, grants, notes);
    }

    /// <summary>Split <paramref name="pool"/> by weight, capping each request at its maximum and redistributing the excess.</summary>
    private static Dictionary<ResourceRequest, double> WaterFill(List<ResourceRequest> tier, double pool)
    {
        var result = tier.ToDictionary(r => r, _ => 0.0, (IEqualityComparer<ResourceRequest>)ReferenceEqualityComparer.Instance);
        var open = tier.Where(r => r.Weight > 0 && r.MaxRam > 0).ToList();
        var left = pool;
        while (open.Count > 0 && left > 1e-9)
        {
            var w = open.Sum(r => r.Weight);
            var capped = open.Where(r => result[r] + left * r.Weight / w >= r.MaxRam).ToList();
            if (capped.Count == 0)
            {
                foreach (var r in open) result[r] += left * r.Weight / w;
                left = 0;
                break;
            }
            foreach (var r in capped)
            {
                left -= r.MaxRam - result[r];
                result[r] = r.MaxRam;
                open.RemoveAll(x => ReferenceEquals(x, r));
            }
        }
        return result;
    }

    /// <summary>
    /// Host capacities limited to <paramref name="ram"/> in total, filled largest-free-first (the
    /// <see cref="Allocator"/> order). RAM in <paramref name="consumed"/> is already taken and stays excluded.
    /// </summary>
    public static IReadOnlyList<HostCapacity> Limit(IReadOnlyList<HostCapacity> capacity, double ram, IReadOnlyDictionary<string, double>? consumed = null)
    {
        var left = Math.Max(0, ram);
        var limited = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var c in capacity.Where(c => c.Eligibility == HostEligibility.Eligible)
                     .Select(c => (c.Host, Avail: Math.Max(0, c.Free - (consumed?.GetValueOrDefault(c.Host) ?? 0)), Used: consumed?.GetValueOrDefault(c.Host) ?? 0))
                     .OrderByDescending(x => x.Avail).ThenBy(x => x.Host, StringComparer.Ordinal))
        {
            var take = Math.Min(c.Avail, left);
            left -= take;
            limited[c.Host] = c.Used + take;
        }
        return capacity.Select(c => limited.TryGetValue(c.Host, out var f) ? c with { Free = Math.Min(c.Free, f) } : c).ToList();
    }
}
