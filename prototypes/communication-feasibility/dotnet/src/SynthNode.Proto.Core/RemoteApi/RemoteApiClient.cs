using System.Text.Json;
using System.Text.Json.Nodes;

namespace SynthNode.Proto.Core.RemoteApi;

public sealed class RemoteApiException(string method, string message) : Exception($"{method}: {message}")
{
    public string Method { get; } = method;
    public string GameError { get; } = message;
}

public sealed record RemoteFileMetadata(string Filename, long Size, double Atime, double Btime, double Mtime);

/// <summary>Operations of Bitburner's official Remote API used by the prototype.</summary>
public interface IRemoteApi
{
    bool IsConnected { get; }
    Task PushFileAsync(string server, string filename, string content, CancellationToken ct = default);
    Task<string> GetFileAsync(string server, string filename, CancellationToken ct = default);
    Task<RemoteFileMetadata> GetFileMetadataAsync(string server, string filename, CancellationToken ct = default);
    Task<IReadOnlyList<RemoteFileMetadata>> GetAllFileMetadataAsync(string server, CancellationToken ct = default);
    Task<IReadOnlyList<(string Filename, string Content)>> GetAllFilesAsync(string server, CancellationToken ct = default);
    Task DeleteFileAsync(string server, string filename, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetFileNamesAsync(string server, CancellationToken ct = default);
    Task<double> CalculateRamAsync(string server, string filename, CancellationToken ct = default);
    Task<JsonElement> CallRawAsync(string method, JsonNode? @params, CancellationToken ct = default);
}

/// <summary>
/// JSON-RPC-like client for the Remote API. In this API the *game* is the WebSocket client and the
/// external tool is the server, so this class works over whatever socket the host accepted.
/// Verified against bitburner-src v3.0.2 src/RemoteFileAPI: request {jsonrpc,id,method,params};
/// success {jsonrpc,id,result}; error {jsonrpc,id,error:string}.
/// </summary>
public sealed class RemoteApiClient : IRemoteApi
{
    private readonly Func<string, CancellationToken, Task> _send;
    private readonly TimeSpan _timeout;
    private readonly object _gate = new();
    private readonly Dictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private int _nextId;
    private bool _connected = true;

    public RemoteApiClient(Func<string, CancellationToken, Task> send, TimeSpan? timeout = null)
    {
        _send = send;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public bool IsConnected { get { lock (_gate) return _connected; } }

    /// <summary>Number of responses that matched no pending request.</summary>
    public int UncorrelatedResponses { get; private set; }

    public void HandleText(string text)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(text);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            UncorrelatedResponses++;
            return;
        }
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number || !idEl.TryGetInt32(out var id))
        {
            UncorrelatedResponses++;
            return;
        }
        TaskCompletionSource<JsonElement>? tcs;
        lock (_gate)
        {
            if (!_pending.Remove(id, out tcs)) { UncorrelatedResponses++; return; }
        }
        tcs.TrySetResult(root);
    }

    public void MarkDisconnected()
    {
        List<TaskCompletionSource<JsonElement>> pending;
        lock (_gate)
        {
            _connected = false;
            pending = _pending.Values.ToList();
            _pending.Clear();
        }
        foreach (var p in pending) p.TrySetException(new IOException("Remote API connection closed"));
    }

    public async Task<JsonElement> CallRawAsync(string method, JsonNode? @params, CancellationToken ct = default)
    {
        int id;
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (!_connected) throw new IOException("Remote API not connected");
            id = ++_nextId;
            _pending[id] = tcs;
        }
        var req = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (@params is not null) req["params"] = @params;
        try
        {
            await _send(req.ToJsonString(), ct).ConfigureAwait(false);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_timeout);
            using (cts.Token.Register(() => tcs.TrySetException(new TimeoutException($"{method}: no response within {_timeout.TotalSeconds:0.#} s"))))
            {
                var resp = await tcs.Task.ConfigureAwait(false);
                if (resp.TryGetProperty("error", out var err))
                    throw new RemoteApiException(method, err.ValueKind == JsonValueKind.String ? err.GetString()! : err.GetRawText());
                if (!resp.TryGetProperty("result", out var result))
                    throw new RemoteApiException(method, "response has neither result nor error");
                return result;
            }
        }
        finally
        {
            lock (_gate) _pending.Remove(id);
        }
    }

    private static JsonObject FileParams(string server, string filename) => new() { ["server"] = server, ["filename"] = filename };

    public async Task PushFileAsync(string server, string filename, string content, CancellationToken ct = default)
    {
        var p = FileParams(server, filename);
        p["content"] = content;
        var r = await CallRawAsync("pushFile", p, ct).ConfigureAwait(false);
        if (r.ValueKind != JsonValueKind.String || r.GetString() != "OK") throw new RemoteApiException("pushFile", $"unexpected result {r.GetRawText()}");
    }

    public async Task<string> GetFileAsync(string server, string filename, CancellationToken ct = default)
    {
        var r = await CallRawAsync("getFile", FileParams(server, filename), ct).ConfigureAwait(false);
        return r.ValueKind == JsonValueKind.String ? r.GetString()! : throw new RemoteApiException("getFile", "result is not a string");
    }

    public async Task<RemoteFileMetadata> GetFileMetadataAsync(string server, string filename, CancellationToken ct = default) =>
        ParseMetadata(await CallRawAsync("getFileMetadata", FileParams(server, filename), ct).ConfigureAwait(false));

    public async Task<IReadOnlyList<RemoteFileMetadata>> GetAllFileMetadataAsync(string server, CancellationToken ct = default)
    {
        var r = await CallRawAsync("getAllFileMetadata", new JsonObject { ["server"] = server }, ct).ConfigureAwait(false);
        return r.EnumerateArray().Select(ParseMetadata).ToList();
    }

    public async Task<IReadOnlyList<(string Filename, string Content)>> GetAllFilesAsync(string server, CancellationToken ct = default)
    {
        var r = await CallRawAsync("getAllFiles", new JsonObject { ["server"] = server }, ct).ConfigureAwait(false);
        return r.EnumerateArray().Select(e => (e.GetProperty("filename").GetString() ?? "", e.GetProperty("content").GetString() ?? "")).ToList();
    }

    public async Task DeleteFileAsync(string server, string filename, CancellationToken ct = default) =>
        await CallRawAsync("deleteFile", FileParams(server, filename), ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<string>> GetFileNamesAsync(string server, CancellationToken ct = default)
    {
        var r = await CallRawAsync("getFileNames", new JsonObject { ["server"] = server }, ct).ConfigureAwait(false);
        return r.EnumerateArray().Select(e => e.GetString() ?? "").ToList();
    }

    public async Task<double> CalculateRamAsync(string server, string filename, CancellationToken ct = default)
    {
        var r = await CallRawAsync("calculateRam", FileParams(server, filename), ct).ConfigureAwait(false);
        return r.ValueKind == JsonValueKind.Number ? r.GetDouble() : throw new RemoteApiException("calculateRam", "result is not a number");
    }

    private static RemoteFileMetadata ParseMetadata(JsonElement e) => new(
        e.GetProperty("filename").GetString() ?? "",
        e.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var sz) ? sz : -1,
        Num(e, "atime"), Num(e, "btime"), Num(e, "mtime"));

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
}
