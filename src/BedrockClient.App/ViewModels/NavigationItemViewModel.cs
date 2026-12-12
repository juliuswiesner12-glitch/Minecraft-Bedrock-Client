using BedrockClient.Core.Modules;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BedrockClient.App.ViewModels;

/// <summary>Ein Eintrag in der Sidebar. Wird aus einem <see cref="IModule"/> erzeugt.</summary>
public sealed partial class NavigationItemViewModel : ObservableObject
{
    public NavigationItemViewModel(IModule module)
    {
        ModuleId = module.Id;
        DisplayName = module.DisplayName;
        IconGlyph = module.IconGlyph;
    }

    public string ModuleId { get; }

    public string DisplayName { get; }

    public string IconGlyph { get; }

    /// <summary>Modul braucht eine Freischaltung (z. B. Premium), die der Benutzer gerade nicht hat.</summary>
    [ObservableProperty]
    public partial bool IsLocked { get; set; }

    /// <summary>Markiert den Eintrag der aktuell angezeigten Seite.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
