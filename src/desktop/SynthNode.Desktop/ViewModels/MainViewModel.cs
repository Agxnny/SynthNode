using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SynthNode.Application.Automation;
using SynthNode.Application.Deployment;
using SynthNode.Core;

namespace SynthNode.Desktop.ViewModels;

public sealed record HostRow(string Host, string Root, string Ram, string Used, string Free, string Unrelated, string Money, string Security, string Level, string Ports, string State, IBrush StateBrush);
public sealed record JobRow(string Script, string Host, string Threads, string Target, string Age);
public sealed record ActivityRow(string Time, string Severity, string Category, string Message, IBrush Brush);
public sealed record CapabilityRow(string Name, string Category, string Status, string Detail, IBrush Brush);
public sealed record RamRow(string Path, string Measured, string Expected, string Status, IBrush Brush);
public sealed record OnboardingStep(int Number, string Title, bool Done, bool Current)
{
    public string Mark => Done ? "✓" : Current ? "›" : Number.ToString(CultureInfo.InvariantCulture);
    public IBrush Brush => Done ? Brushes.MediumAquamarine : Current ? new SolidColorBrush(Color.Parse("#2DD4BF")) : new SolidColorBrush(Color.Parse("#8593A6"));
}

/// <summary>
/// Single view model for the desktop shell and onboarding. It never computes game data itself: every
/// displayed value comes from <see cref="AppSnapshot"/> and is labelled live, stale or unavailable.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private static readonly IBrush Healthy = new SolidColorBrush(Color.Parse("#22C55E"));
    private static readonly IBrush Processing = new SolidColorBrush(Color.Parse("#38BDF8"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#F59E0B"));
    private static readonly IBrush Err = new SolidColorBrush(Color.Parse("#EF4444"));
    private static readonly IBrush Suspended = new SolidColorBrush(Color.Parse("#A78BFA"));
    private static readonly IBrush Inactive = new SolidColorBrush(Color.Parse("#8593A6"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#2DD4BF"));
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(40);

    private readonly SynthNodeService? _svc;
    private readonly string[] _displayProperties;
    private AppSnapshot? _s;

    public MainViewModel(SynthNodeService? service, string? startupError = null, Application.Updates.UpdateService? updates = null, Func<Task>? closeForUpdate = null)
    {
        _svc = service;
        StartupError = startupError;
        _displayProperties = typeof(MainViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is null && p.Name is not nameof(StartupError)).Select(p => p.Name).ToArray();
        InitUpdates(updates, closeForUpdate);
        if (service is not null)
        {
            DesktopIdInput = service.Snapshot.Desktop.SystemId;
            ShowOnboarding = !service.Snapshot.OnboardingComplete;
            PanelEnabledInput = service.PanelEnabled;
            ResumeInput = service.ResumeAfterReconnect;
            HeadroomInput = service.Ledger.HomeHeadroom.ToString("0.##", CultureInfo.InvariantCulture);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            timer.Tick += (_, _) => Refresh();
            timer.Start();
            Refresh();
        }
    }

    public string? StartupError { get; }
    public bool HasStartupError => StartupError is not null;

    // ------------------------------------------------------------------ navigation
    [ObservableProperty] private bool _showOnboarding;
    [ObservableProperty] private string _page = "Overview";
    [ObservableProperty] private bool _sidebarExpanded = true;
    public string[] Pages { get; } = ["Overview", "Strategy", "Connections", "Network", "Resources", "Automation", "Activity", "Settings"];
    public bool IsOverview => Page == "Overview";
    public bool IsStrategy => Page == "Strategy";
    public bool IsConnections => Page == "Connections";
    public bool IsNetwork => Page == "Network";
    public bool IsResources => Page == "Resources";
    public bool IsAutomation => Page == "Automation";
    public bool IsActivity => Page == "Activity";
    public bool IsSettings => Page == "Settings";
    public bool ShowShell => !ShowOnboarding && !HasStartupError;
    public bool ShowWizard => ShowOnboarding && !HasStartupError;
    public double SidebarWidth => SidebarExpanded ? 220 : 56;

    partial void OnPageChanged(string value) => RaiseAll();
    partial void OnShowOnboardingChanged(bool value) => RaiseAll();
    partial void OnSidebarExpandedChanged(bool value) => RaiseAll();

    [RelayCommand] private void ToggleSidebar() => SidebarExpanded = !SidebarExpanded;

    // ------------------------------------------------------------------ inputs and feedback
    [ObservableProperty] private string _desktopIdInput = "";
    [ObservableProperty] private string _gameIdInput = "";
    [ObservableProperty] private string _pairingCodeInput = "";
    [ObservableProperty] private string _feedback = "";
    [ObservableProperty] private bool _replaceModified;
    [ObservableProperty] private bool _replaceForeign;
    [ObservableProperty] private bool _panelEnabledInput;
    [ObservableProperty] private bool _resumeInput = true;
    [ObservableProperty] private string _headroomInput = "4";
    [ObservableProperty] private bool _busy;

    partial void OnPanelEnabledInputChanged(bool value) { if (_svc is not null && _svc.PanelEnabled != value) _svc.PanelEnabled = value; }
    partial void OnResumeInputChanged(bool value) { if (_svc is not null) _svc.ResumeAfterReconnect = value; }

    // ------------------------------------------------------------------ refresh
    private void Refresh()
    {
        if (_svc is null) return;
        _s = _svc.Snapshot;
        SyncStrategyInputs();
        RaiseAll();
    }

    private void RaiseAll()
    {
        foreach (var name in _displayProperties) OnPropertyChanged(new PropertyChangedEventArgs(name));
    }

    private AppSnapshot S => _s ?? _svc!.Snapshot;

    private static string Age(DateTimeOffset at)
    {
        var a = DateTimeOffset.UtcNow - at;
        return a.TotalSeconds < 60 ? $"{a.TotalSeconds:0} s ago" : a.TotalMinutes < 60 ? $"{a.TotalMinutes:0} min ago" : $"{a.TotalHours:0.#} h ago";
    }

    private string Fresh<T>(Observed<T>? o) => o is null ? "unavailable" : S.Runtime is null ? $"stale · {Age(o.At)}" : o.Age > StaleAfter ? $"stale · {Age(o.At)}" : $"live · {Age(o.At)}";
    private IBrush FreshBrush<T>(Observed<T>? o) => o is null ? Inactive : S.Runtime is null || o.Age > StaleAfter ? Warn : Healthy;

    public static string Money(double? v)
    {
        if (v is null) return "—";
        var x = v.Value;
        var abs = Math.Abs(x);
        string[] units = ["", "k", "m", "b", "t", "q"];
        var i = 0;
        while (abs >= 1000 && i < units.Length - 1) { abs /= 1000; x /= 1000; i++; }
        return "$" + x.ToString(i == 0 ? "0.##" : "0.00", CultureInfo.InvariantCulture) + units[i];
    }

    private static string Gb(double v) => v.ToString(v >= 100 ? "0" : "0.##", CultureInfo.InvariantCulture) + " GB";

    // ------------------------------------------------------------------ title and status bar
    public string DesktopId => S.Desktop.SystemId;
    public string GameId => S.Runtime?.GameSystemId ?? S.LastRuntime?.GameSystemId ?? "no game connected";
    public string BitNodeText => S.Game?.Value.Reset is { IsKnown: true } r ? $"BitNode {r.CurrentNode}" : "BitNode —";
    public string RemoteApiText => S.RemoteApiConnected ? "Remote API connected" : "Remote API offline";
    public IBrush RemoteApiBrush => S.RemoteApiConnected ? Healthy : Inactive;
    public string RuntimeText => S.RuntimeState switch
    {
        RuntimeLinkState.Authenticated => "Runtime authenticated",
        RuntimeLinkState.WaitingForPairing => "Runtime waiting for pairing",
        RuntimeLinkState.Disconnected => "Runtime disconnected",
        RuntimeLinkState.Rejected => "Runtime rejected",
        _ => "Runtime not connected",
    };
    public IBrush RuntimeBrush => S.RuntimeState switch
    {
        RuntimeLinkState.Authenticated => Healthy,
        RuntimeLinkState.WaitingForPairing => Warn,
        RuntimeLinkState.Disconnected or RuntimeLinkState.Rejected => Err,
        _ => Inactive,
    };
    public string AutomationText => S.Phase switch
    {
        AutomationPhase.Running => "Automation running",
        AutomationPhase.Paused => "Automation paused",
        AutomationPhase.Reconciling => "Reconciling…",
        AutomationPhase.Stopped => S.Intent == AutomationIntent.Running ? "Starting…" : "Automation stopped",
        AutomationPhase.Disconnected => "Automation stopped (disconnected)",
        _ => "Automation offline",
    };
    public IBrush AutomationBrush => S.Phase switch
    {
        AutomationPhase.Running => Healthy,
        AutomationPhase.Paused => Suspended,
        AutomationPhase.Reconciling => Processing,
        AutomationPhase.Disconnected => Err,
        _ => Inactive,
    };
    public string LatencyText => S.Runtime?.LatencyMs is { } l ? $"{l:0} ms" : "—";
    public string TelemetryText => S.Network is null ? "no telemetry" : $"telemetry {Fresh(S.Network)}";
    public bool CanControl => S.Runtime is not null;
    public bool IsIntentRunning => S.Intent == AutomationIntent.Running;
    public bool IsIntentPaused => S.Intent == AutomationIntent.Paused;
    public bool IsIntentStopped => S.Intent == AutomationIntent.Stopped;

    [RelayCommand] private Task Run() => _svc!.SetIntentAsync(AutomationIntent.Running);
    [RelayCommand] private Task Pause() => _svc!.SetIntentAsync(AutomationIntent.Paused);
    [RelayCommand] private Task Stop() => _svc!.SetIntentAsync(AutomationIntent.Stopped);

    // ------------------------------------------------------------------ overview cards
    public string WealthValue => Money(S.Player?.Value.Money);
    public string WealthFresh => Fresh(S.Player);
    public IBrush WealthBrush => FreshBrush(S.Player);
    public string IncomeValue => S.IncomePerSec is { } i ? Money(i) + "/s" : "—";
    public string IncomeNote => S.IncomePerSec is null ? (S.Phase == AutomationPhase.Running ? "measuring (observed hacks, 60 s window)" : "unavailable while automation is not running")
        : $"observed from hack results, {S.IncomeWindowSec:0} s window · total {Money(S.HackedTotal)}";
    public string HackingValue => S.Player?.Value.Hacking.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string HackingFresh => Fresh(S.Player);
    public string RamValue => S.Resources is { } r ? Gb(r.FreeForAutomation) : "—";
    public string RamNote => S.Resources is { } r ? $"free for automation · {Gb(r.TotalRam)} rooted total · {r.EligibleHosts} eligible host(s)" : "available after network discovery";
    public string UptimeValue => S.Runtime is { } rt ? Duration(DateTimeOffset.UtcNow - rt.AuthenticatedAt) : "—";
    public string UptimeNote => S.Runtime is null ? "runtime session not active" : "current authenticated runtime session";

    private static string Duration(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m {t.Seconds:00}s";

    // RAM utilisation (reconciles to total rooted RAM).
    private double Total => S.Resources?.TotalRam ?? 0;
    public string RamTotalText => S.Resources is { } r ? $"{Gb(r.TotalRam)} total on {r.RootedHosts} rooted host(s)" : "No network data yet.";
    public double SynthShare => Total <= 0 ? 0 : Math.Clamp(S.Resources!.SynthNodeRam / Total, 0, 1);
    public double UnrelatedShare => Total <= 0 ? 0 : Math.Clamp(S.Resources!.UnrelatedRam / Total, 0, 1);
    public double FreeShare => Total <= 0 ? 0 : Math.Clamp(1 - SynthShare - UnrelatedShare, 0, 1);
    public string SynthRamText => S.Resources is { } r ? $"SynthNode {Gb(r.SynthNodeRam)} (kernel, workers, probes)" : "SynthNode —";
    public string UnrelatedRamText => S.Resources is { } r ? $"Other scripts {Gb(r.UnrelatedRam)} (not managed by SynthNode)" : "Other scripts —";
    public string FreeRamText => S.Resources is { } r ? $"Free/unused {Gb(Math.Max(0, r.TotalRam - r.SynthNodeRam - r.UnrelatedRam))} · {Gb(r.FreeForAutomation)} usable after headroom" : "Free —";
    public string WorkersText => S.Resources is { } r ? $"{r.ActiveWorkerThreads} worker thread(s) in {S.Jobs.Count} job(s)" : "No active workers";

    // Strategy.
    public string StrategyObjective => S.Strategy?.Objective ?? (S.Phase == AutomationPhase.Running ? "Planning…" : "No objective — automation is not running");
    public string StrategyNext => S.Strategy?.NextAction ?? "—";
    public string StrategyReason => S.Strategy?.Reason ?? "—";
    public string StrategyConstraints => S.Strategy is { Constraints.Count: > 0 } st ? string.Join("\n", st.Constraints.Select(c => "• " + c)) : "No blocking constraints.";
    public string PhaseDetail => S.PhaseDetail;

    // Lists.
    public IReadOnlyList<ActivityRow> RecentActivity => Activity(8);
    public IReadOnlyList<ActivityRow> AllActivity => Activity(200);
    private IReadOnlyList<ActivityRow> Activity(int n) => S.Activity.Take(n).Select(a => new ActivityRow(a.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
        a.Severity, a.Category, a.Message, a.Severity switch { "error" => Err, "warning" => Warn, _ => Inactive })).ToList();

    public IReadOnlyList<CapabilityRow> Capabilities => S.Capabilities.Select(c => new CapabilityRow(c.Name, c.Category, c.Status switch
    {
        CapabilityStatus.MissingPrerequisite => "Locked",
        CapabilityStatus.ResourceConstrained => "Needs RAM",
        var x => x.ToString(),
    }, c.Detail, c.Status switch
    {
        CapabilityStatus.Active => Healthy,
        CapabilityStatus.Unlocked or CapabilityStatus.Supported => Accent,
        CapabilityStatus.ResourceConstrained => Warn,
        CapabilityStatus.Disabled => Suspended,
        _ => Inactive,
    })).ToList();
    public IReadOnlyList<CapabilityRow> ModuleCapabilities => Capabilities.Where(c => c.Category is "Hacking" or "Runtime" or "Network").ToList();

    public IReadOnlyList<HostRow> Hosts
    {
        get
        {
            var net = S.Network?.Value;
            if (net is null) return [];
            var caps = S.Hosts.ToDictionary(h => h.Host);
            return net.Hosts.OrderByDescending(h => h.Rooted).ThenByDescending(h => h.MaxRam).ThenBy(h => h.Hostname, StringComparer.Ordinal).Select(h =>
            {
                caps.TryGetValue(h.Hostname, out var c);
                var state = c?.Eligibility.ToString() ?? "—";
                return new HostRow(h.Hostname, h.Rooted ? "yes" : "no", Gb(h.MaxRam), Gb(h.UsedRam), c is null ? "—" : Gb(c.Free), c is null ? "—" : Gb(c.UnrelatedAtSnapshot),
                    h.MaxMoney > 0 ? $"{Money(h.Money)} / {Money(h.MaxMoney)}" : "—", $"{h.Security:0.##} / {h.MinSecurity:0.##}", h.RequiredHackingLevel.ToString(CultureInfo.InvariantCulture),
                    h.PortsRequired.ToString(CultureInfo.InvariantCulture), c?.Reason ?? state,
                    c?.Eligibility == HostEligibility.Eligible ? Healthy : h.Rooted ? Warn : Inactive);
            }).ToList();
        }
    }
    public string NetworkSummary => S.Network is { } n ? $"{n.Value.Hosts.Count} reachable host(s) · {n.Value.Hosts.Count(h => h.Rooted)} rooted · observed {Age(n.At)} ({Fresh(S.Network)})" : "No network data yet. It is collected by a temporary in-game probe once the runtime is authenticated.";

    public IReadOnlyList<JobRow> Jobs => S.Jobs.OrderBy(j => j.Host, StringComparer.Ordinal).Select(j => new JobRow(j.Script, j.Host, j.Threads.ToString(CultureInfo.InvariantCulture), j.Target ?? "—",
        $"{Math.Max(0, (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - j.LaunchedAt) / 1000):0} s")).ToList();

    // ------------------------------------------------------------------ connections page
    public string RemoteApiDetail => S.RemoteApiConnected
        ? $"Connected since {S.RemoteApiSince?.ToLocalTime():HH:mm:ss}. Environment: {S.RemoteApiEnvironment}. Used for deployment, verification and RAM measurement only."
        : $"Waiting for Bitburner. In the game open Options › Remote API, set hostname 127.0.0.1 and port {S.RemoteApiPort}, then press Connect. Set 'Reconnection delay' there to 5 so the game reconnects by itself after SynthNode restarts.";
    public string RemoteApiPortText => S.RemoteApiPort.ToString(CultureInfo.InvariantCulture);
    public string RuntimeDetail => S.Runtime is { } rt
        ? $"Game {rt.GameSystemId} · Bitburner {rt.GameVersion} ({rt.GamePlatform}) · runtime {rt.RuntimeVersion} · instance {rt.InstanceId[..8]} · key id {rt.KeyId} · kernel RAM {(rt.KernelRam is { } k ? Gb(k) : "—")}"
        : S.PendingPairing is { } p ? $"Runtime {p.GameSystemId} is waiting for pairing (key id {p.KeyId}). Enter the code it printed in the Terminal."
        : S.RuntimeStateDetail is { } d ? $"Last connection ended: {d}." : "Start the runtime in the Bitburner Terminal: run synthnode/kernel.js";
    public string GameInstallText => S.Runtime?.GameInstallId ?? S.LastRuntime?.GameInstallId ?? "—";
    public string DesktopInstallText => S.Desktop.InstallId;
    public string PairingText => S.ActivePairing is { } ap ? $"Paired with {ap.GameSystemId} (key id {ap.KeyId}) since {ap.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}; last authenticated {(ap.LastAuthenticatedAt is { } la ? la.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "never")}." : "No active pairing.";
    public bool PairingPending => S.PendingPairing is not null;
    public string PendingText => S.PendingPairing is { } p ? $"{p.GameSystemId} · key id {p.KeyId} · {(p.Reason == "key_changed" ? "presents a NEW key" : "not paired yet")}" : "";
    public string InstallationText => S.Installation?.Summary ?? (S.RemoteApiConnected ? "Inspecting…" : "Connect the Remote API to inspect the game installation.");
    public string InstallationStatus => S.Installation?.Status.ToString() ?? "Unknown";
    public bool InstallNeeded => S.Installation is { Status: not Application.Deployment.InstallationStatus.Current };
    public string DeployButtonText => S.Installation?.Status switch
    {
        Application.Deployment.InstallationStatus.NotInstalled => "Install runtime",
        Application.Deployment.InstallationStatus.UpdateAvailable => "Update runtime",
        Application.Deployment.InstallationStatus.NeedsRepair => "Repair runtime",
        Application.Deployment.InstallationStatus.Conflict => "Install (conflicts found)",
        _ => "Verify and redeploy",
    };
    public string ConflictText => S.Installation is { } i && i.Files.Any(f => f.State is FileState.Foreign or FileState.Modified)
        ? "Files needing confirmation:\n" + string.Join("\n", i.Files.Where(f => f.State is FileState.Foreign or FileState.Modified).Select(f => $"• {f.Path} — {(f.State == FileState.Foreign ? "not created by SynthNode" : "modified after deployment")}"))
        : "";
    public bool HasConflicts => ConflictText.Length > 0;
    public string DeploymentText => S.LastDeployment is { } d ? d.Summary + (d.Failed.Count > 0 ? "\n" + string.Join("\n", d.Failed.Select(f => "• " + f)) : "") : "";
    public IReadOnlyList<RamRow> RamRows => S.RamMeasurements.Select(r => new RamRow(r.Path, Gb(r.Measured), r.Expected is { } e ? Gb(e) : "—", r.Matches ? "matches" : "differs", r.Matches ? Healthy : Warn)).ToList();
    public string KernelFitText => S.RamMeasurements.FirstOrDefault(r => r.Path == "synthnode/kernel.js") is { } k
        ? $"Kernel {Gb(k.Measured)} (game-measured). On a fresh 8 GB home this leaves {Gb(8 - k.Measured)} for temporary probes and agents (largest home probe 3.00 GB)."
        : "Native RAM is measured by the game during deployment.";
    public string ShutdownText => S.LastShutdown is { } sd
        ? $"Last connection loss ({sd.Reason}): detected after {sd.SilenceMs / 1000:0.0} s of silence; fail-closed shutdown took {sd.ShutdownMs:0} ms; {sd.Killed} job(s) terminated, {sd.AlreadyEnded} already ended."
        : "No connection loss reported by the current runtime.";
    public string StartCommand => "run synthnode/kernel.js";

    [RelayCommand]
    private async Task Inspect()
    {
        await Guard(async () => Feedback = (await _svc!.InspectInstallationAsync()).Summary);
    }

    [RelayCommand]
    private async Task Deploy()
    {
        await Guard(async () =>
        {
            var r = await _svc!.DeployAsync(new DeployOptions(ReplaceModified, ReplaceForeign));
            Feedback = r.Summary;
            ReplaceForeign = false;
            ReplaceModified = false;
        });
    }

    [RelayCommand]
    private async Task Remove()
    {
        await Guard(async () => Feedback = (await _svc!.RemoveRuntimeAsync(false, false)).Summary);
    }

    [RelayCommand]
    private async Task Pair()
    {
        await Guard(async () =>
        {
            var r = await _svc!.EnterPairingCodeAsync(PairingCodeInput);
            Feedback = r.Message;
            if (r.Success) PairingCodeInput = "";
        });
    }

    [RelayCommand]
    private async Task Revoke()
    {
        await Guard(async () => Feedback = await _svc!.RevokePairingAsync());
    }

    [RelayCommand]
    private async Task SaveDesktopId()
    {
        await Guard(async () =>
        {
            var (ok, error) = await _svc!.SetDesktopSystemIdAsync(DesktopIdInput);
            Feedback = ok ? "Desktop system ID saved. It is a display name, not a credential." : error ?? "Invalid system ID.";
        });
    }

    [RelayCommand]
    private void GenerateDesktopId() => DesktopIdInput = Application.Runtime.DesktopIdentity.Generate();

    [RelayCommand]
    private async Task SaveGameId()
    {
        await Guard(async () => Feedback = (await _svc!.SetGameSystemIdAsync(GameIdInput)).Message);
    }

    [RelayCommand]
    private async Task SaveHeadroom()
    {
        if (double.TryParse(HeadroomInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var h))
            Feedback = (await _svc!.SetHomeHeadroomAsync(h)).Message;
        else Feedback = "Enter a number of GB between 0 and 1024.";
    }

    private async Task Guard(Func<Task> action)
    {
        if (_svc is null) return;
        Busy = true;
        try { await action(); }
        catch (Exception e) { Feedback = e.Message; }
        finally { Busy = false; }
    }

    // ------------------------------------------------------------------ onboarding
    [ObservableProperty] private int _wizardStep;
    partial void OnWizardStepChanged(int value) => RaiseAll();

    private static readonly string[] StepTitles =
    [
        "Welcome", "Desktop system ID", "Connect the Remote API", "Install the runtime", "Start the runtime", "Pair", "Discover capabilities",
    ];

    public IReadOnlyList<OnboardingStep> WizardSteps => StepTitles.Select((t, i) => new OnboardingStep(i + 1, t, i < WizardStep || StepComplete(i), i == WizardStep)).ToList();
    public bool W0 => WizardStep == 0;
    public bool W1 => WizardStep == 1;
    public bool W2 => WizardStep == 2;
    public bool W3 => WizardStep == 3;
    public bool W4 => WizardStep == 4;
    public bool W5 => WizardStep == 5;
    public bool W6 => WizardStep == 6;
    public bool CanGoNext => StepComplete(WizardStep);
    public bool CanGoBack => WizardStep > 0;
    public string NextText => WizardStep == StepTitles.Length - 1 ? "Open dashboard" : "Continue";

    private bool StepComplete(int i) => _svc is not null && i switch
    {
        0 => true,
        1 => S.DesktopIdentityConfigured,
        2 => S.RemoteApiConnected,
        3 => S.Installation?.Status == Application.Deployment.InstallationStatus.Current,
        4 => S.PendingPairing is not null || S.Runtime is not null,
        5 => S.Runtime is not null,
        6 => S.Runtime is not null && S.Network is not null && S.Game is not null,
        _ => false,
    };

    public string RuntimeWaitText => S.Runtime is not null ? $"Runtime {S.Runtime.GameSystemId} is connected and authenticated."
        : S.PendingPairing is { } p ? $"Detected runtime {p.GameSystemId} (Bitburner {p.GameVersion ?? "?"}, {p.Platform ?? "?"}). It printed a pairing code in the Terminal. Continue to pair."
        : "Waiting for the runtime to connect…";
    public string DiscoveryText => S.Game is null || S.Network is null ? "Discovering game capabilities with temporary probes…"
        : $"BitNode {(S.Game.Value.Reset.IsKnown ? S.Game.Value.Reset.CurrentNode.ToString(CultureInfo.InvariantCulture) : "?")} · hacking level {S.Game.Value.Player.Hacking} · {Money(S.Game.Value.Player.Money)} · " +
          $"{S.Network.Value.Hosts.Count} reachable host(s), {S.Network.Value.Hosts.Count(h => h.Rooted)} rooted · programs: {string.Join(", ", S.Game.Value.Programs.OrderBy(x => x, StringComparer.Ordinal))}";

    [RelayCommand]
    private async Task Next()
    {
        if (WizardStep == 1 && !S.DesktopIdentityConfigured) await SaveDesktopId();
        if (!CanGoNext) return;
        if (WizardStep >= StepTitles.Length - 1)
        {
            _svc!.OnboardingComplete = true;
            ShowOnboarding = false;
            Page = "Overview";
            return;
        }
        WizardStep++;
    }

    [RelayCommand] private void Back() { if (WizardStep > 0) WizardStep--; }

    [RelayCommand]
    private void ReopenOnboarding()
    {
        WizardStep = 0;
        ShowOnboarding = true;
    }

    [RelayCommand] private void SkipOnboarding() { _svc!.OnboardingComplete = true; ShowOnboarding = false; }
}
