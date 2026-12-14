using System.Text.Json;

namespace SynthNode.Proto.Core.Protocol;

/// <summary>A structurally validated inbound runtime message.</summary>
public sealed record InboundMessage(string Type, JsonElement Root);

public sealed record ParseResult(InboundMessage? Message, string? ErrorCode, string? ErrorMessage)
{
    public bool Ok => Message is not null;
    public static ParseResult Fail(string code, string message) => new(null, code, message);
}

/// <summary>Validates size, JSON syntax and envelope shape of runtime messages.</summary>
public static class MessageParser
{
    private static readonly HashSet<string> KnownTypes =
        new(StringComparer.Ordinal) { "hello", "hb_ack", "telemetry", "result", "error" };

    public static ParseResult Parse(string? text)
    {
        if (text is null) return ParseResult.Fail("malformed", "empty message");
        if (text.Length > ProtocolConstants.MaxMessageChars)
            return ParseResult.Fail("message_too_large", $"message exceeds {ProtocolConstants.MaxMessageChars} characters");

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException)
        {
            return ParseResult.Fail("malformed", "invalid JSON");
        }

        var root = doc.RootElement.Clone();
        doc.Dispose();
        if (root.ValueKind != JsonValueKind.Object) return ParseResult.Fail("malformed", "message must be a JSON object");
        if (!root.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
            return ParseResult.Fail("malformed", "missing string 'type'");
        var type = typeEl.GetString()!;
        if (!KnownTypes.Contains(type)) return ParseResult.Fail("unknown_type", "unsupported message type");
        return new ParseResult(new InboundMessage(type, root), null, null);
    }

    public static string? GetString(this JsonElement el, string name, int maxLength = 256)
    {
        if (!el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
        var s = v.GetString();
        return s is not null && s.Length <= maxLength ? s : null;
    }

    public static int? GetInt(this JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number) return null;
        return v.TryGetInt32(out var i) ? i : null;
    }

    public static JsonElement? GetObject(this JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Object) return null;
        return v;
    }
}
