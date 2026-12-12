using BedrockClient.Core.Localization;
using BedrockClient.Core.Modules;
using BedrockClient.Modules.Dashboard.ViewModels;
using BedrockClient.Modules.Dashboard.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Modules.Dashboard;

/// <summary>Startseite mit Begrüßung, Status-Übersicht und Ausblick auf kommende Funktionen.</summary>
public sealed class DashboardModule : IModule
{
    public const string ModuleId = "dashboard";

    public string Id => ModuleId;

    public string DisplayName => Loc.Get("Nav.Dashboard");

    public string IconGlyph => ""; // Home

    public int Order => 0;

    public NavigationPlacement Placement => NavigationPlacement.Top;

    public Type PageViewModelType => typeof(DashboardViewModel);

    public void RegisterServices(IServiceCollection services)
    {
        services.AddPage<DashboardViewModel, DashboardView>();
    }
}
