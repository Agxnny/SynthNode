namespace SynthNode.Core;

/// <summary>
/// Capability states. Supported: SynthNode can use it on this game version. Unlocked: the game
/// allows it now. MissingPrerequisite: locked by progression or programs. ResourceConstrained:
/// unlocked but RAM is insufficient. Disabled: unlocked but switched off or outside this prototype.
/// Unknown: not yet observed. Active: in use now.
/// </summary>
public enum CapabilityStatus { Active, Unlocked, Supported, MissingPrerequisite, ResourceConstrained, Disabled, Unknown }

public sealed record CapabilityView(string Id, string Name, string Category, CapabilityStatus Status, string Detail);

public sealed record CapabilityFacts
{
    public bool RemoteApiConnected { get; init; }
    public string? GameVersion { get; init; }
    public IReadOnlySet<string> SupportedGameVersions { get; init; } = new HashSet<string> { "3.0.2" };
    public bool RuntimeDeployed { get; init; }
    public bool RuntimeAuthenticated { get; init; }
    public GameState? Game { get; init; }
    public NetworkSnapshot? Network { get; init; }
    public ResourceSummary? Resources { get; init; }
    public double HomeFreeRam { get; init; }
    public bool AutomationRunning { get; init; }
    public int ActiveWorkers { get; init; }
    public bool PanelEnabled { get; init; }
    public bool PanelRunning { get; init; }
    public double MinWorkerRam { get; init; } = 1.75;
}

/// <summary>
/// Foundational capability registry: a fixed table of descriptors evaluated against observed facts.
/// The persistent kernel references none of these APIs; evidence comes from probes.
/// </summary>
public static class CapabilityRegistry
{
    private sealed record Feature(string Id, string Name, int BitNode, int SourceFile, string Note);

    // Game systems outside this prototype: shown with their unlock state, never activated.
    private static readonly Feature[] Systems =
    [
        new("game.singularity", "Singularity API", 4, 4, "not used by this prototype"),
        new("game.gang", "Gang", 2, 2, "not automated in this prototype"),
        new("game.corporation", "Corporation", 3, 3, "not automated in this prototype"),
        new("game.bladeburner", "Bladeburner", 6, 7, "not automated in this prototype"),
        new("game.hacknet-servers", "Hacknet servers", 9, 9, "not automated in this prototype"),
        new("game.sleeves", "Sleeves", 10, 10, "not automated in this prototype"),
        new("game.stanek", "Stanek's Gift", 13, 13, "not automated in this prototype"),
    ];

    public static IReadOnlyList<CapabilityView> Evaluate(CapabilityFacts f)
    {
        var list = new List<CapabilityView>();
        var g = f.Game;

        list.Add(new("link.remote-api", "Official Remote API", "Connection",
            f.RemoteApiConnected ? CapabilityStatus.Active : CapabilityStatus.MissingPrerequisite,
            f.RemoteApiConnected ? "connected (deployment and RAM measurement)" : "connect in Bitburner: Options › Remote API"));

        list.Add(new("game.version", "Supported game version", "Connection",
            f.GameVersion is null ? CapabilityStatus.Unknown :
            f.SupportedGameVersions.Contains(f.GameVersion) ? CapabilityStatus.Supported : CapabilityStatus.Disabled,
            f.GameVersion is null ? "identified when the runtime connects" :
            f.SupportedGameVersions.Contains(f.GameVersion) ? $"Bitburner {f.GameVersion} is tested" : $"Bitburner {f.GameVersion} is untested; tested: {string.Join(", ", f.SupportedGameVersions)}"));

        list.Add(new("runtime.kernel", "Runtime kernel", "Runtime",
            f.RuntimeAuthenticated ? CapabilityStatus.Active : f.RuntimeDeployed ? CapabilityStatus.Supported : CapabilityStatus.MissingPrerequisite,
            f.RuntimeAuthenticated ? "authenticated" : f.RuntimeDeployed ? "deployed; start it with run synthnode/kernel.js" : "not deployed"));

        list.Add(new("network.discovery", "Network discovery", "Network",
            !f.RuntimeAuthenticated ? CapabilityStatus.Unknown : f.Network is null ? CapabilityStatus.Supported : CapabilityStatus.Active,
            f.Network is null ? "runs as a temporary probe (3.00 GB)" : $"{f.Network.Hosts.Count} host(s) reachable"));

        if (g is null)
        {
            list.Add(new("hacking.root", "Root access", "Hacking", CapabilityStatus.Unknown, "waiting for the state probe"));
            list.Add(new("hacking.basic", "Basic hacking", "Hacking", CapabilityStatus.Unknown, "waiting for the state probe"));
            list.Add(new("hacking.formulas", "Formulas.exe", "Hacking", CapabilityStatus.Unknown, "waiting for the state probe"));
            foreach (var s in Systems) list.Add(new(s.Id, s.Name, "Game systems", CapabilityStatus.Unknown, "waiting for reset information"));
        }
        else
        {
            var openers = Programs.OpenerCount(g.Programs);
            var hasNuke = g.Programs.Contains(Programs.Nuke);
            var rootable = f.Network?.Hosts.Count(h => !h.IsHome && !h.Rooted && h.PortsRequired <= openers) ?? 0;
            list.Add(new("hacking.root", "Root access", "Hacking",
                !hasNuke ? CapabilityStatus.MissingPrerequisite : rootable > 0 ? CapabilityStatus.Unlocked : CapabilityStatus.Supported,
                !hasNuke ? "NUKE.exe not owned" : $"{openers}/5 port openers owned; {rootable} server(s) can be rooted now"));
            foreach (var p in Programs.PortOpeners)
                list.Add(new("program." + p.ToLowerInvariant(), p, "Programs",
                    g.Programs.Contains(p) ? CapabilityStatus.Unlocked : CapabilityStatus.MissingPrerequisite,
                    g.Programs.Contains(p) ? "owned" : "create or buy it in game"));

            var targets = f.Network?.Hosts.Count(h => !h.IsHome && h.Rooted && h.MaxMoney > 0 && h.RequiredHackingLevel <= g.Player.Hacking) ?? 0;
            var free = f.Resources?.FreeForAutomation ?? 0;
            CapabilityStatus hs; string hd;
            if (f.AutomationRunning && f.ActiveWorkers > 0) { hs = CapabilityStatus.Active; hd = $"{f.ActiveWorkers} worker thread(s) running"; }
            else if (targets == 0) { hs = CapabilityStatus.MissingPrerequisite; hd = "no rooted target within hacking level"; }
            else if (free < f.MinWorkerRam) { hs = CapabilityStatus.ResourceConstrained; hd = $"{free:0.##} GB free on eligible hosts"; }
            else if (!f.AutomationRunning) { hs = CapabilityStatus.Unlocked; hd = $"{targets} target(s) available; automation not running"; }
            else { hs = CapabilityStatus.Unlocked; hd = "ready"; }
            list.Add(new("hacking.basic", "Basic hacking", "Hacking", hs, hd));

            list.Add(new("hacking.formulas", "Formulas.exe", "Hacking",
                g.Programs.Contains(Programs.Formulas) ? CapabilityStatus.Disabled : CapabilityStatus.MissingPrerequisite,
                g.Programs.Contains(Programs.Formulas) ? "owned; not used by this prototype" : "not owned"));

            foreach (var s in Systems.Where(_ => g.Reset.IsKnown))
            {
                var unlocked = g.Reset.CurrentNode == s.BitNode || g.Reset.SourceFiles.GetValueOrDefault(s.SourceFile) > 0 ||
                               (s.Id == "game.bladeburner" && g.Reset.CurrentNode == 7) || (s.Id == "game.bladeburner" && g.Reset.SourceFiles.GetValueOrDefault(6) > 0);
                list.Add(new(s.Id, s.Name, "Game systems", unlocked ? CapabilityStatus.Disabled : CapabilityStatus.MissingPrerequisite,
                    unlocked ? $"unlocked; {s.Note}" : $"requires BitNode {s.BitNode} or Source-File {s.SourceFile}"));
            }
            if (!g.Reset.IsKnown)
                foreach (var s in Systems) list.Add(new(s.Id, s.Name, "Game systems", CapabilityStatus.Unknown, "waiting for reset information"));
        }

        list.Add(new("ui.panel", "In-game status panel", "Runtime",
            f.PanelRunning ? CapabilityStatus.Active :
            !f.PanelEnabled ? CapabilityStatus.Disabled :
            !f.RuntimeAuthenticated ? CapabilityStatus.Unknown :
            f.HomeFreeRam < 1.6 ? CapabilityStatus.ResourceConstrained : CapabilityStatus.Unlocked,
            f.PanelRunning ? "running (1.60 GB)" : !f.PanelEnabled ? "off (enable in Settings)" : f.HomeFreeRam < 1.6 ? "needs 1.60 GB free on home" : "ready"));
        return list;
    }
}
