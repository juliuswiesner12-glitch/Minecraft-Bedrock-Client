using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Core.Modules;

/// <summary>
/// Vertrag, den jedes Feature-Modul erfüllen muss.
/// </summary>
/// <remarks>
/// Ein Modul ist eine abgeschlossene Funktion der App (z. B. Dashboard, Einstellungen).
/// Es beschreibt, wie es in der Sidebar erscheint, und registriert seine eigenen
/// Services und Seiten im DI-Container. Die App selbst kennt die Details des Moduls nicht.
/// </remarks>
public interface IModule
{
    /// <summary>Eindeutige, stabile Kennung (z. B. "dashboard"). Wird für Navigation und Einstellungen genutzt.</summary>
    string Id { get; }

    /// <summary>
    /// Anzeigename in der Sidebar, bereits in der aktuellen Sprache, z. B. <c>Loc.Get("Nav.Dashboard")</c>.
    /// Als berechnete Eigenschaft (<c>=&gt;</c>) schreiben, damit ein Sprachwechsel sofort wirkt.
    /// </summary>
    string DisplayName { get; }

    /// <summary>Icon-Zeichen aus der Schrift "Segoe Fluent Icons" bzw. "Segoe MDL2 Assets".</summary>
    string IconGlyph { get; }

    /// <summary>Sortierung innerhalb des Sidebar-Bereichs (kleiner = weiter oben).</summary>
    int Order { get; }

    /// <summary>Ob das Modul im oberen oder unteren Bereich der Sidebar erscheint.</summary>
    NavigationPlacement Placement { get; }

    /// <summary>Das ViewModel der Startseite dieses Moduls. Die Navigation zeigt es an.</summary>
    Type PageViewModelType { get; }

    /// <summary>
    /// Funktion, die für dieses Modul freigeschaltet sein muss (z. B. ein Premium-Feature aus
    /// <c>FeatureKeys</c>), oder <c>null</c>, wenn das Modul für alle verfügbar ist.
    /// </summary>
    /// <remarks>
    /// Hat eine Standard-Implementierung: Bestehende Module müssen nichts ändern.
    /// Ist die Funktion nicht freigeschaltet, zeigt die Navigation statt des Moduls einen Hinweis an.
    /// </remarks>
    string? RequiredFeature => null;

    /// <summary>Registriert die Services, ViewModels und Views des Moduls.</summary>
    void RegisterServices(IServiceCollection services);
}
