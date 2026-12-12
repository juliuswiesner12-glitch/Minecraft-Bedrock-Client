using BedrockClient.Core.Modules;
using BedrockClient.Modules.Account;
using BedrockClient.Modules.Dashboard;
using BedrockClient.Modules.Launcher;
using BedrockClient.Modules.Replay;
using BedrockClient.Modules.Settings;
using BedrockClient.Modules.Statistics;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.App.Hosting;

/// <summary>
/// Liste aller Module der App.
/// </summary>
/// <remarks>
/// Ein neues Feature hinzufügen:
/// <list type="number">
///   <item>Neues Projekt <c>BedrockClient.Modules.MeinFeature</c> anlegen (Vorlage: Dashboard-Modul).</item>
///   <item>Darin eine Klasse anlegen, die <see cref="IModule"/> implementiert.</item>
///   <item>Projekt in BedrockClient.App referenzieren und hier eine Zeile ergänzen.</item>
/// </list>
/// Die Sidebar baut sich danach automatisch auf.
/// </remarks>
internal static class ModuleCatalog
{
    public static void RegisterModules(IServiceCollection services)
    {
        services.AddModule<DashboardModule>();
        services.AddModule<LauncherModule>();
        services.AddModule<ReplayModule>();
        services.AddModule<StatisticsModule>(); // Premium-Beispiel
        services.AddModule<AccountModule>();
        services.AddModule<SettingsModule>();
    }
}
