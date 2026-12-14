using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SynthNode.Proto.Host;

/// <summary>Line-oriented console interface. The same commands can be scripted with --commands.</summary>
public sealed class ConsoleCommands(PrototypeController c)
{
    public const string Help = """
        Remote API (game must be connected via Options > Remote API):
          deploy            push prototype scripts + pairing file to home, verify by SHA-256
          verify            re-read deployed files and compare with the originals
          list              list prototype-owned files on home
          ram               game-native RAM of each prototype script (calculateRam)
          update            push a modified worker.js, verify, then restore the original
          probe             record Remote API error behaviour (unknown method, bad params)
          preserve          compare unrelated-file metadata digest with the pre-deploy baseline
          remove            delete prototype-owned files (running scripts cannot be deleted)
        Runtime (start it in game: run synthnode-proto/runtime-a.js or runtime-b.js):
          ping | telemetry | log <text> | worker <n> [delayMs] [timeoutSec]
          cmd <name> [json-args] [timeoutSec]   send any command name (to test rejection)
          dup               resend the previous command with the same id
          drop              close the runtime connection from the desktop side
          rotate-key        generate a new pairing key (revokes the old one)
        Other:
          status | wait-remote <s> | wait-runtime <s> | wait-telemetry <n> <s> | sleep <s>
          report <path>     write collected evidence as JSON | help | quit
        """;

    /// <summary>Execute one command line. Returns false when the user asked to quit.</summary>
    public async Task<bool> ExecuteAsync(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#')) return true;
        var space = trimmed.IndexOf(' ');
        var verb = (space < 0 ? trimmed : trimmed[..space]).ToLowerInvariant();
        var rest = space < 0 ? "" : trimmed[(space + 1)..].Trim();
        var parts = rest.Length == 0 ? Array.Empty<string>() : rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        try
        {
            switch (verb)
            {
                case "quit": case "exit": return false;
                case "help": Console.WriteLine(Help); break;
                case "status": Console.WriteLine(c.Status()); break;
                case "deploy": await c.DeployAsync(); break;
                case "verify": await c.VerifyAsync(); break;
                case "list": await c.ListAsync(); break;
                case "ram": await c.RamAsync(); break;
                case "update": await c.UpdateAsync(); break;
                case "probe": await c.RemoteProbeAsync(); break;
                case "preserve": await c.PreservationCheckAsync(); break;
                case "remove": await c.RemoveAsync(); break;
                case "ping": c.SendCommand("ping", null, TimeSpan.FromSeconds(5)); break;
                case "telemetry": c.SendCommand("telemetry.now", null, TimeSpan.FromSeconds(10)); break;
                case "log": c.SendCommand("log.write", new JsonObject { ["text"] = rest }, TimeSpan.FromSeconds(5)); break;
                case "worker":
                {
                    var n = parts.Length > 0 ? int.Parse(parts[0], CultureInfo.InvariantCulture) : 1000;
                    var delay = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
                    var timeout = parts.Length > 2 ? double.Parse(parts[2], CultureInfo.InvariantCulture) : 15;
                    c.SendCommand("worker.start", new JsonObject { ["n"] = n, ["delayMs"] = delay }, TimeSpan.FromSeconds(timeout));
                    break;
                }
                case "cmd":
                {
                    var name = parts.Length > 0 ? parts[0] : throw new ArgumentException("cmd <name> [json-args] [timeoutSec]");
                    var args = parts.Length > 1 ? JsonNode.Parse(parts[1])?.AsObject() : null;
                    var timeout = parts.Length > 2 ? double.Parse(parts[2], CultureInfo.InvariantCulture) : 5;
                    c.SendCommand(name, args, TimeSpan.FromSeconds(timeout));
                    break;
                }
                case "dup": c.ResendLast(); break;
                case "drop": c.DropRuntime(); break;
                case "rotate-key": c.RotateKey(); break;
                case "sleep": await Task.Delay(TimeSpan.FromSeconds(double.Parse(parts[0], CultureInfo.InvariantCulture))); break;
                case "wait-remote": await WaitAsync(() => c.RemoteConnected, parts, "Remote API connection"); break;
                case "wait-runtime": await WaitAsync(() => c.RuntimeAuthenticated, parts, "authenticated runtime"); break;
                case "wait-telemetry":
                {
                    var target = c.TelemetryCount + int.Parse(parts[0], CultureInfo.InvariantCulture);
                    await WaitAsync(() => c.TelemetryCount >= target, parts.Skip(1).ToArray(), $"{parts[0]} more telemetry messages");
                    break;
                }
                case "report":
                {
                    var path = parts.Length > 0 ? rest : "prototype-report.json";
                    await File.WriteAllTextAsync(path, c.BuildReport().ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                    c.Log.Info("report", $"evidence written to {path}");
                    break;
                }
                default: Console.WriteLine($"unknown command '{verb}' (try help)"); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            c.Log.Error("console", $"{verb}: {e.Message}");
        }
        c.Log.Info("console", $"done {verb}");
        return true;
    }

    private async Task WaitAsync(Func<bool> condition, string[] parts, string what)
    {
        var seconds = parts.Length > 0 ? double.Parse(parts[0], CultureInfo.InvariantCulture) : 60;
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(100);
        if (condition()) c.Log.Info("console", $"{what}: ready");
        else c.Log.Error("console", $"timed out after {seconds} s waiting for {what}");
    }
}
