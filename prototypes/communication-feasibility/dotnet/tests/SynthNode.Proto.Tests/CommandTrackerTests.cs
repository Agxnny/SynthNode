using System.Text.Json;
using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Commands;

namespace SynthNode.Proto.Tests;

public class CommandTrackerTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly CommandTracker _tracker;

    public CommandTrackerTests() => _tracker = new CommandTracker(_time);

    private static JsonElement Msg(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void EnvelopeCarriesIdNameArgsAndExpiry()
    {
        var p = _tracker.Issue("log.write", new JsonObject { ["text"] = "hi" }, TimeSpan.FromSeconds(5));
        var env = JsonNode.Parse(p.Envelope)!;
        Assert.Equal("cmd", (string?)env["type"]);
        Assert.Equal(p.Id, (string?)env["id"]);
        Assert.Equal("hi", (string?)env["args"]!["text"]);
        Assert.Equal(_time.GetUtcNow().AddSeconds(5).ToUnixTimeMilliseconds(), (long)env["expiresAt"]!);
        Assert.Matches("^[0-9a-f]{16}$", p.Id);
    }

    [Theory]
    [InlineData("ok", CommandStatus.Ok)]
    [InlineData("rejected", CommandStatus.Rejected)]
    [InlineData("failed", CommandStatus.Failed)]
    public void DistinguishesOutcomes(string status, CommandStatus expected)
    {
        var p = _tracker.Issue("ping", null, TimeSpan.FromSeconds(5));
        _time.Advance(TimeSpan.FromMilliseconds(12));
        var d = _tracker.OnResult(Msg($$$"""{"type":"result","id":"{{{p.Id}}}","status":"{{{status}}}","error":{"code":"c","message":"m"}}"""));
        Assert.Equal(ResultDisposition.Completed, d);
        Assert.Equal(expected, p.Outcome.Result.Status);
        Assert.Equal(TimeSpan.FromMilliseconds(12), p.Outcome.Result.Elapsed);
        if (expected != CommandStatus.Ok) Assert.Equal("c", p.Outcome.Result.ErrorCode);
    }

    [Fact]
    public void TimesOutAtDeadlineOnly()
    {
        var p = _tracker.Issue("worker.start", null, TimeSpan.FromSeconds(2));
        _time.Advance(TimeSpan.FromMilliseconds(1999));
        Assert.Empty(_tracker.Sweep());
        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Single(_tracker.Sweep());
        Assert.Equal(CommandStatus.TimedOut, p.Outcome.Result.Status);
        Assert.Equal(0, _tracker.PendingCount);
    }

    [Fact]
    public void ResultAfterTimeoutIsLate()
    {
        var p = _tracker.Issue("worker.start", null, TimeSpan.FromSeconds(1));
        _time.Advance(TimeSpan.FromSeconds(2));
        _tracker.Sweep();
        Assert.Equal(ResultDisposition.Late, _tracker.OnResult(Msg($$"""{"id":"{{p.Id}}","status":"ok"}""")));
        Assert.Equal(CommandStatus.TimedOut, p.Outcome.Result.Status);
    }

    [Fact]
    public void DuplicateResultForCompletedCommandIsNotAppliedTwice()
    {
        var p = _tracker.Issue("log.write", null, TimeSpan.FromSeconds(5));
        Assert.Equal(ResultDisposition.Completed, _tracker.OnResult(Msg($$"""{"id":"{{p.Id}}","status":"ok"}""")));
        Assert.Equal(ResultDisposition.Late, _tracker.OnResult(Msg($$"""{"id":"{{p.Id}}","status":"ok","duplicate":true}""")));
    }

    [Fact]
    public void InFlightDuplicateNoticeDoesNotCompleteTheCommand()
    {
        var p = _tracker.Issue("worker.start", null, TimeSpan.FromSeconds(5));
        var d = _tracker.OnResult(Msg($$$"""{"id":"{{{p.Id}}}","status":"rejected","duplicate":true,"error":{"code":"duplicate_in_flight"}}"""));
        Assert.Equal(ResultDisposition.IgnoredInFlightDuplicate, d);
        Assert.False(p.Outcome.IsCompleted);
    }

    [Fact]
    public void CachedResultAfterReconnectCompletesPendingCommand()
    {
        var p = _tracker.Issue("worker.start", null, TimeSpan.FromSeconds(5));
        _tracker.OnResult(Msg($$"""{"id":"{{p.Id}}","status":"ok","duplicate":true}"""));
        Assert.True(p.Outcome.Result.Duplicate);
        Assert.Equal(CommandStatus.Ok, p.Outcome.Result.Status);
    }

    [Theory]
    [InlineData("""{"id":"zzz","status":"ok"}""", ResultDisposition.Unknown)]
    [InlineData("""{"status":"ok"}""", ResultDisposition.Invalid)]
    [InlineData("""{"id":"x"}""", ResultDisposition.Invalid)]
    public void UncorrelatedOrInvalidResultsAreReported(string json, ResultDisposition expected) =>
        Assert.Equal(expected, _tracker.OnResult(Msg(json)));

    [Fact]
    public void UnknownStatusIsInvalidAndLeavesCommandPending()
    {
        var p = _tracker.Issue("ping", null, TimeSpan.FromSeconds(5));
        Assert.Equal(ResultDisposition.Invalid, _tracker.OnResult(Msg($$"""{"id":"{{p.Id}}","status":"maybe"}""")));
        Assert.False(p.Outcome.IsCompleted);
    }

    [Fact]
    public void CommandIdsCannotBeReused()
    {
        _tracker.Issue("ping", null, TimeSpan.FromSeconds(5), id: "same");
        Assert.Throws<InvalidOperationException>(() => _tracker.Issue("ping", null, TimeSpan.FromSeconds(5), id: "same"));
    }
}
