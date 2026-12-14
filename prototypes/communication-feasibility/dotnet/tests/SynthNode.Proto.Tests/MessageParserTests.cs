using SynthNode.Proto.Core.Protocol;

namespace SynthNode.Proto.Tests;

public class MessageParserTests
{
    [Theory]
    [InlineData("""{"type":"hello"}""", "hello")]
    [InlineData("""{"type":"telemetry","seq":1,"data":{}}""", "telemetry")]
    [InlineData("""{"type":"result","id":"a","status":"ok"}""", "result")]
    public void AcceptsKnownTypes(string text, string type)
    {
        var r = MessageParser.Parse(text);
        Assert.True(r.Ok);
        Assert.Equal(type, r.Message!.Type);
    }

    [Theory]
    [InlineData(null, "malformed")]
    [InlineData("not json", "malformed")]
    [InlineData("[1,2]", "malformed")]
    [InlineData("""{"kind":"hello"}""", "malformed")]
    [InlineData("""{"type":5}""", "malformed")]
    [InlineData("""{"type":"cmd"}""", "unknown_type")]
    [InlineData("""{"type":"eval","code":"x"}""", "unknown_type")]
    public void RejectsInvalidMessages(string? text, string code)
    {
        var r = MessageParser.Parse(text);
        Assert.False(r.Ok);
        Assert.Equal(code, r.ErrorCode);
    }

    [Fact]
    public void RejectsOversizedMessage()
    {
        var text = """{"type":"telemetry","pad":" """ + new string('a', ProtocolConstants.MaxMessageChars) + "\"}";
        Assert.Equal("message_too_large", MessageParser.Parse(text).ErrorCode);
    }

    [Fact]
    public void AcceptsMessageAtSizeLimit()
    {
        var prefix = """{"type":"hb_ack","pad":" """;
        var text = prefix + new string('a', ProtocolConstants.MaxMessageChars - prefix.Length - 2) + "\"}";
        Assert.Equal(ProtocolConstants.MaxMessageChars, text.Length);
        Assert.True(MessageParser.Parse(text).Ok);
    }

    [Fact]
    public void RejectsExcessiveNesting()
    {
        var text = """{"type":"telemetry","d":""" + new string('[', 40) + new string(']', 40) + "}";
        Assert.Equal("malformed", MessageParser.Parse(text).ErrorCode);
    }
}
