using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SynthNode.Application.Automation;
using SynthNode.Application.Persistence;
using SynthNode.Application.Updates;

namespace SynthNode.Tests;

/// <summary>Answers requests from a URL → response table and records every request. No network is used.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    public readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> Routes = new(StringComparer.Ordinal);
    public readonly List<HttpRequestMessage> Requests = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request);
        ct.ThrowIfCancellationRequested();
        var url = request.RequestUri!.AbsoluteUri;
        return Task.FromResult(Routes.TryGetValue(url, out var f) ? f(request) : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public void Bytes(string url, byte[] body) => Routes[url] = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
    public void Text(string url, string body) => Bytes(url, Encoding.UTF8.GetBytes(body));
    public void Redirect(string url, string to) => Routes[url] = _ =>
    {
        var r = new HttpResponseMessage(HttpStatusCode.Found);
        r.Headers.Location = new Uri(to);
        return r;
    };
}

internal sealed class FakeShell : IUpdateShell
{
    public readonly List<string> Started = [];
    public readonly List<Uri> Opened = [];
    public void StartInstaller(string path) => Started.Add(path);
    public void OpenUrl(Uri url) => Opened.Add(url);
}

public sealed class UpdateTests : IDisposable
{
    private const string Api = "https://api.github.com/repos/Agxnny/SynthNode/releases?per_page=30";
    private const string Dl = "https://github.com/Agxnny/SynthNode/releases/download/";
    private readonly TempDir _dir = new();
    private readonly FakeGitHub _gh = new();
    private readonly FakeShell _shell = new();

    public void Dispose() => _dir.Dispose();

    private string Updates => Path.Combine(_dir.Path, "updates");

    private UpdateService Service(string current = "0.2.0", bool canInstall = true, long maxBytes = 512L * 1024 * 1024) =>
        new(new UpdateOptions { CurrentVersion = SemanticVersion.Parse(current), DownloadDirectory = Updates, CanInstall = canInstall, MaxInstallerBytes = maxBytes }, _gh, _shell);

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private static JsonObject Release(string tag, bool prerelease = true, bool draft = false, bool assets = true, long? size = null, string? digest = null, string? owner = "Agxnny")
    {
        var v = tag.TrimStart('v').Split('-')[0];
        var exe = $"SynthNode-{v}-win-x64-setup.exe";
        var list = new JsonArray();
        if (assets)
        {
            list.Add(new JsonObject { ["name"] = exe, ["size"] = size ?? 0, ["browser_download_url"] = $"https://github.com/{owner}/SynthNode/releases/download/{tag}/{exe}", ["digest"] = digest });
            list.Add(new JsonObject { ["name"] = exe + ".sha256", ["size"] = 101, ["browser_download_url"] = $"https://github.com/{owner}/SynthNode/releases/download/{tag}/{exe}.sha256" });
        }
        return new JsonObject
        {
            ["tag_name"] = tag, ["name"] = "SynthNode " + tag.TrimStart('v'), ["draft"] = draft, ["prerelease"] = prerelease,
            ["html_url"] = $"https://github.com/{owner}/SynthNode/releases/tag/{tag}", ["published_at"] = "2026-12-15T04:00:00Z",
            ["body"] = "Notes for " + tag, ["assets"] = list,
        };
    }

    private void List(params JsonObject[] releases) => _gh.Text(Api, new JsonArray(releases.Select(r => (JsonNode)r).ToArray()).ToJsonString());

    /// <summary>Publishes an installer with a correct checksum file for a tag and returns its bytes.</summary>
    private byte[] Publish(string tag, int length = 300_000, string? checksumText = null)
    {
        var v = tag.TrimStart('v').Split('-')[0];
        var exe = $"SynthNode-{v}-win-x64-setup.exe";
        var bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        _gh.Bytes($"{Dl}{tag}/{exe}", bytes);
        _gh.Text($"{Dl}{tag}/{exe}.sha256", checksumText ?? $"﻿{Sha(bytes)}  {exe}\r\n");
        return bytes;
    }

    // ------------------------------------------------------------------ versions
    [Theory]
    [InlineData("0.2.1", "0.2.0")]
    [InlineData("v1.0.0", "0.99.99")]
    [InlineData("0.10.0", "0.9.0")]
    [InlineData("1.0.0", "1.0.0-rc.1")]
    [InlineData("1.0.0-rc.2", "1.0.0-rc.1")]
    [InlineData("1.0.0-rc.10", "1.0.0-rc.2")]
    [InlineData("1.0.0-beta", "1.0.0-alpha.9")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha")]
    [InlineData("1.0.0-alpha.beta", "1.0.0-alpha.1")]
    public void Versions_follow_semver_precedence(string higher, string lower)
    {
        Assert.True(SemanticVersion.Parse(higher) > SemanticVersion.Parse(lower));
        Assert.True(SemanticVersion.Parse(lower) < SemanticVersion.Parse(higher));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("01.2.3")]
    [InlineData("1.2.3.4")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-01")]
    [InlineData("latest")]
    [InlineData("v1.2.3 ")]
    [InlineData("99999999999.0.0")]
    public void Malformed_versions_are_rejected(string text) => Assert.False(SemanticVersion.TryParse(text, out _));

    [Fact]
    public void Build_metadata_is_ignored_and_core_names_the_installer()
    {
        var v = SemanticVersion.Parse("v1.2.3-rc.1+abc");
        Assert.Equal("1.2.3", v.Core);
        Assert.Equal(SemanticVersion.Parse("1.2.3-rc.1"), v);
        Assert.Equal("SynthNode-1.2.3-win-x64-setup.exe", UpdateOptions.InstallerName(v));
    }

    [Fact]
    public void Current_version_defaults_to_the_build_version()
    {
        var v = new UpdateOptions { DownloadDirectory = Updates }.CurrentVersion;
        Assert.Equal(SemanticVersion.FromAssembly(typeof(UpdateService).Assembly), v);
        Assert.False(v.IsPrerelease);
    }

    // ------------------------------------------------------------------ check
    [Fact]
    public async Task Finds_the_newest_prerelease_when_every_release_is_one()
    {
        List(Release("v0.2.0"), Release("v0.2.2"), Release("v0.2.1"), Release("v0.1.0"));
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, r.Status);
        Assert.Equal("0.2.2", r.Latest!.Version.ToString());
        Assert.True(r.Latest.IsPrerelease);
        Assert.True(r.Latest.HasInstaller);
        Assert.Contains("0.2.2 is available (pre-release)", r.Message);
        Assert.Equal("Notes for v0.2.2", r.Latest.Notes);
    }

    [Fact]
    public async Task Stable_channel_ignores_prereleases()
    {
        List(Release("v0.3.0"), Release("v0.2.1", prerelease: false), Release("v0.4.0-rc.1", prerelease: false));
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Stable);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, r.Status);
        Assert.Equal("0.2.1", r.Latest!.Version.ToString());
    }

    [Fact]
    public async Task Stable_channel_with_only_prereleases_reports_none_published()
    {
        List(Release("v0.2.1"));
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Stable);
        Assert.Equal(UpdateCheckStatus.UpToDate, r.Status);
        Assert.Null(r.Latest);
        Assert.Contains("No stable", r.Message);
    }

    [Fact]
    public async Task Up_to_date_when_newest_is_current_or_older()
    {
        List(Release("v0.2.0"), Release("v0.1.0"));
        using var svc = Service("0.2.0");
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.UpToDate, r.Status);
        Assert.Contains("up to date", r.Message);
    }

    [Fact]
    public async Task Drafts_malformed_tags_foreign_urls_and_releases_without_installer_are_skipped()
    {
        var foreignAsset = Release("v0.6.0");
        foreignAsset["assets"]![0]!["browser_download_url"] = "https://evil.example/SynthNode-0.6.0-win-x64-setup.exe";
        List(Release("v0.9.0", draft: true), Release("nightly"), Release("v0.8.0", owner: "someone-else"), Release("v0.7.0", assets: false), foreignAsset, Release("v0.2.3"),
            new JsonObject { ["tag_name"] = 5 }, new JsonObject());
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal("0.2.3", r.Latest!.Version.ToString());
    }

    [Fact]
    public async Task Without_installer_support_releases_are_reported_but_not_required_to_have_assets()
    {
        List(Release("v0.3.0", assets: false));
        using var svc = Service(canInstall: false);
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, r.Status);
        Assert.False(r.Latest!.HasInstaller);
        await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(r.Latest));
    }

    [Fact]
    public async Task Check_sends_only_a_generic_user_agent_and_the_api_headers()
    {
        List(Release("v0.2.1"));
        using var svc = Service();
        await svc.CheckAsync(UpdateChannel.Prerelease);
        var req = Assert.Single(_gh.Requests);
        Assert.Equal(Api, req.RequestUri!.AbsoluteUri);
        Assert.Equal("SynthNode-Desktop/0.2.0", req.Headers.UserAgent.ToString());
        Assert.Contains("application/vnd.github+json", req.Headers.Accept.ToString());
        Assert.Null(req.Headers.Authorization);
    }

    [Fact]
    public async Task Rate_limit_is_explained()
    {
        _gh.Routes[Api] = _ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Forbidden);
            r.Headers.Add("X-RateLimit-Remaining", "0");
            r.Headers.Add("X-RateLimit-Reset", "1800000000");
            return r;
        };
        using var svc = Service();
        var res = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.Failed, res.Status);
        Assert.Contains("limit", res.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "404")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task Http_errors_fail_the_check_without_throwing(HttpStatusCode code, string expected)
    {
        _gh.Routes[Api] = _ => new HttpResponseMessage(code);
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.Failed, r.Status);
        Assert.Contains(expected, r.Message);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"message\":\"x\"}")]
    public async Task Unexpected_responses_fail_the_check(string body)
    {
        _gh.Text(Api, body);
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.Failed, r.Status);
        Assert.Contains("release list", r.Message);
    }

    [Fact]
    public async Task Oversized_release_list_is_refused()
    {
        _gh.Text(Api, "[" + new string(' ', 5 * 1024 * 1024) + "]");
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.Failed, r.Status);
        Assert.Contains("larger than expected", r.Message);
    }

    [Fact]
    public async Task Connection_failure_fails_the_check()
    {
        _gh.Routes[Api] = _ => throw new HttpRequestException("No such host is known.");
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.Failed, r.Status);
        Assert.Contains("Could not reach GitHub", r.Message);
    }

    [Fact]
    public async Task Connection_breaking_while_reading_the_list_fails_the_check()
    {
        _gh.Routes[Api] = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream()) };
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.Failed, r.Status);
        Assert.Contains("broke off", r.Message);
    }

    [Fact]
    public async Task Download_broken_mid_stream_is_an_update_error()
    {
        var bytes = Publish("v0.2.1");
        _gh.Routes[$"{Dl}v0.2.1/SynthNode-0.2.1-win-x64-setup.exe"] = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream()) };
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(release));
        Assert.Contains("broke off", e.Message);
        Assert.Empty(Directory.EnumerateFiles(Updates));
    }

    [Fact]
    public async Task Unwritable_download_folder_is_an_update_error()
    {
        var bytes = Publish("v0.2.1");
        List(Release("v0.2.1", size: bytes.Length));
        // A file where the folder should be makes CreateDirectory fail on every platform.
        var blocked = Path.Combine(_dir.Path, "blocked");
        await File.WriteAllTextAsync(blocked, "");
        using var svc = new UpdateService(new UpdateOptions { CurrentVersion = SemanticVersion.Parse("0.2.0"), DownloadDirectory = Path.Combine(blocked, "updates"), CanInstall = true }, _gh, _shell);
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(r.Latest!));
        Assert.Contains("could not be saved", e.Message);
    }

    private sealed class BrokenStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Cancelled_check_reports_cancellation()
    {
        List(Release("v0.2.1"));
        using var svc = Service();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease, cts.Token);
        Assert.Equal(UpdateCheckStatus.Failed, r.Status);
        Assert.Contains("cancelled", r.Message);
    }

    [Theory]
    [InlineData("http://api.github.com/x")]
    [InlineData("https://api.github.com:8443/x")]
    [InlineData("https://evil.example/x")]
    [InlineData("https://github.com.evil.example/x")]
    [InlineData("https://user:pass@github.com/x")]
    public void Only_https_github_hosts_are_contacted(string url) =>
        Assert.Throws<UpdateException>(() => UpdateService.EnsureAllowed(new Uri(url)));

    [Theory]
    [InlineData("https://api.github.com/repos")]
    [InlineData("https://github.com/Agxnny/SynthNode/releases/download/v1/x")]
    [InlineData("https://objects.githubusercontent.com/x")]
    [InlineData("https://release-assets.githubusercontent.com/x")]
    public void GitHub_hosts_are_allowed(string url) => UpdateService.EnsureAllowed(new Uri(url));

    // ------------------------------------------------------------------ download
    private async Task<(UpdateService Svc, ReleaseCandidate Release)> Offer(string tag, byte[]? published = null, long? size = null, string? digest = null)
    {
        List(Release(tag, size: size ?? published?.Length, digest: digest));
        var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, r.Status);
        return (svc, r.Latest!);
    }

    [Fact]
    public async Task Downloads_and_verifies_the_installer_then_launches_after_rehashing()
    {
        var bytes = Publish("v0.2.1");
        var (svc, release) = await Offer("v0.2.1", bytes, digest: "sha256:" + Sha(bytes));
        using var _ = svc;
        var reports = new List<DownloadProgress>();
        var verified = await svc.DownloadAsync(release, new SyncProgress(reports.Add));
        Assert.Equal(Path.Combine(Updates, "SynthNode-0.2.1-win-x64-setup.exe"), verified.Path);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(verified.Path));
        Assert.Equal(Sha(bytes), verified.Sha256);
        Assert.False(File.Exists(verified.Path + ".partial"));
        Assert.Equal(1.0, reports[^1].Fraction);

        await svc.LaunchAsync(verified);
        Assert.Equal(verified.Path, Assert.Single(_shell.Started));
    }

    [Fact]
    public async Task Redirects_to_the_asset_host_are_followed()
    {
        var bytes = Publish("v0.2.1");
        const string cdn = "https://release-assets.githubusercontent.com/github-production-release-asset/1/abc";
        _gh.Bytes(cdn, bytes);
        _gh.Redirect($"{Dl}v0.2.1/SynthNode-0.2.1-win-x64-setup.exe", cdn);
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        var verified = await svc.DownloadAsync(release);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(verified.Path));
    }

    [Theory]
    [InlineData("http://release-assets.githubusercontent.com/x")]
    [InlineData("https://evil.example/x")]
    public async Task Redirects_away_from_github_or_to_http_are_refused(string target)
    {
        var bytes = Publish("v0.2.1");
        _gh.Redirect($"{Dl}v0.2.1/SynthNode-0.2.1-win-x64-setup.exe", target);
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(release));
        Assert.Contains("only downloaded from GitHub over HTTPS", e.Message);
        Assert.DoesNotContain(_gh.Requests, r => r.RequestUri!.Host == "evil.example");
        Assert.Empty(Directory.EnumerateFiles(Updates));
    }

    [Fact]
    public async Task Redirect_loops_are_bounded()
    {
        Publish("v0.2.1");
        const string a = "https://objects.githubusercontent.com/a";
        _gh.Redirect($"{Dl}v0.2.1/SynthNode-0.2.1-win-x64-setup.exe", a);
        _gh.Redirect(a, a);
        var (svc, release) = await Offer("v0.2.1", size: 300_000);
        using var _ = svc;
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(release));
        Assert.Contains("too many", e.Message);
    }

    [Fact]
    public async Task Hash_mismatch_deletes_the_download()
    {
        var bytes = Publish("v0.2.1", checksumText: new string('a', 64) + "  SynthNode-0.2.1-win-x64-setup.exe");
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(release));
        Assert.Contains("does not match", e.Message);
        Assert.Empty(Directory.EnumerateFiles(Updates));
    }

    [Fact]
    public async Task GitHub_digest_disagreeing_with_checksum_file_stops_before_download()
    {
        var bytes = Publish("v0.2.1");
        var (svc, release) = await Offer("v0.2.1", bytes, digest: "sha256:" + new string('b', 64));
        using var _ = svc;
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(release));
        Assert.Contains("disagree", e.Message);
        Assert.DoesNotContain(_gh.Requests, r => r.RequestUri!.AbsoluteUri.EndsWith(".exe", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a hash")]
    [InlineData("abc123  SynthNode-0.2.1-win-x64-setup.exe")]
    public async Task Malformed_checksum_file_stops_before_download(string text)
    {
        var bytes = Publish("v0.2.1", checksumText: text);
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(release));
        Assert.Contains("checksum file", e.Message);
    }

    [Fact]
    public async Task Checksum_file_naming_another_file_is_refused()
    {
        var bytes = new byte[10];
        var text = $"{Sha(bytes)}  SynthNode-9.9.9-win-x64-setup.exe";
        Assert.Contains("not SynthNode-0.2.1", Assert.Throws<UpdateException>(() => UpdateService.ParseChecksumFile(text, "SynthNode-0.2.1-win-x64-setup.exe")).Message);
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{0} *SynthNode-0.2.1-win-x64-setup.exe")]
    [InlineData("﻿{0}  SynthNode-0.2.1-win-x64-setup.exe\r\n")]
    [InlineData("{0}  synthnode-0.2.1-WIN-x64-setup.exe")]
    public void Checksum_file_formats_are_accepted(string format)
    {
        var hash = Sha([1, 2, 3]);
        Assert.Equal(hash, UpdateService.ParseChecksumFile(string.Format(format, hash.ToUpperInvariant()), "SynthNode-0.2.1-win-x64-setup.exe"));
    }

    [Fact]
    public async Task Installer_larger_than_listed_is_stopped()
    {
        Publish("v0.2.1", length: 300_000);
        var (svc, release) = await Offer("v0.2.1", size: 1000);
        using var _ = svc;
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(release));
        Assert.Contains("size", e.Message);
        Assert.Empty(Directory.EnumerateFiles(Updates));
    }

    [Fact]
    public async Task Truncated_download_is_rejected()
    {
        Publish("v0.2.1", length: 300_000);
        var (svc, release) = await Offer("v0.2.1", size: 400_000);
        using var _ = svc;
        // ByteArrayContent announces its real length, which differs from the listed size.
        await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(release));
        Assert.Empty(Directory.EnumerateFiles(Updates));
    }

    [Fact]
    public async Task Installer_above_the_size_cap_is_refused_before_download()
    {
        Publish("v0.2.1", length: 3000);
        List(Release("v0.2.1", size: 3000));
        using var svc = Service(maxBytes: 2000);
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(r.Latest!));
        Assert.Contains("larger than SynthNode accepts", e.Message);
        Assert.Single(_gh.Requests); // only the release list
    }

    [Fact]
    public async Task Cancelled_download_leaves_nothing_behind()
    {
        var bytes = Publish("v0.2.1");
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p => { if (p.Received > 0) cts.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => svc.DownloadAsync(release, progress, cts.Token));
        Assert.Empty(Directory.EnumerateFiles(Updates));
    }

    [Fact]
    public async Task Older_downloads_are_removed_and_unrelated_files_kept()
    {
        Directory.CreateDirectory(Updates);
        await File.WriteAllTextAsync(Path.Combine(Updates, "SynthNode-0.1.0-win-x64-setup.exe"), "old");
        await File.WriteAllTextAsync(Path.Combine(Updates, "SynthNode-0.1.5-win-x64-setup.exe.partial"), "old");
        await File.WriteAllTextAsync(Path.Combine(Updates, "notes.txt"), "keep");
        var bytes = Publish("v0.2.1");
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        await svc.DownloadAsync(release);
        Assert.Equal(["SynthNode-0.2.1-win-x64-setup.exe", "notes.txt"], Directory.EnumerateFiles(Updates).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Release_not_newer_than_current_is_not_downloaded()
    {
        var bytes = Publish("v0.2.1");
        var (svc, release) = await Offer("v0.2.1", bytes);
        svc.Dispose();
        using var older = Service("0.3.0");
        var e = await Assert.ThrowsAsync<UpdateException>(() => older.DownloadAsync(release));
        Assert.Contains("not newer", e.Message);
    }

    // ------------------------------------------------------------------ launch
    [Fact]
    public async Task Installer_changed_after_verification_is_deleted_and_not_started()
    {
        var bytes = Publish("v0.2.1");
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        var verified = await svc.DownloadAsync(release);
        await File.WriteAllTextAsync(verified.Path, "tampered");
        var e = await Assert.ThrowsAsync<UpdateException>(() => svc.LaunchAsync(verified));
        Assert.Contains("changed after it was verified", e.Message);
        Assert.Empty(_shell.Started);
        Assert.False(File.Exists(verified.Path));
    }

    [Fact]
    public async Task Installer_outside_the_update_folder_is_not_started()
    {
        var bytes = Publish("v0.2.1");
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        var verified = await svc.DownloadAsync(release);
        var elsewhere = Path.Combine(_dir.Path, "SynthNode-0.2.1-win-x64-setup.exe");
        File.Copy(verified.Path, elsewhere);
        await Assert.ThrowsAsync<UpdateException>(() => svc.LaunchAsync(verified with { Path = elsewhere }));
        await Assert.ThrowsAsync<UpdateException>(() => svc.LaunchAsync(verified with { Path = Path.Combine(Updates, "..", "SynthNode-0.2.1-win-x64-setup.exe") }));
        Assert.Empty(_shell.Started);
    }

    [Fact]
    public async Task Missing_installer_is_reported()
    {
        var bytes = Publish("v0.2.1");
        var (svc, release) = await Offer("v0.2.1", bytes);
        using var _ = svc;
        var verified = await svc.DownloadAsync(release);
        File.Delete(verified.Path);
        Assert.Contains("gone", (await Assert.ThrowsAsync<UpdateException>(() => svc.LaunchAsync(verified))).Message);
    }

    [Fact]
    public async Task Release_page_opens_only_repository_pages()
    {
        List(Release("v0.2.1"));
        using var svc = Service();
        var r = await svc.CheckAsync(UpdateChannel.Prerelease);
        svc.OpenReleasePage(r.Latest);
        svc.OpenReleasePage(null);
        Assert.Equal(["https://github.com/Agxnny/SynthNode/releases/tag/v0.2.1", "https://github.com/Agxnny/SynthNode/releases"], _shell.Opened.Select(u => u.AbsoluteUri));
        Assert.Throws<UpdateException>(() => svc.OpenReleasePage(r.Latest! with { PageUrl = new Uri("https://evil.example/") }));
    }

    // ------------------------------------------------------------------ setting
    [Fact]
    public async Task Channel_setting_defaults_to_prereleases_and_persists()
    {
        var paths = new AppPaths(Path.Combine(_dir.Path, "data"));
        await using (var svc = new SynthNodeService(paths))
        {
            Assert.Equal(UpdateChannel.Prerelease, svc.UpdateChannel);
            svc.UpdateChannel = UpdateChannel.Stable;
        }
        await using (var svc = new SynthNodeService(paths))
            Assert.Equal(UpdateChannel.Stable, svc.UpdateChannel);
        Assert.Equal(Path.Combine(paths.Root, "updates"), paths.Updates);
    }

    /// <summary>Progress&lt;T&gt; posts to the thread pool; tests need reports in order and immediately.</summary>
    private sealed class SyncProgress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }
}
