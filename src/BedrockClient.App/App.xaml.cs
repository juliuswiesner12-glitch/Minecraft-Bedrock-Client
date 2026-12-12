using System.Windows;
using System.Windows.Threading;
using BedrockClient.App.Hosting;
using BedrockClient.App.Views;
using BedrockClient.Core.Modules;
using BedrockClient.Core.Settings;
using BedrockClient.UI.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BedrockClient.App;

/// <summary>
/// Einstiegspunkt der Anwendung.
/// </summary>
/// <remarks>
/// Ablauf beim Start:
/// <list type="number">
///   <item>DI-Container (Host) aufbauen, alle Module registrieren.</item>
///   <item>Einstellungen laden und Theme anwenden.</item>
///   <item>Views der Module als DataTemplates registrieren.</item>
///   <item>Hauptfenster anzeigen und zur Startseite navigieren.</item>
/// </list>
/// </remarks>
public partial class App : Application
{
    private IHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _host = AppHost.Build(e.Args);
        _host.Start();

        var services = _host.Services;

        var settings = services.GetRequiredService<ISettingsService>();
        settings.Load();

        services.GetRequiredService<AppearanceSync>().Start();
        PageTemplateRegistrar.Register(Resources, services.GetServices<PageRegistration>());

        var window = services.GetRequiredService<MainWindow>();
        MainWindow = window;

        if (settings.Current.StartMinimized)
        {
            window.WindowState = WindowState.Minimized;
        }

        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            _host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            _host.Dispose();
        }

        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _host?.Services.GetService<ILogger<App>>()?.LogError(e.Exception, "Unbehandelter Fehler");

        MessageBox.Show(
            $"Ein unerwarteter Fehler ist aufgetreten:\n\n{e.Exception.Message}",
            "Bedrock Client",
            MessageBoxButton.OK,
            MessageBoxImage.Error);

        // Die App läuft weiter, statt komplett abzustürzen.
        e.Handled = true;
    }
}
