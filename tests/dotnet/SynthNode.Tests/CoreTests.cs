using SynthNode.Core;

namespace SynthNode.Tests;

internal static class Net
{
    public static HostInfo Host(string name, double maxRam, double used = 0, bool rooted = true, int ports = 0, int level = 1,
        double maxMoney = 0, double money = 0, double minSec = 1, double sec = 1, IReadOnlyList<ProcessInfo>? procs = null) =>
        new(name, "home", rooted, maxRam, used, ports, level, maxMoney, money, minSec, sec, 10, 1000, 3200, 4000, procs ?? []);

    public static NetworkSnapshot Snapshot(double at, params HostInfo[] hosts) => new(at, hosts);

    public static GameState Game(int hacking = 1, params string[] programs) =>
        new(0, new PlayerState(1000, hacking, "Sector-12"), ResetState.Unknown, new HashSet<string>(programs));
}

public class ProcessOwnershipTests
{
    [Theory]
    [InlineData("synthnode/w-hack.js", new[] { "7601", "sn-0a1b2c3d-5", "n00dles", "0" }, true)]
    [InlineData("synthnode/w-hack.js", new[] { "7601", "my-own-tag" }, false)] // SynthNode path, not a SynthNode job tag
    [InlineData("w-hack.js", new[] { "7601", "sn-0a1b2c3d-5" }, false)]      // job tag on a player script path
    [InlineData("synthnode/kernel.js", new string[0], false)]
    public void Only_tagged_synthnode_artifacts_are_jobs(string file, string[] args, bool owned) =>
        Assert.Equal(owned, new ProcessInfo(1, file, 1, args, true).IsSynthNodeJob);
}

public class ResourceLedgerTests
{
    [Fact]
    public void Free_ram_subtracts_used_reserved_and_home_headroom()
    {
        var l = new ResourceLedger { HomeHeadroom = 2 };
        l.ApplySnapshot(Net.Snapshot(1000, Net.Host("home", 32, used: 4), Net.Host("n00dles", 4)));
        Assert.Equal(26, l.Capacity("home").Free);
        l.Reserve("n00dles", "w.weaken", 1, 1.75, "worker");
        Assert.Equal(4 - 1.75, l.Capacity("n00dles").Free, 6);
    }

    [Fact]
    public void Ram_launched_before_a_snapshot_is_not_counted_twice()
    {
        var l = new ResourceLedger();
        l.ApplySnapshot(Net.Snapshot(1000, Net.Host("n00dles", 16)));
        var a = l.Reserve("n00dles", "w.grow", 2, 1.75, "worker");
        l.Confirm(a.Id, "sn-00000000-1", launchedAt: 1500);
        Assert.Equal(16 - 3.5, l.Capacity("n00dles").Free, 6); // after the snapshot: counted from the ledger
        // A newer snapshot already includes the job's 3.5 GB in used RAM.
        l.ApplySnapshot(Net.Snapshot(2000, Net.Host("n00dles", 16, used: 3.5)));
        var c = l.Capacity("n00dles");
        Assert.Equal(16 - 3.5, c.Free, 6);
        Assert.Equal(3.5, c.OwnedAtSnapshot, 6);
        Assert.Equal(0, c.UnrelatedAtSnapshot, 6);
    }

    [Fact]
    public void Running_synthnode_probe_in_the_snapshot_is_owned_not_unrelated()
    {
        var l = new ResourceLedger { FileRam = new Dictionary<string, double> { ["synthnode/p-network.js"] = 3.0 } };
        var a = l.Reserve("foodnstuff", "p.network", 1, 3.0, "probe");
        l.Confirm(a.Id, "sn-0a1b2c3d-4", 900);
        var procs = new[]
        {
            new ProcessInfo(9, "synthnode/p-network.js", 1, ["7601", "sn-0a1b2c3d-4"], true),
            new ProcessInfo(10, "hog.js", 1, [], false),
        };
        l.ApplySnapshot(Net.Snapshot(1000, Net.Host("foodnstuff", 16, used: 6.6, procs: procs)));
        var c = l.Capacity("foodnstuff");
        Assert.Equal(3.0, c.OwnedAtSnapshot, 6);
        Assert.Equal(3.6, c.UnrelatedAtSnapshot, 6);
    }

    [Fact]
    public void Probe_that_took_the_snapshot_frees_its_ram_once_it_has_reported()
    {
        // Fresh 8 GB home: kernel 3.4 + player 1.6 + the network probe itself 3.0 = 8.0 used in its own snapshot.
        var l = new ResourceLedger { HomeHeadroom = 4, FileRam = new Dictionary<string, double> { ["synthnode/p-network.js"] = 3.0, ["synthnode/kernel.js"] = 3.4 } };
        var a = l.Reserve("home", "p.network", 1, 3.0, "probe");
        l.Confirm(a.Id, "sn-0a1b2c3d-1", 900);
        var procs = new[]
        {
            new ProcessInfo(1, "player.js", 1, [], false),
            new ProcessInfo(2, "synthnode/kernel.js", 1, [], false),
            new ProcessInfo(3, "synthnode/p-network.js", 1, ["7601", "sn-0a1b2c3d-1"], true),
        };
        l.ApplySnapshot(Net.Snapshot(1000, Net.Host("home", 8, used: 8.0, procs: procs)));
        Assert.Null(Allocator.ProbeHost(l.AllCapacities(3.4), 2.2)); // the probe is still running
        l.Release("sn-0a1b2c3d-1");                                   // it reported
        var c = l.Capacity("home", 3.4);
        Assert.Equal(3.0, c.EndedSinceSnapshot, 6);
        Assert.Equal(1.6, c.UnrelatedAtSnapshot, 6);
        Assert.Equal("home", Allocator.ProbeHost(l.AllCapacities(3.4), 3.0));
    }

    [Fact]
    public void Player_ram_is_unrelated_and_never_reclaimed()
    {
        var l = new ResourceLedger();
        l.ApplySnapshot(Net.Snapshot(1000, Net.Host("foodnstuff", 16, used: 3.6)));
        var c = l.Capacity("foodnstuff");
        Assert.Equal(3.6, c.UnrelatedAtSnapshot, 6);
        Assert.Equal(12.4, c.Free, 6);
    }

    [Fact]
    public void Kernel_ram_on_home_is_reported_separately()
    {
        var l = new ResourceLedger { HomeHeadroom = 0 };
        l.ApplySnapshot(Net.Snapshot(1000, Net.Host("home", 8, used: 5.0)));
        var c = l.Capacity("home", kernelRam: 3.4);
        Assert.Equal(3.4, c.KernelRam, 6);
        Assert.Equal(1.6, c.UnrelatedAtSnapshot, 6);
    }

    [Fact]
    public void Rejected_launch_marks_host_stale_until_the_next_snapshot()
    {
        var l = new ResourceLedger();
        l.ApplySnapshot(Net.Snapshot(1000, Net.Host("n00dles", 4)));
        var a = l.Reserve("n00dles", "w.hack", 2, 1.7, "worker");
        l.Reject(a.Id);
        Assert.Equal(HostEligibility.Stale, l.Capacity("n00dles").Eligibility);
        Assert.Equal(0, l.Capacity("n00dles").Free);
        l.ApplySnapshot(Net.Snapshot(2000, Net.Host("n00dles", 4)));
        Assert.Equal(HostEligibility.Eligible, l.Capacity("n00dles").Eligibility);
    }

    [Fact]
    public void Release_frees_ram_and_release_all_clears_after_disconnect()
    {
        var l = new ResourceLedger();
        l.ApplySnapshot(Net.Snapshot(1000, Net.Host("n00dles", 4)));
        var a = l.Reserve("n00dles", "w.hack", 1, 1.7, "worker");
        l.Confirm(a.Id, "sn-00000000-1", 1500);
        l.Release("sn-00000000-1");
        Assert.Equal(4, l.Capacity("n00dles").Free);
        l.Reserve("n00dles", "w.hack", 1, 1.7, "worker");
        l.ReleaseAll();
        Assert.Empty(l.Allocations);
    }

    [Fact]
    public void Ineligible_hosts_offer_no_capacity()
    {
        var l = new ResourceLedger { IsDeployed = h => h != "sigma-cosmetics" };
        l.ExcludedHosts.Add("joesguns");
        l.ApplySnapshot(Net.Snapshot(1000,
            Net.Host("n00dles", 4, rooted: false), Net.Host("joesguns", 16), Net.Host("sigma-cosmetics", 16), Net.Host("CSEC", 0)));
        Assert.Equal(HostEligibility.NotRooted, l.Capacity("n00dles").Eligibility);
        Assert.Equal(HostEligibility.Excluded, l.Capacity("joesguns").Eligibility);
        Assert.Equal(HostEligibility.NotDeployed, l.Capacity("sigma-cosmetics").Eligibility);
        Assert.Equal(HostEligibility.NoRam, l.Capacity("CSEC").Eligibility);
        Assert.Equal(HostEligibility.Stale, l.Capacity("gone").Eligibility);
        Assert.All(l.AllCapacities(), c => Assert.Equal(0, c.Free));
    }
}

public class AllocatorTests
{
    private static HostCapacity Cap(string host, double free, double max = 16) =>
        new(host, max, 0, 0, 0, 0, 0, 0, 0, free, HostEligibility.Eligible, "ready");

    [Fact]
    public void Placement_is_deterministic_largest_free_first_then_name()
    {
        var hosts = new[] { Cap("b", 4), Cap("a", 4), Cap("c", 8) };
        var p = Allocator.Place(hosts, 1.75, 5);
        Assert.Equal([("c", 4), ("a", 1)], p.Select(x => (x.Host, x.Threads)).ToArray());
        Assert.Equal(p, Allocator.Place(hosts, 1.75, 5));
    }

    [Fact]
    public void Fragmented_ram_never_overcommits()
    {
        var hosts = new[] { Cap("a", 1.7), Cap("b", 1.7), Cap("c", 1.0) };
        Assert.Equal(0, Allocator.CapacityThreads(hosts, 1.75));
        Assert.Empty(Allocator.Place(hosts, 1.75, 3));
        Assert.Equal(2, Allocator.Place(hosts, 1.7, 5).Sum(x => x.Threads)); // partial placement
    }

    [Fact]
    public void Consumed_ram_is_shared_across_calls()
    {
        var hosts = new[] { Cap("a", 7) };
        var consumed = new Dictionary<string, double>();
        Assert.Equal(2, Allocator.Place(hosts, 1.75, 2, consumed).Sum(x => x.Threads));
        Assert.Equal(2, Allocator.Place(hosts, 1.75, 5, consumed).Sum(x => x.Threads));
        Assert.Empty(Allocator.Place(hosts, 1.75, 1, consumed));
    }

    [Fact]
    public void Control_reserve_keeps_room_for_probes_on_one_host()
    {
        var hosts = new[] { Cap("home", 4, 8), Cap("joesguns", 16), Cap("foodnstuff", 16), Cap("n00dles", 4, 4) };
        Assert.Equal("foodnstuff", Allocator.ControlReserveHost(hosts, 3.8));
        var reduced = Allocator.WithoutControlReserve(hosts, 3.8);
        Assert.Equal(12.2, reduced.Single(h => h.Host == "foodnstuff").Free, 6);
        Assert.Equal(16, reduced.Single(h => h.Host == "joesguns").Free);
        var small = hosts.Where(h => h.Host is "home" or "n00dles").ToList();
        Assert.Equal(small, Allocator.WithoutControlReserve(small, 8)); // no remote host big enough: unchanged
    }
}

public class ProbePlacementTests
{
    private static HostCapacity Cap(string host, double max, double used, double free, HostEligibility e = HostEligibility.Eligible) =>
        new(host, max, used, 0, 0, 0, 0, 0, host == "home" ? 4 : 0, free, e, "");

    [Fact]
    public void Remote_host_preferred_then_home_headroom_then_nothing()
    {
        var hosts = new List<HostCapacity> { Cap("home", 8, 3.4, 0.6), Cap("a", 16, 12, 4), Cap("b", 16, 14, 2) };
        Assert.Equal("a", Allocator.ProbeHost(hosts, 3.8));
        Assert.Equal("home", Allocator.ProbeHost(hosts, 4.5)); // 8 - 3.4 = 4.6 raw on home, headroom is for probes
        Assert.Null(Allocator.ProbeHost(hosts, 5));
        hosts[1] = Cap("a", 16, 12, 0, HostEligibility.Stale);
        Assert.Equal("home", Allocator.ProbeHost(hosts, 3.8));
    }
}

public class HackingPlannerTests
{
    private static readonly Dictionary<string, double> Ram = new() { ["w.hack"] = 1.7, ["w.grow"] = 1.75, ["w.weaken"] = 1.75 };

    private static List<HostCapacity> Caps(NetworkSnapshot n)
    {
        var l = new ResourceLedger();
        l.ApplySnapshot(n);
        return l.AllCapacities().ToList();
    }

    [Fact]
    public void Root_candidates_need_nuke_and_enough_port_openers()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("n00dles", 4, rooted: false), Net.Host("neo-net", 32, rooted: false, ports: 1));
        var p = new HackingPlanner();
        Assert.Empty(p.RootCandidates(n, Net.Game()));
        Assert.Equal(["n00dles"], p.RootCandidates(n, Net.Game(1, "NUKE.exe")));
        Assert.Equal(["n00dles", "neo-net"], p.RootCandidates(n, Net.Game(1, "NUKE.exe", "BruteSSH.exe")));
    }

    [Fact]
    public void Weakens_first_when_security_is_high()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("n00dles", 16, maxMoney: 70000, money: 70000, minSec: 1, sec: 3));
        var d = new HackingPlanner(new HackingSettings { EarlyIncomeShare = 0 }).Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [], new Dictionary<string, TargetAnalysis>());
        Assert.All(d.Steps, s => Assert.Equal(HackOp.Weaken, s.Op));
        // (3-1)/0.05 = 40 threads needed; capacity is 9 on n00dles + 2 on home (8 GB minus 4 GB headroom).
        Assert.Equal(11, d.Steps.Sum(s => s.Threads));
        Assert.Contains("n00dles", d.AnalysisNeeded);
    }

    [Fact]
    public void Grow_demand_follows_current_money_not_the_cached_analysis()
    {
        // Analysed at full money (0 threads to max), then hacked down to half: grow must still be planned.
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("big", 1024), Net.Host("n00dles", 4, maxMoney: 70000, money: 35000, minSec: 1, sec: 1));
        var stale = new Dictionary<string, TargetAnalysis> { ["n00dles"] = new(0, "n00dles", 0.01, 0, 10) };
        var d = new HackingPlanner(new HackingSettings { EarlyIncomeShare = 0 }).Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [], stale);
        Assert.Equal(11, d.Steps.Where(s => s.Op == HackOp.Grow).Sum(s => s.Threads)); // 10 per doubling x 1 doubling x 1.1
    }

    [Theory]
    [InlineData(70000, 0)]
    [InlineData(35000, 11)]
    [InlineData(17500, 22)]
    public void Grow_threads_needed_scales_with_doublings(double money, int expected) =>
        Assert.Equal(expected, HackingPlanner.GrowThreadsNeeded(new TargetAnalysis(0, "t", 0.01, 0, 10), money, 70000));

    [Fact]
    public void Grow_threads_needed_is_unbounded_without_analysis_or_money()
    {
        Assert.Equal(int.MaxValue, HackingPlanner.GrowThreadsNeeded(null, 100, 70000));
        Assert.Equal(int.MaxValue, HackingPlanner.GrowThreadsNeeded(new TargetAnalysis(0, "t", 0.01, 0, 10), 0, 70000));
    }

    [Fact]
    public void Threads_already_in_flight_are_not_planned_again()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("big", 1024), Net.Host("n00dles", 4, maxMoney: 70000, money: 70000, minSec: 1, sec: 3));
        var p = new HackingPlanner(new HackingSettings { EarlyIncomeShare = 0 });
        var first = p.Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [], new Dictionary<string, TargetAnalysis>());
        Assert.Equal(40, first.Steps.Sum(s => s.Threads)); // (3 - 1) / 0.05
        var second = p.Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [new InFlight("n00dles", HackOp.Weaken, 40)], new Dictionary<string, TargetAnalysis>());
        Assert.Empty(second.Steps);
    }

    [Fact]
    public void Hacks_with_compensating_weaken_when_prepared_and_analysed()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("big", 1024), Net.Host("n00dles", 4, maxMoney: 70000, money: 70000, minSec: 1, sec: 1));
        var analysis = new Dictionary<string, TargetAnalysis> { ["n00dles"] = new(0, "n00dles", 0.01, 10, 5) };
        var d = new HackingPlanner().Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [], analysis);
        Assert.Equal(50, d.Steps.Where(s => s.Op == HackOp.Hack).Sum(s => s.Threads));
        Assert.Equal(2, d.Steps.Where(s => s.Op == HackOp.Weaken).Sum(s => s.Threads));
    }

    [Fact]
    public void Early_income_hacks_with_a_bounded_share_while_the_target_is_prepared()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("big", 175), Net.Host("foodnstuff", 0, maxMoney: 50_000_000, money: 2_000_000, minSec: 3, sec: 10));
        var analysis = new Dictionary<string, TargetAnalysis> { ["foodnstuff"] = new(0, "foodnstuff", 0.001, 500, 50) };
        var d = new HackingPlanner().Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [], analysis);
        var hack = d.Steps.Where(s => s.Op == HackOp.Hack).Sum(s => s.Threads);
        Assert.InRange(hack, 1, 102 / 4 + 1);                     // at most 25 % of capacity
        Assert.True(d.Steps.Where(s => s.Op == HackOp.Weaken).Sum(s => s.Threads) > 0); // preparation continues
        // Not repeated while a hack is in flight.
        var again = new HackingPlanner().Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [new InFlight("foodnstuff", HackOp.Hack, hack)], analysis);
        Assert.DoesNotContain(again.Steps, s => s.Op == HackOp.Hack);
    }

    [Fact]
    public void No_steps_without_capacity_and_the_constraint_is_explained()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8, used: 8), Net.Host("n00dles", 4, used: 4, maxMoney: 70000, money: 70000, minSec: 1, sec: 3));
        var d = new HackingPlanner().Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [], new Dictionary<string, TargetAnalysis>());
        Assert.Empty(d.Steps);
        Assert.Contains(d.Explanation.Constraints, c => c.Contains("No free RAM"));
    }

    [Fact]
    public void Target_choice_is_sticky_until_clearly_better()
    {
        var p = new HackingPlanner();
        var a = Net.Host("a", 0, maxMoney: 100, minSec: 1);
        var b = Net.Host("b", 0, maxMoney: 120, minSec: 1);
        Assert.Equal("b", p.ChooseTargets(Net.Snapshot(0, a, b), Net.Game(10))[0]);
        var c = Net.Host("c", 0, maxMoney: 150, minSec: 1); // 1.25x better: not enough to switch
        Assert.Equal("b", p.ChooseTargets(Net.Snapshot(0, a, b, c), Net.Game(10))[0]);
        var d = Net.Host("d", 0, maxMoney: 1000, minSec: 1);
        Assert.Equal("d", p.ChooseTargets(Net.Snapshot(0, a, b, c, d), Net.Game(10))[0]);
    }

    [Fact]
    public void Plans_are_deterministic()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("x", 32), Net.Host("y", 32), Net.Host("n00dles", 4, maxMoney: 70000, money: 1000, minSec: 1, sec: 1));
        var d1 = new HackingPlanner().Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [], new Dictionary<string, TargetAnalysis>());
        var d2 = new HackingPlanner().Plan(n, Net.Game(1, "NUKE.exe"), Caps(n), Ram, [], new Dictionary<string, TargetAnalysis>());
        Assert.Equal(d1.Steps, d2.Steps);
    }
}

public class CapabilityTests
{
    private static CapabilityStatus Status(IReadOnlyList<CapabilityView> list, string id) => list.Single(c => c.Id == id).Status;

    [Fact]
    public void Before_connection_most_capabilities_are_unknown_or_missing()
    {
        var list = CapabilityRegistry.Evaluate(new CapabilityFacts());
        Assert.Equal(CapabilityStatus.MissingPrerequisite, Status(list, "link.remote-api"));
        Assert.Equal(CapabilityStatus.Unknown, Status(list, "game.version"));
        Assert.Equal(CapabilityStatus.Unknown, Status(list, "hacking.basic"));
        Assert.Equal(CapabilityStatus.Disabled, Status(list, "ui.panel"));
    }

    [Fact]
    public void Untested_game_version_is_disabled_not_assumed()
    {
        var list = CapabilityRegistry.Evaluate(new CapabilityFacts { GameVersion = "3.1.0" });
        Assert.Equal(CapabilityStatus.Disabled, Status(list, "game.version"));
    }

    [Fact]
    public void Fresh_save_reports_programs_and_resource_constraints()
    {
        var n = Net.Snapshot(0, Net.Host("home", 8), Net.Host("n00dles", 4, rooted: false, maxMoney: 70000));
        var list = CapabilityRegistry.Evaluate(new CapabilityFacts
        {
            RemoteApiConnected = true, GameVersion = "3.0.2", RuntimeDeployed = true, RuntimeAuthenticated = true,
            Game = Net.Game(1, "NUKE.exe"), Network = n, PanelEnabled = true, HomeFreeRam = 1.0,
        });
        Assert.Equal(CapabilityStatus.Unlocked, Status(list, "hacking.root"));
        Assert.Equal(CapabilityStatus.MissingPrerequisite, Status(list, "program.brutessh.exe"));
        Assert.Equal(CapabilityStatus.MissingPrerequisite, Status(list, "hacking.basic"));
        Assert.Equal(CapabilityStatus.ResourceConstrained, Status(list, "ui.panel"));
        Assert.Equal(CapabilityStatus.Unknown, Status(list, "game.gang")); // reset info not known yet
    }

    [Fact]
    public void Game_systems_follow_bitnode_and_source_files()
    {
        var game = Net.Game(1, "NUKE.exe") with { Reset = new ResetState(2, 0, 0, new Dictionary<int, int> { [4] = 1 }) };
        var list = CapabilityRegistry.Evaluate(new CapabilityFacts { RuntimeAuthenticated = true, Game = game });
        Assert.Equal(CapabilityStatus.Disabled, Status(list, "game.gang"));        // in BitNode 2: unlocked, not automated
        Assert.Equal(CapabilityStatus.Disabled, Status(list, "game.singularity")); // Source-File 4
        Assert.Equal(CapabilityStatus.MissingPrerequisite, Status(list, "game.corporation"));
    }
}
