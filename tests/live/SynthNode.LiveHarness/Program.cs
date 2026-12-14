// SynthNode live integrated test.
//
// Runs the real desktop application services (the same SynthNodeService the Avalonia UI uses) and a
// local browser build of Bitburner in headless Chromium (fresh profile = disposable save). The
// browser is driven only through player-level actions (Options › Remote API, Terminal, reload).
// The pairing code is read from the Terminal, exactly as a player would copy it.
//
// Usage: dotnet run -- --dist <bitburner-src root> --out <evidence dir> [--minutes 6]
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
