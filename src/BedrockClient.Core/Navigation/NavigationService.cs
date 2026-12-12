using BedrockClient.Core.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Core.Navigation;

/// <summary>Standard-Implementierung von <see cref="INavigationService"/>.</summary>
public sealed class NavigationService : INavigationService
{
    private readonly IServiceProvider _services;
    private readonly Dictionary<string, IModule> _modulesById;

    public NavigationService(IServiceProvider services, IEnumerable<IModule> modules)
    {
        _services = services;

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

        if (ReferenceEquals(module, CurrentModule))
        {
            return; // Bereits auf dieser Seite: nichts tun.
        }

        var page = _services.GetRequiredService(module.PageViewModelType);

        (CurrentPage as INavigationAware)?.OnNavigatedFrom();

        CurrentModule = module;
        CurrentPage = page;

        (page as INavigationAware)?.OnNavigatedTo();

        Navigated?.Invoke(this, EventArgs.Empty);
    }
}
