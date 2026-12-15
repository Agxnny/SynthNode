namespace SynthNode.Application.Updates;

/// <summary>Which GitHub releases count as updates.</summary>
public enum UpdateChannel
{
    /// <summary>Releases and pre-releases. The default while every SynthNode release is a pre-release.</summary>
    Prerelease,

    /// <summary>Only releases that are not marked as pre-releases.</summary>
    Stable,
}

/// <summary>Where releases are looked up and what the updater accepts. Defaults point at the official repository.</summary>
public sealed record UpdateOptions
{
    public string Owner { get; init; } = "Agxnny";
    public string Repository { get; init; } = "SynthNode";

    /// <summary>The version of this application. Defaults to the build's <c>Version</c>.</summary>
    public SemanticVersion CurrentVersion { get; init; } = SemanticVersion.FromAssembly(typeof(UpdateOptions).Assembly);

    /// <summary>Folder that receives downloaded installers. It is emptied of older SynthNode installers before each download.</summary>
    public required string DownloadDirectory { get; init; }

    /// <summary>Whether this machine can run the Windows installer. Elsewhere the updater only reports and links releases.</summary>
    public bool CanInstall { get; init; } = OperatingSystem.IsWindows() && System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.X64;

    public long MaxInstallerBytes { get; init; } = 512L * 1024 * 1024;
    public int MaxMetadataBytes { get; init; } = 4 * 1024 * 1024;
    public int MaxChecksumBytes { get; init; } = 4 * 1024;
    public TimeSpan CheckTimeout { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromMinutes(20);

    /// <summary>The installer file name that a release must carry for a version, e.g. <c>SynthNode-0.2.1-win-x64-setup.exe</c>.</summary>
    public static string InstallerName(SemanticVersion v) => $"SynthNode-{v.Core}-win-x64-setup.exe";
}

/// <summary>A release file as GitHub lists it. <see cref="ApiSha256"/> is GitHub's own digest when it provides one.</summary>
public sealed record ReleaseAsset(string Name, long Size, Uri DownloadUrl, string? ApiSha256);

/// <summary>A published release that this application could update to.</summary>
public sealed record ReleaseCandidate(
    SemanticVersion Version,
    string Tag,
    string Title,
    bool IsPrerelease,
    DateTimeOffset? PublishedAt,
    Uri PageUrl,
    ReleaseAsset? Installer,
    ReleaseAsset? Checksum,
    string Notes)
{
    public bool HasInstaller => Installer is not null && Checksum is not null;
}

public enum UpdateCheckStatus { UpToDate, UpdateAvailable, Failed }

public sealed record UpdateCheckResult(UpdateCheckStatus Status, SemanticVersion Current, ReleaseCandidate? Latest, string Message, DateTimeOffset CheckedAt);

/// <summary>An installer whose SHA-256 matched the release's checksum file when it was downloaded.</summary>
public sealed record VerifiedInstaller(ReleaseCandidate Release, string Path, string Sha256, long Size);

public readonly record struct DownloadProgress(long Received, long Total)
{
    public double Fraction => Total <= 0 ? 0 : Math.Clamp((double)Received / Total, 0, 1);
}

/// <summary>A failure the user can act on. The message is written for the user and never contains secrets.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The operating-system actions the updater needs, separated so tests never start processes.</summary>
public interface IUpdateShell
{
    /// <summary>Start the downloaded installer as a normal interactive program.</summary>
    void StartInstaller(string path);

    /// <summary>Open a release page in the default browser.</summary>
    void OpenUrl(Uri url);
}

public sealed class DefaultUpdateShell : IUpdateShell
{
    public void StartInstaller(string path) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
        {
            UseShellExecute = true,
            WorkingDirectory = System.IO.Path.GetDirectoryName(path)!,
        })?.Dispose();

    public void OpenUrl(Uri url) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
}
