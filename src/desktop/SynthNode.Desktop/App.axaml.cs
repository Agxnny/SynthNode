using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SynthNode.Application.Automation;
using SynthNode.Application.Persistence;
using SynthNode.Application.Updates;
using SynthNode.Desktop.ViewModels;
using SynthNode.Desktop.Views;

namespace SynthNode.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>
    /// Ports can be overridden for development or when another tool uses the defaults
    /// (SYNTHNODE_REMOTE_API_PORT, SYNTHNODE_RUNTIME_PORT). The endpoints always stay on loopback.
    /// </summary>
    private static ServiceOptions Options()
    {
        static int Port(string name, int fallback) =>
            int.TryParse(Environment.GetEnvironmentVariable(name), out var p) && p is > 1023 and < 65536 ? p : fallback;
        var defaults = new SynthNode.Application.Hosting.EndpointOptions();
        return new ServiceOptions
        {
            Endpoints = defaults with
            {
                RemoteApiPort = Port("SYNTHNODE_REMOTE_API_PORT", defaults.RemoteApiPort),
                RuntimePort = Port("SYNTHNODE_RUNTIME_PORT", defaults.RuntimePort),
            },
        };
    }

    public override async void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            SynthNodeService? service = null;
            string? startupError = null;
            try
            {
                service = new SynthNodeService(new AppPaths(), Options());
                await service.StartAsync();
            }
            catch (Exception e)
            {
                startupError = e is IOException && e.Message.Contains("address", StringComparison.OrdinalIgnoreCase)
                    ? $"SynthNode could not open its local ports ({Options().Endpoints.RemoteApiPort}/{Options().Endpoints.RuntimePort}). Is another copy of SynthNode, or another Remote API tool, already running?\n\n" + e.Message
                    : e.Message;
            }
            var updates = service is null ? null : new UpdateService(new UpdateOptions { DownloadDirectory = service.Paths.Updates });
            var closing = 0;
            async Task CloseServiceAsync()
            {
                if (Interlocked.Exchange(ref closing, 1) != 0 || service is null) return;
                await service.DisposeAsync();
                updates?.Dispose();
            }
            // Installing an update: end the runtime session cleanly (the runtime stops SynthNode's workers), then exit
            // so the installer can replace the application files.
            async Task CloseForUpdateAsync()
            {
                try { await CloseServiceAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (TimeoutException) { }
                desktop.Shutdown();
            }
            var vm = new MainViewModel(service, startupError, updates, CloseForUpdateAsync);
            desktop.MainWindow = new MainWindow { DataContext = vm };
            desktop.ShutdownRequested += async (_, _) => await CloseServiceAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
