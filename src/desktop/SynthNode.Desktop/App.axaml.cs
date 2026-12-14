using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SynthNode.Application.Automation;
using SynthNode.Application.Persistence;
using SynthNode.Desktop.ViewModels;
using SynthNode.Desktop.Views;

namespace SynthNode.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override async void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            SynthNodeService? service = null;
            string? startupError = null;
            try
            {
                service = new SynthNodeService(new AppPaths());
                await service.StartAsync();
            }
            catch (Exception e)
            {
                startupError = e is IOException && e.Message.Contains("address", StringComparison.OrdinalIgnoreCase)
                    ? "SynthNode could not open its local ports (12525/12526). Is another copy of SynthNode, or another Remote API tool, already running?\n\n" + e.Message
                    : e.Message;
            }
            var vm = new MainViewModel(service, startupError);
            desktop.MainWindow = new MainWindow { DataContext = vm };
            desktop.ShutdownRequested += async (_, _) => { if (service is not null) await service.DisposeAsync(); };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
