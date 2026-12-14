using System.Text.Json.Nodes;
using SynthNode.Proto.Core.Auth;
using SynthNode.Proto.Core.Commands;
using SynthNode.Proto.Core.Protocol;
using SynthNode.Proto.Core.Runtime;

namespace SynthNode.Proto.Tests;

public class RuntimeSessionTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly PairingCredential _cred = PairingCredential.Generate();
    private readonly FakeTransport _transport = new();
    private readonly RecordingObserver _observer = new();
    private readonly CommandTracker _commands;
    private readonly ChallengeAuthenticator _auth;
    private readonly RuntimeSession _session;

    public RuntimeSessionTests()
    {
        _commands = new CommandTracker(_time);
        _auth = new ChallengeAuthenticator(() => _cred, _time);
        _session = new RuntimeSession(_transport, _observer, _auth, _commands, _time);
        _session.Start();
    }

    private JsonObject Challenge => _transport.Last("challenge");

    private void Authenticate()
    {
        var hello = RuntimeSimulator.Hello(_cred, Challenge);
        _session.HandleText(hello);
        Assert.Equal(SessionState.Authenticated, _session.State);
        Assert.Equal(RuntimeSimulator.ExpectedServerProof(_cred, Challenge, hello), (string?)_transport.Last("auth_ok")["serverProof"]);
    }

    [Fact]
    public void StartSendsChallengeWithProtocolVersion()
    {
        Assert.Equal(SessionState.AwaitingHello, _session.State);
        Assert.Equal(ProtocolConstants.ProtocolVersion, (int)Challenge["protocol"]!);
        Assert.False(string.IsNullOrEmpty((string?)Challenge["nonce"]));
    }

    [Fact]
    public void ValidHelloAuthenticatesAndReportsIdentity()
    {
        Authenticate();
        var id = Assert.Single(_observer.Authenticated);
        Assert.Equal("inst-1", id.InstanceId);
        Assert.Equal("3.0.2", id.GameVersion);
        Assert.Equal("Browser", id.GamePlatform);
        Assert.Equal("dep", id.DeploymentId);
    }

    [Fact]
    public void WrongCredentialIsRejectedAndClosed()
    {
        _session.HandleText(RuntimeSimulator.Hello(PairingCredential.Generate(), Challenge));
        Assert.True(_transport.Any("auth_failed"));
        Assert.False(_transport.Any("auth_ok"));
        Assert.Equal(ProtocolConstants.CloseCodes.AuthFailed, _transport.Closed?.Code);
        Assert.Equal(SessionState.Closed, _session.State);
        Assert.Empty(_observer.Authenticated);
        // The runtime is not told why; the reason stays in the desktop log.
        Assert.Equal("authentication failed", (string?)_transport.Last("auth_failed")["reason"]);
        Assert.Equal("invalid credential", Assert.Single(_observer.AuthFailures));
    }

    [Fact]
    public void HelloCapturedFromAnotherConnectionIsRejected()
    {
        var other = new FakeTransport();
        var otherSession = new RuntimeSession(other, new RecordingObserver(), _auth, _commands, _time);
        otherSession.Start();
        var captured = RuntimeSimulator.Hello(_cred, other.Last("challenge"));
        otherSession.HandleText(captured); // legitimate use
        Assert.Equal(SessionState.Authenticated, otherSession.State);

        _session.HandleText(captured); // replay on this connection
        Assert.Equal(SessionState.Closed, _session.State);
        Assert.Equal(ProtocolConstants.CloseCodes.AuthFailed, _transport.Closed?.Code);
    }

    [Theory]
    [InlineData("""{"type":"telemetry","seq":1,"data":{"money":1e30}}""")]
    [InlineData("""{"type":"result","id":"abc","status":"ok","data":{}}""")]
    [InlineData("""{"type":"hb_ack","seq":1}""")]
    public void UnauthenticatedTrafficIsRejectedAndClosed(string msg)
    {
        var cmd = _commands.Issue("ping", null, TimeSpan.FromSeconds(5), id: "abc");
        _session.HandleText(msg);
        Assert.Equal(ProtocolConstants.CloseCodes.Unauthenticated, _transport.Closed?.Code);
        Assert.Empty(_observer.Telemetry);
        Assert.Empty(_observer.Results);
        Assert.False(cmd.Outcome.IsCompleted);
    }

    [Fact]
    public void CommandsCannotBeSentBeforeAuthentication()
    {
        var cmd = _commands.Issue("ping", null, TimeSpan.FromSeconds(5));
        Assert.False(_session.TrySendCommand(cmd));
        Assert.False(_transport.Any("cmd"));
        Authenticate();
        Assert.True(_session.TrySendCommand(cmd));
        Assert.True(_transport.Any("cmd"));
    }

    [Fact]
    public void ProtocolMismatchIsReportedAndClosed()
    {
        _session.HandleText(RuntimeSimulator.Hello(_cred, Challenge, protocol: 2));
        Assert.Equal("protocol_unsupported", (string?)_transport.Last("error")["code"]);
        Assert.Equal(ProtocolConstants.CloseCodes.ProtocolUnsupported, _transport.Closed?.Code);
    }

    [Fact]
    public void OverlappingProtocolRangeIsAccepted()
    {
        _session.HandleText(RuntimeSimulator.Hello(_cred, Challenge, protocol: 1, min: 1, max: 3));
        Assert.Equal(SessionState.Authenticated, _session.State);
    }

    [Fact]
    public void AuthenticationTimeoutClosesConnection()
    {
        _time.Advance(TimeSpan.FromSeconds(11));
        _session.Tick();
        Assert.Equal(ProtocolConstants.CloseCodes.AuthTimeout, _transport.Closed?.Code);
    }

    [Fact]
    public void HeartbeatsAreSentAndRoundTripMeasured()
    {
        Authenticate();
        _time.Advance(TimeSpan.FromSeconds(5));
        _session.Tick();
        var hb = _transport.Last("hb");
        _time.Advance(TimeSpan.FromMilliseconds(40));
        _session.HandleText($$$"""{"type":"hb_ack","seq":{{{(long)hb["seq"]!}}}}""");
        Assert.Equal(TimeSpan.FromMilliseconds(40), _session.LastHeartbeatRoundTrip);
    }

    [Fact]
    public void SilentRuntimeIsDisconnectedAfterHeartbeatTimeout()
    {
        Authenticate();
        for (var i = 0; i < 3; i++) { _time.Advance(TimeSpan.FromSeconds(5)); _session.Tick(); }
        Assert.Null(_transport.Closed);
        _time.Advance(TimeSpan.FromSeconds(1));
        _session.Tick();
        Assert.Equal(ProtocolConstants.CloseCodes.HeartbeatTimeout, _transport.Closed?.Code);
        Assert.Equal(SessionState.Closed, _session.State);
    }

    [Fact]
    public void MalformedMessagesAreCountedThenConnectionClosed()
    {
        Authenticate();
        for (var i = 0; i < RuntimeSession.MaxProtocolErrors - 1; i++) _session.HandleText("{nope");
        Assert.Null(_transport.Closed);
        Assert.Equal("malformed", (string?)_transport.Last("error")["code"]);
        _session.HandleText("""{"type":"bogus"}""");
        Assert.Equal(ProtocolConstants.CloseCodes.TooManyErrors, _transport.Closed?.Code);
    }

    [Fact]
    public void OversizedMessageClosesConnection()
    {
        Authenticate();
        _session.HandleText(new string('x', ProtocolConstants.MaxMessageChars + 1));
        Assert.Equal(ProtocolConstants.CloseCodes.MessageTooLarge, _transport.Closed?.Code);
    }

    [Fact]
    public void TelemetryWithStaleSequenceIsIgnored()
    {
        Authenticate();
        _session.HandleText("""{"type":"telemetry","seq":2,"data":{}}""");
        _session.HandleText("""{"type":"telemetry","seq":2,"data":{}}""");
        _session.HandleText("""{"type":"telemetry","seq":1,"data":{}}""");
        _session.HandleText("""{"type":"telemetry","seq":3,"data":{}}""");
        Assert.Equal(new long[] { 2, 3 }, _observer.Telemetry);
        Assert.Equal(2, _observer.Violations.Count);
    }

    [Fact]
    public void ResultsAreCorrelatedThroughTheTracker()
    {
        Authenticate();
        var cmd = _commands.Issue("ping", null, TimeSpan.FromSeconds(5));
        _session.TrySendCommand(cmd);
        _session.HandleText($$$"""{"type":"result","id":"{{{cmd.Id}}}","status":"ok","data":{"pong":true}}""");
        Assert.True(cmd.Outcome.IsCompletedSuccessfully);
        Assert.Equal(CommandStatus.Ok, cmd.Outcome.Result.Status);
        Assert.Equal(ResultDisposition.Completed, Assert.Single(_observer.Results));
    }

    [Fact]
    public void ClosedSessionIgnoresFurtherInput()
    {
        Authenticate();
        _session.OnTransportClosed(1006, "lost");
        _session.HandleText("""{"type":"telemetry","seq":9,"data":{}}""");
        Assert.Empty(_observer.Telemetry);
        Assert.Equal(new[] { 1006 }, _observer.Closes);
        Assert.False(_session.TrySendCommand(_commands.Issue("ping", null, TimeSpan.FromSeconds(1))));
    }

    [Theory]
    [InlineData("""{"type":"telemetry","seq":"1","data":{}}""")]
    [InlineData("""{"type":"telemetry","seq":true,"data":{}}""")]
    [InlineData("""{"type":"hb_ack","seq":"1"}""")]
    [InlineData("""{"type":"hb_ack","seq":1.5}""")]
    public void NonIntegerSequenceIsHandledWithoutThrowing(string msg)
    {
        Authenticate();
        _session.HandleText(msg);
        Assert.Equal(SessionState.Authenticated, _session.State);
        Assert.Empty(_observer.Telemetry);
    }
}
