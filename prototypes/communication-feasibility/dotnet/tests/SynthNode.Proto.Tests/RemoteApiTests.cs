using System.Text.Json;
using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Auth;
using SynthNode.Proto.Core.Diagnostics;
using SynthNode.Proto.Core.RemoteApi;

namespace SynthNode.Proto.Tests;

/// <summary>
/// In-memory stand-in for the game side of the Remote API, modelled on bitburner-src v3.0.2
/// src/RemoteFileAPI/MessageHandlers.ts (error strings copied from there).
/// </summary>
public sealed class FakeGameFiles
{
    public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> Mtime { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Running { get; } = new(StringComparer.Ordinal);
    public Func<string, string>? StoreTransform { get; set; }
    private double _clock = 1000;

    public string Handle(string request)
    {
        var req = JsonNode.Parse(request)!;
        var id = (int)req["id"]!;
        var p = req["params"];
        string? Str(string n) => p?[n]?.GetValue<string>();
        JsonNode? result;
        try
        {
            switch ((string?)req["method"])
            {
                case "pushFile":
                    Files[Str("filename")!] = StoreTransform is null ? Str("content")! : StoreTransform(Str("content")!);
                    Mtime[Str("filename")!] = ++_clock;
                    result = "OK";
                    break;
                case "getFile":
                    result = Files.TryGetValue(Str("filename") ?? throw new ArgumentException($"Invalid params: {p!.ToJsonString()}"), out var c)
                        ? c : throw new ArgumentException($"File does not exist. Filename: {Str("filename")}");
                    break;
                case "getFileMetadata":
                    result = Meta(Str("filename")!);
                    break;
                case "getFileNames":
                    result = new JsonArray(Files.Keys.Select(k => (JsonNode)k).ToArray());
                    break;
                case "getAllFiles":
                    result = new JsonArray(Files.Select(f => (JsonNode)new JsonObject { ["filename"] = f.Key, ["content"] = f.Value }).ToArray());
                    break;
                case "getAllFileMetadata":
                    result = new JsonArray(Files.Keys.Select(k => (JsonNode)Meta(k)).ToArray());
                    break;
                case "calculateRam":
                    result = Files.ContainsKey(Str("filename")!) ? 1.6 : throw new ArgumentException("File does not exist.");
                    break;
                case "deleteFile":
                    if (Running.Contains(Str("filename")!)) throw new ArgumentException("Cannot delete a script that is currently running!");
                    result = Files.Remove(Str("filename")!) ? "OK" : throw new ArgumentException("not found");
                    break;
                default:
                    throw new ArgumentException("Unknown message received");
            }
        }
        catch (ArgumentException e)
        {
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = e.Message }.ToJsonString();
        }
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString();
    }

    private JsonObject Meta(string f) => new()
    {
        ["filename"] = f, ["size"] = Files[f].Length, ["atime"] = 0, ["btime"] = 0, ["mtime"] = Mtime.GetValueOrDefault(f),
    };
}

public class RemoteApiClientTests
{
    private readonly List<string> _sent = new();

    [Fact]
    public async Task RequestsUseDocumentedJsonRpcShape()
    {
        RemoteApiClient? client = null;
        client = new RemoteApiClient((text, _) =>
        {
            _sent.Add(text);
            var id = (int)JsonNode.Parse(text)!["id"]!;
            client!.HandleText($$"""{"jsonrpc":"2.0","id":{{id}},"result":2.6}""");
            return Task.CompletedTask;
        });
        Assert.Equal(2.6, await client.CalculateRamAsync("home", "a.js"));
        var req = JsonNode.Parse(_sent.Single())!;
        Assert.Equal("2.0", (string?)req["jsonrpc"]);
        Assert.Equal("calculateRam", (string?)req["method"]);
        Assert.Equal("home", (string?)req["params"]!["server"]);
        Assert.Equal("a.js", (string?)req["params"]!["filename"]);
    }

    [Fact]
    public async Task StringErrorsBecomeRemoteApiExceptions()
    {
        RemoteApiClient? client = null;
        client = new RemoteApiClient((text, _) =>
        {
            var id = (int)JsonNode.Parse(text)!["id"]!;
            client!.HandleText($$"""{"jsonrpc":"2.0","id":{{id}},"error":"Unknown message received"}""");
            return Task.CompletedTask;
        });
        var e = await Assert.ThrowsAsync<RemoteApiException>(() => client.CallRawAsync("nope", null));
        Assert.Equal("Unknown message received", e.GameError);
    }

    [Fact]
    public async Task MissingResponseTimesOut()
    {
        var client = new RemoteApiClient((_, _) => Task.CompletedTask, TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAsync<TimeoutException>(() => client.GetFileNamesAsync("home"));
    }

    [Fact]
    public async Task DisconnectFailsPendingAndFutureCalls()
    {
        var client = new RemoteApiClient((_, _) => Task.CompletedTask, TimeSpan.FromSeconds(30));
        var pending = client.GetFileNamesAsync("home");
        client.MarkDisconnected();
        await Assert.ThrowsAsync<IOException>(() => pending);
        await Assert.ThrowsAsync<IOException>(() => client.GetFileNamesAsync("home"));
        Assert.False(client.IsConnected);
    }

    [Fact]
    public void UncorrelatedAndMalformedResponsesAreCounted()
    {
        var client = new RemoteApiClient((_, _) => Task.CompletedTask);
        client.HandleText("""{"jsonrpc":"2.0","id":99,"result":"OK"}""");
        client.HandleText("garbage");
        client.HandleText("""{"jsonrpc":"2.0","id":"1","result":"OK"}""");
        Assert.Equal(3, client.UncorrelatedResponses);
    }
}

public class PrototypeDeployerTests
{
    private readonly FakeGameFiles _game = new();
    private readonly PrototypeDeployer _deployer;
    private readonly RemoteApiClient _client;

    public PrototypeDeployerTests()
    {
        _client = new RemoteApiClient((text, _) =>
        {
            _client!.HandleText(_game.Handle(text));
            return Task.CompletedTask;
        });
        _deployer = new PrototypeDeployer(_client, new EventLog());
        _game.Files["player.js"] = "export async function main(ns) {}";
        _game.Files["notes.txt"] = "player notes";
    }

    private static PrototypeFile Script(string name, string body = "x") =>
        new($"synthnode-proto/{name}", $"// {PrototypeDeployer.ScriptMarker}\n{body}");

    [Fact]
    public async Task DeploysAndVerifiesOwnedFiles()
    {
        var files = new[] { Script("a.js"), Script("b.js") };
        var r = await _deployer.DeployAsync(files);
        Assert.Equal(2, r.Pushed);
        Assert.Equal(2, r.Verified);
        Assert.Empty(r.Mismatched);
        Assert.Equal(new[] { "synthnode-proto/a.js", "synthnode-proto/b.js" }, await _deployer.ListOwnedAsync());
    }

    [Fact]
    public async Task DetectsContentAlteredInStorage()
    {
        _game.StoreTransform = s => s.Replace("\n", "\r\n");
        var r = await _deployer.DeployAsync(new[] { Script("a.js") });
        Assert.Equal(new[] { "synthnode-proto/a.js" }, r.Mismatched);
    }

    [Fact]
    public async Task RefusesToOverwriteUnmarkedFileAtPrototypePath()
    {
        _game.Files["synthnode-proto/a.js"] = "player's own file";
        var r = await _deployer.DeployAsync(new[] { Script("a.js") });
        Assert.Equal(new[] { "synthnode-proto/a.js" }, r.Refused);
        Assert.Equal("player's own file", _game.Files["synthnode-proto/a.js"]);
    }

    [Fact]
    public async Task RefusesPathsOutsidePrefix()
    {
        var r = await _deployer.DeployAsync(new[] { new PrototypeFile("player.js", $"// {PrototypeDeployer.ScriptMarker}") });
        Assert.Equal(new[] { "player.js" }, r.Refused);
        Assert.Equal("export async function main(ns) {}", _game.Files["player.js"]);
    }

    [Theory]
    [InlineData("synthnode-proto/a.js", true)]
    [InlineData("synthnode-proto/../player.js", false)]
    [InlineData("player.js", false)]
    [InlineData("other/synthnode-proto/a.js", false)]
    public void OwnershipPathRules(string path, bool owned) => Assert.Equal(owned, PrototypeDeployer.IsOwnedPath(path));

    [Fact]
    public async Task RemoveDeletesOnlyMarkedFilesAndKeepsRunningScripts()
    {
        await _deployer.DeployAsync(new[] { Script("a.js"), Script("runtime.js") });
        _game.Files["synthnode-proto/player-notes.txt"] = "mine";
        _game.Running.Add("synthnode-proto/runtime.js");
        var (removed, kept) = await _deployer.RemoveAsync();
        Assert.Equal(new[] { "synthnode-proto/a.js" }, removed);
        Assert.Contains("synthnode-proto/runtime.js", kept);
        Assert.Contains("synthnode-proto/player-notes.txt", kept);
        Assert.True(_game.Files.ContainsKey("player.js"));
        Assert.True(_game.Files.ContainsKey("notes.txt"));
    }

    [Fact]
    public async Task UnrelatedSnapshotIsStableAcrossPrototypeActivity()
    {
        var before = await _deployer.SnapshotUnrelatedAsync();
        await _deployer.DeployAsync(new[] { Script("a.js") });
        await _deployer.RemoveAsync();
        var after = await _deployer.SnapshotUnrelatedAsync();
        Assert.Equal(2, before.Count);
        Assert.Equal(before, after);
        _game.Files["player.js"] += " ";
        Assert.NotEqual(before.ContentDigest, (await _deployer.SnapshotUnrelatedAsync()).ContentDigest);
    }

    [Fact]
    public async Task UpdatePushesNewVersionAndVerifies()
    {
        await _deployer.DeployAsync(new[] { Script("w.js") });
        var (ok, before, after) = await _deployer.UpdateAsync(Script("w.js", "y"));
        Assert.True(ok);
        Assert.True(after > before);
        Assert.EndsWith("y", _game.Files["synthnode-proto/w.js"]);
    }

    [Fact]
    public void PairingFileCarriesKeyButIsMarkedOwned()
    {
        var cred = PairingCredential.Generate();
        var f = PrototypeDeployer.BuildPairingFile(cred, "ws://127.0.0.1:12526/runtime", 7321, "dep");
        var doc = JsonNode.Parse(f.Content)!;
        Assert.Equal(PrototypeDeployer.PairingPath, f.GamePath);
        Assert.Equal(cred.ToBase64(), (string?)doc["key"]);
        Assert.True(PrototypeDeployer.HasOwnershipMarker(f.GamePath, f.Content));
    }
}
