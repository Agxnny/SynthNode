using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SynthNode.Core.Strategy;

namespace SynthNode.Application.Persistence;

/// <summary>
/// Strategic persistence (schema 2). Everything is keyed by the game installation ID, so configuration,
/// objectives and history of one game are never applied to another.
/// </summary>
public sealed partial class Database
{
    public const int DecisionHistoryLimit = 2000;

    internal static readonly JsonSerializerOptions StrategyJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        WriteIndented = false,
    };

    // ------------------------------------------------------------------ configuration

    public bool HasStrategyConfiguration(string gameInstallId) =>
        Scalar("SELECT 1 FROM strategy_settings WHERE game_install_id=$g LIMIT 1", ("$g", gameInstallId)) is not null;

    public IReadOnlyList<string> GamesWithStrategy()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT game_install_id FROM strategy_settings UNION SELECT DISTINCT game_install_id FROM objectives";
            using var r = cmd.ExecuteReader();
            var list = new List<string>();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    /// <summary>Load a game's configuration. Missing or unreadable values fall back to defaults.</summary>
    public StrategyConfiguration LoadStrategyConfiguration(string gameInstallId)
    {
        var s = new Dictionary<string, string>(StringComparer.Ordinal);
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM strategy_settings WHERE game_install_id=$g";
            cmd.Parameters.AddWithValue("$g", gameInstallId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) s[r.GetString(0)] = r.GetString(1);
        }
        var c = new StrategyConfiguration();
        T E<T>(string key, T fallback) where T : struct, Enum => s.TryGetValue(key, out var v) && Enum.TryParse<T>(v, out var e) && Enum.IsDefined(e) ? e : fallback;
        double D(string key, double fallback) => s.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : fallback;
        var modules = new Dictionary<string, ModulePreference>(StringComparer.Ordinal);
        foreach (var d in ModuleCoordinator.Descriptors)
            modules[d.Id] = new ModulePreference(s.GetValueOrDefault($"module.{d.Id}.enabled") != "false", E($"module.{d.Id}.priority", ModulePriority.Normal));
        FocusId? secondary = s.TryGetValue("focus.secondary", out var sec) && Enum.TryParse<FocusId>(sec, out var sf) && Enum.IsDefined(sf) ? sf : null;
        return c with
        {
            Mode = E("mode", c.Mode),
            PrimaryFocus = E("focus.primary", c.PrimaryFocus),
            SecondaryFocus = secondary,
            Modules = modules,
            MinimumFocusDwell = TimeSpan.FromMinutes(Math.Clamp(D("stability.minutes", c.MinimumFocusDwell.TotalMinutes), 1, 120)),
            NetworkReserveShare = Math.Clamp(D("resources.networkReserve", 0), 0, 0.9),
            Budget = new BudgetPolicy
            {
                MinimumReserve = Math.Max(0, D("budget.minimumReserve", 0)),
                AllowAutomatedSpending = s.GetValueOrDefault("budget.allowSpending") == "true",
            },
        };
    }

    public void SaveStrategyConfiguration(string gameInstallId, StrategyConfiguration c)
    {
        var values = new Dictionary<string, string>
        {
            ["mode"] = c.Mode.ToString(),
            ["focus.primary"] = c.PrimaryFocus.ToString(),
            ["focus.secondary"] = c.SecondaryFocus?.ToString() ?? "",
            ["stability.minutes"] = c.MinimumFocusDwell.TotalMinutes.ToString("0.###", CultureInfo.InvariantCulture),
            ["resources.networkReserve"] = c.NetworkReserveShare.ToString("0.####", CultureInfo.InvariantCulture),
            ["budget.minimumReserve"] = c.Budget.MinimumReserve.ToString("R", CultureInfo.InvariantCulture),
            ["budget.allowSpending"] = c.Budget.AllowAutomatedSpending ? "true" : "false",
        };
        foreach (var d in ModuleCoordinator.Descriptors)
        {
            var p = c.Module(d.Id);
            values[$"module.{d.Id}.enabled"] = p.Enabled ? "true" : "false";
            values[$"module.{d.Id}.priority"] = p.Priority.ToString();
        }
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            foreach (var (k, v) in values)
            {
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO strategy_settings(game_install_id, key, value) VALUES ($g, $k, $v) ON CONFLICT(game_install_id, key) DO UPDATE SET value=excluded.value";
                cmd.Parameters.AddWithValue("$g", gameInstallId);
                cmd.Parameters.AddWithValue("$k", k);
                cmd.Parameters.AddWithValue("$v", v);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------ objectives

    /// <summary>
    /// Load a game's objectives. A stored objective this version cannot read (for example one written by a
    /// newer version) is returned as <see cref="ObjectiveState.Failed"/> so it is shown, never silently dropped.
    /// </summary>
    public IReadOnlyList<Objective> LoadObjectives(string gameInstallId)
    {
        var list = new List<Objective>();
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT id, json, updated_at FROM objectives WHERE game_install_id=$g ORDER BY position, id";
            cmd.Parameters.AddWithValue("$g", gameInstallId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetString(0);
                Objective? o = null;
                try { o = JsonSerializer.Deserialize<Objective>(r.GetString(1), StrategyJson); }
                catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException) { }
                if (o is not null && o.Id == id && o.GameInstallId == gameInstallId) list.Add(o);
                else
                    list.Add(new Objective
                    {
                        Id = id, GameInstallId = gameInstallId, Type = ObjectiveType.Money, Description = "Unreadable objective",
                        CreatedAt = DateTimeOffset.Parse(r.GetString(2), CultureInfo.InvariantCulture), State = ObjectiveState.Failed,
                        Note = "this version cannot read the stored objective (created by a newer SynthNode?); remove it or update SynthNode",
                    });
            }
        }
        return list;
    }

    public void SaveObjectives(IEnumerable<Objective> objectives, IEnumerable<string> deleted)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            foreach (var id in deleted)
            {
                using var del = _db.CreateCommand();
                del.Transaction = tx;
                del.CommandText = "DELETE FROM objectives WHERE id=$i";
                del.Parameters.AddWithValue("$i", id);
                del.ExecuteNonQuery();
            }
            foreach (var o in objectives)
            {
                if (o.Description == "Unreadable objective" && o.State == ObjectiveState.Failed) continue; // never overwrite data we could not read
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO objectives(id, game_install_id, origin, state, position, updated_at, json) VALUES ($i, $g, $o, $s, $p, $u, $j)
                    ON CONFLICT(id) DO UPDATE SET origin=excluded.origin, state=excluded.state, position=excluded.position, updated_at=excluded.updated_at, json=excluded.json
                    """;
                cmd.Parameters.AddWithValue("$i", o.Id);
                cmd.Parameters.AddWithValue("$g", o.GameInstallId);
                cmd.Parameters.AddWithValue("$o", o.Origin.ToString());
                cmd.Parameters.AddWithValue("$s", o.State.ToString());
                cmd.Parameters.AddWithValue("$p", o.Position);
                cmd.Parameters.AddWithValue("$u", o.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$j", JsonSerializer.Serialize(o, StrategyJson));
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------ decision history

    public void AddDecisions(string gameInstallId, IEnumerable<StrategicDecision> decisions)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            foreach (var d in decisions)
            {
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO decisions(decision_id, game_install_id, at, kind, summary, json) VALUES ($d, $g, $t, $k, $s, $j)";
                cmd.Parameters.AddWithValue("$d", d.Id);
                cmd.Parameters.AddWithValue("$g", gameInstallId);
                cmd.Parameters.AddWithValue("$t", d.At.ToString("O", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$k", d.Kind.ToString());
                cmd.Parameters.AddWithValue("$s", d.Summary);
                cmd.Parameters.AddWithValue("$j", JsonSerializer.Serialize(d, StrategyJson));
                cmd.ExecuteNonQuery();
            }
            using (var prune = _db.CreateCommand())
            {
                prune.Transaction = tx;
                prune.CommandText = "DELETE FROM decisions WHERE game_install_id=$g AND id <= (SELECT MAX(id) - $n FROM decisions WHERE game_install_id=$g)";
                prune.Parameters.AddWithValue("$g", gameInstallId);
                prune.Parameters.AddWithValue("$n", DecisionHistoryLimit);
                prune.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Most recent decisions first. Unreadable rows are skipped (the summary column is kept for diagnostics).</summary>
    public IReadOnlyList<StrategicDecision> RecentDecisions(string gameInstallId, int count)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT json FROM decisions WHERE game_install_id=$g ORDER BY id DESC LIMIT $n";
            cmd.Parameters.AddWithValue("$g", gameInstallId);
            cmd.Parameters.AddWithValue("$n", count);
            using var r = cmd.ExecuteReader();
            var list = new List<StrategicDecision>();
            while (r.Read())
            {
                try { if (JsonSerializer.Deserialize<StrategicDecision>(r.GetString(0), StrategyJson) is { } d) list.Add(d); }
                catch (Exception e) when (e is JsonException or NotSupportedException) { }
            }
            return list;
        }
    }
}
