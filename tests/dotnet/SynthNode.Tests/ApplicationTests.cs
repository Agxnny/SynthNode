using System.Text.Json;
using System.Text.Json.Nodes;
using SynthNode.Application.Deployment;
using SynthNode.Application.Persistence;
using SynthNode.Application.RemoteApi;
using SynthNode.Application.Runtime;
using SynthNode.Application.Security;
using SynthNode.Protocol;

namespace SynthNode.Tests;

/// <summary>In-memory Remote API: per-host files, optional write failures, RAM values from the manifest.</summary>
internal sealed class FakeRemoteApi : IRemoteApi
{
    public readonly Dictionary<string, Dictionary<string, string>> Hosts = new() { ["home"] = new() };
    public readonly HashSet<string> FailWrites = [];
    public readonly List<string> Deleted = [];
    public Func<string, double> Ram { get; set; } = _ => 1.6;
    public bool IsConnected { get; set; } = true;

    private Dictionary<string, string> H(string host) => Hosts.TryGetValue(host, out var h) ? h : throw new RemoteApiException("x", "Invalid hostname");

    public Task PushFileAsync(string server, string filename, string content, CancellationToken ct = default)
    {
        if (FailWrites.Contains(filename)) throw new RemoteApiException("pushFile", "write refused");
        H(server)[filename] = content;
        return Task.CompletedTask;
    }

    public Task<string> GetFileAsync(string server, string filename, CancellationToken ct = default) =>
        H(server).TryGetValue(filename, out var c) ? Task.FromResult(c) : throw new RemoteApiException("getFile", "File doesn't exist");

    public Task<RemoteFileMetadata> GetFileMetadataAsync(string server, string filename, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<RemoteFileMetadata>> GetAllFileMetadataAsync(string server, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<(string Filename, string Content)>> GetAllFilesAsync(string server, CancellationToken ct = default) =>
        throw new NotSupportedException("SynthNode must not retrieve whole file sets");

    public Task DeleteFileAsync(string server, string filename, CancellationToken ct = default)
    {
        if (!H(server).Remove(filename)) throw new RemoteApiException("deleteFile", "File doesn't exist");
        Deleted.Add($"{server}:{filename}");
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> GetFileNamesAsync(string server, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(H(server).Keys.ToList());

    public Task<double> CalculateRamAsync(string server, string filename, CancellationToken ct = default) => Task.FromResult(Ram(filename));
    public Task<JsonElement> CallRawAsync(string method, JsonNode? @params, CancellationToken ct = default) => throw new NotSupportedException();
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "synthnode-tests-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}

public sealed class DeploymentTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly Database _db;
    private readonly FakeRemoteApi _api = new();
    private readonly DeploymentService _svc;
    private readonly ArtifactCatalog _catalog = ArtifactCatalog.LoadEmbedded();

    public DeploymentTests()
    {
        _db = new Database(Path.Combine(_dir.Path, "t.db"));
        var hub = new RemoteApiHub();
        hub.AttachForTesting(_api);
        _api.Ram = f => _catalog.Find(f)?.ExpectedRam ?? 0;
        _svc = new DeploymentService(hub, _catalog, _db, () => "{\"owner\":\"synthnode\",\"format\":1}");
    }

    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    [Fact]
    public void Catalog_contains_the_kernel_workers_and_hashes()
    {
        Assert.Contains(_catalog.Files, f => f.Path == "synthnode/kernel.js" && f.ExpectedRam == 3.40);
        Assert.All(_catalog.Files, f => Assert.Equal(ArtifactCatalog.Sha256Hex(f.Content), f.Sha256));
        Assert.All(_catalog.Files, f => Assert.DoesNotContain("\r\n", f.Content));
    }

    [Fact]
    public async Task Fresh_install_writes_verifies_records_ownership_and_measures_ram()
    {
        Assert.Equal(InstallationStatus.NotInstalled, (await _svc.InspectAsync()).Status);
        var r = await _svc.DeployAsync();
        Assert.True(r.Success, r.Summary);
        Assert.Equal(_catalog.Files.Count, r.Written.Count);
        Assert.True(_api.Hosts["home"].ContainsKey(ArtifactCatalog.ConfigFile));
        Assert.True(_api.Hosts["home"].ContainsKey(ArtifactCatalog.InstallRecordFile));
        Assert.NotNull(_db.Installation("home"));
        Assert.All(r.Ram, m => Assert.True(m.Matches));
        Assert.Equal(InstallationStatus.Current, (await _svc.InspectAsync()).Status);
    }

    [Fact]
    public async Task Foreign_file_at_a_synthnode_path_blocks_deployment_until_confirmed()
    {
        _api.Hosts["home"]["synthnode/w-hack.js"] = "player's own file";
        var report = await _svc.InspectAsync();
        Assert.Equal(InstallationStatus.Conflict, report.Status);
        var r = await _svc.DeployAsync();
        Assert.False(r.Success);
        Assert.Empty(r.Written);
        Assert.Equal("player's own file", _api.Hosts["home"]["synthnode/w-hack.js"]);
        var forced = await _svc.DeployAsync("home", new DeployOptions(ReplaceForeign: true));
        Assert.True(forced.Success, forced.Summary);
    }

    [Fact]
    public async Task Modified_and_missing_files_need_repair_and_modified_needs_confirmation()
    {
        await _svc.DeployAsync();
        _api.Hosts["home"]["synthnode/w-grow.js"] += "\n// edited";
        _api.Hosts["home"].Remove("synthnode/w-weaken.js");
        var report = await _svc.InspectAsync();
        Assert.Equal(InstallationStatus.NeedsRepair, report.Status);
        Assert.False((await _svc.DeployAsync()).Success);
        var repaired = await _svc.DeployAsync("home", new DeployOptions(ReplaceModified: true));
        Assert.True(repaired.Success, repaired.Summary);
        Assert.Equal(["synthnode/w-grow.js", "synthnode/w-weaken.js"], repaired.Written.Order());
    }

    [Fact]
    public async Task Previous_owned_version_is_an_update_not_a_conflict()
    {
        await _svc.DeployAsync();
        // Simulate an older owned version: record its hash as owned, then place it.
        const string old = "// synthnode:artifact old version\n";
        var rec = _db.Installation("home")!;
        var files = JsonNode.Parse(rec.FilesJson)!.AsObject();
        files["synthnode/w-hack.js"] = ArtifactCatalog.Sha256Hex(old);
        _db.SaveInstallation(rec with { FilesJson = files.ToJsonString(), RuntimeVersion = "0.0.9" });
        _api.Hosts["home"]["synthnode/w-hack.js"] = old;
        var report = await _svc.InspectAsync();
        Assert.Equal(InstallationStatus.UpdateAvailable, report.Status);
        Assert.True((await _svc.DeployAsync()).Success);
    }

    [Fact]
    public async Task Partial_write_failure_is_reported_and_repairable()
    {
        _api.FailWrites.Add("synthnode/p-target.js");
        var r = await _svc.DeployAsync();
        Assert.False(r.Success);
        Assert.Contains(r.Failed, f => f.StartsWith("synthnode/p-target.js", StringComparison.Ordinal));
        Assert.Empty(r.Ram); // RAM is not measured over an incomplete installation
        _api.FailWrites.Clear();
        Assert.True((await _svc.DeployAsync()).Success);
    }

    [Fact]
    public async Task Remote_hosts_get_only_files_scoped_to_all_hosts()
    {
        _api.Hosts["n00dles"] = new();
        var r = await _svc.DeployAsync("n00dles", new DeployOptions(MeasureRam: false));
        Assert.True(r.Success, r.Summary);
        Assert.DoesNotContain("synthnode/kernel.js", _api.Hosts["n00dles"].Keys);
        Assert.DoesNotContain(ArtifactCatalog.ConfigFile, _api.Hosts["n00dles"].Keys);
        Assert.Contains("synthnode/w-hack.js", _api.Hosts["n00dles"].Keys);
    }

    [Fact]
    public async Task Removal_deletes_only_verified_owned_files_and_keeps_player_files_and_pairing()
    {
        await _svc.DeployAsync();
        _api.Hosts["home"]["synthnode/notes.txt"] = "player notes in our folder";
        _api.Hosts["home"]["my-script.js"] = "player";
        _api.Hosts["home"][ArtifactCatalog.CredentialFile] = "{}";
        _api.Hosts["home"]["synthnode/w-grow.js"] += "\n// edited";
        var r = await _svc.RemoveAsync();
        Assert.Empty(r.Failed);
        Assert.Contains("synthnode/notes.txt", r.Kept);
        Assert.Contains("synthnode/w-grow.js", r.Kept);
        Assert.True(_api.Hosts["home"].ContainsKey("my-script.js"));
        Assert.True(_api.Hosts["home"].ContainsKey("synthnode/notes.txt"));
        Assert.True(_api.Hosts["home"].ContainsKey(ArtifactCatalog.CredentialFile));
        Assert.False(_api.Hosts["home"].ContainsKey("synthnode/kernel.js"));
        Assert.Null(_db.Installation("home"));
    }
}

public sealed class PersistenceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string DbPath => Path.Combine(_dir.Path, "synthnode.db");
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Settings_identity_and_pairings_survive_a_restart()
    {
        string installId;
        using (var db = new Database(DbPath))
        {
            db.SetSetting("panel.enabled", "true");
            var id = new DesktopIdentity(db);
            Assert.True(id.TrySetSystemId("MAIN-PC", out _));
            installId = id.InstallId;
            db.AddPairing(new string('b', 32), "0123456789abcdef", "GAME-1");
        }
        using (var db = new Database(DbPath))
        {
            Assert.Equal("true", db.GetSetting("panel.enabled"));
            var id = new DesktopIdentity(db);
            Assert.Equal(installId, id.InstallId);
            Assert.Equal("MAIN-PC", id.SystemId);
            Assert.True(id.IsConfigured);
            Assert.Equal("0123456789abcdef", db.ActivePairing(new string('b', 32))!.KeyId);
        }
    }

    [Fact]
    public void New_pairing_supersedes_the_previous_one()
    {
        using var db = new Database(DbPath);
        var game = new string('b', 32);
        db.AddPairing(game, "1111111111111111", "GAME-1");
        db.AddPairing(game, "2222222222222222", "GAME-1");
        Assert.Equal("2222222222222222", db.ActivePairing(game)!.KeyId);
        Assert.Single(db.AllPairings(), p => p.Status == "active");
    }

    [Fact]
    public void Generated_desktop_id_is_valid_but_not_configured_until_saved()
    {
        using var db = new Database(DbPath);
        var id = new DesktopIdentity(db);
        Assert.False(id.IsConfigured);
        Assert.True(Validate.SystemId(id.SystemId));
        Assert.False(id.TrySetSystemId("<bad>", out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Database_never_stores_key_material()
    {
        var key = PairingKey.Generate();
        using (var db = new Database(DbPath))
        {
            var store = new FileCredentialStore(Path.Combine(_dir.Path, "credentials"));
            var pairing = new PairingService(db, store, new DesktopIdentity(db));
            pairing.PairingRequired(Hello(key), null, "pairing_required", "");
            Assert.True(pairing.EnterCode(key.ToCode()).Success);
            db.AddActivity(DateTimeOffset.UtcNow, "info", "pairing", "paired");
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var raw = File.ReadAllBytes(DbPath);
        var text = System.Text.Encoding.Latin1.GetString(raw);
        Assert.DoesNotContain(key.ToCode(), text);
        Assert.DoesNotContain(key.ToCode().Replace("-", ""), text);
        Assert.DoesNotContain(Convert.ToBase64String(key.ExportForStorage()), text);
        Assert.Equal(-1, IndexOf(raw, key.ExportForStorage()));
    }

    internal static HelloMessage Hello(PairingKey key, string game = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb") =>
        new(1, new RuntimeIdentityInfo(game, "GAME-TEST", new string('c', 32), "0.1.0", 1, 0), new GameInfo("3.0.2", null, "Browser"),
            key.KeyId, Convert.ToBase64String(new byte[32]), Convert.ToBase64String(new byte[32]), null);

    private static int IndexOf(byte[] hay, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= hay.Length; i++)
            if (hay.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        return -1;
    }
}

public sealed class PairingServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly Database _db;
    private readonly FileCredentialStore _store;
    private readonly PairingService _svc;
    private const string Game = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    public PairingServiceTests()
    {
        _db = new Database(Path.Combine(_dir.Path, "t.db"));
        _store = new FileCredentialStore(Path.Combine(_dir.Path, "credentials"));
        _svc = new PairingService(_db, _store, new DesktopIdentity(_db));
    }

    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    [Fact]
    public void Code_must_match_the_waiting_runtime()
    {
        var key = PairingKey.Generate();
        Assert.False(_svc.EnterCode(key.ToCode()).Success); // nothing waiting
        _svc.PairingRequired(PersistenceTests.Hello(key), null, "pairing_required", "");
        Assert.False(_svc.EnterCode(PairingKey.Generate().ToCode()).Success); // another key
        Assert.Null(_svc.LookupKey(Game, key.KeyId));
        Assert.True(_svc.EnterCode(key.ToCode()).Success);
        Assert.Equal(key.KeyId, _svc.LookupKey(Game, key.KeyId)!.KeyId);
        Assert.Null(_svc.Pending);
    }

    [Fact]
    public void Revocation_deletes_the_key_and_refuses_that_key_id()
    {
        var key = PairingKey.Generate();
        _svc.PairingRequired(PersistenceTests.Hello(key), null, "pairing_required", "");
        _svc.EnterCode(key.ToCode());
        Assert.True(_svc.Revoke(Game));
        Assert.True(_svc.IsRevoked(Game, key.KeyId));
        Assert.Null(_svc.LookupKey(Game, key.KeyId));
        Assert.Null(_store.LoadPairingKey(Game, key.KeyId));
    }

    [Fact]
    public void Replacement_key_can_be_paired_after_rotation()
    {
        var oldKey = PairingKey.Generate();
        _svc.PairingRequired(PersistenceTests.Hello(oldKey), null, "pairing_required", "");
        _svc.EnterCode(oldKey.ToCode());
        var newKey = PairingKey.Generate();
        _svc.PairingRequired(PersistenceTests.Hello(newKey), null, "key_changed", "");
        Assert.Equal("key_changed", _svc.Pending!.Reason);
        Assert.True(_svc.EnterCode(newKey.ToCode()).Success);
        Assert.Equal(newKey.KeyId, _svc.LookupKey(Game, newKey.KeyId)!.KeyId);
    }

    [Fact]
    public void Untrusted_display_names_from_the_game_are_sanitised()
    {
        var key = PairingKey.Generate();
        var hello = PersistenceTests.Hello(key) with { Game = new GameInfo("3.0.2\u001b[31m-very-long-version-string", null, "Browser") };
        _svc.PairingRequired(hello, null, "pairing_required", "");
        Assert.DoesNotContain('\u001b', _svc.Pending!.GameVersion!);
        Assert.True(_svc.Pending.GameVersion!.Length <= 16);
    }
}

public sealed class CredentialStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void File_store_round_trips_and_is_user_only_on_unix()
    {
        var store = new FileCredentialStore(Path.Combine(_dir.Path, "c"));
        var key = PairingKey.Generate();
        store.SavePairingKey(new string('b', 32), key);
        Assert.Equal(key.KeyId, store.LoadPairingKey(new string('b', 32), key.KeyId)!.KeyId);
        if (!OperatingSystem.IsWindows())
        {
            var file = Directory.GetFiles(Path.Combine(_dir.Path, "c")).Single();
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }
    }

    [Fact]
    public void Stored_key_with_a_different_id_is_not_returned()
    {
        var store = new FileCredentialStore(Path.Combine(_dir.Path, "c"));
        var key = PairingKey.Generate();
        store.Save(CredentialStores.PairingName(new string('b', 32), "0000000000000000"), key.ExportForStorage());
        Assert.Null(store.LoadPairingKey(new string('b', 32), "0000000000000000"));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("")]
    public void Unsafe_credential_names_are_refused(string name)
    {
        var store = new FileCredentialStore(Path.Combine(_dir.Path, "c"));
        Assert.ThrowsAny<ArgumentException>(() => store.Save(name, [1, 2, 3]));
    }
}
