namespace SynthNode.Proto.Core.Diagnostics;

public sealed record LogEvent(DateTimeOffset At, string Category, string Message, bool IsError);

/// <summary>Thread-safe console event log with a bounded in-memory history for status and tests.</summary>
public sealed class EventLog
{
    private readonly object _gate = new();
    private readonly List<LogEvent> _events = new();
    private readonly TextWriter? _out;
    private readonly TimeProvider _time;

    public EventLog(TextWriter? output = null, TimeProvider? time = null)
    {
        _out = output;
        _time = time ?? TimeProvider.System;
    }

    public event Action<LogEvent>? Logged;

    public void Info(string category, string message) => Add(category, message, false);
    public void Error(string category, string message) => Add(category, message, true);

    private void Add(string category, string message, bool isError)
    {
        var e = new LogEvent(_time.GetLocalNow(), category, message, isError);
        lock (_gate)
        {
            _events.Add(e);
            if (_events.Count > 2000) _events.RemoveRange(0, 500);
            _out?.WriteLine($"{e.At:HH:mm:ss.fff} [{category,-9}] {(isError ? "ERROR " : "")}{message}");
        }
        Logged?.Invoke(e);
    }

    public IReadOnlyList<LogEvent> Snapshot()
    {
        lock (_gate) return _events.ToArray();
    }
}
