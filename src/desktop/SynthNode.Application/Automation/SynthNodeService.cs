using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using SynthNode.Application.Deployment;
using SynthNode.Application.Hosting;
using SynthNode.Application.Persistence;
using SynthNode.Application.RemoteApi;
using SynthNode.Application.Runtime;
using SynthNode.Application.Security;
using SynthNode.Core;
using SynthNode.Core.Strategy;
using SynthNode.Protocol;

namespace SynthNode.Application.Automation;

public sealed record ServiceOptions
{
    public EndpointOptions Endpoints { get; init; } = new();
    public int ResultPort { get; init; } = 7601;
    public int StatusPort { get; init; } = 7602;
    public TimeSpan Tick { get; init; } = TimeSpan.FromMilliseconds(250);
    public TimeSpan NetworkProbeInterval { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan NetworkProbeIdleInterval { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan StateProbeInterval { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan PlanInterval { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// The desktop application's single composition root and automation controller. All state changes
/// run on one serial work loop; the UI reads immutable <see cref="AppSnapshot"/>s and issues commands.
/// The desktop decides strategy and authorises plans; the runtime validates and executes them; the
/// game remains authoritative for state and admission.
/// </summary>
public sealed partial class SynthNodeService : IAsyncDisposable
{
    private readonly ServiceOptions _options;
    private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly List<ActivityEntry> _activity = [];
    private readonly ResourceLedger _ledger = new();
    private readonly HackingPlanner _planner = new();
    private readonly Dictionary<string, JobView> _jobs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _allocationByStep = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TargetAnalysis> _analysis = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _hostDeploy = new(StringComparer.Ordinal); // host -> "deployed" | "failed: …" | "deploying"
    private readonly Queue<(DateTimeOffset At, double Value)> _hackIncome = new();
    private readonly Dictionary<string, double> _scriptRam = new(StringComparer.Ordinal);
    private Task? _loop;
    private LoopbackServer? _server;

    // Session state (owned by the work loop).
    private RuntimeSession? _session;
    private RuntimeView? _runtime, _lastRuntime;
    private RuntimeLinkState _runtimeState = RuntimeLinkState.NotConnected;
    private string? _runtimeDetail;
    private bool _reconciled;
    private AutomationPhase _phase = AutomationPhase.Offline;
    private string _phaseDetail = "Waiting for the game.";
    private StrategyExplanation? _strategy;
    private Observed<GameState>? _game;
    private Observed<NetworkSnapshot>? _network;
    private ShutdownReport? _lastShutdown;
    private InstallationReport? _installation;
    private DeploymentResult? _lastDeployment;
    private IReadOnlyList<RamMeasurement> _ram = [];
    private DateTimeOffset _nextNetworkProbe, _nextStateProbe, _nextPlan, _nextStat;
    private string? _networkProbeJob, _stateProbeJob, _resetProbeJob, _targetProbeJob, _rootJob;
    private ResetState _reset = ResetState.Unknown;
    private DateTimeOffset _nextResetProbe;
    private bool _deploying;
    private double _hackedTotal;
    private AppSnapshot _snapshot;

    public SynthNodeService(AppPaths paths, ServiceOptions? options = null, ICredentialStore? credentials = null)
    {
        _options = options ?? new ServiceOptions();
        Paths = paths;
        Db = new Database(paths.Database);
        Credentials = credentials ?? CredentialStores.CreateDefault(paths.Credentials);
        Identity = new DesktopIdentity(Db);
        Catalog = ArtifactCatalog.LoadEmbedded();
        RemoteApi = new RemoteApiHub();
        Pairing = new PairingService(Db, Credentials, Identity);
        Runtime = new RuntimeHub(Pairing);
        Deployment = new DeploymentService(RemoteApi, Catalog, Db, ConfigJson);
        foreach (var f in Catalog.Files.Where(f => f.ScriptId is not null && f.ExpectedRam is not null)) _scriptRam[f.ScriptId!] = f.ExpectedRam!.Value;
        _ledger.IsDeployed = h => h == "home" || _hostDeploy.GetValueOrDefault(h) == "deployed";
        _ledger.FileRam = Catalog.Files.Where(f => f.ExpectedRam is not null).ToDictionary(f => f.Path, f => f.ExpectedRam!.Value, StringComparer.Ordinal);
        Intent = Enum.TryParse<AutomationIntent>(Db.GetSetting("automation.intent"), out var i) ? i : AutomationIntent.Stopped;
        foreach (var a in Db.RecentActivity(200).Reverse()) _activity.Add(new ActivityEntry(a.At, a.Severity, a.Category, a.Message));
        if (double.TryParse(Db.GetSetting("resources.homeHeadroom"), NumberStyles.Float, CultureInfo.InvariantCulture, out var headroom) && headroom is >= 0 and <= 1024)
            _ledger.HomeHeadroom = headroom;
        // Show the strategy of the last paired game until a runtime connects (it is labelled as such).
        if (Db.AllPairings().FirstOrDefault(p => p.Status == "active") is { } last) LoadStrategy(last.GameInstallId, last.GameSystemId);

        RemoteApi.Changed += () => Post(OnRemoteApiChangedAsync);
        Pairing.Changed += () => Post(() => Task.CompletedTask);
        Pairing.Activity += (s, c, m) => Post(() => { Log(s, c, m); return Task.CompletedTask; });
        Runtime.Authenticated += s => Post(() => OnAuthenticatedAsync(s));
        Runtime.Lost += (s, why) => Post(() => OnLostAsync(s, why));
        Runtime.JobReceived += (s, j) => Post(() => OnJobAsync(s, j));
        Runtime.StateReceived += (s, st) => Post(() => { if (s == _session && _runtime is not null) _runtime = _runtime with { KernelRam = st.KernelRam }; return Task.CompletedTask; });
        Runtime.Notice += m => Post(() => { Log("warning", "runtime", m); return Task.CompletedTask; });
        _snapshot = BuildSnapshot();
    }

    public AppPaths Paths { get; }
    public Database Db { get; }
    public ICredentialStore Credentials { get; }
    public DesktopIdentity Identity { get; }
    public ArtifactCatalog Catalog { get; }
    public RemoteApiHub RemoteApi { get; }
    public PairingService Pairing { get; }
    public RuntimeHub Runtime { get; }
    public DeploymentService Deployment { get; }
    public ResourceLedger Ledger => _ledger;
    public AutomationIntent Intent { get; private set; }
    public ServiceOptions Options => _options;

    /// <summary>Latest UI snapshot (thread-safe; replaced atomically).</summary>
    public AppSnapshot Snapshot => Volatile.Read(ref _snapshot);

    public event Action<AppSnapshot>? SnapshotChanged;

    public bool PanelEnabled
    {
        get => Db.GetSetting("panel.enabled") == "true";
        set => Post(async () =>
        {
            Db.SetSetting("panel.enabled", value ? "true" : "false");
            if (_session?.IsAuthenticated == true && _reconciled) await SetPanelAsync(value).ConfigureAwait(false);
        });
    }

    public bool ResumeAfterReconnect
    {
        get => Db.GetSetting("automation.resume") != "false";
        set => Db.SetSetting("automation.resume", value ? "true" : "false");
    }

    /// <summary>Which releases a manual update check offers. Pre-releases by default while every release is one.</summary>
    public Updates.UpdateChannel UpdateChannel
    {
        get => Db.GetSetting("updates.channel") == "stable" ? Updates.UpdateChannel.Stable : Updates.UpdateChannel.Prerelease;
        set => Db.SetSetting("updates.channel", value == Updates.UpdateChannel.Stable ? "stable" : "prerelease");
    }

    /// <summary>Adds an entry to the activity history from outside the automation loop (for example the updater).</summary>
    public void RecordActivity(string severity, string category, string message) =>
        Post(() => { Log(severity, category, message); return Task.CompletedTask; });

    public bool OnboardingComplete
    {
        get => Db.GetSetting("onboarding.complete") == "true";
        set => Db.SetSetting("onboarding.complete", value ? "true" : "false");
    }

    // ===================================================================== lifecycle
    public async Task StartAsync(CancellationToken ct = default)
    {
        _server = await LoopbackServer.StartAsync(_options.Endpoints, RemoteApi.HandleSocketAsync, Runtime.HandleSocketAsync,
            m => Post(() => { Log("warning", "security", m); return Task.CompletedTask; }), ct).ConfigureAwait(false);
        _loop = Task.Run(LoopAsync);
        Log("info", "system", $"SynthNode Desktop started. Listening on 127.0.0.1:{_options.Endpoints.RemoteApiPort} (Remote API) and 127.0.0.1:{_options.Endpoints.RuntimePort} (runtime).");
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _work.Writer.TryComplete();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { } }
        if (_server is not null) await _server.DisposeAsync().ConfigureAwait(false);
        // The loop has ended, so the engine is no longer shared. Closing the desktop ends the runtime session
        // (the runtime stops SynthNode work); record that in the decision history.
        if (_session is not null && _engine is not null)
        {
            _engine.OnDisconnected(DateTimeOffset.UtcNow, desktopClosing: true);
            PersistStrategy();
        }
        Db.Dispose();
    }

    private void Post(Func<Task> work) => _work.Writer.TryWrite(work);

    /// <summary>Run work on the loop and wait for its result.</summary>
    public Task<T> InvokeAsync<T>(Func<Task<T>> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () =>
        {
            try { tcs.TrySetResult(await work().ConfigureAwait(false)); }
            catch (Exception e) { tcs.TrySetException(e); }
        });
        return tcs.Task;
    }

    private async Task LoopAsync()
    {
        var ct = _stop.Token;
        var nextTick = DateTimeOffset.UtcNow;
        while (!ct.IsCancellationRequested)
        {
            var wait = nextTick - DateTimeOffset.UtcNow;
            if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(wait);
            try
            {
                if (await _work.Reader.WaitToReadAsync(timeout.Token).ConfigureAwait(false))
                    while (_work.Reader.TryRead(out var item))
                    {
                        try { await item().ConfigureAwait(false); }
                        catch (Exception e) { Log("error", "system", $"Internal error: {e.GetType().Name}: {e.Message}"); }
                    }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (OperationCanceledException) { break; }
            if (DateTimeOffset.UtcNow >= nextTick)
            {
                nextTick = DateTimeOffset.UtcNow + _options.Tick;
                try { await TickAsync().ConfigureAwait(false); }
                catch (Exception e) { Log("error", "automation", $"Automation tick failed: {e.GetType().Name}: {e.Message}"); }
            }
            Publish();
        }
    }

    // ===================================================================== activity
    private void Log(string severity, string category, string message)
    {
        var e = new ActivityEntry(DateTimeOffset.UtcNow, severity, category, message);
        _activity.Add(e);
        if (_activity.Count > 500) _activity.RemoveRange(0, _activity.Count - 500);
        try { Db.AddActivity(e.At, severity, category, message); } catch (Exception) { /* activity must never break automation */ }
    }

    // ===================================================================== snapshot
    private void Publish()
    {
        var s = BuildSnapshot();
        Volatile.Write(ref _snapshot, s);
        SnapshotChanged?.Invoke(s);
    }

    /// <summary>Observed hacking income over the last 60 s; null until 5 s of observations exist.</summary>
    private double? IncomeRate()
    {
        if (_hackIncome.Count == 0 && _phase != AutomationPhase.Running) return null;
        var since = _hackIncome.Count > 0 ? _hackIncome.Peek().At : DateTimeOffset.UtcNow;
        var window = Math.Min(60, Math.Max(0, (DateTimeOffset.UtcNow - since).TotalSeconds));
        return window >= 5 ? _hackIncome.Sum(h => h.Value) / 60.0 : null;
    }

    private CapabilityFacts CapabilityFactsNow()
    {
        var resources = _network is null ? null : _ledger.Summary(_runtime?.KernelRam ?? 0);
        var workerThreads = _jobs.Values.Where(j => Scripts.IsWorker(j.Script)).Sum(j => j.Threads);
        var homeCap = _network is null ? null : _ledger.Capacity("home", _runtime?.KernelRam ?? 0);
        return new CapabilityFacts
        {
            RemoteApiConnected = RemoteApi.IsConnected,
            GameVersion = _runtime?.GameVersion,
            SupportedGameVersions = Catalog.SupportedGameVersions.ToHashSet(),
            RuntimeDeployed = _installation is { Status: InstallationStatus.Current or InstallationStatus.UpdateAvailable } || _runtime is not null,
            RuntimeAuthenticated = _session?.IsAuthenticated == true,
            Game = _game?.Value,
            Network = _network?.Value,
            Resources = resources,
            HomeFreeRam = homeCap is null ? 0 : Math.Max(0, homeCap.MaxRam - (homeCap.UsedAtSnapshot - homeCap.EndedSinceSnapshot) - homeCap.AllocatedSinceSnapshot - homeCap.Reserved),
            AutomationRunning = _phase == AutomationPhase.Running,
            ActiveWorkers = workerThreads,
            PanelEnabled = PanelEnabled,
            PanelRunning = _session?.IsAuthenticated == true && (_panelShown || (_session.LastState?.PanelPid ?? 0) > 0),
        };
    }

    private AppSnapshot BuildSnapshot()
    {
        var resources = _network is null ? null : _ledger.Summary(_runtime?.KernelRam ?? 0);
        var income = IncomeRate();
        var window = _hackIncome.Count > 0 || _phase == AutomationPhase.Running ? 60 : 0;
        var pending = Pairing.Pending;
        var facts = CapabilityFactsNow();
        var activePairing = _runtime is not null ? Db.ActivePairing(_runtime.GameInstallId) : _lastRuntime is not null ? Db.ActivePairing(_lastRuntime.GameInstallId) : Db.AllPairings().FirstOrDefault(p => p.Status == "active");
        return new AppSnapshot
        {
            Desktop = Identity.Info,
            DesktopIdentityConfigured = Identity.IsConfigured,
            OnboardingComplete = OnboardingComplete,
            RemoteApiConnected = RemoteApi.IsConnected,
            RemoteApiEnvironment = RemoteApi.IsConnected ? RemoteApi.Environment : "",
            RemoteApiSince = RemoteApi.IsConnected ? RemoteApi.ConnectedAt : RemoteApi.DisconnectedAt,
            RemoteApiPort = _options.Endpoints.RemoteApiPort,
            RuntimePort = _options.Endpoints.RuntimePort,
            RuntimeState = _session?.IsAuthenticated == true ? RuntimeLinkState.Authenticated : pending is not null ? RuntimeLinkState.WaitingForPairing : _runtimeState,
            Runtime = _session?.IsAuthenticated == true && _runtime is not null ? _runtime with { LatencyMs = _session.LatencyMs } : null,
            LastRuntime = _lastRuntime,
            RuntimeStateDetail = _runtimeDetail,
            PendingPairing = pending,
            ActivePairing = activePairing,
            Installation = _installation,
            LastDeployment = _lastDeployment,
            RamMeasurements = _ram,
            Intent = Intent,
            Phase = _phase,
            PhaseDetail = _phaseDetail,
            Strategy = _strategy,
            Player = _game is null ? null : new Observed<PlayerState>(_game.Value.Player, _game.At),
            Game = _game,
            Network = _network,
            IncomePerSec = income,
            IncomeWindowSec = window,
            HackedTotal = _hackedTotal,
            Resources = resources,
            Hosts = _network is null ? [] : _ledger.AllCapacities(_runtime?.KernelRam ?? 0),
            Jobs = _jobs.Values.ToList(),
            Capabilities = CapabilityRegistry.Evaluate(facts),
            Activity = _activity.TakeLast(200).Reverse().ToList(),
            LastShutdown = _lastShutdown,
            HostDeployState = new Dictionary<string, string>(_hostDeploy),
            PanelEnabled = facts.PanelEnabled,
            ResumeAfterReconnect = ResumeAfterReconnect,
            CredentialStore = Credentials.Description,
            DataDirectory = Paths.Root,
            Strategic = _engine?.Current,
            StrategyConfig = _engine?.Config,
            StrategyGameName = _engine is null ? null : _engineGameName,
            StrategyGameConnected = _engine is not null && _runtime?.GameInstallId == _engine.GameInstallId && _session?.IsAuthenticated == true,
            Decisions = _decisions.Take(100).ToList(),
            ExperiencePerSec = ExperienceRate(),
            HomeHeadroom = _ledger.HomeHeadroom,
        };
    }

    private string ConfigJson() => new JsonObject
    {
        ["owner"] = "synthnode",
        ["format"] = 1,
        ["url"] = $"ws://127.0.0.1:{_options.Endpoints.RuntimePort}/runtime",
        ["resultPort"] = _options.ResultPort,
        ["statusPort"] = _options.StatusPort,
        ["desktopSystemId"] = Identity.SystemId,
    }.ToJsonString();

    // ===================================================================== UI commands
    public Task<(bool Ok, string? Error)> SetDesktopSystemIdAsync(string value) => InvokeAsync(() =>
    {
        var ok = Identity.TrySetSystemId(value, out var error);
        if (ok) Log("info", "identity", $"Desktop system ID set to {Identity.SystemId}.");
        return Task.FromResult((ok, error));
    });

    public Task<PairingAttemptResult> EnterPairingCodeAsync(string code) => InvokeAsync(() => Task.FromResult(Pairing.EnterCode(code)));

    public Task<InstallationReport> InspectInstallationAsync() => InvokeAsync(async () =>
    {
        _installation = await Deployment.InspectAsync("home").ConfigureAwait(false);
        Log("info", "deployment", _installation.Summary);
        return _installation;
    });

    public Task<DeploymentResult> DeployAsync(DeployOptions options) => InvokeAsync(async () =>
    {
        Log("info", "deployment", "Deploying the SynthNode runtime to home through the Remote API…");
        var r = await Deployment.DeployAsync("home", options).ConfigureAwait(false);
        _lastDeployment = r;
        if (r.Ram.Count > 0) _ram = r.Ram;
        foreach (var m in r.Ram)
        {
            var id = Catalog.Find(m.Path)?.ScriptId;
            if (id is not null) _scriptRam[id] = m.Measured;
        }
        if (r.Ram.Count > 0)
        {
            var fileRam = new Dictionary<string, double>(_ledger.FileRam, StringComparer.Ordinal);
            foreach (var m in r.Ram) fileRam[m.Path] = m.Measured;
            _ledger.FileRam = fileRam;
        }
        Log(r.Success ? "info" : "error", "deployment", r.Summary);
        foreach (var m in r.Ram.Where(m => !m.Matches))
            Log("warning", "deployment", $"{m.Path}: game measured {m.Measured:0.00} GB, expected {m.Expected:0.00} GB. The measured value is used.");
        _installation = await Deployment.InspectAsync("home").ConfigureAwait(false);
        return r;
    });

    public Task<RemovalResult> RemoveRuntimeAsync(bool includeModified, bool includePairingData) => InvokeAsync(async () =>
    {
        var r = await Deployment.RemoveAsync("home", includeModified, includePairingData).ConfigureAwait(false);
        Log(r.Failed.Count == 0 ? "info" : "warning", "deployment", r.Summary);
        _installation = await Deployment.InspectAsync("home").ConfigureAwait(false);
        return r;
    });

    public Task SetIntentAsync(AutomationIntent intent) => InvokeAsync(async () =>
    {
        Intent = intent;
        Db.SetSetting("automation.intent", intent.ToString());
        Log("info", "automation", $"{intent switch { AutomationIntent.Running => "Run", AutomationIntent.Paused => "Pause", _ => "Stop" }} requested.");
        if (_session?.IsAuthenticated == true && _reconciled) await ApplyIntentAsync().ConfigureAwait(false);
        else if (intent == AutomationIntent.Running) _phaseDetail = "Automation will start once the runtime is connected and reconciled.";
        return true;
    });

    public Task<(bool Ok, string Message)> SetGameSystemIdAsync(string value) => InvokeAsync(async () =>
    {
        if (_session?.IsAuthenticated != true) return (false, "The runtime is not connected.");
        if (!Validate.SystemId(value.Trim())) return (false, "Use 1–32 characters: letters, digits, spaces, '_', '.', '-'.");
        var id = _session.NewId("id");
        var r = await _session.SendCommandAsync(id, new IdentitySetMessage(id, value.Trim())).ConfigureAwait(false);
        if (r.Status != "ok") return (false, r.Error?.Message ?? "rejected");
        _runtime = _runtime! with { GameSystemId = value.Trim() };
        Log("info", "identity", $"Game system ID set to {value.Trim()} (pairing unchanged).");
        return (true, "Updated.");
    });

    /// <summary>Revoke the active pairing; if the runtime is connected it first rotates its key so the old key is dead on both sides.</summary>
    public Task<string> RevokePairingAsync() => InvokeAsync(async () =>
    {
        var gameId = _runtime?.GameInstallId ?? _lastRuntime?.GameInstallId ?? Db.AllPairings().FirstOrDefault(p => p.Status == "active")?.GameInstallId;
        if (gameId is null) return "There is no active pairing.";
        if (_session?.IsAuthenticated == true)
        {
            var id = _session.NewId("rot");
            try { await _session.SendCommandAsync(id, new PairingRotateMessage(id)).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or TimeoutException) { }
        }
        else if (RemoteApi.IsConnected)
        {
            try { await RemoteApi.Require().DeleteFileAsync("home", ArtifactCatalog.CredentialFile).ConfigureAwait(false); }
            catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException) { }
        }
        Pairing.Revoke(gameId);
        return "Pairing revoked. Start the runtime again (or look at the Terminal) for a new pairing code.";
    });

    // ===================================================================== events
    private async Task OnRemoteApiChangedAsync()
    {
        if (!RemoteApi.IsConnected)
        {
            Log("warning", "remote-api", "Bitburner Remote API disconnected. Deployment and new hosts are unavailable until it reconnects. The game reconnects by itself only if Options › Remote API › Reconnection delay is above 0; otherwise press Connect there.");
            return;
        }
        Log("info", "remote-api", $"Bitburner Remote API connected ({RemoteApi.Environment}).");
        try
        {
            _installation = await Deployment.InspectAsync("home").ConfigureAwait(false);
            Log("info", "deployment", _installation.Summary);
        }
        catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException or InvalidOperationException)
        {
            Log("warning", "deployment", $"Could not inspect the installation: {e.Message}");
        }
    }

    private async Task OnAuthenticatedAsync(RuntimeSession s)
    {
        var h = s.Hello!;
        var rt = h.Runtime!;
        _session = s;
        _reconciled = false;
        _jobs.Clear();
        _ledger.ReleaseAll();
        _hostDeploy.Clear();
        _networkProbeJob = _stateProbeJob = _resetProbeJob = _targetProbeJob = _rootJob = null;
        // Observations from an earlier session must not decide where reconciliation probes run, nor stand in for
        // them: drop them so the first probes bootstrap on home and planning waits for fresh data.
        _network = null;
        _game = null;
        _analysis.Clear();
        _runtime = new RuntimeView(rt.GameInstallId, Validate.Display(rt.SystemId, 32), rt.InstanceId, Validate.Display(rt.Version, 16),
            Validate.Display(h.Game?.Version, 16), Validate.Display(h.Game?.Platform, 16), OriginPolicy.DescribeEnvironment(s.Origin),
            s.AuthenticatedAt ?? DateTimeOffset.UtcNow, null, null, h.KeyId!);
        _lastRuntime = _runtime;
        _runtimeState = RuntimeLinkState.Authenticated;
        _runtimeDetail = null;
        Pairing.MarkAuthenticated(rt.GameInstallId, _runtime.GameSystemId);
        LoadStrategy(rt.GameInstallId, _runtime.GameSystemId);
        _expSamples.Clear();
        _moduleFailures.Clear();
        _lastHacking = null;
        var previous = Db.Game(rt.GameInstallId);
        Db.UpsertGame(new GameRecord(rt.GameInstallId, _runtime.GameSystemId, _runtime.GameVersion, _runtime.GamePlatform, _runtime.RuntimeVersion, DateTimeOffset.UtcNow, null, null, null));
        var restart = previous is not null && _lastShutdown is null;
        Log("info", "auth", $"Runtime {_runtime.GameSystemId} authenticated (mutual HMAC-SHA256, key id {h.KeyId}); Bitburner {_runtime.GameVersion} ({_runtime.GamePlatform}); instance {rt.InstanceId[..8]}.");
        if (h.LastShutdown is { } sd)
        {
            _lastShutdown = sd;
            Log("warning", "recovery", string.Create(CultureInfo.InvariantCulture,
                $"The runtime stopped automation after a connection loss ({sd.Reason}): silence {sd.SilenceMs / 1000:0.0} s before detection, shutdown took {sd.ShutdownMs:0} ms, {sd.Killed} job(s) terminated, {sd.AlreadyEnded} already ended."));
        }
        if (_runtime.RuntimeVersion != Catalog.RuntimeVersion)
            Log("warning", "deployment", $"The running runtime is {_runtime.RuntimeVersion}; this desktop ships {Catalog.RuntimeVersion}. Update it from Connections, then restart the runtime.");
        if (_runtime.GameVersion is { } gv && !Catalog.SupportedGameVersions.Contains(gv))
            Log("warning", "compatibility", $"Bitburner {gv} has not been tested with this SynthNode version (tested: {string.Join(", ", Catalog.SupportedGameVersions)}).");
        _ = restart;
        await ReconcileAsync(s).ConfigureAwait(false);
    }

    private Task OnLostAsync(RuntimeSession s, string why)
    {
        if (s != _session) return Task.CompletedTask;
        _panelShown = false;
        _session = null;
        _reconciled = false;
        _runtimeState = RuntimeLinkState.Disconnected;
        _runtimeDetail = why;
        _phase = AutomationPhase.Disconnected;
        _phaseDetail = "Runtime disconnected. The runtime stops all SynthNode automation on its side; nothing resumes until it reconnects and state is reconciled.";
        _jobs.Clear();
        _ledger.ReleaseAll();
        _allocationByStep.Clear();
        _networkProbeJob = _stateProbeJob = _resetProbeJob = _targetProbeJob = _rootJob = null;
        Log("warning", "connection", $"Runtime connection lost ({why}). Pending plans were invalidated.");
        _engine?.OnDisconnected(DateTimeOffset.UtcNow);
        EvaluateStrategy();
        return Task.CompletedTask;
    }

    // ===================================================================== reconciliation
    private async Task ReconcileAsync(RuntimeSession s)
    {
        _phase = AutomationPhase.Reconciling;
        _phaseDetail = "Reconciling game state before any automation…";
        Publish();
        try
        {
            // 1. Whatever the kernel still tracks is cancelled: previous plans are never continued.
            var qid = s.NewId("q");
            var q = await s.SendCommandAsync(qid, new QueryMessage(qid)).ConfigureAwait(false);
            if (q.Data is { } d && d.TryGetProperty("jobs", out var jobs) && jobs.GetArrayLength() > 0)
            {
                var ids = jobs.EnumerateArray().Select(j => j.GetProperty("jobId").GetString()!).ToList();
                var cid = s.NewId("c");
                await s.SendCommandAsync(cid, new CancelMessage(cid, ids)).ConfigureAwait(false);
                Log("info", "recovery", $"Cancelled {ids.Count} job(s) the runtime still tracked from before the reconnect.");
            }
            // 2. Fresh observations.
            var state = await ProbeAndWaitAsync(s, Scripts.StateProbe, TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            if (state is not null) ApplyState(state.Value);
            var reset = await ProbeAndWaitAsync(s, Scripts.ResetProbe, TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            if (reset is not null) ApplyReset(reset.Value);
            else _nextResetProbe = DateTimeOffset.UtcNow.AddSeconds(10);
            var net = await ProbeAndWaitAsync(s, Scripts.NetworkProbe, TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            if (net is not null) ApplyNetwork(net.Value);
            if (_network is null || _game is null)
            {
                _phase = AutomationPhase.Stopped;
                _phaseDetail = "Could not observe the game (not enough free RAM on home for a probe?). Automation stays stopped; retrying.";
                Log("warning", "recovery", _phaseDetail);
                _nextNetworkProbe = _nextStateProbe = DateTimeOffset.UtcNow.AddSeconds(5);
                _reconciled = true; // allow periodic probes to retry; planning requires observations
                return;
            }
            // 3. SynthNode processes left by an earlier kernel instance are terminated, never adopted.
            var leftovers = _network.Value.Hosts.SelectMany(h => h.Processes).Where(p => p.IsSynthNodeJob).Select(p => p.Pid).ToList();
            if (leftovers.Count > 0)
            {
                var rid = s.NewId("reap");
                var r = await s.SendCommandAsync(rid, new ReapMessage(rid, leftovers)).ConfigureAwait(false);
                var killed = r.Data?.GetProperty("pids").EnumerateArray().Count(p => p.GetProperty("killed").GetBoolean()) ?? 0;
                Log("info", "recovery", $"Terminated {killed} SynthNode process(es) left from an earlier runtime instance.");
            }
            _reconciled = true;
            if (PanelEnabled) await SetPanelAsync(true).ConfigureAwait(false);
            Log("info", "recovery", "Game state reconciled.");
            if (Intent != AutomationIntent.Stopped && !ResumeAfterReconnect)
            {
                Intent = AutomationIntent.Stopped;
                Db.SetSetting("automation.intent", Intent.ToString());
                Log("info", "automation", "Automation was not resumed automatically (setting).");
            }
            await ApplyIntentAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException)
        {
            Log("warning", "recovery", $"Reconciliation interrupted: {e.Message}");
        }
    }

    private async Task ApplyIntentAsync()
    {
        var s = _session;
        if (s is null || !s.IsAuthenticated) return;
        var action = Intent switch { AutomationIntent.Running => "run", AutomationIntent.Paused => "pause", _ => "stop" };
        var id = s.NewId("ctl");
        var r = await s.SendCommandAsync(id, new ControlMessage(id, action)).ConfigureAwait(false);
        if (r.Status != "ok")
        {
            Log("error", "automation", $"Runtime refused {action}: {r.Error?.Message}");
            return;
        }
        var killed = r.Data is { } d && d.TryGetProperty("killed", out var k) ? k.GetInt32() : 0;
        switch (Intent)
        {
            case AutomationIntent.Running:
                _phase = AutomationPhase.Running;
                _phaseDetail = "Automation running.";
                _nextPlan = DateTimeOffset.UtcNow;
                break;
            case AutomationIntent.Paused:
                _phase = AutomationPhase.Paused;
                _phaseDetail = "Paused: no new operations are started; running workers finish their current operation.";
                break;
            default:
                foreach (var j in _jobs.Keys.ToList()) { _ledger.Release(j); }
                _jobs.Clear();
                _networkProbeJob = _stateProbeJob = _resetProbeJob = _targetProbeJob = _rootJob = null;
                _phase = AutomationPhase.Stopped;
                _phaseDetail = $"Stopped: the runtime terminated {killed} SynthNode job(s). Unrelated scripts were not touched.";
                break;
        }
        Log("info", "automation", _phaseDetail);
    }

    private async Task SetPanelAsync(bool show, bool quiet = false)
    {
        var s = _session;
        if (s is null) return;
        _nextPanelCheck = DateTimeOffset.UtcNow + PanelRetryInterval;
        var id = s.NewId("panel");
        try
        {
            var r = await s.SendCommandAsync(id, new PanelMessage(id, show)).ConfigureAwait(false);
            _panelStartFailed = show && r.Status != "ok";
            _panelShown = show && r.Status == "ok";
            if (r.Status == "ok" || !quiet)
                Log(r.Status == "ok" ? "info" : "warning", "panel", r.Status == "ok" ? (show ? "In-game status panel started." : "In-game status panel closed.") : $"In-game panel: {r.Error?.Message}; SynthNode retries when home has room.");
        }
        catch (Exception e) when (e is IOException or TimeoutException) { }
    }

    private static readonly TimeSpan PanelRetryInterval = TimeSpan.FromSeconds(30);
    private DateTimeOffset _nextPanelCheck;

    private bool _panelStartFailed;
    private bool _panelShown; // last panel command we know succeeded; the periodic state message confirms it

    /// <summary>
    /// The panel is enabled, its last start was refused (usually not enough free RAM on home), and the
    /// latest network snapshot still shows it is not running. A panel the player closed on purpose is not
    /// restarted; it comes back on the next runtime start or when the setting is switched on again.
    /// </summary>
    private bool PanelMissing(DateTimeOffset now)
    {
        if (!PanelEnabled || !_panelStartFailed || now < _nextPanelCheck || _network is null) return false;
        var snap = _network.Value;
        if (snap.At < (_nextPanelCheck - PanelRetryInterval).ToUnixTimeMilliseconds()) return false;
        var home = snap.Find("home");
        return home is not null && !home.Processes.Any(p => p.IsPanel);
    }

    // ===================================================================== probes and plans
    private readonly Dictionary<string, TaskCompletionSource<JsonElement?>> _probeWaiters = new(StringComparer.Ordinal);

    private async Task<JsonElement?> ProbeAndWaitAsync(RuntimeSession s, string script, TimeSpan timeout, string? target = null)
    {
        var jobId = await LaunchProbeAsync(s, script, target).ConfigureAwait(false);
        if (jobId is null) return null;
        var tcs = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _probeWaiters[jobId] = tcs;
        // Process loop work while waiting (job results arrive through the work queue).
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (!tcs.Task.IsCompleted && DateTimeOffset.UtcNow < deadline && s.IsAuthenticated)
        {
            while (_work.Reader.TryRead(out var item))
            {
                try { await item().ConfigureAwait(false); }
                catch (Exception e) { Log("error", "system", $"Internal error: {e.Message}"); }
            }
            if (!tcs.Task.IsCompleted) await Task.Delay(20).ConfigureAwait(false);
        }
        _probeWaiters.Remove(jobId);
        return tcs.Task.IsCompletedSuccessfully ? tcs.Task.Result : null;
    }

    private string? ProbeHost(double ram) =>
        _network is null ? "home" : Allocator.ProbeHost(_ledger.AllCapacities(_runtime?.KernelRam ?? 0), ram);

    private DateTimeOffset _probeWaitLoggedAt;

    private async Task<string?> LaunchProbeAsync(RuntimeSession s, string script, string? target = null, IReadOnlyList<string>? hosts = null)
    {
        var ram = _scriptRam.GetValueOrDefault(script, 3.8);
        var host = ProbeHost(ram);
        if (host is null)
        {
            // Nothing fits right now (probes already running, or the player is using the RAM). Retry on
            // a later tick; never queue launches. Logged at most once a minute.
            if (DateTimeOffset.UtcNow - _probeWaitLoggedAt > TimeSpan.FromMinutes(1))
            {
                _probeWaitLoggedAt = DateTimeOffset.UtcNow;
                Log("info", "probe", $"{script} is waiting for {ram:0.##} GB of free RAM.");
            }
            return null;
        }
        var step = new PlanStep("s1", script, host, 1, target, hosts, 0, 60000);
        var r = await SendPlanAsync(s, [step], ram, "probe").ConfigureAwait(false);
        var first = r.FirstOrDefault();
        if (first is null || !first.Ok)
        {
            if (first is not null) Log("warning", "probe", $"{script} could not start on {host}: {first.Error}");
            return null;
        }
        return first.JobId;
    }

    /// <summary>Reserve, send one plan, then confirm or reject each reservation from the runtime's reply.</summary>
    private async Task<IReadOnlyList<StepResult>> SendPlanAsync(RuntimeSession s, IReadOnlyList<PlanStep> steps, double ramPerThreadDefault, string purpose,
        IReadOnlyDictionary<string, HackPurpose>? stepPurpose = null)
    {
        var planId = s.NewId("plan");
        var allocations = new Dictionary<string, Allocation>(StringComparer.Ordinal);
        foreach (var st in steps)
            allocations[st.Id] = _ledger.Reserve(st.Host, st.Script, st.Threads, _scriptRam.GetValueOrDefault(st.Script, ramPerThreadDefault),
                stepPurpose?.TryGetValue(st.Id, out var hp) == true ? (hp == HackPurpose.Experience ? "hacking.experience" : "hacking.money") : purpose);
        ReplyMessage reply;
        try
        {
            reply = await s.SendCommandAsync(planId, new PlanMessage(planId, s.ConnectionId, RuntimeHub.NowMs() + 10_000, steps)).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException)
        {
            foreach (var a in allocations.Values) _ledger.Reject(a.Id);
            Log("warning", "automation", $"Plan {planId} was not confirmed ({e.Message}); its reservations were released.");
            return [];
        }
        if (reply.Status != "ok" || reply.Data is null)
        {
            foreach (var a in allocations.Values) _ledger.Reject(a.Id);
            Log("warning", "automation", $"Runtime rejected plan ({reply.Error?.Code}: {reply.Error?.Message}).");
            return [];
        }
        var results = reply.Data.Value.GetProperty("steps").Deserialize<List<StepResult>>(Json.Options) ?? [];
        foreach (var res in results)
        {
            var step = steps.First(x => x.Id == res.Id);
            var alloc = allocations[res.Id];
            if (res.Ok && res.JobId is not null)
            {
                _ledger.Confirm(alloc.Id, res.JobId, res.LaunchedAt);
                var op = step.Script switch { Scripts.Hack => HackOp.Hack, Scripts.Grow => HackOp.Grow, Scripts.Weaken => HackOp.Weaken, _ => (HackOp?)null };
                _jobs[res.JobId] = new JobView(res.JobId, step.Script, step.Host, step.Threads, step.Target, op, res.LaunchedAt,
                    stepPurpose?.TryGetValue(res.Id, out var jp) == true ? jp : null);
            }
            else
            {
                _ledger.Reject(alloc.Id);
            }
        }
        foreach (var missing in allocations.Keys.Except(results.Select(r => r.Id))) _ledger.Reject(allocations[missing].Id);
        return results;
    }

    private async Task OnJobAsync(RuntimeSession s, JobMessage j)
    {
        if (s != _session) return;
        _ledger.Release(j.JobId);
        _jobs.Remove(j.JobId);
        if (_probeWaiters.TryGetValue(j.JobId, out var waiter)) waiter.TrySetResult(j.Ok ? j.Data : null);
        if (j.JobId == _networkProbeJob) _networkProbeJob = null;
        if (j.JobId == _stateProbeJob) _stateProbeJob = null;
        if (j.JobId == _resetProbeJob) _resetProbeJob = null;
        if (j.JobId == _targetProbeJob) _targetProbeJob = null;
        if (j.JobId == _rootJob) _rootJob = null;
        if (j.Kind == "lost")
        {
            Log("warning", "jobs", $"{j.Script} on {j.Host} produced no result before its deadline ({j.Error}).");
            return;
        }
        if (!j.Ok)
        {
            Log("warning", "jobs", $"{j.Script} on {j.Host} failed: {Validate.Display(j.Error, 160)}");
            if (j.Script == Scripts.Root) ModuleFailed(ModuleIds.Root);
            return;
        }
        if (j.Script == Scripts.Root) ModuleSucceeded(ModuleIds.Root);
        if (j.Data is not { } data) return;
        try
        {
            switch (j.Script)
            {
                case Scripts.NetworkProbe when !_probeWaiters.ContainsKey(j.JobId):
                    ApplyNetwork(data);
                    break;
                case Scripts.StateProbe when !_probeWaiters.ContainsKey(j.JobId):
                    ApplyState(data);
                    break;
                case Scripts.ResetProbe when !_probeWaiters.ContainsKey(j.JobId):
                    ApplyReset(data);
                    break;
                case Scripts.TargetProbe:
                    var a = new TargetAnalysis(data.GetProperty("at").GetDouble(), data.GetProperty("target").GetString()!,
                        data.GetProperty("hackFractionPerThread").GetDouble(), data.GetProperty("growThreadsToMax").GetDouble(), data.GetProperty("growThreadsDouble").GetDouble());
                    _analysis[a.Target] = a;
                    break;
                case Scripts.Root:
                    var rooted = data.GetProperty("results").EnumerateArray().Where(r => r.GetProperty("rooted").GetBoolean()).Select(r => r.GetProperty("host").GetString()).ToList();
                    if (rooted.Count > 0) Log("info", "hacking", $"Root access gained on {rooted.Count} server(s): {string.Join(", ", rooted)}.");
                    _nextNetworkProbe = DateTimeOffset.UtcNow;
                    break;
                case Scripts.Hack:
                    var value = data.GetProperty("value").GetDouble();
                    if (value > 0)
                    {
                        _hackIncome.Enqueue((DateTimeOffset.UtcNow, value));
                        _hackedTotal += value;
                    }
                    break;
            }
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException or FormatException)
        {
            Log("warning", "jobs", $"Ignored malformed result from {j.Script}: {e.Message}");
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private void ApplyNetwork(JsonElement data)
    {
        var hosts = data.GetProperty("hosts").EnumerateArray().Select(h => new HostInfo(
            Validate.Display(h.GetProperty("hostname").GetString(), 64), h.GetProperty("parent").GetString() ?? "", h.GetProperty("rooted").GetBoolean(),
            h.GetProperty("maxRam").GetDouble(), h.GetProperty("usedRam").GetDouble(), h.GetProperty("portsRequired").GetInt32(),
            h.GetProperty("requiredHackingLevel").GetInt32(), h.GetProperty("maxMoney").GetDouble(), h.GetProperty("money").GetDouble(),
            h.GetProperty("minSecurity").GetDouble(), h.GetProperty("security").GetDouble(), h.GetProperty("growth").GetDouble(),
            h.GetProperty("hackTime").GetDouble(), h.GetProperty("growTime").GetDouble(), h.GetProperty("weakenTime").GetDouble(),
            h.GetProperty("processes").EnumerateArray().Select(p => new ProcessInfo(p.GetProperty("pid").GetInt32(), p.GetProperty("filename").GetString() ?? "",
                p.GetProperty("threads").GetInt32(), p.GetProperty("args").EnumerateArray().Select(a => a.ValueKind == JsonValueKind.String ? a.GetString()! : a.GetRawText()).ToList(),
                p.TryGetProperty("temporary", out var t) && t.GetBoolean())).ToList()))
            .Where(h => Validate.Host(h.Hostname)).ToList();
        var snap = new NetworkSnapshot(data.GetProperty("at").GetDouble(), hosts);
        var firstTime = _network is null;
        var newlyRooted = _network is null ? [] : hosts.Where(h => h.Rooted && _network.Value.Find(h.Hostname) is { Rooted: false }).Select(h => h.Hostname).ToList();
        _network = new Observed<NetworkSnapshot>(snap, DateTimeOffset.UtcNow);
        _ledger.ApplySnapshot(snap);
        RetryFailedModules();
        if (firstTime) Log("info", "network", $"Network discovered: {hosts.Count} reachable host(s), {hosts.Count(h => h.Rooted)} rooted, {hosts.Where(h => h.Rooted).Sum(h => h.MaxRam):0.##} GB rooted RAM.");
        if (newlyRooted.Count > 0) Log("info", "network", $"New execution host(s) available: {string.Join(", ", newlyRooted)}.");
    }

    private void ApplyState(JsonElement data)
    {
        var p = data.GetProperty("player");
        // Optional fields: experience from runtime 0.2.0; factions from every runtime version.
        double? exp = p.TryGetProperty("exp", out var ex) && ex.ValueKind == JsonValueKind.Object && ex.TryGetProperty("hacking", out var hx) && hx.ValueKind == JsonValueKind.Number ? hx.GetDouble() : null;
        var factions = p.TryGetProperty("factions", out var fs) && fs.ValueKind == JsonValueKind.Array
            ? fs.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.String).Select(f => Validate.Display(f.GetString(), 64)).Take(64).ToList()
            : [];
        RecordExperience(exp);
        var game = new GameState(data.GetProperty("at").GetDouble(),
            new PlayerState(p.GetProperty("money").GetDouble(), p.GetProperty("hacking").GetInt32(), Validate.Display(p.GetProperty("city").GetString(), 32), exp, factions),
            _reset,
            data.GetProperty("programs").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal));
        var prevGame = _game?.Value;
        _game = new Observed<GameState>(game, DateTimeOffset.UtcNow);
        if (prevGame is not null && game.Player.Hacking / 10 > prevGame.Player.Hacking / 10)
            Log("info", "player", $"Hacking level {game.Player.Hacking}.");
        if (prevGame is not null)
            foreach (var prog in game.Programs.Except(prevGame.Programs))
                Log("info", "player", $"New program available: {prog}.");
    }

    private void ApplyReset(JsonElement data)
    {
        var sfs = new Dictionary<int, int>();
        foreach (var kv in data.GetProperty("ownedSF").EnumerateObject())
            if (int.TryParse(kv.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) sfs[n] = kv.Value.GetInt32();
        _reset = new ResetState(data.GetProperty("currentNode").GetInt32(), data.GetProperty("lastAugReset").GetDouble(), data.GetProperty("lastNodeReset").GetDouble(), sfs);
        if (_game is not null) _game = _game with { Value = _game.Value with { Reset = _reset } };
        if (_runtime is null) return;
        var rec = Db.Game(_runtime.GameInstallId);
        if (rec?.LastAugReset is { } aug && rec.LastNodeReset is { } node && (Math.Abs(aug - _reset.LastAugReset) > 1 || Math.Abs(node - _reset.LastNodeReset) > 1))
        {
            Log("warning", "progression", Math.Abs(node - _reset.LastNodeReset) > 1
                ? $"BitNode change detected (now BitNode {_reset.CurrentNode}). Host inventory and analysis were reset."
                : "Augmentation installation (soft reset) detected. Host inventory and analysis were reset; remote hosts need root access again.");
            _hostDeploy.Clear();
            _analysis.Clear();
            _planner.ResetTargets();
            _expSamples.Clear();
            _engine?.OnProgressionReset(Math.Abs(node - _reset.LastNodeReset) > 1, _reset.CurrentNode, DateTimeOffset.UtcNow);
            PersistStrategy();
        }
        Db.UpsertGame(new GameRecord(_runtime.GameInstallId, _runtime.GameSystemId, _runtime.GameVersion, _runtime.GamePlatform, _runtime.RuntimeVersion,
            DateTimeOffset.UtcNow, _reset.LastAugReset, _reset.LastNodeReset, _reset.CurrentNode));
    }

    // ===================================================================== periodic work
    private async Task TickAsync()
    {
        var now = DateTimeOffset.UtcNow;
        while (_hackIncome.Count > 0 && now - _hackIncome.Peek().At > TimeSpan.FromSeconds(60)) _hackIncome.Dequeue();
        if (now >= _nextStrategy) EvaluateStrategy();
        var s = _session;
        if (s is null || !s.IsAuthenticated || !_reconciled) return;

        if (now >= _nextStat)
        {
            _nextStat = now.AddSeconds(30);
            var sum = _ledger.Summary(_runtime?.KernelRam ?? 0);
            Db.AddStat(new StatRecord(now, _game?.Value.Player.Money, _game?.Value.Player.Hacking, Snapshot.IncomePerSec, sum.SynthNodeRam, sum.ActiveWorkerThreads));
        }

        if (PanelMissing(now)) await SetPanelAsync(true, quiet: true).ConfigureAwait(false);

        var running = _phase == AutomationPhase.Running;
        if (_networkProbeJob is null && now >= _nextNetworkProbe)
        {
            _nextNetworkProbe = now + (running ? _options.NetworkProbeInterval : _options.NetworkProbeIdleInterval);
            _networkProbeJob = await LaunchProbeAsync(s, Scripts.NetworkProbe).ConfigureAwait(false);
        }
        if (_stateProbeJob is null && now >= _nextStateProbe)
        {
            _nextStateProbe = now + (running ? _options.StateProbeInterval : _options.NetworkProbeIdleInterval);
            _stateProbeJob = await LaunchProbeAsync(s, Scripts.StateProbe).ConfigureAwait(false);
        }
        if (_resetProbeJob is null && now >= _nextResetProbe)
        {
            _nextResetProbe = now.AddMinutes(_reset.IsKnown ? 5 : 0.25);
            _resetProbeJob = await LaunchProbeAsync(s, Scripts.ResetProbe).ConfigureAwait(false);
        }
        if (_network is null || _game is null) return;
        if (_phase is AutomationPhase.Stopped && Intent == AutomationIntent.Running) { await ApplyIntentAsync().ConfigureAwait(false); return; }
        if (!running || now < _nextPlan) return;
        _nextPlan = now + _options.PlanInterval;
        await PlanAsync(s).ConfigureAwait(false);
    }

    private async Task PlanAsync(RuntimeSession s)
    {
        var net = _network!.Value;
        var game = _game!.Value;

        // Prepare newly rooted hosts (deployment through the Remote API, rooted hosts only).
        if (!_deploying)
        {
            var pending = net.Hosts.Where(h => !h.IsHome && h.Rooted && h.MaxRam > 0 && !_hostDeploy.ContainsKey(h.Hostname)).Select(h => h.Hostname).ToList();
            if (pending.Count > 0 && RemoteApi.IsConnected)
            {
                _deploying = true;
                try
                {
                    foreach (var host in pending.Take(8))
                    {
                        try
                        {
                            var r = await Deployment.DeployAsync(host, new DeployOptions(MeasureRam: false)).ConfigureAwait(false);
                            _hostDeploy[host] = r.Success ? "deployed" : "failed: " + r.Summary;
                            if (!r.Success) Log("warning", "deployment", $"{host}: {r.Summary}");
                        }
                        catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException or InvalidOperationException)
                        {
                            _hostDeploy[host] = "failed: " + e.Message;
                        }
                    }
                    var deployedCount = pending.Take(8).Count(h => _hostDeploy[h] == "deployed");
                    if (deployedCount > 0) Log("info", "deployment", $"Worker files deployed and verified on {deployedCount} rooted host(s).");
                }
                finally { _deploying = false; }
            }
        }

        // Workers leave room on one host for probes and agents, so analysis keeps working once the network
        // is full of workers: room for the two largest, because the network probe and target analysis overlap.
        var capacity = Allocator.WithoutControlReserve(_ledger.AllCapacities(_runtime?.KernelRam ?? 0), ControlReserveRam());

        // The strategic layer decides the emphasis, module enablement and RAM grants; the planner decides the operations.
        var assessment = EvaluateStrategy(capacity);
        var directive = assessment?.Directive;
        if (directive is not null && directive.Epoch != _plannerEpoch)
        {
            // Mode change, reset or reconnect: plans built under the previous strategy are not continued.
            if (_plannerEpoch >= 0) _planner.ResetTargets();
            _plannerEpoch = directive.Epoch;
        }
        var rootEnabled = directive?.IsEnabled(ModuleIds.Root) ?? true;
        var hackingEnabled = directive?.IsEnabled(ModuleIds.Hacking) ?? true;
        var inflight = _jobs.Values.Where(j => j.Op is not null && j.Target is not null)
            .Select(j => new InFlight(j.Target!, j.Op!.Value, j.Threads, j.Purpose ?? HackPurpose.Money)).ToList();
        var decision = _planner.Plan(net, game, capacity, _scriptRam, inflight, _analysis, directive?.Hacking);
        _lastHacking = decision;
        _strategy = hackingEnabled ? decision.Explanation
            : new StrategyExplanation("Basic hacking is disabled", "No worker operations", "Disabled by you in Automation.", decision.Explanation.Constraints);

        if (rootEnabled && decision.RootCandidates.Count > 0 && _rootJob is null)
        {
            _rootJob = await LaunchProbeAsync(s, Scripts.Root, hosts: decision.RootCandidates).ConfigureAwait(false);
            if (_rootJob is not null) Log("info", "hacking", $"Attempting root access on {decision.RootCandidates.Count} server(s) with owned programs.");
        }
        if (!hackingEnabled) return;
        if (decision.AnalysisNeeded.Count > 0 && _targetProbeJob is null)
            _targetProbeJob = await LaunchProbeAsync(s, Scripts.TargetProbe, target: decision.AnalysisNeeded[0]).ConfigureAwait(false);

        if (decision.Steps.Count == 0) return;
        var planned = decision.Steps.Take(400).ToList();
        var steps = planned.Select((w, i) =>
        {
            var t = net.Find(w.Target)!;
            var opMs = w.Op switch { HackOp.Hack => t.HackTime, HackOp.Grow => t.GrowTime, _ => t.WeakenTime };
            var maxMs = (int)Math.Clamp(opMs + 30_000, 5_000, 86_000_000);
            return new PlanStep($"s{i}", w.Script, w.Host, w.Threads, w.Target, null, 0, maxMs);
        }).ToList();
        var purposes = planned.Select((w, i) => (Id: $"s{i}", w.Purpose)).ToDictionary(x => x.Id, x => x.Purpose, StringComparer.Ordinal);
        var results = await SendPlanAsync(s, steps, 1.75, "worker", purposes).ConfigureAwait(false);
        var ok = results.Where(r => r.Ok).ToList();
        if (ok.Count > 0)
        {
            ModuleSucceeded(ModuleIds.Hacking);
            var byOp = planned.Select((w, i) => (w, r: results.FirstOrDefault(r => r.Id == $"s{i}"))).Where(x => x.r?.Ok == true)
                .GroupBy(x => (x.w.Op, x.w.Target, x.w.Purpose))
                .Select(g => $"{g.Key.Op.ToString().ToLowerInvariant()} {g.Key.Target} ×{g.Sum(x => x.w.Threads)}{(g.Key.Purpose == HackPurpose.Experience ? " (experience)" : "")}");
            Log("info", "hacking", $"Launched {ok.Count} worker(s) on {ok.Select(r => steps.First(st => st.Id == r.Id).Host).Distinct().Count()} host(s): {string.Join(", ", byOp)}.");
        }
        else ModuleFailed(ModuleIds.Hacking);
        var refused = results.Count - ok.Count;
        if (refused > 0)
        {
            Log("warning", "resources", $"{refused} launch(es) refused by the game (RAM taken by other activity?). Those hosts are re-measured before reuse.");
            _nextNetworkProbe = DateTimeOffset.UtcNow;
        }
    }
}
