// SynthNode live integrated test.
//
// Runs the real desktop application services (the same SynthNodeService the Avalonia UI uses) and a
// local browser build of Bitburner in headless Chromium (fresh profile = disposable save). The
// browser is driven only through player-level actions (Options › Remote API, Terminal, reload).
// The pairing code is read from the Terminal, exactly as a player would copy it.
//
// Usage: dotnet run -- --dist <bitburner-src root> --out <evidence dir> [--minutes 6] [--only all|strategy]
// --only strategy runs setup, the strategic-coordination phase, and disconnect/restart persistence.
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SynthNode.Application.Automation;
using SynthNode.Application.Deployment;
using SynthNode.Application.Persistence;
using SynthNode.Application.Security;
using SynthNode.Core;
using SynthNode.Core.Strategy;

var argsMap = new Dictionary<string, string>();
for (var i = 0; i + 1 < args.Length; i += 2) argsMap[args[i].TrimStart('-')] = args[i + 1];
var dist = Path.GetFullPath(argsMap.GetValueOrDefault("dist", "bitburner-src"));
var outDir = Path.GetFullPath(argsMap.GetValueOrDefault("out", "evidence"));
var minutes = double.Parse(argsMap.GetValueOrDefault("minutes", "6"), CultureInfo.InvariantCulture);
var only = argsMap.GetValueOrDefault("only", "all");
Directory.CreateDirectory(outDir);
var dataDir = Path.Combine(Path.GetTempPath(), "synthnode-live-" + Guid.NewGuid().ToString("n")[..8]);

var transcript = new List<string>();
var results = new JsonObject();
var checks = new JsonArray();
void Note(string s)
{
    // Pairing codes are secrets even in a disposable save: never written to evidence.
    s = Regex.Replace(s, "[A-Z2-7]{4}(?:-[A-Z2-7]{1,4}){12}", "[pairing code redacted]");
    var line = $"{DateTimeOffset.UtcNow:HH:mm:ss.fff} {s}";
    lock (transcript) transcript.Add(line);
    Console.WriteLine(line);
}
var failures = 0;
void Check(string name, bool ok, string detail = "")
{
    if (!ok) failures++;
    checks.Add(new JsonObject { ["check"] = name, ["pass"] = ok, ["detail"] = detail });
    Note($"[{(ok ? "PASS" : "FAIL")}] {name}{(detail.Length > 0 ? " — " + detail : "")}");
}
async Task<bool> WaitFor(Func<bool> pred, TimeSpan timeout, string what)
{
    var sw = Stopwatch.StartNew();
    while (sw.Elapsed < timeout)
    {
        if (pred()) return true;
        await Task.Delay(200);
    }
    Note($"timed out after {timeout.TotalSeconds:0} s waiting for {what}");
    return false;
}

// ------------------------------------------------------------------ browser driver
var driverScript = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "game-driver.cjs");
if (!File.Exists(driverScript)) driverScript = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "game-driver.cjs"));
var driver = Process.Start(new ProcessStartInfo("node", [driverScript, dist, "8017"])
{
    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
})!;
driver.ErrorDataReceived += (_, e) => { if (e.Data is not null) Note("[driver] " + e.Data); };
driver.BeginErrorReadLine();
var driverId = 0;
async Task<JsonNode?> Drive(string cmd, object? extra = null)
{
    var msg = extra is null ? new JsonObject() : JsonSerializer.SerializeToNode(extra)!.AsObject();
    msg["cmd"] = cmd;
    msg["id"] = ++driverId;
    await driver.StandardInput.WriteLineAsync(msg.ToJsonString());
    await driver.StandardInput.FlushAsync();
    var line = await driver.StandardOutput.ReadLineAsync() ?? throw new IOException("driver exited");
    var resp = JsonNode.Parse(line)!;
    if (resp["ok"]!.GetValue<bool>() != true) throw new InvalidOperationException($"driver {cmd}: {resp["error"]}");
    return resp["result"];
}
async Task<string> Terminal(string text, int waitMs = 800)
{
    var r = await Drive("terminal", new { text, waitMs });
    var output = r!["output"]!.GetValue<string>();
    Note($"terminal> {text}\n{output.Trim()}");
    return output;
}

SynthNodeService? svc = null;
async Task<SynthNodeService> StartService()
{
    var s = new SynthNodeService(new AppPaths(dataDir), new ServiceOptions(), new FileCredentialStore(Path.Combine(dataDir, "credentials")));
    s.Ledger.HomeHeadroom = 4.0;
    await s.StartAsync();
    return s;
}
int lastActivity = 0;
void DumpActivity()
{
    if (svc is null) return;
    var all = svc.Snapshot.Activity.Reverse().ToList();
    foreach (var a in all.Skip(Math.Min(lastActivity, all.Count))) Note($"[desktop:{a.Category}] {a.Message}");
    lastActivity = all.Count;
}
var activityPump = Task.Run(async () => { while (true) { await Task.Delay(500); try { DumpActivity(); } catch { } } });

var playerScript = "/** @param {NS} ns */\nexport async function main(ns) { for (;;) { await ns.asleep(1000); } }\n";
var playerNotes = "My own notes. SynthNode must not touch this.\n";
string Sha(string s) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s)));

// ------------------------------------------------------------------ strategic coordination phase
var strategy = new JsonObject();
results["strategy"] = strategy;
(int Money, int Experience) Threads(SynthNodeService s) =>
    (s.Snapshot.Jobs.Where(j => j.Op is not null && j.Purpose != HackPurpose.Experience).Sum(j => j.Threads),
     s.Snapshot.Jobs.Where(j => j.Op is not null && j.Purpose == HackPurpose.Experience).Sum(j => j.Threads));
JsonObject Observe(SynthNodeService s, string label)
{
    var snap = s.Snapshot;
    var a = snap.Strategic;
    var (m, x) = Threads(s);
    var o = new JsonObject
    {
        ["label"] = label, ["mode"] = a?.Mode.ToString(), ["focus"] = a?.EffectiveFocus.ToString(), ["emphasis"] = a?.Profile.Emphasis.ToString(),
        ["moneyShare"] = a?.Profile.MoneyShare, ["direction"] = a?.Direction, ["reasons"] = new JsonArray((a?.Reasons ?? []).Select(r => (JsonNode?)r).ToArray()),
        ["objective"] = a?.CurrentObjective is { } co ? $"{co.Description} [{co.State}] {co.CurrentText}" : null,
        ["moneyThreads"] = m, ["experienceThreads"] = x, ["income"] = snap.IncomePerSec, ["expPerSec"] = snap.ExperiencePerSec,
        ["hacking"] = snap.Player?.Value.Hacking, ["money"] = snap.Player?.Value.Money,
        ["measurements"] = new JsonArray((a?.Measurements ?? []).Select(r => (JsonNode?)r).ToArray()),
        ["modules"] = new JsonArray((a?.Modules ?? []).Select(md => (JsonNode?)$"{md.Name}: {md.Lifecycle} ({md.Summary})").ToArray()),
    };
    Note($"strategy[{label}] {o.ToJsonString()}");
    return o;
}
async Task StrategyPhase(SynthNodeService s)
{
    // 1. Autonomous decision on a fresh save.
    Check("strategy: assessment available for the connected game", await WaitFor(() => s.Snapshot.Strategic?.HasTelemetry == true, TimeSpan.FromSeconds(20), "strategy"),
        $"game {s.Snapshot.StrategyGameName}");
    var auto = s.Snapshot.Strategic!;
    strategy["autonomous"] = Observe(s, "autonomous");
    Check("strategy: Autonomous by default with a rule-based focus and reasons",
        auto.Mode == ControlMode.Autonomous && auto.EffectiveFocus is FocusId.MoneyGeneration or FocusId.HackingExperience or FocusId.BalancedProgression && auto.Reasons.Count > 0,
        $"{FocusCatalog.Name(auto.EffectiveFocus)}: {auto.Reasons.FirstOrDefault()}");
    Check("strategy: decision recorded in history and Activity",
        s.Snapshot.Decisions.Any(d => d.Kind == DecisionKind.FocusChanged) && s.Snapshot.Activity.Any(a => a.Category == "strategy"),
        s.Snapshot.Decisions.FirstOrDefault(d => d.Kind == DecisionKind.FocusChanged)?.Summary ?? "");
    var focuses = auto.Focuses;
    Check("strategy: focus availability reflects implementation and game capabilities",
        focuses.Single(f => f.Id == FocusId.MoneyGeneration).Selectable && !focuses.Single(f => f.Id == FocusId.GangDevelopment).Selectable,
        string.Join("; ", focuses.Select(f => $"{f.Name}={f.Availability}")));

    // 2. Directed Money then Directed Experience: different behaviour in the game.
    var instance = s.Snapshot.Runtime?.InstanceId;
    Check("strategy: Directed mode accepted", (await s.SetControlModeAsync(ControlMode.Directed)).Ok);
    Check("strategy: Money generation selected", (await s.SetFocusAsync(FocusId.MoneyGeneration, null)).Ok);
    await Task.Delay(TimeSpan.FromSeconds(75));
    var money = Observe(s, "directed-money");
    strategy["directedMoney"] = money;
    var (mm, mx) = Threads(s);
    Check("strategy: Money focus runs money operations only", s.Snapshot.Strategic!.Profile.Emphasis == HackingEmphasis.Money && mm > 0 && mx == 0,
        $"{mm} money thread(s), {mx} experience thread(s)");

    Check("strategy: Hacking experience selected", (await s.SetFocusAsync(FocusId.HackingExperience, null)).Ok);
    var levelBefore = s.Snapshot.Player?.Value.Hacking ?? 0;
    // Running money workers finish their operation first (they are not killed), so the shift takes as long as
    // the longest operation in flight: several minutes at hacking level 1-2.
    var shiftClock = Stopwatch.StartNew();
    var shifted = await WaitFor(() => Threads(s) is var t && t.Experience > t.Money, TimeSpan.FromMinutes(8), "experience operations to take over");
    strategy["experienceShiftSeconds"] = Math.Round(shiftClock.Elapsed.TotalSeconds);
    Note($"experience operations took over after {shiftClock.Elapsed.TotalSeconds:0} s (shifted={shifted})");
    await WaitFor(() => s.Snapshot.ExperiencePerSec is > 0, TimeSpan.FromMinutes(3), "experience gain");
    var exp = Observe(s, "directed-experience");
    strategy["directedExperience"] = exp;
    var (em, ex) = Threads(s);
    Check("strategy: Experience focus moves most capacity to experience operations", s.Snapshot.Strategic!.Profile.Emphasis == HackingEmphasis.Experience && ex > em,
        $"{em} money thread(s), {ex} experience thread(s); {string.Join(" | ", s.Snapshot.Strategic.Measurements)}");
    Check("strategy: hacking experience is measured from game telemetry", s.Snapshot.ExperiencePerSec is > 0 || (s.Snapshot.Player?.Value.Hacking ?? 0) > levelBefore,
        $"{s.Snapshot.ExperiencePerSec:0.###} exp/s; level {levelBefore} → {s.Snapshot.Player?.Value.Hacking}");

    Check("strategy: Balanced selected", (await s.SetFocusAsync(FocusId.BalancedProgression, null)).Ok);
    await Task.Delay(TimeSpan.FromSeconds(60));
    var bal = Observe(s, "directed-balanced");
    strategy["directedBalanced"] = bal;
    var (bm, bx) = Threads(s);
    Check("strategy: Balanced focus runs both money and experience operations", s.Snapshot.Strategic!.Profile.Emphasis == HackingEmphasis.Balanced && bm > 0 && bx > 0,
        $"{bm} money thread(s), {bx} experience thread(s)");
    Check("strategy: focus changes did not disrupt the runtime", s.Snapshot.Runtime?.InstanceId == instance && s.Snapshot.Phase == AutomationPhase.Running);

    // 3. Objectives: tracked, completed from telemetry, blocked with reasons.
    var level = s.Snapshot.Player?.Value.Hacking ?? 1;
    Check("strategy: invalid objective refused", !(await s.AddObjectiveAsync(ObjectiveType.HackingLevel, 0, null, 0)).Ok);
    Check("strategy: hacking level objective added", (await s.AddObjectiveAsync(ObjectiveType.HackingLevel, level + 2, null, 0)).Ok, $"target level {level + 2}");
    var moneyTarget = Math.Ceiling((s.Snapshot.Player?.Value.Money ?? 0) + 20_000);
    Check("strategy: money objective added", (await s.AddObjectiveAsync(ObjectiveType.Money, moneyTarget, null, 0)).Ok, Fmt.Money(moneyTarget));
    Check("strategy: program objective added", (await s.AddObjectiveAsync(ObjectiveType.Program, null, "BruteSSH.exe", 0)).Ok);
    Check("strategy: augmentation objective added", (await s.AddObjectiveAsync(ObjectiveType.Augmentation, null, "CashRoot Starter Kit", 0)).Ok);
    await WaitFor(() => s.Snapshot.Strategic?.CurrentObjective?.Type == ObjectiveType.HackingLevel, TimeSpan.FromSeconds(10), "level objective active");
    Check("strategy: the level objective directs strategy toward experience", s.Snapshot.Strategic?.EffectiveFocus == FocusId.HackingExperience,
        s.Snapshot.Strategic?.Reasons.FirstOrDefault() ?? "");
    Check("strategy: hacking level objective completed from game telemetry",
        await WaitFor(() => s.Snapshot.Strategic?.Objectives.Any(o => o.Type == ObjectiveType.HackingLevel && o.State == ObjectiveState.Completed) == true, TimeSpan.FromMinutes(6), "level objective"),
        s.Snapshot.Decisions.FirstOrDefault(d => d.Kind == DecisionKind.ObjectiveCompleted)?.Summary ?? Observe(s, "level-timeout")["objective"]?.ToString() ?? "");
    Check("strategy: money objective completed from game telemetry",
        await WaitFor(() => s.Snapshot.Strategic?.Objectives.Any(o => o.Type == ObjectiveType.Money && o.Origin == ObjectiveOrigin.Player && o.State == ObjectiveState.Completed) == true, TimeSpan.FromMinutes(6), "money objective"),
        s.Snapshot.Decisions.FirstOrDefault(d => d.Kind == DecisionKind.ObjectiveCompleted)?.Summary ?? Observe(s, "money-timeout")["objective"]?.ToString() ?? "");
    var program = await WaitFor(() => s.Snapshot.Strategic?.CurrentObjective is { Type: ObjectiveType.Program, State: ObjectiveState.Blocked }, TimeSpan.FromSeconds(20), "program objective blocked");
    Check("strategy: program objective blocked with a reason (SynthNode does not buy programs)", program && s.Snapshot.Strategic!.CurrentObjective!.Blockers.Any(b => b.Contains("does not buy")),
        string.Join(" ", s.Snapshot.Strategic?.CurrentObjective?.Blockers ?? []));
    Check("strategy: unsupported augmentation objective reported, not attempted",
        s.Snapshot.Strategic!.Insights.Any(i => i.Kind == InsightKind.Blocker && i.Text.Contains("CashRoot")),
        string.Join(" | ", s.Snapshot.Strategic.Insights.Where(i => i.Text.Contains("CashRoot")).Select(i => i.Text)));
    strategy["objectives"] = Observe(s, "objectives");
    strategy["objectiveList"] = new JsonArray(s.Snapshot.Strategic.Objectives.Select(o => (JsonNode?)$"{o.Description} [{o.Origin}/{o.State}] {o.CurrentText} {string.Join(" ", o.Blockers)}").ToArray());

    // 4. Module control: a disabled module stays disabled across a mode change.
    Check("strategy: required network module cannot be disabled", !(await s.SetModulePreferenceAsync(ModuleIds.Network, false, null)).Ok);
    Check("strategy: hacking module disabled", (await s.SetModulePreferenceAsync(ModuleIds.Hacking, false, null)).Ok);
    var launches = s.Snapshot.Activity.Count(a => a.Message.StartsWith("Launched", StringComparison.Ordinal));
    await Task.Delay(TimeSpan.FromSeconds(20));
    Check("strategy: disabled hacking starts no new operations",
        s.Snapshot.Activity.Count(a => a.Message.StartsWith("Launched", StringComparison.Ordinal)) == launches && s.Snapshot.Strategic!.Modules.Single(m => m.Id == ModuleIds.Hacking).Lifecycle == ModuleLifecycle.Disabled);
    Check("strategy: Manual mode accepted", (await s.SetControlModeAsync(ControlMode.Manual)).Ok);
    Check("strategy: Autonomous mode accepted", (await s.SetControlModeAsync(ControlMode.Autonomous)).Ok);
    await Task.Delay(TimeSpan.FromSeconds(3));
    Check("strategy: mode changes never re-enable a disabled module", s.Snapshot.StrategyConfig!.Module(ModuleIds.Hacking).Enabled == false
        && s.Snapshot.Strategic!.Modules.Single(m => m.Id == ModuleIds.Hacking).Lifecycle == ModuleLifecycle.Disabled);
    Check("strategy: hacking module re-enabled by the user", (await s.SetModulePreferenceAsync(ModuleIds.Hacking, true, null)).Ok);
    Check("strategy: hacking resumes after re-enabling", await WaitFor(() => s.Snapshot.Jobs.Any(j => j.Op is not null), TimeSpan.FromSeconds(30), "hacking resumes"));
    strategy["autonomousAgain"] = Observe(s, "autonomous-again");

    // 5. Budget: authorisation only, no spending.
    var budgetSaved = (await s.SetBudgetPolicyAsync(100_000, false)).Ok;
    await WaitFor(() => s.Snapshot.Strategic?.Directive.Budget.Reserved >= 100_000, TimeSpan.FromSeconds(5), "budget view");
    var bv = s.Snapshot.Strategic!.Directive.Budget;
    Check("strategy: financial policy saved (spending stays authorisation-only)", budgetSaved && bv.Reserved >= 100_000 && s.Snapshot.StrategyConfig?.Budget.AllowAutomatedSpending == false,
        $"reserved {Fmt.Money(bv.Reserved)}; {JsonSerializer.Serialize(bv)}");

    // 6. Pause and Stop are reflected in the strategy.
    await s.SetIntentAsync(AutomationIntent.Paused);
    await Task.Delay(TimeSpan.FromSeconds(3));
    Check("strategy: pause reported", s.Snapshot.Strategic!.Insights.Any(i => i.Code == "paused"));
    await s.SetIntentAsync(AutomationIntent.Stopped);
    await Task.Delay(TimeSpan.FromSeconds(3));
    Check("strategy: stop reported and nothing runs", s.Snapshot.Strategic!.Insights.Any(i => i.Code == "stopped") && !s.Snapshot.Jobs.Any(j => j.Op is not null));
    await s.SetIntentAsync(AutomationIntent.Running);
    await WaitFor(() => s.Snapshot.Jobs.Count(j => j.Op is not null) >= 1, TimeSpan.FromSeconds(30), "running again");

    // Leave a recognisable configuration for the persistence check after the desktop restarts.
    await s.SetControlModeAsync(ControlMode.Directed);
    await s.SetFocusAsync(FocusId.HackingExperience, FocusId.MoneyGeneration);
    await Task.Delay(TimeSpan.FromSeconds(2));
}
void StrategyPersisted(SynthNodeService s)
{
    var c = s.Snapshot.StrategyConfig;
    Check("strategy: configuration restored after desktop restart", c is { Mode: ControlMode.Directed, PrimaryFocus: FocusId.HackingExperience, SecondaryFocus: FocusId.MoneyGeneration },
        c is null ? "none" : $"{c.Mode}, {c.PrimaryFocus} + {c.SecondaryFocus}");
    Check("strategy: objectives and history restored after desktop restart",
        s.Snapshot.Strategic?.Objectives.Any(o => o.Type == ObjectiveType.Program && o.Origin == ObjectiveOrigin.Player) == true && s.Snapshot.Decisions.Count > 5,
        $"{s.Snapshot.Strategic?.Objectives.Count} objective(s), {s.Snapshot.Decisions.Count} decision(s)");
    Check("strategy: desktop shutdown recorded in decision history", s.Snapshot.Decisions.Any(d => d.Kind == DecisionKind.AutomationSuspended),
        s.Snapshot.Decisions.FirstOrDefault(d => d.Kind == DecisionKind.AutomationSuspended)?.Summary ?? "");
}

// Optional: hand the live game over to the real desktop application (same data directory, so the stored
// pairing authenticates) and capture its pages with xdotool + ImageMagick under the current DISPLAY.
async Task CaptureDesktopUi(string dll)
{
    async Task<string> Sh(string cmd)
    {
        using var p = Process.Start(new ProcessStartInfo("bash", ["-c", cmd]) { RedirectStandardOutput = true, UseShellExecute = false })!;
        var o = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return o.Trim();
    }
    await svc!.DisposeAsync();
    svc = null;
    var psi = new ProcessStartInfo("dotnet", [dll]) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
    psi.Environment["SYNTHNODE_DATA_DIR"] = dataDir;
    using var app = Process.Start(psi)!;
    app.OutputDataReceived += (_, _) => { };
    app.ErrorDataReceived += (_, _) => { };
    app.BeginOutputReadLine();
    app.BeginErrorReadLine();
    try
    {
        await Task.Delay(TimeSpan.FromSeconds(10));
        // The newest visible SynthNode window (run with no other SynthNode window on this display).
        var win = await Sh($"xdotool search --onlyvisible --name SynthNode | tail -1");
        Note($"desktop UI window {win}");
        await Sh($"xdotool windowmove {win} 0 0 windowsize {win} 1600 1000");
        await Task.Delay(1000);
        await Sh("import -window root " + Path.Combine(outDir, "ui-0-setup.png"));
        await Sh("xdotool mousemove 139 965 click 1"); // Skip setup for now
        await Task.Delay(1500);
        win = await Sh($"xdotool search --onlyvisible --name SynthNode | tail -1");
        await Sh($"xdotool windowmove {win} 0 0 windowsize {win} 1600 1000 windowactivate {win}");
        await Task.Delay(TimeSpan.FromSeconds(60)); // re-authentication, reconciliation, a few strategy evaluations
        // As a player would after restarting SynthNode (the game's reconnection delay defaults to 0).
        await Drive("connectRemoteApi", new { port = 12525 });
        await Task.Delay(TimeSpan.FromSeconds(20));
        async Task Page(int y, string name, int scrolls = 0)
        {
            await Sh("xdotool mousemove 800 600 " + string.Concat(Enumerable.Repeat("click 4 ", 40))); // back to the top
            await Sh($"xdotool mousemove 60 {y} click 1");
            await Task.Delay(1500);
            await Sh("import -window root " + Path.Combine(outDir, $"ui-{name}.png"));
            for (var i = 1; i <= scrolls; i++)
            {
                await Sh("xdotool mousemove 800 600 " + string.Concat(Enumerable.Repeat("click 5 ", 8)));
                await Task.Delay(800);
                await Sh("import -window root " + Path.Combine(outDir, $"ui-{name}-{i}.png"));
            }
        }
        await Page(84, "1-overview", 1);
        await Page(119, "2-strategy", 4);
        await Page(259, "3-automation", 1);
        await Page(294, "4-activity");
        Check("desktop UI: live game captured in the real application", File.Exists(Path.Combine(outDir, "ui-2-strategy.png")));
    }
    finally
    {
        try { app.Kill(true); } catch { }
    }
}

try
{
    svc = await StartService();
    var start = await Drive("start");
    results["banner"] = start!["banner"]!.GetValue<string>();
    Note("game: " + results["banner"]);
    Check("desktop starts with a generated desktop system ID", svc.Snapshot.Desktop.SystemId.StartsWith("DESK-", StringComparison.Ordinal), svc.Snapshot.Desktop.SystemId);
    (await svc.SetDesktopSystemIdAsync("Live Test Desk")).Ok.ToString();

    // --------------------------------------------------------------- Remote API and installation discovery
    await Drive("connectRemoteApi", new { port = 12525 });
    Check("Remote API connection detected", await WaitFor(() => svc.Snapshot.RemoteApiConnected, TimeSpan.FromSeconds(15), "Remote API"), svc.Snapshot.RemoteApiEnvironment);
    await WaitFor(() => svc.Snapshot.Installation is not null, TimeSpan.FromSeconds(10), "inspection");
    Check("fresh save: SynthNode not installed", svc.Snapshot.Installation?.Status == InstallationStatus.NotInstalled, svc.Snapshot.Installation?.Summary ?? "");

    // Player's own files and a running player script that must survive everything.
    var api = svc.RemoteApi.Require();
    await api.PushFileAsync("home", "player-script.js", playerScript);
    await api.PushFileAsync("home", "notes/player-notes.txt", playerNotes);
    await Terminal("run player-script.js");

    // A foreign file at a SynthNode path must block deployment (no overwrite by path resemblance).
    await api.PushFileAsync("home", "synthnode/w-hack.js", "// my own hack script\nexport async function main(ns) { await ns.hack('n00dles'); }\n");
    var inspect = await svc.InspectInstallationAsync();
    Check("foreign file at a SynthNode path detected as conflict", inspect.Status == InstallationStatus.Conflict, inspect.Summary);
    var blocked = await svc.DeployAsync(new DeployOptions());
    var foreignAfter = await api.GetFileAsync("home", "synthnode/w-hack.js");
    Check("deployment refuses to overwrite the foreign file", !blocked.Success && foreignAfter.Contains("my own hack script") && blocked.Written.Count == 0, blocked.Summary);
    await api.DeleteFileAsync("home", "synthnode/w-hack.js"); // the player removes their file

    var deploy = await svc.DeployAsync(new DeployOptions());
    Check("automatic deployment of runtime files with SHA-256 verification", deploy.Success, deploy.Summary);
    results["ram"] = new JsonObject(deploy.Ram.Select(r => KeyValuePair.Create(r.Path, (JsonNode?)new JsonObject { ["measured"] = r.Measured, ["expected"] = r.Expected })));
    foreach (var r in deploy.Ram) Note($"calculateRam {r.Path} = {r.Measured:0.00} GB (expected {r.Expected:0.00})");
    var kernelRam = deploy.Ram.FirstOrDefault(r => r.Path == "synthnode/kernel.js")?.Measured;
    Check("kernel native RAM measured at ~3.40 GB", kernelRam is > 3.39 and < 3.41, $"{kernelRam:0.00} GB");
    Check("all executables match their RAM budget", deploy.Ram.All(r => r.Matches), string.Join(", ", deploy.Ram.Where(r => !r.Matches).Select(r => r.Path)));
    var after = await svc.InspectInstallationAsync();
    Check("installation verified as current", after.Status == InstallationStatus.Current, after.Summary);

    // Modified file detection and repair.
    await api.PushFileAsync("home", "synthnode/p-target.js", "// tampered\n");
    var mod = await svc.InspectInstallationAsync();
    Check("modified owned file detected", mod.Status == InstallationStatus.NeedsRepair && mod.With(FileState.Modified).Any(), mod.Summary);
    var repairBlocked = await svc.DeployAsync(new DeployOptions());
    var repair = await svc.DeployAsync(new DeployOptions(ReplaceModified: true));
    Check("repair requires confirmation, then restores the file", !repairBlocked.Success && repair.Success, repair.Summary);
    await api.DeleteFileAsync("home", "synthnode/lib/report.js");
    var missing = await svc.InspectInstallationAsync();
    var repair2 = await svc.DeployAsync(new DeployOptions());
    Check("missing file detected and repaired", missing.With(FileState.Missing).Any() && repair2.Success, missing.Summary);

    // --------------------------------------------------------------- runtime start, pairing, authentication
    var memOut = await Terminal("mem synthnode/kernel.js", 800);
    results["memKernel"] = memOut.Trim();
    var runOut = await Terminal("run synthnode/kernel.js", 2500);
    var codeMatch = Regex.Match(runOut, "([A-Z2-7]{4}(?:-[A-Z2-7]{1,4}){12})");
    Check("runtime prints a pairing code in the Terminal", codeMatch.Success);
    var code = codeMatch.Groups[1].Value;
    Check("desktop detects the runtime waiting for pairing", await WaitFor(() => svc.Snapshot.PendingPairing is not null, TimeSpan.FromSeconds(10), "pending pairing"),
        svc.Snapshot.PendingPairing?.GameSystemId ?? "");
    // A mistyped code is refused locally (key id mismatch), never stored.
    var typo = code[..10] + (code[10] == 'A' ? 'B' : 'A') + code[11..];
    var bad = await svc.EnterPairingCodeAsync(typo);
    Check("mistyped pairing code is refused", !bad.Success, bad.Message);
    Check("no command was executed before authentication", svc.Snapshot.Runtime is null);
    var good = await svc.EnterPairingCodeAsync(code);
    Check("pairing code accepted", good.Success, good.Message);
    Check("mutual authentication succeeds", await WaitFor(() => svc.Snapshot.Runtime is not null, TimeSpan.FromSeconds(15), "authentication"));
    var rt = svc.Snapshot.Runtime!;
    results["runtime"] = JsonSerializer.SerializeToNode(rt);
    Check("identities exchanged: game and desktop", rt.GameSystemId.StartsWith("GAME-", StringComparison.Ordinal) && svc.Snapshot.Desktop.SystemId == "Live Test Desk",
        $"game {rt.GameSystemId} ({rt.GameVersion}, {rt.GamePlatform}); desktop {svc.Snapshot.Desktop.SystemId}");
    Check("state reconciled before automation", await WaitFor(() => svc.Snapshot.Network is not null && svc.Snapshot.Phase == AutomationPhase.Stopped, TimeSpan.FromSeconds(30), "reconcile"),
        $"phase {svc.Snapshot.Phase}");
    var free1 = await Terminal("free", 500);
    results["freeAfterKernel"] = free1.Trim();

    // Unauthenticated connection: commands are refused and nothing runs.
    using (var raw = new ClientWebSocket())
    {
        await raw.ConnectAsync(new Uri("ws://127.0.0.1:12526/runtime"), CancellationToken.None);
        var buf = new byte[65536];
        var first = await raw.ReceiveAsync(buf, CancellationToken.None);
        var plan = """{"type":"plan","id":"evil","session":"x","expiresAt":9e15,"steps":[{"id":"a","script":"w.hack","host":"home","threads":1,"target":"n00dles"}]}""";
        await raw.SendAsync(Encoding.UTF8.GetBytes(plan), WebSocketMessageType.Text, true, CancellationToken.None);
        var resp = await raw.ReceiveAsync(buf, CancellationToken.None);
        var text = Encoding.UTF8.GetString(buf, 0, resp.Count);
        string? closed = null;
        try { var c = await raw.ReceiveAsync(buf, CancellationToken.None); closed = c.CloseStatus?.ToString(); } catch (WebSocketException) { closed = "aborted"; }
        Check("unauthenticated command rejected and connection closed", text.Contains("unauthenticated") && closed is not null, $"{text} / close {raw.CloseStatus} {(int?)raw.CloseStatus}");
    }

    // Capability discovery.
    var caps = svc.Snapshot.Capabilities;
    results["capabilities"] = JsonSerializer.SerializeToNode(caps.Select(c => new { c.Id, Status = c.Status.ToString(), c.Detail }));
    Check("capabilities discovered (BitNode, programs, network)", svc.Snapshot.Game?.Value.Reset.CurrentNode == 1 && svc.Snapshot.Game.Value.Programs.Contains("NUKE.exe") && caps.Any(c => c.Id == "hacking.root"),
        string.Join("; ", caps.Take(8).Select(c => $"{c.Id}={c.Status}")));

    // Resource pressure: the player occupies RAM on a host SynthNode will use (foodnstuff is rooted
    // with NUKE alone; root it here as a player would so the script can run there).
    await api.PushFileAsync("home", "hog.js", "/** @param {NS} ns */\nexport async function main(ns) { ns.getServer(); for (;;) await ns.asleep(1000); }\n");
    await Terminal("scp hog.js foodnstuff", 500);
    await Terminal("connect foodnstuff", 500);
    await Terminal("run NUKE.exe", 800);
    var hog = await Terminal("run hog.js -t 1", 800);
    await Terminal("home", 500);
    results["hogStart"] = hog.Trim();

    // --------------------------------------------------------------- automation
    await svc.SetIntentAsync(AutomationIntent.Running);
    Check("automation running", await WaitFor(() => svc.Snapshot.Phase == AutomationPhase.Running, TimeSpan.FromSeconds(10), "running"));
    Check("root access gained on reachable 0-port servers", await WaitFor(() => svc.Snapshot.Network?.Value.Hosts.Count(h => h.Rooted && !h.IsHome) >= 5, TimeSpan.FromSeconds(60), "rooting"),
        $"{svc.Snapshot.Network?.Value.Hosts.Count(h => h.Rooted && !h.IsHome)} remote host(s) rooted");
    Check("workers distributed across several rooted hosts", await WaitFor(() => svc.Snapshot.Jobs.Where(j => j.Op is not null).Select(j => j.Host).Distinct().Count() >= 3, TimeSpan.FromSeconds(90), "distributed workers"),
        string.Join(", ", svc.Snapshot.Jobs.Where(j => j.Op is not null).GroupBy(j => j.Host).Select(g => $"{g.Key}×{g.Sum(j => j.Threads)}")));
    var homeWorkers = svc.Snapshot.Jobs.Where(j => j.Op is not null && j.Host == "home").Sum(j => j.Threads);
    if (only == "strategy")
    {
        await StrategyPhase(svc);
        var jobsAtLoss = svc.Snapshot.Jobs.Count(j => j.Op is not null);
        await svc.DisposeAsync();
        svc = null;
        await Task.Delay(TimeSpan.FromSeconds(3));
        var psS = await Terminal("ps", 500);
        Check("strategy: connection loss stops managed automation", !psS.Contains("synthnode/w-"), $"{jobsAtLoss} job(s) before the desktop exited");
        svc = await StartService();
        lastActivity = 0;
        Check("strategy: runtime re-authenticates after desktop restart", await WaitFor(() => svc.Snapshot.Runtime is not null && svc.Snapshot.Strategic?.HasTelemetry == true, TimeSpan.FromSeconds(40), "re-auth"));
        StrategyPersisted(svc);
        strategy["afterRestart"] = Observe(svc, "after-restart");
        await Drive("screenshot", new { file = Path.Combine(outDir, "game-terminal.png") });
        if (argsMap.TryGetValue("ui", out var uiDll)) await CaptureDesktopUi(uiDll);
        goto Done;
    }
    Note($"strategy: {svc.Snapshot.Strategy?.Objective} / {svc.Snapshot.Strategy?.NextAction} / {svc.Snapshot.Strategy?.Reason}");


    var runFor = TimeSpan.FromMinutes(minutes);
    Note($"letting automation run for {runFor.TotalMinutes:0.#} minute(s)…");
    var sw = Stopwatch.StartNew();
    var samples = new JsonArray();
    while (sw.Elapsed < runFor)
    {
        await Task.Delay(TimeSpan.FromSeconds(30));
        var s = svc.Snapshot;
        samples.Add(new JsonObject
        {
            ["t"] = Math.Round(sw.Elapsed.TotalSeconds), ["money"] = s.Player?.Value.Money, ["hacking"] = s.Player?.Value.Hacking,
            ["income"] = s.IncomePerSec, ["hacked"] = s.HackedTotal, ["workers"] = s.Jobs.Where(j => j.Op is not null).Sum(j => j.Threads),
            ["hosts"] = s.Jobs.Select(j => j.Host).Distinct().Count(), ["free"] = s.Resources?.FreeForAutomation, ["total"] = s.Resources?.TotalRam,
            ["unrelated"] = s.Resources?.UnrelatedRam, ["targets"] = s.Strategy?.NextAction,
        });
        Note($"sample {samples.Last()!.ToJsonString()}");
    }
    results["samples"] = samples;
    Check("basic hacking produced money", svc.Snapshot.HackedTotal > 0, $"{svc.Snapshot.HackedTotal:0} hacked in {runFor.TotalMinutes:0.#} min");
    var foodnstuff = svc.Snapshot.Hosts.FirstOrDefault(h => h.Host == "foodnstuff");
    Check("player RAM on a shared host is counted as unrelated", foodnstuff is not null && foodnstuff.UnrelatedAtSnapshot > 0, $"foodnstuff unrelated {foodnstuff?.UnrelatedAtSnapshot:0.##} GB");

    // Pause: no new launches.
    await svc.SetIntentAsync(AutomationIntent.Paused);
    var launchesBefore = svc.Snapshot.Activity.Count(a => a.Message.StartsWith("Launched", StringComparison.Ordinal));
    await Task.Delay(TimeSpan.FromSeconds(15));
    var launchesAfter = svc.Snapshot.Activity.Count(a => a.Message.StartsWith("Launched", StringComparison.Ordinal));
    Check("pause prevents new operations", svc.Snapshot.Phase == AutomationPhase.Paused && launchesAfter == launchesBefore, $"{launchesAfter - launchesBefore} launches during pause");

    // Stop: owned automation terminated; unrelated processes untouched.
    await svc.SetIntentAsync(AutomationIntent.Running);
    await WaitFor(() => svc.Snapshot.Jobs.Any(j => j.Op is not null), TimeSpan.FromSeconds(30), "workers again");
    await svc.SetIntentAsync(AutomationIntent.Stopped);
    var stopMsg = svc.Snapshot.PhaseDetail;
    await Task.Delay(TimeSpan.FromSeconds(1));
    var ps = await Terminal("ps", 500);
    var psFood = await Terminal("connect foodnstuff", 300) + await Terminal("ps", 500) + await Terminal("home", 300);
    Check("stop terminates owned automation", svc.Snapshot.Phase == AutomationPhase.Stopped && !Regex.IsMatch(psFood, @"synthnode/w-"), stopMsg);
    Check("unrelated player processes keep running after stop", ps.Contains("player-script.js") && psFood.Contains("hog.js"));

    // --------------------------------------------------------------- connection loss (desktop exits)
    await svc.SetIntentAsync(AutomationIntent.Running);
    await WaitFor(() => svc.Snapshot.Jobs.Count(j => j.Op is not null) >= 3, TimeSpan.FromSeconds(30), "workers before disconnect");
    var jobsBefore = svc.Snapshot.Jobs.Count(j => j.Op is not null);
    Note($"disposing the desktop service with {jobsBefore} worker job(s) running");
    var tLoss = DateTimeOffset.UtcNow;
    await svc.DisposeAsync();
    svc = null;
    await Task.Delay(TimeSpan.FromSeconds(3));
    var psLoss = await Terminal("connect foodnstuff", 300) + await Terminal("ps", 500) + await Terminal("home", 300);
    var psHomeLoss = await Terminal("ps", 500);
    Check("connection loss stops managed automation (no SynthNode workers remain)", !Regex.IsMatch(psLoss + psHomeLoss, @"synthnode/w-"), "kernel still running: " + psHomeLoss.Contains("synthnode/kernel.js"));
    Check("kernel stays alive for reconnection while disconnected", psHomeLoss.Contains("synthnode/kernel.js"));
    await Task.Delay(TimeSpan.FromSeconds(5));
    var psLater = await Terminal("ps", 500);
    Check("no automation is started while disconnected", !psLater.Contains("synthnode/w-") && !psLater.Contains("synthnode/p-"));

    // Desktop restarts with the same data: automatic authentication, reconciliation, then resume.
    svc = await StartService();
    lastActivity = 0;
    Check("desktop restart: runtime re-authenticates automatically with the stored pairing", await WaitFor(() => svc.Snapshot.Runtime is not null, TimeSpan.FromSeconds(30), "re-auth"));
    Check("reported shutdown after connection loss", svc.Snapshot.LastShutdown is not null,
        svc.Snapshot.LastShutdown is { } sd ? $"reason {sd.Reason}; silence {sd.SilenceMs:0} ms; shutdown {sd.ShutdownMs:0} ms; killed {sd.Killed}" : "");
    results["shutdownCloseEvent"] = JsonSerializer.SerializeToNode(svc.Snapshot.LastShutdown);
    Check("automation resumes only after reconciliation", await WaitFor(() => svc.Snapshot.Phase == AutomationPhase.Running, TimeSpan.FromSeconds(40), "resume"),
        string.Join(" | ", svc.Snapshot.Activity.Where(a => a.Category == "recovery").Take(4).Select(a => a.Message)));
    if (!svc.RemoteApi.IsConnected) await Drive("connectRemoteApi", new { port = 12525 });

    // --------------------------------------------------------------- silent connection loss (network emulation)
    await WaitFor(() => svc.Snapshot.Jobs.Count(j => j.Op is not null) >= 1, TimeSpan.FromSeconds(30), "workers before silent loss");
    await Drive("offline", new { value = true });
    var silentStart = DateTimeOffset.UtcNow;
    var lost = await WaitFor(() => svc.Snapshot.Runtime is null, TimeSpan.FromSeconds(20), "desktop notices loss");
    Note($"desktop noticed loss after {(DateTimeOffset.UtcNow - silentStart).TotalSeconds:0.0} s (lost={lost})");
    await Task.Delay(TimeSpan.FromSeconds(8));
    var psSilent = await Terminal("ps", 500);
    await Drive("offline", new { value = false });
    Check("silent loss (emulated offline): desktop detects within heartbeat timeout", lost, $"{(DateTimeOffset.UtcNow - silentStart).TotalSeconds:0.0} s incl. checks");
    await WaitFor(() => svc.Snapshot.Runtime is not null && svc.Snapshot.Phase == AutomationPhase.Running, TimeSpan.FromSeconds(60), "recover after silent loss");
    results["shutdownSilent"] = JsonSerializer.SerializeToNode(svc.Snapshot.LastShutdown);
    Check("runtime-side detection of the silent loss reported", svc.Snapshot.LastShutdown is not null,
        svc.Snapshot.LastShutdown is { } sd2 ? $"reason {sd2.Reason}; silence {sd2.SilenceMs:0} ms; shutdown {sd2.ShutdownMs:0} ms; killed {sd2.Killed}" : "");

    // --------------------------------------------------------------- incorrect key after key replacement
    await Terminal("kill synthnode/kernel.js", 1000);
    var newKey = await Terminal("run synthnode/kernel.js --new-key", 3000);
    var newCode = Regex.Match(newKey, "([A-Z2-7]{4}(?:-[A-Z2-7]{1,4}){12})").Groups[1].Value;
    Check("--new-key rotates the key and exits (not restored with the flag after a reload)", newKey.Contains("start the runtime with", StringComparison.OrdinalIgnoreCase));
    await Terminal("run synthnode/kernel.js", 1500);
    await Task.Delay(TimeSpan.FromSeconds(4));
    Check("runtime with a key the desktop does not hold is not authenticated", svc.Snapshot.Runtime is null && svc.Snapshot.PendingPairing is not null,
        svc.Snapshot.Activity.FirstOrDefault(a => a.Category == "pairing")?.Message ?? "");
    var paired2 = await svc.EnterPairingCodeAsync(newCode);
    Check("re-pairing with the replacement key authenticates", paired2.Success && await WaitFor(() => svc.Snapshot.Runtime is not null, TimeSpan.FromSeconds(20), "auth new key"));
    await WaitFor(() => svc.Snapshot.Phase == AutomationPhase.Running, TimeSpan.FromSeconds(40), "running after re-pair");

    // --------------------------------------------------------------- in-game panel
    svc.PanelEnabled = true;
    await Task.Delay(TimeSpan.FromSeconds(4));
    await Drive("screenshot", new { file = Path.Combine(outDir, "game-panel.png") });
    var memPanel = await Terminal("mem synthnode/panel.js", 500);
    results["memPanel"] = memPanel.Trim();
    Check("in-game status panel running", svc.Snapshot.Capabilities.Any(c => c.Id == "ui.panel" && c.Status == CapabilityStatus.Active),
        svc.Snapshot.Capabilities.First(c => c.Id == "ui.panel").Detail);
    await Terminal("kill synthnode/panel.js", 800);
    await Task.Delay(TimeSpan.FromSeconds(3));
    Check("closing the panel does not affect automation", svc.Snapshot.Runtime is not null && svc.Snapshot.Phase == AutomationPhase.Running);
    svc.PanelEnabled = false;

    // --------------------------------------------------------------- game reload (kernel restored by the game)
    await Drive("save");
    var instanceBefore = svc.Snapshot.Runtime?.InstanceId;
    await Drive("reload");
    Check("after reload the restored kernel reconnects as a new instance",
        await WaitFor(() => svc.Snapshot.Runtime is not null && svc.Snapshot.Runtime.InstanceId != instanceBefore, TimeSpan.FromSeconds(60), "reload reconnect"),
        $"{instanceBefore?[..8]} → {svc.Snapshot.Runtime?.InstanceId[..8]}");
    Check("automation resumes after reload and reconciliation", await WaitFor(() => svc.Snapshot.Phase == AutomationPhase.Running, TimeSpan.FromSeconds(60), "resume after reload"));
    Check("Remote API reconnected automatically after reload", await WaitFor(() => svc.Snapshot.RemoteApiConnected, TimeSpan.FromSeconds(20), "rfa after reload"));

    // --------------------------------------------------------------- kernel killed by the player
    await WaitFor(() => svc.Snapshot.Jobs.Count(j => j.Op is not null) >= 1, TimeSpan.FromSeconds(30), "workers before kill");
    await Terminal("kill synthnode/kernel.js", 1500);
    var psKill = await Terminal("ps", 500) + await Terminal("connect foodnstuff", 300) + await Terminal("ps", 500) + await Terminal("home", 300);
    Check("killing the kernel terminates its workers (atExit)", !psKill.Contains("synthnode/w-"));

    // --------------------------------------------------------------- unrelated files preserved
    api = svc.RemoteApi.Require();
    var notes = await api.GetFileAsync("home", "notes/player-notes.txt");
    var script = await api.GetFileAsync("home", "player-script.js");
    var psEnd = await Terminal("ps", 500);
    Check("unrelated player files unchanged", Sha(notes) == Sha(playerNotes) && Sha(script) == Sha(playerScript));
    Check("unrelated player process still running at the end", psEnd.Contains("player-script.js"));
    results["finalSnapshot"] = new JsonObject
    {
        ["money"] = svc.Snapshot.Player?.Value.Money, ["hacking"] = svc.Snapshot.Player?.Value.Hacking, ["hackedTotal"] = svc.Snapshot.HackedTotal,
        ["rootedHosts"] = svc.Snapshot.Network?.Value.Hosts.Count(h => h.Rooted), ["totalRam"] = svc.Snapshot.Resources?.TotalRam,
    };
Done:;
}
catch (Exception e)
{
    failures++;
    Note("HARNESS ERROR: " + e);
}
finally
{
    DumpActivity();
    results["checks"] = checks;
    results["failures"] = failures;
    File.WriteAllText(Path.Combine(outDir, "results.json"), results.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    lock (transcript) File.WriteAllLines(Path.Combine(outDir, "transcript.txt"), transcript);
    try { await Drive("exit"); } catch { }
    if (svc is not null) await svc.DisposeAsync();
    try { Directory.Delete(dataDir, true); } catch { }
}
Console.WriteLine($"{checks.Count - failures}/{checks.Count} checks passed");
return failures == 0 ? 0 : 1;
