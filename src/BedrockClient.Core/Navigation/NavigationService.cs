using BedrockClient.Core.Modules;
using BedrockClient.Core.Premium;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Core.Navigation;

/// <summary>Standard-Implementierung von <see cref="INavigationService"/>.</summary>
/// <remarks>
/// Gesperrte Module (siehe <see cref="IModule.RequiredFeature"/>) werden nicht geöffnet. Stattdessen
/// erscheint eine <see cref="ILockedFeaturePage"/>. Ändern sich die Berechtigungen (Anmelden, Kauf,
/// Abmelden), wird die aktuelle Seite automatisch neu bewertet.
/// </remarks>
public sealed class NavigationService : INavigationService
{
    private readonly IServiceProvider _services;
    private readonly IFeatureAccess? _features;
    private readonly Dictionary<string, IModule> _modulesById;
    private bool _currentIsLocked;

    /// <param name="services">DI-Container, aus dem die Seiten erzeugt werden.</param>
    /// <param name="modules">Alle registrierten Module.</param>
    /// <param name="features">Freischaltungen. Ohne Angabe sind alle Module offen (z. B. in Tests).</param>
    public NavigationService(IServiceProvider services, IEnumerable<IModule> modules, IFeatureAccess? features = null)
    {
        _services = services;
        _features = features;

        Modules = modules
            .OrderBy(m => m.Placement)
            .ThenBy(m => m.Order)
            .ThenBy(m => m.DisplayName, StringComparer.CurrentCulture)
            .ToList();

        _modulesById = new Dictionary<string, IModule>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in Modules)
        {
            if (!_modulesById.TryAdd(module.Id, module))
            {
                throw new InvalidOperationException($"Die Modul-Id '{module.Id}' ist mehrfach registriert.");
            }
        }

        if (_features is not null)
        {
            _features.Changed += (_, _) => OnFeaturesChanged();
        }
    }

    public object? CurrentPage { get; private set; }

    public IModule? CurrentModule { get; private set; }

    public IReadOnlyList<IModule> Modules { get; }

    public event EventHandler? Navigated;

    public void NavigateTo(string moduleId)
    {
        if (!_modulesById.TryGetValue(moduleId, out var module))
        {
            throw new ArgumentException($"Unbekanntes Modul '{moduleId}'.", nameof(moduleId));
        }

        var locked = IsLocked(module);
        if (ReferenceEquals(module, CurrentModule) && locked == _currentIsLocked)
        {
            return; // Bereits auf dieser Seite: nichts tun.
        }

        var page = locked ? CreateLockedPage(module) : _services.GetRequiredService(module.PageViewModelType);

        (CurrentPage as INavigationAware)?.OnNavigatedFrom();

        CurrentModule = module;
        CurrentPage = page;
        _currentIsLocked = locked;

        (page as INavigationAware)?.OnNavigatedTo();

        Navigated?.Invoke(this, EventArgs.Empty);
    }

    public bool IsLocked(IModule module) =>
        module.RequiredFeature is { } feature && _features is not null && !_features.HasFeature(feature);

    private object CreateLockedPage(IModule module)
    {
        var page = _services.GetService<ILockedFeaturePage>()
                   ?? throw new InvalidOperationException(
                       $"Das Modul '{module.Id}' ist gesperrt, aber es ist keine {nameof(ILockedFeaturePage)} registriert.");
        page.Show(module);
        return page;
    }

    /// <summary>Wird die aktuelle Seite durch neue Berechtigungen ent- oder gesperrt, wird sie neu geladen.</summary>
    private void OnFeaturesChanged()
    {
        if (CurrentModule is { } module && IsLocked(module) != _currentIsLocked)
        {
            NavigateTo(module.Id);
        }
    }
}
