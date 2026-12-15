namespace SynthNode.Core;

/// <summary>A process as reported by the in-game network probe (ns.ps).</summary>
public sealed record ProcessInfo(int Pid, string Filename, int Threads, IReadOnlyList<string> Args, bool Temporary)
{
    /// <summary>SynthNode-owned: a SynthNode artifact path and a SynthNode job tag argument.</summary>
    public bool IsSynthNodeJob =>
        Filename.StartsWith("synthnode/", StringComparison.Ordinal) && Args.Count > 1 &&
        System.Text.RegularExpressions.Regex.IsMatch(Args[1], "^sn-[0-9a-f]{8}-\\d+$");

    public bool IsKernel => Filename == "synthnode/kernel.js";
    public bool IsPanel => Filename == "synthnode/panel.js";
}

/// <summary>One host as discovered in game by breadth-first scan from home.</summary>
public sealed record HostInfo(
    string Hostname,
    string Parent,
    bool Rooted,
    double MaxRam,
    double UsedRam,
    int PortsRequired,
    int RequiredHackingLevel,
    double MaxMoney,
    double Money,
    double MinSecurity,
    double Security,
    double Growth,
    double HackTime,
    double GrowTime,
    double WeakenTime,
    IReadOnlyList<ProcessInfo> Processes)
{
    public bool IsHome => Hostname == "home";
}

/// <summary>Result of the network probe. <see cref="At"/> is the game clock (ms since epoch) when it ran.</summary>
public sealed record NetworkSnapshot(double At, IReadOnlyList<HostInfo> Hosts)
{
    public HostInfo? Find(string host) => Hosts.FirstOrDefault(h => h.Hostname == host);
}

/// <summary>
/// Player telemetry from the state probe. <see cref="HackingExp"/> is reported by runtime 0.2.0 and later
/// (null from older runtimes); <see cref="Factions"/> lists joined factions (empty when unknown).
/// </summary>
public sealed record PlayerState(double Money, int Hacking, string City, double? HackingExp = null, IReadOnlyList<string>? Factions = null)
{
    public IReadOnlyList<string> JoinedFactions => Factions ?? [];
}

public sealed record ResetState(int CurrentNode, double LastAugReset, double LastNodeReset, IReadOnlyDictionary<int, int> SourceFiles)
{
    /// <summary>Placeholder until the reset probe has reported (CurrentNode 0 = unknown).</summary>
    public static readonly ResetState Unknown = new(0, 0, 0, new Dictionary<int, int>());
    public bool IsKnown => CurrentNode > 0;
}

/// <summary>Player state and owned programs (state probe) combined with reset information (reset probe).</summary>
public sealed record GameState(double At, PlayerState Player, ResetState Reset, IReadOnlySet<string> Programs);

/// <summary>Result of the target analysis probe (the game's own hackAnalyze / growthAnalyze).</summary>
public sealed record TargetAnalysis(double At, string Target, double HackFractionPerThread, double GrowThreadsToMax, double GrowThreadsDouble);

public static class Programs
{
    public const string Nuke = "NUKE.exe";
    public static readonly string[] PortOpeners = ["BruteSSH.exe", "FTPCrack.exe", "relaySMTP.exe", "HTTPWorm.exe", "SQLInject.exe"];
    public const string Formulas = "Formulas.exe";

    /// <summary>Programs whose ownership the state probe reports (src/runtime/synthnode/p-state.js).</summary>
    public static readonly string[] Observable = ["NUKE.exe", "BruteSSH.exe", "FTPCrack.exe", "relaySMTP.exe", "HTTPWorm.exe", "SQLInject.exe", "Formulas.exe", "AutoLink.exe", "DeepscanV1.exe", "DeepscanV2.exe", "ServerProfiler.exe"];

    /// <summary>
    /// Darkweb prices of the port openers in Bitburner 3.0.2 (src/DarkWeb/DarkWebItems.ts), used only to
    /// explain money bottlenecks. SynthNode does not buy programs.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, double> DarkwebPrice = new Dictionary<string, double>
    {
        ["BruteSSH.exe"] = 500e3, ["FTPCrack.exe"] = 1.5e6, ["relaySMTP.exe"] = 5e6, ["HTTPWorm.exe"] = 30e6, ["SQLInject.exe"] = 250e6, ["Formulas.exe"] = 5e9,
    };

    /// <summary>TOR router price in Bitburner 3.0.2 (src/Constants.ts, TorRouterCost).</summary>
    public const double TorRouterPrice = 200e3;

    /// <summary>The cheapest port opener the player does not own, or null when all five are owned.</summary>
    public static string? NextOpener(IReadOnlySet<string> owned) => PortOpeners.FirstOrDefault(p => !owned.Contains(p));

    public static int OpenerCount(IReadOnlySet<string> owned) => PortOpeners.Count(owned.Contains);
}

/// <summary>Allowlisted runtime script ids (must match src/runtime/synthnode/lib/protocol.js).</summary>
public static class Scripts
{
    public const string Hack = "w.hack";
    public const string Grow = "w.grow";
    public const string Weaken = "w.weaken";
    public const string Root = "a.root";
    public const string NetworkProbe = "p.network";
    public const string StateProbe = "p.state";
    public const string ResetProbe = "p.reset";
    public const string TargetProbe = "p.target";

    public static readonly IReadOnlyDictionary<string, string> Files = new Dictionary<string, string>
    {
        [Hack] = "synthnode/w-hack.js",
        [Grow] = "synthnode/w-grow.js",
        [Weaken] = "synthnode/w-weaken.js",
        [Root] = "synthnode/a-root.js",
        [NetworkProbe] = "synthnode/p-network.js",
        [StateProbe] = "synthnode/p-state.js",
        [ResetProbe] = "synthnode/p-reset.js",
        [TargetProbe] = "synthnode/p-target.js",
    };

    public static bool IsWorker(string id) => id is Hack or Grow or Weaken;
    public static bool IsProbe(string id) => id is NetworkProbe or StateProbe or ResetProbe or TargetProbe;
}
