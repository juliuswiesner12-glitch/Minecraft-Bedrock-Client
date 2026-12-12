using BedrockClient.Core.Localization;
using BedrockClient.Core.Modules;
using BedrockClient.Core.Premium;
using BedrockClient.Modules.Statistics.ViewModels;
using BedrockClient.Modules.Statistics.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Modules.Statistics;

/// <summary>
/// Beispiel für ein Premium-Modul. Inhaltlich noch ein Platzhalter.
/// </summary>
/// <remarks>
/// Der einzige Unterschied zu einem normalen Modul ist <see cref="RequiredFeature"/>.
/// Ohne Freischaltung zeigt die Navigation automatisch die Hinweisseite statt dieser Seite.
/// </remarks>
public sealed class StatisticsModule : IModule
{
    public const string ModuleId = "statistics";

    public string Id => ModuleId;

    public string DisplayName => Loc.Get("Nav.Statistics");

    public string IconGlyph => ""; // Chart

    public int Order => 10;

    public NavigationPlacement Placement => NavigationPlacement.Top;

    public Type PageViewModelType => typeof(StatisticsViewModel);

    public string? RequiredFeature => FeatureKeys.AdvancedStatistics;

    public void RegisterServices(IServiceCollection services)
    {
        services.AddPage<StatisticsViewModel, StatisticsView>();
    }
}
