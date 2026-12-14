using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SynthNode.Application.Deployment;

public sealed record ArtifactFile(string Path, string Role, string Scope, string? ScriptId, double? ExpectedRam, string Content, string Sha256)
{
    public bool IsExecutable => ExpectedRam is not null;
    public bool DeployToAllHosts => Scope == "all";
}

/// <summary>Runtime artifacts embedded in the desktop application (no download at install or deploy time).</summary>
public sealed class ArtifactCatalog
{
    public ArtifactCatalog(string runtimeVersion, int protocol, IReadOnlyList<string> supportedGameVersions, IReadOnlyList<ArtifactFile> files)
    {
        RuntimeVersion = runtimeVersion;
        Protocol = protocol;
        SupportedGameVersions = supportedGameVersions;
        Files = files;
    }

    public string RuntimeVersion { get; }
    public int Protocol { get; }
    public IReadOnlyList<string> SupportedGameVersions { get; }
    public IReadOnlyList<ArtifactFile> Files { get; }

    public const string ConfigFile = "synthnode/config.txt";
    public const string IdentityFile = "synthnode/identity.txt";
    public const string CredentialFile = "synthnode/credential.txt";
    public const string InstallRecordFile = "synthnode/install.txt";
    public static readonly IReadOnlySet<string> GeneratedFiles = new HashSet<string> { ConfigFile, IdentityFile, CredentialFile, InstallRecordFile };

    public ArtifactFile? Find(string path) => Files.FirstOrDefault(f => f.Path == path);

    public static string Sha256Hex(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

    public static ArtifactCatalog LoadEmbedded()
    {
        var asm = typeof(ArtifactCatalog).Assembly;
        var names = asm.GetManifestResourceNames().ToDictionary(n => n.Replace('\\', '/'), n => n, StringComparer.Ordinal);
        string Read(string logical)
        {
            if (!names.TryGetValue(logical, out var actual)) throw new InvalidOperationException($"runtime artifact '{logical}' is missing from this build");
            using var s = asm.GetManifestResourceStream(actual)!;
            using var r = new StreamReader(s, Encoding.UTF8);
            return r.ReadToEnd().Replace("\r\n", "\n");
        }
        using var manifest = JsonDocument.Parse(Read("runtime/manifest.json"));
        var root = manifest.RootElement;
        var files = new List<ArtifactFile>();
        foreach (var f in root.GetProperty("files").EnumerateArray())
        {
            var path = f.GetProperty("path").GetString()!;
            var content = Read("runtime/" + path);
            files.Add(new ArtifactFile(path, f.GetProperty("role").GetString()!, f.GetProperty("scope").GetString()!,
                f.TryGetProperty("scriptId", out var sid) ? sid.GetString() : null,
                f.TryGetProperty("expectedRam", out var er) ? er.GetDouble() : null, content, Sha256Hex(content)));
        }
        return new ArtifactCatalog(root.GetProperty("runtimeVersion").GetString()!, root.GetProperty("protocol").GetInt32(),
            root.GetProperty("supportedGameVersions").EnumerateArray().Select(v => v.GetString()!).ToList(), files);
    }
}
