using BedrockClient.Core.Modules;

namespace BedrockClient.Core.Navigation;

/// <summary>
/// Steuert, welche Seite im Hauptbereich der App angezeigt wird.
/// </summary>
/// <remarks>
/// Die Navigation arbeitet nur mit ViewModels. Welche View dazu gehört,
/// entscheidet die Oberfläche anhand der <see cref="PageRegistration"/>en.
/// </remarks>
public interface INavigationService
{
    /// <summary>Das ViewModel der aktuell angezeigten Seite, oder <c>null</c> vor der ersten Navigation.</summary>
    object? CurrentPage { get; }

    /// <summary>Das Modul, dessen Seite gerade angezeigt wird.</summary>
    IModule? CurrentModule { get; }

    /// <summary>Alle Module in Sidebar-Reihenfolge.</summary>
    IReadOnlyList<IModule> Modules { get; }

    /// <summary>Wird nach jedem Seitenwechsel ausgelöst.</summary>
    event EventHandler? Navigated;

    /// <summary>Navigiert zur Startseite des Moduls mit der angegebenen <paramref name="moduleId"/>.</summary>
    /// <exception cref="ArgumentException">Wenn kein Modul mit dieser Id existiert.</exception>
    void NavigateTo(string moduleId);

    /// <summary>Ob das Modul wegen einer fehlenden Freischaltung (z. B. Premium) gesperrt ist.</summary>
    bool IsLocked(IModule module);
}
