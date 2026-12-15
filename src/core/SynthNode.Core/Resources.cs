namespace SynthNode.Core;

public enum HostEligibility { Eligible, NotRooted, NoRam, NotDeployed, Stale, Excluded }

/// <summary>Per-host capacity view derived from the last snapshot and the ledger.</summary>
public sealed record HostCapacity(
    string Host,
    double MaxRam,
    double UsedAtSnapshot,
    double OwnedAtSnapshot,
    double UnrelatedAtSnapshot,
    double KernelRam,
    double AllocatedSinceSnapshot,
    double Reserved,
    double Headroom,
    double Free,
    HostEligibility Eligibility,
    string Reason,
    double EndedSinceSnapshot = 0);

public sealed record Allocation(string Id, string Host, string Script, int Threads, double Ram, string Purpose)
{
    public string? JobId { get; set; }
    public double LaunchedAt { get; set; }
    public bool Pending => JobId is null;
}

public sealed record ResourceSummary(
    double TotalRam,
    double UsedRam,
    double SynthNodeRam,
    double UnrelatedRam,
    double FreeForAutomation,
    int EligibleHosts,
    int RootedHosts,
    int ActiveJobs,
    int ActiveWorkerThreads);

/// <summary>
/// Resource inventory and reservation ledger. Capacity comes from the latest in-game snapshot; RAM
/// launched after the snapshot and pending reservations are added on top, so nothing is counted twice:
/// an allocation is either inside the snapshot's used RAM (launched before it) or in the ledger
/// (launched after it). The game's own admission at exec remains final.
/// </summary>
public sealed class ResourceLedger
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Allocation> _allocations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _staleUntilSnapshot = new(StringComparer.Ordinal);
    private NetworkSnapshot? _snapshot;
    private long _next;

    /// <summary>RAM kept free on home for probes, agents and recovery (GB).</summary>
    public double HomeHeadroom { get; set; } = 4.0;

    /// <summary>Hosts the user excluded from automation.</summary>
    public ISet<string> ExcludedHosts { get; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// RAM per thread of SynthNode files by path (from the manifest or the game's measurement). When set,
    /// RAM owned by SynthNode at snapshot time is taken from the snapshot's own process list, so a probe
    /// that was running while it took the snapshot is never mistaken for a player script.
    /// </summary>
    public IReadOnlyDictionary<string, double> FileRam { get; set; } = new Dictionary<string, double>();

    /// <summary>Hosts with deployed and verified worker files.</summary>
    public Func<string, bool> IsDeployed { get; set; } = _ => true;

    public NetworkSnapshot? Snapshot { get { lock (_gate) return _snapshot; } }

    public void ApplySnapshot(NetworkSnapshot snapshot)
    {
        lock (_gate)
        {
            // Allocations launched before snapshot.At are contained in the snapshot's used RAM; the
            // capacity calculation only adds allocations launched after it.
            _snapshot = snapshot;
            _staleUntilSnapshot.Clear();
        }
    }

    public Allocation Reserve(string host, string script, int threads, double ramPerThread, string purpose)
    {
        lock (_gate)
        {
            var a = new Allocation($"r{++_next}", host, script, threads, Math.Round(ramPerThread * threads, 4), purpose);
            _allocations[a.Id] = a;
            return a;
        }
    }

    /// <summary>A reservation became a running job.</summary>
    public void Confirm(string allocationId, string jobId, double launchedAt)
    {
        lock (_gate)
        {
            if (_allocations.TryGetValue(allocationId, out var a))
            {
                a.JobId = jobId;
                a.LaunchedAt = launchedAt;
            }
        }
    }

    /// <summary>A reservation was refused by the game; the host is treated as stale until the next snapshot.</summary>
    public void Reject(string allocationId)
    {
        lock (_gate)
        {
            if (_allocations.Remove(allocationId, out var a)) _staleUntilSnapshot[a.Host] = 1;
        }
    }

    /// <summary>The job finished, was terminated or is lost.</summary>
    public void Release(string jobId)
    {
        lock (_gate)
        {
            var hit = _allocations.Values.FirstOrDefault(a => a.JobId == jobId);
            if (hit is not null) _allocations.Remove(hit.Id);
        }
    }

    public void ReleaseAll()
    {
        lock (_gate) _allocations.Clear();
    }

    public IReadOnlyList<Allocation> Allocations
    {
        get { lock (_gate) return _allocations.Values.ToList(); }
    }

    public HostCapacity Capacity(string host, double kernelRam = 0)
    {
        lock (_gate) return CapacityLocked(host, kernelRam);
    }

    private HostCapacity CapacityLocked(string hostname, double kernelRam)
    {
        var h = _snapshot?.Find(hostname);
        if (h is null)
            return new HostCapacity(hostname, 0, 0, 0, 0, 0, 0, 0, 0, 0, HostEligibility.Stale, "not in the latest snapshot");
        var since = _allocations.Values.Where(a => a.Host == hostname && !a.Pending && a.LaunchedAt > _snapshot!.At).Sum(a => a.Ram);
        var reserved = _allocations.Values.Where(a => a.Host == hostname && a.Pending).Sum(a => a.Ram);
        double owned, kernel, ended = 0;
        if (FileRam.Count > 0 && h.Processes.Count > 0)
        {
            double Ram(ProcessInfo p) => FileRam.TryGetValue(p.Filename, out var r) ? r * p.Threads : 0;
            // SynthNode jobs in the snapshot whose allocation has been released have reported and ended
            // since (the network probe itself is always one of them). Their RAM is free again. If the game
            // has not released it yet, its admission refuses the launch and the host waits for fresh data.
            var active = _allocations.Values.Where(a => a.Host == hostname && a.JobId is not null).Select(a => a.JobId!).ToHashSet(StringComparer.Ordinal);
            var jobs = h.Processes.Where(p => p.IsSynthNodeJob).ToList();
            ended = Math.Min(h.UsedRam, jobs.Where(p => !active.Contains(p.Args[1])).Sum(Ram));
            owned = Math.Min(h.UsedRam - ended, jobs.Where(p => active.Contains(p.Args[1])).Sum(Ram));
            var kernelAndPanel = h.Processes.Where(p => p.IsKernel || p.IsPanel).Sum(p => p.IsKernel && kernelRam > 0 ? kernelRam : Ram(p));
            kernel = Math.Min(kernelAndPanel, Math.Max(0, h.UsedRam - ended - owned));
        }
        else
        {
            // Fallback without a process list: allocations launched before the snapshot are inside its used RAM.
            var ownedAtSnapshot = _allocations.Values.Where(a => a.Host == hostname && !a.Pending && a.LaunchedAt <= _snapshot!.At).Sum(a => a.Ram);
            owned = Math.Min(h.UsedRam, ownedAtSnapshot);
            kernel = h.IsHome ? Math.Min(kernelRam, Math.Max(0, h.UsedRam - owned)) : 0;
        }
        var unrelated = Math.Max(0, h.UsedRam - ended - owned - kernel);
        var headroom = h.IsHome ? HomeHeadroom : 0;
        var free = Math.Max(0, h.MaxRam - (h.UsedRam - ended) - since - reserved - headroom);

        HostEligibility e; string reason;
        if (ExcludedHosts.Contains(hostname)) { e = HostEligibility.Excluded; reason = "excluded in settings"; }
        else if (!h.Rooted) { e = HostEligibility.NotRooted; reason = $"needs root access ({h.PortsRequired} port(s))"; }
        else if (h.MaxRam <= 0) { e = HostEligibility.NoRam; reason = "no RAM"; }
        else if (!IsDeployed(hostname)) { e = HostEligibility.NotDeployed; reason = "worker files not deployed yet"; }
        else if (_staleUntilSnapshot.ContainsKey(hostname)) { e = HostEligibility.Stale; reason = "a launch was refused; waiting for fresh data"; }
        else { e = HostEligibility.Eligible; reason = "ready"; }
        return new HostCapacity(hostname, h.MaxRam, h.UsedRam, owned, unrelated, kernel, since, reserved, headroom, e == HostEligibility.Eligible ? free : 0, e, reason, ended);
    }

    public IReadOnlyList<HostCapacity> AllCapacities(double kernelRam = 0)
    {
        lock (_gate)
        {
            if (_snapshot is null) return [];
            return _snapshot.Hosts.Select(h => CapacityLocked(h.Hostname, kernelRam)).ToList();
        }
    }

    public ResourceSummary Summary(double kernelRam = 0)
    {
        lock (_gate)
        {
            if (_snapshot is null) return new ResourceSummary(0, 0, 0, 0, 0, 0, 0, 0, 0);
            var caps = _snapshot.Hosts.Where(h => h.Rooted).Select(h => CapacityLocked(h.Hostname, kernelRam)).ToList();
            var jobs = _allocations.Values.Where(a => !a.Pending).ToList();
            var synth = jobs.Sum(a => a.Ram) + caps.Sum(c => c.KernelRam);
            var total = caps.Sum(c => c.MaxRam);
            var used = caps.Sum(c => c.UsedAtSnapshot + c.AllocatedSinceSnapshot);
            return new ResourceSummary(
                total,
                Math.Min(total, used),
                synth,
                caps.Sum(c => c.UnrelatedAtSnapshot),
                caps.Sum(c => c.Free),
                caps.Count(c => c.Eligibility == HostEligibility.Eligible),
                caps.Count,
                jobs.Count,
                jobs.Where(a => Scripts.IsWorker(a.Script)).Sum(a => a.Threads));
        }
    }
}

public sealed record Placement(string Host, int Threads);

/// <summary>Deterministic first-fit placement over free capacity (largest free first, then host name).</summary>
public static class Allocator
{
    public static IReadOnlyList<Placement> Place(IEnumerable<HostCapacity> hosts, double ramPerThread, int threads, Dictionary<string, double>? consumed = null)
    {
        if (threads <= 0 || ramPerThread <= 0) return [];
        consumed ??= new Dictionary<string, double>(StringComparer.Ordinal);
        var result = new List<Placement>();
        var ordered = hosts.Where(h => h.Eligibility == HostEligibility.Eligible)
            .Select(h => (h.Host, Free: h.Free - consumed.GetValueOrDefault(h.Host)))
            .OrderByDescending(x => x.Free).ThenBy(x => x.Host, StringComparer.Ordinal).ToList();
        var remaining = threads;
        foreach (var (host, free) in ordered)
        {
            if (remaining <= 0) break;
            var fit = (int)Math.Floor((free + 1e-9) / ramPerThread);
            if (fit <= 0) continue;
            var take = Math.Min(fit, remaining);
            result.Add(new Placement(host, take));
            consumed[host] = consumed.GetValueOrDefault(host) + take * ramPerThread;
            remaining -= take;
        }
        return result;
    }

    /// <summary>
    /// Chooses the host that keeps room for SynthNode's own short-lived probes and agents (the control
    /// reserve) so that workers never crowd them out: the eligible non-home host with the most RAM that
    /// can hold <paramref name="ram"/> (ties by name). Returns null when no such host exists.
    /// </summary>
    public static string? ControlReserveHost(IEnumerable<HostCapacity> hosts, double ram) =>
        hosts.Where(h => h.Host != "home" && h.Eligibility == HostEligibility.Eligible && h.MaxRam >= ram)
            .OrderByDescending(h => h.MaxRam).ThenBy(h => h.Host, StringComparer.Ordinal)
            .Select(h => h.Host).FirstOrDefault();

    /// <summary>Capacities for worker planning: the control-reserve host loses <paramref name="ram"/> of free RAM.</summary>
    public static IReadOnlyList<HostCapacity> WithoutControlReserve(IReadOnlyList<HostCapacity> hosts, double ram)
    {
        var reserveHost = ControlReserveHost(hosts, ram);
        if (reserveHost is null) return hosts;
        return hosts.Select(h => h.Host == reserveHost ? h with { Free = Math.Max(0, h.Free - ram), Reason = h.Reason + "; keeps room for probes" } : h).ToList();
    }

    /// <summary>
    /// Host for a short-lived probe or agent: the eligible non-home host with the most free RAM that
    /// fits (ties by name); otherwise home, where probes may use the home headroom (it exists for
    /// them). Null when nothing fits now; the caller retries after the next snapshot.
    /// </summary>
    public static string? ProbeHost(IEnumerable<HostCapacity> hosts, double ram)
    {
        var list = hosts.ToList();
        var remote = list.Where(c => c.Host != "home" && c.Eligibility == HostEligibility.Eligible && c.Free + 1e-9 >= ram)
            .OrderByDescending(c => c.Free).ThenBy(c => c.Host, StringComparer.Ordinal).FirstOrDefault();
        if (remote is not null) return remote.Host;
        // Home stays usable while marked stale: the network probe that clears staleness has to run somewhere,
        // and on a fresh save home is often the only place it fits. The game's own admission stays final.
        var home = list.FirstOrDefault(c => c.Host == "home" && c.Eligibility is HostEligibility.Eligible or HostEligibility.Stale);
        if (home is null) return null;
        var raw = home.MaxRam - (home.UsedAtSnapshot - home.EndedSinceSnapshot) - home.AllocatedSinceSnapshot - home.Reserved;
        return raw + 1e-9 >= ram ? "home" : null;
    }

    public static int CapacityThreads(IEnumerable<HostCapacity> hosts, double ramPerThread, Dictionary<string, double>? consumed = null) =>
        hosts.Where(h => h.Eligibility == HostEligibility.Eligible)
            .Sum(h => (int)Math.Floor(Math.Max(0, h.Free - (consumed?.GetValueOrDefault(h.Host) ?? 0) + 1e-9) / ramPerThread));
}
