using BedrockClient.Core.Modules;
using BedrockClient.Core.Navigation;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Core.Tests.TestDoubles;

internal sealed class FakeModule(
    string id,
    Type pageViewModelType,
    int order = 0,
    NavigationPlacement placement = NavigationPlacement.Top,
    string? requiredFeature = null)
    : IModule
{
    public string? RequiredFeature { get; } = requiredFeature;

    public string Id { get; } = id;

    public string DisplayName => Id;

    public string IconGlyph => "?";

    public int Order { get; } = order;

    public NavigationPlacement Placement { get; } = placement;

    public Type PageViewModelType { get; } = pageViewModelType;

    public void RegisterServices(IServiceCollection services) => services.AddTransient(PageViewModelType);
}

internal sealed class PageA : NavigationProbe;

internal sealed class PageB : NavigationProbe;

/// <summary>Seite, die mitzählt, wie oft sie betreten und verlassen wurde.</summary>
internal abstract class NavigationProbe : INavigationAware
{
    public int NavigatedToCount { get; private set; }

    public int NavigatedFromCount { get; private set; }

    public void OnNavigatedTo() => NavigatedToCount++;

    public void OnNavigatedFrom() => NavigatedFromCount++;
}

/// <summary>Ersatz für die Hinweisseite gesperrter Module.</summary>
internal sealed class FakeLockedPage : ILockedFeaturePage
{
    public IModule? LockedModule { get; private set; }

    public void Show(IModule lockedModule) => LockedModule = lockedModule;
}
