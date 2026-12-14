namespace SynthNode.Proto.Host;

/// <summary>
/// Browser Origin allowlist for the runtime endpoint. This blocks unrelated web pages from even
/// attempting a handshake; it is not authentication (non-browser clients can forge Origin).
/// </summary>
public sealed class OriginPolicy(PrototypeOptions options)
{
    private static readonly string[] Defaults =
    {
        "https://bitburner-official.github.io", // official browser build
        "file://", "null",                       // Electron/Steam loads index.html from disk (to be confirmed live)
    };

    public bool Allowed(string? origin)
    {
        if (options.AllowAnyOrigin) return true;
        if (origin is null) return true; // non-browser client; authentication still required
        if (Defaults.Contains(origin, StringComparer.OrdinalIgnoreCase)) return true;
        if (options.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)) return true;
        // Locally served builds (e.g. a self-built copy of the game on localhost).
        return Uri.TryCreate(origin, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" &&
               (u.Host == "localhost" || u.Host == "127.0.0.1" || u.Host == "[::1]");
    }
}
