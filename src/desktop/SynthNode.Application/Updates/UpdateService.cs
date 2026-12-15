using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SynthNode.Application.Updates;

/// <summary>
/// Manual update check and installer download from the project's GitHub Releases.
/// <list type="bullet">
/// <item>Contacts GitHub only when the user asks: no background checks, no telemetry, no account.</item>
/// <item>HTTPS only, and only to GitHub's API, github.com and GitHub's release-asset hosts; every redirect is checked.</item>
/// <item>The installer is accepted only if its SHA-256 matches the release's <c>.sha256</c> file (and GitHub's own
/// asset digest when present), and it is hashed again immediately before it is started.</item>
/// </list>
/// The checksum comes from the same release as the installer, so it detects corrupted or altered downloads, not a
/// compromised release. The installer is not code-signed; see docs/user/UPDATING.md.
/// </summary>
public sealed partial class UpdateService : IDisposable
{
    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
    };
    private const int MaxRedirects = 5;
    private const int MaxNotesChars = 4000;

    private readonly HttpClient _http;
    private readonly IUpdateShell _shell;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public UpdateService(UpdateOptions options, HttpMessageHandler? handler = null, IUpdateShell? shell = null)
    {
        Options = options;
        _shell = shell ?? new DefaultUpdateShell();
        // Redirects are followed by hand so that every hop can be checked against the allowlist.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        // A generic product token: no user, machine or installation identifiers are sent.
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SynthNode-Desktop", options.CurrentVersion.ToString()));
    }

    public UpdateOptions Options { get; }
    public SemanticVersion CurrentVersion => Options.CurrentVersion;

    private string ReleasesApi => $"https://api.github.com/repos/{Options.Owner}/{Options.Repository}/releases?per_page=30";
    private string DownloadPrefix => $"https://github.com/{Options.Owner}/{Options.Repository}/releases/download/";
    private string PagePrefix => $"https://github.com/{Options.Owner}/{Options.Repository}/releases/";

    /// <summary>The project's release list, for when no installable update is offered.</summary>
    public Uri ReleasesPage => new($"https://github.com/{Options.Owner}/{Options.Repository}/releases");

    // ===================================================================== check

    /// <summary>Asks GitHub for the newest release on <paramref name="channel"/>. Never throws for network or data errors.</summary>
    public async Task<UpdateCheckResult> CheckAsync(UpdateChannel channel, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Options.CheckTimeout);
            byte[] body;
            try
            {
                using var response = await GetAsync(new Uri(ReleasesApi), "application/vnd.github+json", timeout.Token).ConfigureAwait(false);
                await EnsureSuccessAsync(response, "the release list").ConfigureAwait(false);
                body = await ReadBoundedAsync(response, Options.MaxMetadataBytes, "The release list", timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new UpdateException($"GitHub did not answer within {Options.CheckTimeout.TotalSeconds:0} seconds. Check your internet connection and try again.");
            }
            var releases = ParseReleases(body);
            var latest = SelectLatest(releases, channel);
            if (latest is null)
            {
                var what = channel == UpdateChannel.Stable ? "No stable (non-pre-release) SynthNode release" : "No SynthNode release";
                return new(UpdateCheckStatus.UpToDate, CurrentVersion, null,
                    $"{what} with a Windows installer is published yet. You have {CurrentVersion}.", now);
            }
            if (latest.Version > CurrentVersion)
                return new(UpdateCheckStatus.UpdateAvailable, CurrentVersion, latest,
                    $"SynthNode {latest.Version} is available{(latest.IsPrerelease ? " (pre-release)" : "")}. You have {CurrentVersion}.", now);
            return new(UpdateCheckStatus.UpToDate, CurrentVersion, latest,
                $"SynthNode is up to date. You have {CurrentVersion}; the newest {(channel == UpdateChannel.Stable ? "stable release" : "release")} is {latest.Version}.", now);
        }
        catch (UpdateException e)
        {
            return new(UpdateCheckStatus.Failed, CurrentVersion, null, e.Message, now);
        }
        catch (OperationCanceledException)
        {
            return new(UpdateCheckStatus.Failed, CurrentVersion, null, "The update check was cancelled.", now);
        }
        catch (HttpRequestException e)
        {
            return new(UpdateCheckStatus.Failed, CurrentVersion, null, $"Could not reach GitHub: {e.Message}", now);
        }
        catch (IOException e)
        {
            // The connection broke while the release list was being read (HttpIOException).
            return new(UpdateCheckStatus.Failed, CurrentVersion, null, $"The connection to GitHub broke off: {e.Message}", now);
        }
    }

    /// <summary>Parses GitHub's release list. Entries that are drafts, malformed or point outside this repository are dropped.</summary>
    internal IReadOnlyList<ReleaseCandidate> ParseReleases(byte[] json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { throw new UpdateException("GitHub returned a release list that could not be read."); }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new UpdateException("GitHub returned a release list in an unexpected format.");
            var list = new List<ReleaseCandidate>();
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object) continue;
                if (Bool(r, "draft")) continue;
                var tag = Str(r, "tag_name");
                if (!SemanticVersion.TryParse(tag, out var version)) continue;
                if (!TryUri(Str(r, "html_url"), PagePrefix, out var page)) continue;
                ReleaseAsset? installer = null, checksum = null;
                var installerName = UpdateOptions.InstallerName(version);
                if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in assets.EnumerateArray())
                    {
                        if (a.ValueKind != JsonValueKind.Object) continue;
                        var name = Str(a, "name");
                        if (name is null || !TryUri(Str(a, "browser_download_url"), DownloadPrefix, out var url)) continue;
                        var size = a.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var n) ? n : -1;
                        var asset = new ReleaseAsset(name, size, url, ApiDigest(Str(a, "digest")));
                        if (string.Equals(name, installerName, StringComparison.Ordinal)) installer = asset;
                        else if (string.Equals(name, installerName + ".sha256", StringComparison.Ordinal)) checksum = asset;
                    }
                }
                DateTimeOffset? published = DateTimeOffset.TryParse(Str(r, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var p) ? p : null;
                var notes = Str(r, "body") ?? "";
                if (notes.Length > MaxNotesChars) notes = notes[..MaxNotesChars] + "…";
                list.Add(new ReleaseCandidate(version, tag!, Str(r, "name") is { Length: > 0 } t ? t : tag!, Bool(r, "prerelease"), published, page,
                    installer, checksum, notes.Replace("\r\n", "\n", StringComparison.Ordinal)));
            }
            return list;
        }
    }

    /// <summary>The highest version on the channel. Where this machine can install, only releases with both installer files count.</summary>
    internal ReleaseCandidate? SelectLatest(IEnumerable<ReleaseCandidate> releases, UpdateChannel channel) =>
        releases
            .Where(r => channel == UpdateChannel.Prerelease || (!r.IsPrerelease && !r.Version.IsPrerelease))
            .Where(r => !Options.CanInstall || r.HasInstaller)
            .OrderByDescending(r => r.Version)
            .FirstOrDefault();

    // ===================================================================== download

    /// <summary>
    /// Downloads the release's installer, verifies it and returns its path. On any failure no installer is left behind.
    /// </summary>
    public async Task<VerifiedInstaller> DownloadAsync(ReleaseCandidate release, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        if (!Options.CanInstall) throw new UpdateException("Installing updates from inside SynthNode is only supported on 64-bit Windows. Download the release from its page instead.");
        if (release.Installer is not { } installer || release.Checksum is not { } checksum)
            throw new UpdateException($"Release {release.Version} has no Windows installer with a checksum file.");
        if (release.Version <= CurrentVersion) throw new UpdateException($"Release {release.Version} is not newer than this version ({CurrentVersion}).");
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false)) throw new UpdateException("A download is already in progress.");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Options.DownloadTimeout);
            try
            {
                return await DownloadCoreAsync(release, installer, checksum, progress, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new UpdateException($"The download took longer than {Options.DownloadTimeout.TotalMinutes:0} minutes and was stopped. Try again.");
            }
            catch (HttpRequestException e)
            {
                throw new UpdateException($"The download failed: {e.Message}", e);
            }
            catch (HttpIOException e)
            {
                throw new UpdateException($"The download broke off: {e.Message}", e);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new UpdateException($"The installer could not be saved in {Options.DownloadDirectory}: {e.Message}", e);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<VerifiedInstaller> DownloadCoreAsync(ReleaseCandidate release, ReleaseAsset installer, ReleaseAsset checksum, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (installer.Size > Options.MaxInstallerBytes)
            throw new UpdateException($"The installer for {release.Version} is larger than SynthNode accepts ({installer.Size / 1048576} MB).");

        // 1. The published checksum.
        string expected;
        using (var response = await GetAsync(checksum.DownloadUrl, "application/octet-stream", ct).ConfigureAwait(false))
        {
            await EnsureSuccessAsync(response, "the checksum file").ConfigureAwait(false);
            var text = Encoding.UTF8.GetString(await ReadBoundedAsync(response, Options.MaxChecksumBytes, "The checksum file", ct).ConfigureAwait(false));
            expected = ParseChecksumFile(text, installer.Name);
        }
        if (installer.ApiSha256 is { } apiDigest && !string.Equals(apiDigest, expected, StringComparison.Ordinal))
            throw new UpdateException($"The release's checksum file and GitHub's own digest for {installer.Name} disagree. The installer was not downloaded.");

        // 2. The installer, hashed while it streams to a temporary file.
        Directory.CreateDirectory(Options.DownloadDirectory);
        RemoveOldDownloads();
        var final = Path.Combine(Options.DownloadDirectory, installer.Name);
        var partial = final + ".partial";
        long received = 0;
        try
        {
            using var response = await GetAsync(installer.DownloadUrl, "application/octet-stream", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, "the installer").ConfigureAwait(false);
            var total = installer.Size > 0 ? installer.Size : response.Content.Headers.ContentLength ?? -1;
            if (response.Content.Headers.ContentLength is { } announced && (announced > Options.MaxInstallerBytes || (installer.Size > 0 && announced != installer.Size)))
                throw new UpdateException("GitHub announced an installer of a different size than the release lists. The download was stopped.");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                progress?.Report(new DownloadProgress(0, total));
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    received += read;
                    if (received > Options.MaxInstallerBytes || (installer.Size > 0 && received > installer.Size))
                        throw new UpdateException("The installer is larger than the release lists. The download was stopped.");
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    progress?.Report(new DownloadProgress(received, total));
                }
            }
            if (installer.Size > 0 && received != installer.Size)
                throw new UpdateException($"The download ended early ({received} of {installer.Size} bytes). Try again.");
            var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(expected)))
                throw new UpdateException($"The downloaded installer does not match the release's SHA-256 checksum, so it was deleted. Expected {expected}, got {actual}.");
            File.Move(partial, final, overwrite: true);
            return new VerifiedInstaller(release, final, expected, received);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    /// <summary>
    /// Reads a checksum file as written by <c>packaging/windows/build-installer.ps1</c> (<c>&lt;sha256&gt;  &lt;file name&gt;</c>, also
    /// <c>sha256sum</c>'s <c>*name</c> form, or a bare hash). A named file must be the installer.
    /// </summary>
    internal static string ParseChecksumFile(string text, string expectedName)
    {
        var line = text.TrimStart('﻿').Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var m = line is null ? Match.Empty : ChecksumLine().Match(line);
        if (!m.Success) throw new UpdateException("The release's checksum file is not in the expected format. The installer was not downloaded.");
        if (m.Groups[2].Success && !string.Equals(m.Groups[2].Value.Trim(), expectedName, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException($"The release's checksum file is for '{m.Groups[2].Value.Trim()}', not {expectedName}. The installer was not downloaded.");
        return m.Groups[1].Value.ToLowerInvariant();
    }

    [GeneratedRegex(@"^([0-9A-Fa-f]{64})(?:\s+\*?(\S.*))?$")]
    private static partial Regex ChecksumLine();

    // ===================================================================== install

    /// <summary>
    /// Hashes the downloaded installer once more and starts it. The caller then closes SynthNode so the installer can
    /// replace its files; user data in the data folder is never touched by the installer.
    /// </summary>
    public async Task LaunchAsync(VerifiedInstaller installer, CancellationToken ct = default)
    {
        if (!Options.CanInstall) throw new UpdateException("Installing updates from inside SynthNode is only supported on 64-bit Windows.");
        var full = Path.GetFullPath(installer.Path);
        var dir = Path.GetFullPath(Options.DownloadDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || !string.Equals(Path.GetFileName(full), UpdateOptions.InstallerName(installer.Release.Version), StringComparison.Ordinal))
            throw new UpdateException("Refusing to start an installer from outside SynthNode's update folder.");
        if (!File.Exists(full)) throw new UpdateException("The downloaded installer is gone. Download it again.");
        string actual;
        try
        {
            await using var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct).ConfigureAwait(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException($"The downloaded installer could not be read: {e.Message}", e);
        }
        if (!string.Equals(actual, installer.Sha256, StringComparison.Ordinal))
        {
            TryDelete(full);
            throw new UpdateException("The downloaded installer changed after it was verified, so it was deleted. Download it again.");
        }
        _shell.StartInstaller(full);
    }

    /// <summary>Opens a release page (or the release list) in the browser. Only this repository's pages are opened.</summary>
    public void OpenReleasePage(ReleaseCandidate? release)
    {
        var url = release?.PageUrl ?? ReleasesPage;
        if (!url.AbsoluteUri.StartsWith(PagePrefix, StringComparison.OrdinalIgnoreCase) && url != ReleasesPage) throw new UpdateException("Refusing to open a page outside the SynthNode releases.");
        _shell.OpenUrl(url);
    }

    // ===================================================================== HTTP helpers

    private async Task<HttpResponseMessage> GetAsync(Uri uri, string accept, CancellationToken ct)
    {
        for (var hop = 0; ; hop++)
        {
            EnsureAllowed(uri);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd(accept);
            if (uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)) request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location is null) throw new UpdateException("GitHub sent a redirect without a destination.");
                if (hop >= MaxRedirects) throw new UpdateException("GitHub redirected too many times.");
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }
            return response;
        }
    }

    /// <summary>HTTPS on the default port to GitHub's hosts only, without credentials in the URL.</summary>
    internal static void EnsureAllowed(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0 || !AllowedHosts.Contains(uri.Host))
            throw new UpdateException($"Refusing to contact {(uri.IsAbsoluteUri ? uri.GetLeftPart(UriPartial.Authority) : "a relative address")}: updates are only downloaded from GitHub over HTTPS.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string what)
    {
        if (response.IsSuccessStatusCode) return;
        var code = (int)response.StatusCode;
        if (code is 403 or 429 && response.Headers.TryGetValues("X-RateLimit-Remaining", out var rem) && rem.FirstOrDefault() == "0")
        {
            var reset = response.Headers.TryGetValues("X-RateLimit-Reset", out var r) && long.TryParse(r.FirstOrDefault(), out var epoch)
                ? $" after {DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime():HH:mm}" : " later";
            throw new UpdateException($"GitHub's limit for update checks from this network was reached (60 per hour). Try again{reset}.");
        }
        if (code == 429) throw new UpdateException("GitHub asked SynthNode to slow down. Try again in a few minutes.");
        if (code == 404) throw new UpdateException($"GitHub could not find {what} (HTTP 404).");
        await Task.CompletedTask.ConfigureAwait(false);
        throw new UpdateException($"GitHub returned an error for {what} (HTTP {code}). Try again later.");
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int max, string what, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > max) throw new UpdateException($"{what} is larger than expected.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > max) throw new UpdateException($"{what} is larger than expected.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static bool TryUri(string? value, string requiredPrefix, out Uri uri)
    {
        uri = null!;
        if (value is null || !value.StartsWith(requiredPrefix, StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(value, UriKind.Absolute, out var u)) return false;
        try { EnsureAllowed(u); } catch (UpdateException) { return false; }
        uri = u;
        return true;
    }

    private static string? ApiDigest(string? digest) =>
        digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 71 && digest.AsSpan(7).ContainsAnyExcept("0123456789abcdefABCDEF") is false
            ? digest[7..].ToLowerInvariant() : null;

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private void RemoveOldDownloads()
    {
        foreach (var f in Directory.EnumerateFiles(Options.DownloadDirectory, "SynthNode-*-win-x64-setup.exe*")) TryDelete(f);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }
}
