using BedrockClient.App.Security;
using BedrockClient.App.ViewModels;
using BedrockClient.App.Views;
using BedrockClient.Core.Accounts;
using BedrockClient.Core.Accounts.Development;
using BedrockClient.Core.Hosting;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Premium;
using BedrockClient.Core.Settings;
using BedrockClient.Core.Theming;
using BedrockClient.UI.Theming;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BedrockClient.App.Hosting;

/// <summary>
/// Baut den DI-Container ("Composition Root").
/// Hier – und nur hier – wird festgelegt, welche Implementierung zu welcher Schnittstelle gehört.
/// </summary>
internal static class AppHost
{
    public static IHost Build(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        var services = builder.Services;

        // Kern-Services (eine Instanz für die gesamte Laufzeit)
        services.AddSingleton<IAppPaths, AppPaths>();
        services.AddSingleton<ISettingsService, JsonSettingsService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<AppearanceSync>();

        // Konten & Premium
        services.AddSingleton<ISecretProtector, DpapiSecretProtector>();
        services.AddSingleton<ITokenStore, ProtectedFileTokenStore>();
        services.AddSingleton<IAuthService, AuthService>();
        services.AddSingleton<IFeatureAccess, SessionFeatureAccess>();

        // Solange es keinen echten Server gibt: lokal simulierter Server und Demo-Käufe.
        // Später nur diese drei Zeilen gegen die echten Umsetzungen tauschen (z. B. HttpAuthBackend).
        services.AddSingleton<DevAuthBackend>();
        services.AddSingleton<IAuthBackend>(sp => sp.GetRequiredService<DevAuthBackend>());
        services.AddSingleton<IPurchaseService, DevPurchaseService>();

        // Hauptfenster
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();

        // Feature-Module
        ModuleCatalog.RegisterModules(services);

        return builder.Build();
    }
}
