using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SynthNode.Application.Persistence;

/// <summary>Locations of desktop-side data. Never inside the installation directory, so updates keep it.</summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Environment.GetEnvironmentVariable("SYNTHNODE_DATA_DIR") ??
               Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "SynthNode");
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }
    public string Database => Path.Combine(Root, "synthnode.db");
    public string Credentials => Path.Combine(Root, "credentials");
    public string Logs => Path.Combine(Root, "logs");
    public string Updates => Path.Combine(Root, "updates");
}

public sealed record PairingRecord(long Id, string GameInstallId, string KeyId, string GameSystemId, string Status, DateTimeOffset CreatedAt, DateTimeOffset? LastAuthenticatedAt);

public sealed record ActivityRecord(long Id, DateTimeOffset At, string Severity, string Category, string Message);

public sealed record StatRecord(DateTimeOffset At, double? Money, int? Hacking, double? IncomePerSec, double? ManagedRam, int Workers);

public sealed record GameRecord(string GameInstallId, string SystemId, string? GameVersion, string? Platform, string? RuntimeVersion, DateTimeOffset LastSeen, double? LastAugReset, double? LastNodeReset, int? BitNode);

public sealed record InstallationRecord(string Host, string RuntimeVersion, string FilesJson, DateTimeOffset DeployedAt, string DeploymentId);

/// <summary>
/// SQLite persistence for configuration, identity, pairing records (no key material), installation
/// records, activity and basic statistics. Credentials are stored separately (see Security).
/// </summary>
public sealed partial class Database : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _gate = new();
    public const int SchemaVersion = 2;

    public Database(string path)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;");
        Migrate();
    }

    private void Migrate()
    {
        Exec("CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL)");
        var v = Scalar("SELECT value FROM meta WHERE key='schema'");
        if (v is null)
        {
            Exec("""
                CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE pairings (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    game_install_id TEXT NOT NULL,
                    key_id TEXT NOT NULL,
                    game_system_id TEXT NOT NULL,
                    status TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    last_auth_at TEXT);
                CREATE INDEX ix_pairings_game ON pairings(game_install_id, status);
                CREATE TABLE games (
                    game_install_id TEXT PRIMARY KEY,
                    system_id TEXT NOT NULL,
                    game_version TEXT, platform TEXT, runtime_version TEXT,
                    last_seen TEXT NOT NULL,
                    last_aug_reset REAL, last_node_reset REAL, bitnode INTEGER);
                CREATE TABLE installations (
                    host TEXT PRIMARY KEY,
                    runtime_version TEXT NOT NULL,
                    files_json TEXT NOT NULL,
                    deployed_at TEXT NOT NULL,
                    deployment_id TEXT NOT NULL);
                CREATE TABLE activity (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    at TEXT NOT NULL, severity TEXT NOT NULL, category TEXT NOT NULL, message TEXT NOT NULL);
                CREATE TABLE stats (
                    at TEXT NOT NULL, money REAL, hacking INTEGER, income REAL, managed_ram REAL, workers INTEGER NOT NULL);
                INSERT INTO meta(key, value) VALUES ('schema', '1');
                """);
            v = "1";
        }
        var version = int.Parse(v, CultureInfo.InvariantCulture);
        if (version > SchemaVersion)
            throw new InvalidOperationException($"The SynthNode database was created by a newer version (schema {v}). Update SynthNode Desktop.");
        if (version < 2) MigrateToStrategy();
    }

    /// <summary>
    /// Schema 2 (SynthNode 0.2.0): strategic configuration, objectives and decision history, each keyed by
    /// the game installation ID. Additive only: schema 1 data is untouched. One transaction, so an
    /// interrupted migration leaves schema 1 intact and is retried on the next start.
    /// </summary>
    private void MigrateToStrategy() => Exec("""
        BEGIN;
        CREATE TABLE IF NOT EXISTS strategy_settings (
            game_install_id TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL,
            PRIMARY KEY (game_install_id, key));
        CREATE TABLE IF NOT EXISTS objectives (
            id TEXT PRIMARY KEY,
            game_install_id TEXT NOT NULL,
            origin TEXT NOT NULL,
            state TEXT NOT NULL,
            position INTEGER NOT NULL,
            updated_at TEXT NOT NULL,
            json TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_objectives_game ON objectives(game_install_id);
        CREATE TABLE IF NOT EXISTS decisions (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            decision_id TEXT NOT NULL,
            game_install_id TEXT NOT NULL,
            at TEXT NOT NULL,
            kind TEXT NOT NULL,
            summary TEXT NOT NULL,
            json TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_decisions_game ON decisions(game_install_id, id);
        UPDATE meta SET value='2' WHERE key='schema';
        COMMIT;
        """);

    // ------------------------------------------------------------------ settings
    public string? GetSetting(string key) => Scalar("SELECT value FROM settings WHERE key=$k", ("$k", key));

    public void SetSetting(string key, string value) =>
        Exec("INSERT INTO settings(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));

    public IReadOnlyDictionary<string, string> AllSettings()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM settings";
            using var r = cmd.ExecuteReader();
            var d = new Dictionary<string, string>();
            while (r.Read()) d[r.GetString(0)] = r.GetString(1);
            return d;
        }
    }

    // ------------------------------------------------------------------ pairings
    public long AddPairing(string gameInstallId, string keyId, string systemId)
    {
        lock (_gate)
        {
            Exec("""
                BEGIN;
                UPDATE pairings SET status='replaced' WHERE game_install_id=$g AND status='active';
                INSERT INTO pairings(game_install_id, key_id, game_system_id, status, created_at) VALUES ($g, $k, $s, 'active', $t);
                COMMIT;
                """, ("$g", gameInstallId), ("$k", keyId), ("$s", systemId), ("$t", Now()));
            return long.Parse(Scalar("SELECT last_insert_rowid()")!, CultureInfo.InvariantCulture);
        }
    }

    public PairingRecord? ActivePairing(string gameInstallId) =>
        Pairings($"WHERE game_install_id=$g AND status='active' ORDER BY id DESC LIMIT 1", ("$g", gameInstallId)).FirstOrDefault();

    public bool IsRevoked(string gameInstallId, string keyId) =>
        Scalar("SELECT 1 FROM pairings WHERE game_install_id=$g AND key_id=$k AND status='revoked' LIMIT 1", ("$g", gameInstallId), ("$k", keyId)) is not null;

    public IReadOnlyList<PairingRecord> AllPairings() => Pairings("ORDER BY id DESC");

    public void SetPairingStatus(long id, string status) => Exec("UPDATE pairings SET status=$s WHERE id=$i", ("$s", status), ("$i", id));

    public void TouchPairing(long id, string systemId) =>
        Exec("UPDATE pairings SET last_auth_at=$t, game_system_id=$s WHERE id=$i", ("$t", Now()), ("$s", systemId), ("$i", id));

    private List<PairingRecord> Pairings(string where, params (string, object)[] args)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT id, game_install_id, key_id, game_system_id, status, created_at, last_auth_at FROM pairings " + where;
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v);
            using var r = cmd.ExecuteReader();
            var list = new List<PairingRecord>();
            while (r.Read())
                list.Add(new PairingRecord(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture), r.IsDBNull(6) ? null : DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture)));
            return list;
        }
    }

    // ------------------------------------------------------------------ games
    public void UpsertGame(GameRecord g) => Exec("""
        INSERT INTO games(game_install_id, system_id, game_version, platform, runtime_version, last_seen, last_aug_reset, last_node_reset, bitnode)
        VALUES ($g, $s, $v, $p, $r, $t, $a, $n, $b)
        ON CONFLICT(game_install_id) DO UPDATE SET system_id=excluded.system_id, game_version=excluded.game_version,
          platform=excluded.platform, runtime_version=excluded.runtime_version, last_seen=excluded.last_seen,
          last_aug_reset=COALESCE(excluded.last_aug_reset, games.last_aug_reset),
          last_node_reset=COALESCE(excluded.last_node_reset, games.last_node_reset),
          bitnode=COALESCE(excluded.bitnode, games.bitnode)
        """, ("$g", g.GameInstallId), ("$s", g.SystemId), ("$v", (object?)g.GameVersion ?? DBNull.Value), ("$p", (object?)g.Platform ?? DBNull.Value),
        ("$r", (object?)g.RuntimeVersion ?? DBNull.Value), ("$t", g.LastSeen.ToString("O", CultureInfo.InvariantCulture)),
        ("$a", (object?)g.LastAugReset ?? DBNull.Value), ("$n", (object?)g.LastNodeReset ?? DBNull.Value), ("$b", (object?)g.BitNode ?? DBNull.Value));

    public GameRecord? Game(string gameInstallId)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT game_install_id, system_id, game_version, platform, runtime_version, last_seen, last_aug_reset, last_node_reset, bitnode FROM games WHERE game_install_id=$g";
            cmd.Parameters.AddWithValue("$g", gameInstallId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new GameRecord(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture),
                r.IsDBNull(6) ? null : r.GetDouble(6), r.IsDBNull(7) ? null : r.GetDouble(7), r.IsDBNull(8) ? null : r.GetInt32(8));
        }
    }

    // ------------------------------------------------------------------ installations
    public void SaveInstallation(InstallationRecord rec) => Exec("""
        INSERT INTO installations(host, runtime_version, files_json, deployed_at, deployment_id) VALUES ($h, $v, $f, $t, $d)
        ON CONFLICT(host) DO UPDATE SET runtime_version=excluded.runtime_version, files_json=excluded.files_json,
          deployed_at=excluded.deployed_at, deployment_id=excluded.deployment_id
        """, ("$h", rec.Host), ("$v", rec.RuntimeVersion), ("$f", rec.FilesJson), ("$t", rec.DeployedAt.ToString("O", CultureInfo.InvariantCulture)), ("$d", rec.DeploymentId));

    public InstallationRecord? Installation(string host)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT host, runtime_version, files_json, deployed_at, deployment_id FROM installations WHERE host=$h";
            cmd.Parameters.AddWithValue("$h", host);
            using var r = cmd.ExecuteReader();
            return r.Read() ? new InstallationRecord(r.GetString(0), r.GetString(1), r.GetString(2), DateTimeOffset.Parse(r.GetString(3), CultureInfo.InvariantCulture), r.GetString(4)) : null;
        }
    }

    public void DeleteInstallation(string host) => Exec("DELETE FROM installations WHERE host=$h", ("$h", host));

    // ------------------------------------------------------------------ activity and stats
    public void AddActivity(DateTimeOffset at, string severity, string category, string message)
    {
        Exec("INSERT INTO activity(at, severity, category, message) VALUES ($t, $s, $c, $m)",
            ("$t", at.ToString("O", CultureInfo.InvariantCulture)), ("$s", severity), ("$c", category), ("$m", message));
        Exec("DELETE FROM activity WHERE id <= (SELECT MAX(id) - 5000 FROM activity)");
    }

    public IReadOnlyList<ActivityRecord> RecentActivity(int count)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT id, at, severity, category, message FROM activity ORDER BY id DESC LIMIT $n";
            cmd.Parameters.AddWithValue("$n", count);
            using var r = cmd.ExecuteReader();
            var list = new List<ActivityRecord>();
            while (r.Read()) list.Add(new ActivityRecord(r.GetInt64(0), DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture), r.GetString(2), r.GetString(3), r.GetString(4)));
            return list;
        }
    }

    public void AddStat(StatRecord s)
    {
        Exec("INSERT INTO stats(at, money, hacking, income, managed_ram, workers) VALUES ($t, $m, $h, $i, $r, $w)",
            ("$t", s.At.ToString("O", CultureInfo.InvariantCulture)), ("$m", (object?)s.Money ?? DBNull.Value), ("$h", (object?)s.Hacking ?? DBNull.Value),
            ("$i", (object?)s.IncomePerSec ?? DBNull.Value), ("$r", (object?)s.ManagedRam ?? DBNull.Value), ("$w", s.Workers));
        Exec("DELETE FROM stats WHERE at < $cut", ("$cut", DateTimeOffset.UtcNow.AddDays(-30).ToString("O", CultureInfo.InvariantCulture)));
    }

    public IReadOnlyList<StatRecord> Stats(DateTimeOffset since)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT at, money, hacking, income, managed_ram, workers FROM stats WHERE at >= $s ORDER BY at";
            cmd.Parameters.AddWithValue("$s", since.ToString("O", CultureInfo.InvariantCulture));
            using var r = cmd.ExecuteReader();
            var list = new List<StatRecord>();
            while (r.Read())
                list.Add(new StatRecord(DateTimeOffset.Parse(r.GetString(0), CultureInfo.InvariantCulture), r.IsDBNull(1) ? null : r.GetDouble(1),
                    r.IsDBNull(2) ? null : r.GetInt32(2), r.IsDBNull(3) ? null : r.GetDouble(3), r.IsDBNull(4) ? null : r.GetDouble(4), r.GetInt32(5)));
            return list;
        }
    }

    // ------------------------------------------------------------------ helpers
    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private void Exec(string sql, params (string, object)[] args)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v);
            cmd.ExecuteNonQuery();
        }
    }

    private string? Scalar(string sql, params (string, object)[] args)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v);
            var o = cmd.ExecuteScalar();
            return o is null or DBNull ? null : Convert.ToString(o, CultureInfo.InvariantCulture);
        }
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
    }
}
