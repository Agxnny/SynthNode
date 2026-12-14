using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Auth;
using SynthNode.Proto.Core.Diagnostics;

namespace SynthNode.Proto.Core.RemoteApi;

public sealed record PrototypeFile(string GamePath, string Content)
{
    public string Sha256 => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Content))).ToLowerInvariant();
}

public sealed record DeployReport(int Pushed, int Verified, IReadOnlyList<string> Mismatched, IReadOnlyList<string> Refused);

/// <summary>Digest of files outside the prototype prefix: ContentDigest covers names + contents, MetadataDigest names + sizes + mtimes.</summary>
public sealed record UnrelatedSnapshot(int Count, string ContentDigest, string MetadataDigest);

/// <summary>
/// Deploys, verifies, measures and removes prototype-owned files through the official Remote API.
/// Ownership rules: only paths under <see cref="Prefix"/>; never overwrite or delete a file at such a
/// path unless it carries the prototype ownership marker. Unrelated files are only enumerated by
/// metadata to prove they were not modified.
/// </summary>
public sealed class PrototypeDeployer
{
    public const string Prefix = "synthnode-proto/";
    public const string ScriptMarker = "synthnode-proto:owned";
    public const string PairingPath = "synthnode-proto/pairing.txt";
    public const string Server = "home";

    private readonly IRemoteApi _api;
    private readonly EventLog _log;

    public PrototypeDeployer(IRemoteApi api, EventLog log)
    {
        _api = api;
        _log = log;
    }

    public static bool IsOwnedPath(string path) =>
        path.StartsWith(Prefix, StringComparison.Ordinal) && !path.Contains("..", StringComparison.Ordinal);

    public static bool HasOwnershipMarker(string path, string content) =>
        path == PairingPath
            ? content.Contains("\"owner\":\"synthnode-proto\"", StringComparison.Ordinal)
            : content.Contains(ScriptMarker, StringComparison.Ordinal);

    /// <summary>Load prototype scripts from the repository's netscript directory.</summary>
    public static IReadOnlyList<PrototypeFile> LoadScripts(string netscriptDir)
    {
        var dir = Path.Combine(netscriptDir, "synthnode-proto");
        return Directory.GetFiles(dir, "*.js").OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => new PrototypeFile(Prefix + Path.GetFileName(f), File.ReadAllText(f).Replace("\r\n", "\n")))
            .ToList();
    }

    public static PrototypeFile BuildPairingFile(PairingCredential cred, string runtimeUrl, int resultPort, string deploymentId) =>
        new(PairingPath, new JsonObject
        {
            ["owner"] = "synthnode-proto",
            ["url"] = runtimeUrl,
            ["key"] = cred.ToBase64(),
            ["resultPort"] = resultPort,
            ["deploymentId"] = deploymentId,
        }.ToJsonString());

    /// <summary>
    /// Digest every file outside the prototype prefix. Contents are hashed in memory only and never
    /// logged. Two digests are kept because Bitburner updates mtime on any write, even an identical one.
    /// </summary>
    public async Task<UnrelatedSnapshot> SnapshotUnrelatedAsync(CancellationToken ct = default)
    {
        var files = (await _api.GetAllFilesAsync(Server, ct)).Where(f => !IsOwnedPath(f.Filename))
            .OrderBy(f => f.Filename, StringComparer.Ordinal).ToList();
        var contentLines = files.Select(f => $"{f.Filename}|{new PrototypeFile(f.Filename, f.Content).Sha256}");
        var meta = (await _api.GetAllFileMetadataAsync(Server, ct)).Where(m => !IsOwnedPath(m.Filename))
            .OrderBy(m => m.Filename, StringComparer.Ordinal).Select(m => $"{m.Filename}|{m.Size}|{m.Mtime}");
        return new UnrelatedSnapshot(files.Count, Digest(contentLines), Digest(meta));
    }

    private static string Digest(IEnumerable<string> lines) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))))[..16].ToLowerInvariant();

    public async Task<DeployReport> DeployAsync(IReadOnlyList<PrototypeFile> files, CancellationToken ct = default)
    {
        var existing = (await _api.GetFileNamesAsync(Server, ct)).ToHashSet(StringComparer.Ordinal);
        var refused = new List<string>();
        var pushed = 0;
        foreach (var f in files)
        {
            if (!IsOwnedPath(f.GamePath)) { refused.Add(f.GamePath); continue; }
            if (existing.Contains(f.GamePath))
            {
                var current = await _api.GetFileAsync(Server, f.GamePath, ct);
                if (!HasOwnershipMarker(f.GamePath, current))
                {
                    _log.Error("deploy", $"refusing to overwrite {f.GamePath}: existing file lacks the prototype ownership marker");
                    refused.Add(f.GamePath);
                    continue;
                }
            }
            await _api.PushFileAsync(Server, f.GamePath, f.Content, ct);
            pushed++;
            _log.Info("deploy", f.GamePath == PairingPath ? $"pushed {f.GamePath} (pairing credential; contents not logged)" : $"pushed {f.GamePath} ({f.Content.Length} chars, sha256 {f.Sha256[..12]})");
        }
        var (verified, mismatched) = await VerifyAsync(files.Where(f => !refused.Contains(f.GamePath)).ToList(), ct);
        return new DeployReport(pushed, verified, mismatched, refused);
    }

    public async Task<(int Verified, IReadOnlyList<string> Mismatched)> VerifyAsync(IReadOnlyList<PrototypeFile> files, CancellationToken ct = default)
    {
        var mismatched = new List<string>();
        var verified = 0;
        foreach (var f in files)
        {
            var remote = await _api.GetFileAsync(Server, f.GamePath, ct);
            var remoteHash = new PrototypeFile(f.GamePath, remote).Sha256;
            if (remoteHash == f.Sha256) verified++;
            else
            {
                mismatched.Add(f.GamePath);
                _log.Error("verify", $"{f.GamePath}: retrieved sha256 {remoteHash[..12]} != local {f.Sha256[..12]}");
            }
        }
        _log.Info("verify", $"{verified}/{files.Count} files retrieved and matched by SHA-256");
        return (verified, mismatched);
    }

    public async Task<IReadOnlyList<string>> ListOwnedAsync(CancellationToken ct = default)
    {
        var names = await _api.GetFileNamesAsync(Server, ct);
        return names.Where(IsOwnedPath).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    public async Task<IReadOnlyDictionary<string, double?>> MeasureRamAsync(IEnumerable<string> scripts, CancellationToken ct = default)
    {
        var result = new SortedDictionary<string, double?>(StringComparer.Ordinal);
        foreach (var s in scripts.Where(s => s.EndsWith(".js", StringComparison.Ordinal)))
        {
            try
            {
                result[s] = await _api.CalculateRamAsync(Server, s, ct);
                _log.Info("ram", $"{s}: {result[s]:0.00} GB (game-native calculateRam)");
            }
            catch (RemoteApiException e)
            {
                result[s] = null;
                _log.Error("ram", $"{s}: {e.GameError}");
            }
        }
        return result;
    }

    /// <summary>Push a modified version of an owned script, verify it, and report metadata changes.</summary>
    public async Task<(bool Verified, double MtimeBefore, double MtimeAfter)> UpdateAsync(PrototypeFile updated, CancellationToken ct = default)
    {
        if (!IsOwnedPath(updated.GamePath)) throw new InvalidOperationException("not a prototype path");
        var before = await _api.GetFileMetadataAsync(Server, updated.GamePath, ct);
        var current = await _api.GetFileAsync(Server, updated.GamePath, ct);
        if (!HasOwnershipMarker(updated.GamePath, current)) throw new InvalidOperationException("existing file is not prototype-owned");
        await _api.PushFileAsync(Server, updated.GamePath, updated.Content, ct);
        var (verified, _) = await VerifyAsync(new[] { updated }, ct);
        var after = await _api.GetFileMetadataAsync(Server, updated.GamePath, ct);
        _log.Info("update", $"{updated.GamePath}: mtime {before.Mtime} -> {after.Mtime}, size {before.Size} -> {after.Size}");
        return (verified == 1, before.Mtime, after.Mtime);
    }

    /// <summary>Delete prototype-owned files. Files lacking the marker, or running scripts, are left in place.</summary>
    public async Task<(IReadOnlyList<string> Removed, IReadOnlyList<string> Kept)> RemoveAsync(CancellationToken ct = default)
    {
        var removed = new List<string>();
        var kept = new List<string>();
        foreach (var path in await ListOwnedAsync(ct))
        {
            var content = await _api.GetFileAsync(Server, path, ct);
            if (!HasOwnershipMarker(path, content))
            {
                kept.Add(path);
                _log.Error("remove", $"kept {path}: no ownership marker");
                continue;
            }
            try
            {
                await _api.DeleteFileAsync(Server, path, ct);
                removed.Add(path);
                _log.Info("remove", $"deleted {path}");
            }
            catch (RemoteApiException e)
            {
                kept.Add(path);
                _log.Error("remove", $"kept {path}: {e.GameError}");
            }
        }
        return (removed, kept);
    }
}
