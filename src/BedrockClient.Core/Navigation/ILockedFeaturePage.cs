using BedrockClient.Core.Modules;

namespace BedrockClient.Core.Navigation;

/// <summary>
/// Seite, die anstelle eines gesperrten Moduls angezeigt wird ("Diese Funktion gehört zu Premium").
/// </summary>
/// <remarks>
/// Die Navigation kennt nur diese Schnittstelle. Wie die Seite aussieht, entscheidet das Konto-Modul,
/// das sie registriert.
/// </remarks>
public interface ILockedFeaturePage
{
    /// <summary>Teilt der Seite mit, welches Modul gesperrt ist.</summary>
    void Show(IModule lockedModule);
}
