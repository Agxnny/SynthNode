using System.Net;

namespace SynthNode.Proto.Host;

/// <summary>Command-line options. Every network listener is restricted to loopback.</summary>
public sealed class PrototypeOptions
{
    public int RemoteApiPort { get; set; } = 12525;
    public int RuntimePort { get; set; } = 12526;
    public IPAddress Bind { get; set; } = IPAddress.Loopback;
    public string? NetscriptDir { get; set; }
    public string PairingFile { get; set; } = SynthNode.Proto.Core.Auth.PairingCredential.DefaultPath();
    public bool RotateKey { get; set; }
    public int ResultPort { get; set; } = 7321;
    public string? CommandFile { get; set; }
    public List<string> AllowedOrigins { get; } = new();
    public bool AllowAnyOrigin { get; set; }

    public string RuntimeUrl => $"ws://{(Bind.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "[::1]" : "127.0.0.1")}:{RuntimePort}/runtime";

    public static PrototypeOptions Parse(string[] args)
    {
        var o = new PrototypeOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--remote-api-port": o.RemoteApiPort = int.Parse(Next()); break;
                case "--runtime-port": o.RuntimePort = int.Parse(Next()); break;
                case "--bind":
                    var ip = IPAddress.Parse(Next());
                    if (!IPAddress.IsLoopback(ip)) throw new ArgumentException("the prototype only binds to loopback addresses");
                    o.Bind = ip;
                    break;
                case "--netscript-dir": o.NetscriptDir = Next(); break;
                case "--pairing-file": o.PairingFile = Next(); break;
                case "--rotate-key": o.RotateKey = true; break;
                case "--result-port": o.ResultPort = int.Parse(Next()); break;
                case "--commands": o.CommandFile = Next(); break;
                case "--allow-origin": o.AllowedOrigins.Add(Next()); break;
                case "--allow-any-origin": o.AllowAnyOrigin = true; break;
                case "-h": case "--help": throw new HelpRequestedException();
                default: throw new ArgumentException($"unknown option {args[i]}");
            }
        }
        if (o.ResultPort < 1) throw new ArgumentException("--result-port must be positive");
        return o;
    }

    public static string Usage => """
        SynthNode communication feasibility prototype (not production software)

        Options:
          --remote-api-port <n>   Port the game's Remote API connects to (default 12525)
          --runtime-port <n>      Port the in-game runtime connects to (default 12526)
          --bind <ip>             Loopback address to bind (default 127.0.0.1; non-loopback refused)
          --netscript-dir <dir>   Directory containing synthnode-proto/*.js (auto-detected)
          --pairing-file <path>   Pairing key location (default: per-user local app data)
          --rotate-key            Generate a new pairing key at start (revokes the old one)
          --result-port <n>       Netscript port used by workers/agents (default 7321)
          --commands <file>       Run console commands from a file, then continue on stdin
          --allow-origin <o>      Additional allowed WebSocket Origin for the runtime endpoint
          --allow-any-origin      Disable the runtime Origin allowlist (authentication still required)
        """;
}

public sealed class HelpRequestedException : Exception;
