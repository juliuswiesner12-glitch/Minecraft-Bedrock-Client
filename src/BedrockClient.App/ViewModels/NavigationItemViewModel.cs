using BedrockClient.Core.Modules;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BedrockClient.App.ViewModels;

/// <summary>Ein Eintrag in der Sidebar. Wird aus einem <see cref="IModule"/> erzeugt.</summary>
public sealed partial class NavigationItemViewModel : ObservableObject
{
    private readonly IModule _module;

    public NavigationItemViewModel(IModule module)
    {
        _module = module;
        ModuleId = module.Id;
        IconGlyph = module.IconGlyph;
        DisplayName = module.DisplayName;
    }

    public string ModuleId { get; }

    public string IconGlyph { get; }

    /// <summary>Name in der aktuellen Sprache. Wird nach einem Sprachwechsel über <see cref="RefreshText"/> erneuert.</summary>
    [ObservableProperty]
    public partial string DisplayName { get; private set; }

    /// <summary>Modul braucht eine Freischaltung (z. B. Premium), die der Benutzer gerade nicht hat.</summary>
    [ObservableProperty]
    public partial bool IsLocked { get; set; }

    /// <summary>Markiert den Eintrag der aktuell angezeigten Seite.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Liest den Anzeigenamen neu (z. B. nach einem Sprachwechsel).</summary>
    public void RefreshText() => DisplayName = _module.DisplayName;
}
