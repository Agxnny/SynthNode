using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Protocol;

namespace SynthNode.Proto.Core.Commands;

public enum CommandStatus { Ok, Rejected, Failed, TimedOut }

public sealed record CommandOutcome(
    string Id, string Name, CommandStatus Status, JsonElement? Data, string? ErrorCode, string? ErrorMessage,
    TimeSpan Elapsed, bool Duplicate);

public enum ResultDisposition { Completed, IgnoredInFlightDuplicate, Late, Unknown, Invalid }

public sealed class PendingCommand
{
    internal PendingCommand(string id, string name, string envelope, DateTimeOffset issuedAt, DateTimeOffset deadline)
    {
        Id = id; Name = name; Envelope = envelope; IssuedAt = issuedAt; Deadline = deadline;
    }

    public string Id { get; }
    public string Name { get; }
    public string Envelope { get; }
    public DateTimeOffset IssuedAt { get; }
    public DateTimeOffset Deadline { get; }
    internal TaskCompletionSource<CommandOutcome> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<CommandOutcome> Outcome => Completion.Task;
}

/// <summary>
/// Issues structured commands with unique ids and correlates results. Distinguishes ok, rejected,
/// failed and timed-out outcomes; detects duplicate, late and uncorrelated results.
/// </summary>
public sealed class CommandTracker
{
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly Dictionary<string, PendingCommand> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandStatus> _completed = new(StringComparer.Ordinal);

    public CommandTracker(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public int PendingCount { get { lock (_gate) return _pending.Count; } }

    public PendingCommand Issue(string name, JsonObject? args, TimeSpan timeout, string? id = null)
    {
        // The desktop may also *send* unsupported names to demonstrate runtime rejection; the
        // tracker itself does not restrict names, the runtime allowlist does.
        id ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var now = _time.GetUtcNow();
        var deadline = now + timeout;
        var envelope = new JsonObject
        {
            ["type"] = "cmd",
            ["id"] = id,
            ["name"] = name,
            ["args"] = args ?? new JsonObject(),
            ["issuedAt"] = now.ToUnixTimeMilliseconds(),
            ["expiresAt"] = deadline.ToUnixTimeMilliseconds(),
        }.ToJsonString();
        var p = new PendingCommand(id, name, envelope, now, deadline);
        lock (_gate)
        {
            if (_pending.ContainsKey(id) || _completed.ContainsKey(id))
                throw new InvalidOperationException($"command id {id} already used");
            _pending[id] = p;
        }
        return p;
    }

    public IReadOnlyList<PendingCommand> Pending()
    {
        lock (_gate) return _pending.Values.ToArray();
    }

    public ResultDisposition OnResult(JsonElement msg)
    {
        var id = msg.GetString("id", 64);
        var status = msg.GetString("status", 16);
        if (id is null || status is null) return ResultDisposition.Invalid;
        var duplicate = msg.TryGetProperty("duplicate", out var d) && d.ValueKind == JsonValueKind.True;

        PendingCommand? p;
        lock (_gate)
        {
            if (!_pending.TryGetValue(id, out p))
                return _completed.ContainsKey(id) ? ResultDisposition.Late : ResultDisposition.Unknown;

            string? code = null, message = null;
            if (msg.GetObject("error") is { } err)
            {
                code = err.GetString("code", 64);
                message = err.GetString("message", 512);
            }
            if (duplicate && code == "duplicate_in_flight") return ResultDisposition.IgnoredInFlightDuplicate;

            CommandStatus s;
            switch (status)
            {
                case "ok": s = CommandStatus.Ok; break;
                case "rejected": s = CommandStatus.Rejected; break;
                case "failed": s = CommandStatus.Failed; break;
                default: return ResultDisposition.Invalid;
            }
            _pending.Remove(id);
            _completed[id] = s;
            JsonElement? data = msg.TryGetProperty("data", out var de) ? de.Clone() : null;
            p.Completion.TrySetResult(new CommandOutcome(id, p.Name, s, data, code, message, _time.GetUtcNow() - p.IssuedAt, duplicate));
        }
        return ResultDisposition.Completed;
    }

    /// <summary>Time out overdue commands. Returns the commands that timed out.</summary>
    public IReadOnlyList<PendingCommand> Sweep()
    {
        var now = _time.GetUtcNow();
        var expired = new List<PendingCommand>();
        lock (_gate)
        {
            foreach (var p in _pending.Values.Where(p => now >= p.Deadline).ToList())
            {
                _pending.Remove(p.Id);
                _completed[p.Id] = CommandStatus.TimedOut;
                expired.Add(p);
                p.Completion.TrySetResult(new CommandOutcome(p.Id, p.Name, CommandStatus.TimedOut, null, "timeout", "no result before deadline", now - p.IssuedAt, false));
            }
        }
        return expired;
    }
}
