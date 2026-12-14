using System.Net;
using SynthNode.Proto.Core.Diagnostics;
using SynthNode.Proto.Host;

PrototypeOptions options;
try
{
    options = PrototypeOptions.Parse(args);
}
catch (HelpRequestedException)
{
    Console.WriteLine(PrototypeOptions.Usage);
    return 0;
}
catch (Exception e) when (e is ArgumentException or FormatException)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine(PrototypeOptions.Usage);
    return 2;
}

var log = new EventLog(Console.Out);
var controller = new PrototypeController(options, log);

using var shutdown = new CancellationTokenSource();
var app = PrototypeHost.Build(options, controller, log, shutdown.Token);
await app.StartAsync();
log.Info("host", $"Remote API endpoint ws://{options.Bind}:{options.RemoteApiPort}  (in game: Options > Remote API, hostname 127.0.0.1, port {options.RemoteApiPort})");
log.Info("host", $"Runtime endpoint    {options.RuntimeUrl}");

using var ticker = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
var tickTask = Task.Run(async () =>
{
    while (await ticker.WaitForNextTickAsync()) controller.Tick();
});

var console = new ConsoleCommands(controller);
var keepGoing = true;
if (options.CommandFile is not null)
{
    foreach (var line in await File.ReadAllLinesAsync(options.CommandFile))
    {
        if (!line.TrimStart().StartsWith('#') && line.Trim().Length > 0) log.Info("console", $"> {line.Trim()}");
        if (!(keepGoing = await console.ExecuteAsync(line))) break;
    }
}
if (keepGoing)
{
    Console.WriteLine("Type 'help' for commands.");
    string? input;
    while ((input = await Task.Run(Console.ReadLine)) is not null)
        if (!await console.ExecuteAsync(input)) break;
}

controller.Shutdown();
await Task.Delay(500); // let close frames flush
shutdown.Cancel();
ticker.Dispose();
await app.StopAsync();
return 0;
