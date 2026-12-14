using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SynthNode.Application.Persistence;
using SynthNode.Application.RemoteApi;

namespace SynthNode.Application.Deployment;

public enum FileState { Current, Outdated, Modified, Missing, Foreign }

public sealed record FileInspection(string Path, FileState State, string? PresentHash, string ExpectedHash);

public enum InstallationStatus { NotInstalled, Current, UpdateAvailable, NeedsRepair, Conflict }

public sealed record InstallationReport(
    string Host,
    InstallationStatus Status,
    string? InstalledVersion,
    IReadOnlyList<FileInspection> Files,
    IReadOnlyList<string> UnrecognisedFiles,
    bool HasPairingData,
    string Summary)
{
    public IEnumerable<FileInspection> With(FileState s) => Files.Where(f => f.State == s);
}

public sealed record RamMeasurement(string Path, double Measured, double? Expected)
{
    public bool Matches => Expected is null || Math.Abs(Measured - Expected.Value) < 0.005;
}

public sealed record DeployOptions(bool ReplaceModified = false, bool ReplaceForeign = false, bool MeasureRam = true);

public sealed record DeploymentResult(
    string Host,
    bool Success,
    IReadOnlyList<string> Written,
    IReadOnlyList<string> Unchanged,
    IReadOnlyList<string> Failed,
    IReadOnlyList<RamMeasurement> Ram,
    string Summary);

public sealed record RemovalResult(IReadOnlyList<string> Deleted, IReadOnlyList<string> Kept, IReadOnlyList<string> Failed, string Summary);

/// <summary>
/// Deploys SynthNode's runtime through the official Remote API with manifests, SHA-256 verification,
/// native RAM measurement and ownership records. Never overwrites or deletes a file only because its
/// path looks like a SynthNode path: overwriting a modified or foreign file needs an explicit option.
/// Remote hosts are only deployed to after the in-game probe reports root access on them.
/// </summary>
public sealed class DeploymentService(RemoteApiHub hub, ArtifactCatalog catalog, Database db, Func<string> configJson)
{
    public ArtifactCatalog Catalog => catalog;

    private IEnumerable<ArtifactFile> FilesFor(string host) => host == "home" ? catalog.Files : catalog.Files.Where(f => f.DeployToAllHosts);

    /// <summary>Hashes previously deployed by SynthNode per path (desktop record and game-side record).</summary>
    private async Task<(Dictionary<string, HashSet<string>> Owned, string? Version)> OwnershipAsync(IRemoteApi api, string host, IReadOnlyList<string> names, CancellationToken ct)
    {
        var owned = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        string? version = null;
        void Add(JsonElement files)
        {
            foreach (var p in files.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String)
                {
                    if (!owned.TryGetValue(p.Name, out var set)) owned[p.Name] = set = new HashSet<string>(StringComparer.Ordinal);
                    set.Add(p.Value.GetString()!);
                }
        }
        var rec = db.Installation(host);
        if (rec is not null)
        {
            using var d = JsonDocument.Parse(rec.FilesJson);
            Add(d.RootElement);
            version = rec.RuntimeVersion;
        }
        if (names.Contains(ArtifactCatalog.InstallRecordFile))
        {
            try
            {
                using var d = JsonDocument.Parse(await api.GetFileAsync(host, ArtifactCatalog.InstallRecordFile, ct).ConfigureAwait(false));
                if (d.RootElement.TryGetProperty("owner", out var o) && o.GetString() == "synthnode" && d.RootElement.TryGetProperty("files", out var files))
                {
                    Add(files);
                    version ??= d.RootElement.TryGetProperty("runtimeVersion", out var v) ? v.GetString() : null;
                }
            }
            catch (Exception e) when (e is JsonException or RemoteApiException) { /* unreadable record: treat as absent */ }
        }
        return (owned, version);
    }

    public async Task<InstallationReport> InspectAsync(string host = "home", CancellationToken ct = default)
    {
        var api = hub.Require();
        var names = await api.GetFileNamesAsync(host, ct).ConfigureAwait(false);
        var (owned, version) = await OwnershipAsync(api, host, names, ct).ConfigureAwait(false);
        var files = new List<FileInspection>();
        foreach (var f in FilesFor(host))
        {
            if (!names.Contains(f.Path)) { files.Add(new(f.Path, FileState.Missing, null, f.Sha256)); continue; }
            var present = ArtifactCatalog.Sha256Hex((await api.GetFileAsync(host, f.Path, ct).ConfigureAwait(false)).Replace("\r\n", "\n"));
            FileState state;
            if (present == f.Sha256) state = FileState.Current;
            else if (owned.TryGetValue(f.Path, out var hashes) && hashes.Contains(present)) state = FileState.Outdated;
            else if (owned.ContainsKey(f.Path)) state = FileState.Modified;
            else state = FileState.Foreign;
            files.Add(new(f.Path, state, present, f.Sha256));
        }
        var unrecognised = names.Where(n => n.StartsWith("synthnode/", StringComparison.Ordinal) && catalog.Find(n) is null && !ArtifactCatalog.GeneratedFiles.Contains(n)).ToList();
        var hasPairing = names.Contains(ArtifactCatalog.CredentialFile);
        var anyPresent = files.Any(f => f.State != FileState.Missing);
        InstallationStatus status;
        if (!anyPresent && owned.Count == 0) status = InstallationStatus.NotInstalled;
        else if (files.Any(f => f.State == FileState.Foreign)) status = InstallationStatus.Conflict;
        else if (files.Any(f => f.State is FileState.Modified or FileState.Missing)) status = InstallationStatus.NeedsRepair;
        else if (files.Any(f => f.State == FileState.Outdated)) status = InstallationStatus.UpdateAvailable;
        else status = InstallationStatus.Current;
        var summary = status switch
        {
            InstallationStatus.NotInstalled => "SynthNode is not installed in this game.",
            InstallationStatus.Current => $"SynthNode runtime {catalog.RuntimeVersion} is installed and verified ({files.Count} files).",
            InstallationStatus.UpdateAvailable => $"Installed runtime {version ?? "(unknown)"} can be updated to {catalog.RuntimeVersion} ({files.Count(f => f.State == FileState.Outdated)} file(s)).",
            InstallationStatus.NeedsRepair => $"Installation needs repair: {files.Count(f => f.State == FileState.Missing)} missing, {files.Count(f => f.State == FileState.Modified)} modified.",
            _ => $"{files.Count(f => f.State == FileState.Foreign)} file(s) at SynthNode paths were not created by SynthNode. They are left untouched unless you choose to replace them.",
        };
        return new InstallationReport(host, status, version, files, unrecognised, hasPairing, summary);
    }

    public async Task<DeploymentResult> DeployAsync(string host = "home", DeployOptions? options = null, CancellationToken ct = default)
    {
        options ??= new DeployOptions();
        var api = hub.Require();
        var report = await InspectAsync(host, ct).ConfigureAwait(false);
        var blocked = report.Files.Where(f => (f.State == FileState.Foreign && !options.ReplaceForeign) || (f.State == FileState.Modified && !options.ReplaceModified)).ToList();
        if (blocked.Count > 0)
            return new DeploymentResult(host, false, [], [], blocked.Select(b => b.Path).ToList(), [],
                $"Nothing was written: {blocked.Count} file(s) are {(blocked.Any(b => b.State == FileState.Foreign) ? "not owned by SynthNode" : "modified since deployment")}: {string.Join(", ", blocked.Select(b => b.Path))}. Confirm replacement to continue.");

        var written = new List<string>();
        var unchanged = new List<string>();
        var failed = new List<string>();
        foreach (var f in report.Files)
        {
            if (f.State == FileState.Current) { unchanged.Add(f.Path); continue; }
            var artifact = catalog.Find(f.Path)!;
            try
            {
                await api.PushFileAsync(host, f.Path, artifact.Content, ct).ConfigureAwait(false);
                written.Add(f.Path);
            }
            catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException)
            {
                failed.Add($"{f.Path}: {e.Message}");
            }
        }
        if (host == "home")
        {
            try { await api.PushFileAsync(host, ArtifactCatalog.ConfigFile, configJson(), ct).ConfigureAwait(false); }
            catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException) { failed.Add($"{ArtifactCatalog.ConfigFile}: {e.Message}"); }
        }

        // Verify every file by reading it back.
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in FilesFor(host))
        {
            try
            {
                var back = ArtifactCatalog.Sha256Hex((await api.GetFileAsync(host, f.Path, ct).ConfigureAwait(false)).Replace("\r\n", "\n"));
                if (back != f.Sha256) failed.Add($"{f.Path}: verification failed (hash mismatch after write)");
                else hashes[f.Path] = back;
            }
            catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException)
            {
                failed.Add($"{f.Path}: verification failed ({e.Message})");
            }
        }

        var deploymentId = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var filesJson = JsonSerializer.Serialize(hashes);
        if (hashes.Count > 0)
        {
            db.SaveInstallation(new InstallationRecord(host, catalog.RuntimeVersion, filesJson, DateTimeOffset.UtcNow, deploymentId));
            var record = new JsonObject
            {
                ["owner"] = "synthnode",
                ["format"] = 1,
                ["runtimeVersion"] = catalog.RuntimeVersion,
                ["deploymentId"] = deploymentId,
                ["deployedAt"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["files"] = JsonNode.Parse(filesJson),
            };
            try { await api.PushFileAsync(host, ArtifactCatalog.InstallRecordFile, record.ToJsonString(), ct).ConfigureAwait(false); }
            catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException) { failed.Add($"{ArtifactCatalog.InstallRecordFile}: {e.Message}"); }
        }

        var ram = new List<RamMeasurement>();
        if (options.MeasureRam && failed.Count == 0)
        {
            foreach (var f in FilesFor(host).Where(f => f.IsExecutable))
            {
                try { ram.Add(new RamMeasurement(f.Path, await api.CalculateRamAsync(host, f.Path, ct).ConfigureAwait(false), f.ExpectedRam)); }
                catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException) { failed.Add($"{f.Path}: RAM measurement failed ({e.Message})"); }
            }
        }
        var ok = failed.Count == 0;
        var summary = ok
            ? $"Deployed runtime {catalog.RuntimeVersion} to {host}: {written.Count} written, {unchanged.Count} already current, all {hashes.Count} verified by SHA-256."
            : $"Deployment to {host} incomplete: {failed.Count} problem(s). {written.Count} file(s) were written; the installation can be repaired by deploying again.";
        return new DeploymentResult(host, ok, written, unchanged, failed, ram, summary);
    }

    /// <summary>Remove verified SynthNode files. Foreign files are never removed; modified files only on request.</summary>
    public async Task<RemovalResult> RemoveAsync(string host = "home", bool includeModified = false, bool includePairingData = false, CancellationToken ct = default)
    {
        var api = hub.Require();
        var report = await InspectAsync(host, ct).ConfigureAwait(false);
        var deleted = new List<string>();
        var kept = new List<string>();
        var failed = new List<string>();
        async Task Del(string path)
        {
            try { await api.DeleteFileAsync(host, path, ct).ConfigureAwait(false); deleted.Add(path); }
            catch (Exception e) when (e is RemoteApiException or IOException or TimeoutException) { failed.Add($"{path}: {e.Message}"); }
        }
        foreach (var f in report.Files)
        {
            if (f.State == FileState.Missing) continue;
            if (f.State is FileState.Current or FileState.Outdated || (f.State == FileState.Modified && includeModified)) await Del(f.Path).ConfigureAwait(false);
            else kept.Add(f.Path);
        }
        var names = await api.GetFileNamesAsync(host, ct).ConfigureAwait(false);
        foreach (var g in new[] { ArtifactCatalog.ConfigFile, ArtifactCatalog.InstallRecordFile })
            if (names.Contains(g) && failed.Count == 0) await Del(g).ConfigureAwait(false);
        if (includePairingData)
            foreach (var g in new[] { ArtifactCatalog.IdentityFile, ArtifactCatalog.CredentialFile })
                if (names.Contains(g)) await Del(g).ConfigureAwait(false);
        if (failed.Count == 0) db.DeleteInstallation(host);
        kept.AddRange(report.UnrecognisedFiles);
        return new RemovalResult(deleted, kept, failed,
            failed.Count == 0 ? $"Removed {deleted.Count} SynthNode file(s) from {host}; {kept.Count} file(s) not owned by SynthNode were kept."
                              : $"Removal incomplete: {string.Join("; ", failed)}");
    }

    /// <summary>Measure the native RAM of every executable on home without deploying.</summary>
    public async Task<IReadOnlyList<RamMeasurement>> MeasureRamAsync(CancellationToken ct = default)
    {
        var api = hub.Require();
        var list = new List<RamMeasurement>();
        foreach (var f in catalog.Files.Where(f => f.IsExecutable))
            list.Add(new RamMeasurement(f.Path, await api.CalculateRamAsync("home", f.Path, ct).ConfigureAwait(false), f.ExpectedRam));
        return list;
    }
}
