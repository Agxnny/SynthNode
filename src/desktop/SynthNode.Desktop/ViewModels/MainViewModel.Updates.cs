using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SynthNode.Application.Updates;

namespace SynthNode.Desktop.ViewModels;

/// <summary>
/// Manual update check: Settings › Updates and the sidebar button. GitHub is contacted only when the user presses
/// a button. Installing starts the verified installer and closes SynthNode so its files can be replaced.
/// </summary>
public sealed partial class MainViewModel
{
    private const string ChannelPrerelease = "Pre-releases and releases";
    private const string ChannelStable = "Stable releases only";

    private UpdateService? _updates;
    private Func<Task>? _closeForUpdate;
    private UpdateCheckResult? _updateCheck;
    private VerifiedInstaller? _verified;
    private CancellationTokenSource? _updateCts;
    private DownloadProgress _downloadProgress;

    public string[] UpdateChannelChoices { get; } = [ChannelPrerelease, ChannelStable];

    [ObservableProperty] private string _updateChannelInput = ChannelPrerelease;
    [ObservableProperty] private bool _updateChecking;
    [ObservableProperty] private bool _updateDownloading;
    [ObservableProperty] private string _updateMessage = "";

    private void InitUpdates(UpdateService? updates, Func<Task>? closeForUpdate)
    {
        _updates = updates;
        _closeForUpdate = closeForUpdate;
        if (_svc is not null) UpdateChannelInput = _svc.UpdateChannel == UpdateChannel.Stable ? ChannelStable : ChannelPrerelease;
    }

    private UpdateChannel SelectedChannel => UpdateChannelInput == ChannelStable ? UpdateChannel.Stable : UpdateChannel.Prerelease;

    partial void OnUpdateChannelInputChanged(string value)
    {
        if (_svc is not null && _svc.UpdateChannel != SelectedChannel) _svc.UpdateChannel = SelectedChannel;
        // A result for the other channel no longer applies.
        if (_updateCheck is not null && !UpdateDownloading) { _updateCheck = null; _verified = null; UpdateMessage = ""; }
        RaiseAll();
    }

    partial void OnUpdateCheckingChanged(bool value) => RaiseAll();
    partial void OnUpdateDownloadingChanged(bool value) => RaiseAll();
    partial void OnUpdateMessageChanged(string value) => RaiseAll();

    // ------------------------------------------------------------------ display
    public string CurrentVersionText => $"SynthNode {(_updates?.CurrentVersion ?? SemanticVersion.FromAssembly(typeof(UpdateService).Assembly))}";
    public bool UpdatesAvailableInBuild => _updates is not null;
    private ReleaseCandidate? Offered => _updateCheck is { Status: UpdateCheckStatus.UpdateAvailable, Latest: { } l } ? l : null;
    public bool HasUpdateOffer => Offered is not null;
    public string UpdateStatusText => UpdateChecking ? "Checking GitHub for releases…"
        : UpdateMessage.Length > 0 ? UpdateMessage
        : _updateCheck?.Message ?? "SynthNode does not check for updates by itself. Press Check for updates to ask GitHub for the newest release.";
    public IBrush UpdateStatusBrush => _updateCheck?.Status switch
    {
        UpdateCheckStatus.UpdateAvailable => Accent,
        UpdateCheckStatus.Failed => Warn,
        UpdateCheckStatus.UpToDate => Healthy,
        _ => Inactive,
    };
    public string LastCheckedText => _updateCheck is { } c ? $"Last checked {c.CheckedAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}" : "";
    public string UpdateReleaseText => Offered is { } r
        ? $"{r.Title} · {(r.IsPrerelease ? "pre-release" : "release")}{(r.PublishedAt is { } p ? " · published " + p.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "")}" +
          (r.Installer is { Size: > 0 } i ? $" · installer {i.Size / 1048576.0:0.0} MB" : "")
        : "";
    public string UpdateNotesText => Offered?.Notes is { Length: > 0 } n ? n : "";
    public bool HasUpdateNotes => UpdateNotesText.Length > 0;
    public bool UpdateBusy => UpdateChecking || UpdateDownloading;
    public bool CanCheckForUpdates => _updates is not null && !UpdateBusy;
    public bool CanDownloadUpdate => _updates is { Options.CanInstall: true } && Offered is { HasInstaller: true } && _verified is null && !UpdateBusy;
    public bool CanInstallUpdate => _verified is not null && Offered is not null && _verified.Release == Offered && !UpdateBusy;
    public bool CanOpenReleasePage => _updates is not null;
    public bool InstallUnsupported => _updates is { Options.CanInstall: false } && HasUpdateOffer;
    public double UpdateProgressValue => _downloadProgress.Fraction;
    public string UpdateProgressText => _downloadProgress.Total > 0
        ? $"{_downloadProgress.Received / 1048576.0:0.0} of {_downloadProgress.Total / 1048576.0:0.0} MB"
        : $"{_downloadProgress.Received / 1048576.0:0.0} MB";
    public string InstallWarningText => _svc is not null && S.Intent == Application.Automation.AutomationIntent.Running
        ? "Installing closes SynthNode. The game runtime stops SynthNode's workers within a few seconds, as it does whenever SynthNode closes, and reconnects after the new version starts."
        : "Installing closes SynthNode and opens the installer. Your settings, history and pairing are kept.";
    public string StatusBarUpdateText => Offered is { } r ? $"Update {r.Version} available" : "";
    public bool ShowStatusBarUpdate => Offered is not null;

    // ------------------------------------------------------------------ commands
    [RelayCommand]
    private async Task CheckForUpdates()
    {
        if (_updates is null || UpdateBusy) return;
        Page = "Settings";
        UpdateMessage = "";
        _verified = null;
        UpdateChecking = true;
        try
        {
            _updateCheck = await _updates.CheckAsync(SelectedChannel);
            if (_updateCheck.Status == UpdateCheckStatus.Failed) _svc?.RecordActivity("warning", "update", "Update check failed: " + _updateCheck.Message);
            else if (_updateCheck.Status == UpdateCheckStatus.UpdateAvailable) _svc?.RecordActivity("info", "update", _updateCheck.Message);
        }
        finally { UpdateChecking = false; }
    }

    [RelayCommand]
    private async Task DownloadUpdate()
    {
        if (_updates is null || Offered is not { } release || UpdateBusy) return;
        UpdateMessage = "";
        _downloadProgress = default;
        _updateCts = new CancellationTokenSource();
        UpdateDownloading = true;
        var progress = new Progress<DownloadProgress>(p => { _downloadProgress = p; Dispatcher.UIThread.Post(RaiseAll); });
        try
        {
            _verified = await _updates.DownloadAsync(release, progress, _updateCts.Token);
            UpdateMessage = $"SynthNode {release.Version} was downloaded and its SHA-256 checksum matches the release ({_verified.Sha256[..16]}…). Press Install to continue.";
            _svc?.RecordActivity("info", "update", $"Downloaded and verified the SynthNode {release.Version} installer (SHA-256 {_verified.Sha256}).");
        }
        catch (OperationCanceledException) { UpdateMessage = "Download cancelled."; }
        catch (UpdateException e)
        {
            UpdateMessage = e.Message;
            _svc?.RecordActivity("warning", "update", "Update download failed: " + e.Message);
        }
        finally
        {
            _updateCts.Dispose();
            _updateCts = null;
            UpdateDownloading = false;
        }
    }

    [RelayCommand] private void CancelUpdate() => _updateCts?.Cancel();

    [RelayCommand]
    private async Task InstallUpdate()
    {
        if (_updates is null || _verified is not { } installer || UpdateBusy) return;
        try
        {
            await _updates.LaunchAsync(installer);
        }
        catch (Exception e) when (e is UpdateException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            // Win32Exception: the user declined a Windows prompt, or Windows blocked the program.
            _verified = e is UpdateException ? null : _verified;
            UpdateMessage = e is UpdateException ? e.Message : $"The installer could not be started: {e.Message}";
            return;
        }
        _svc?.RecordActivity("info", "update", $"Started the SynthNode {installer.Release.Version} installer; SynthNode closed so it could be updated.");
        UpdateMessage = "The installer has started. SynthNode is closing…";
        if (_closeForUpdate is not null) await _closeForUpdate();
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        try { _updates?.OpenReleasePage(_updateCheck?.Latest); }
        catch (Exception e) when (e is UpdateException or System.ComponentModel.Win32Exception or InvalidOperationException) { UpdateMessage = $"The release page could not be opened: {e.Message}"; }
    }
}
