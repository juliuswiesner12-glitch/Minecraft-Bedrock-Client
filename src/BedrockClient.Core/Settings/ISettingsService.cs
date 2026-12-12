namespace BedrockClient.Core.Settings;

/// <summary>Lädt, ändert und speichert die <see cref="AppSettings"/>.</summary>
public interface ISettingsService
{
    /// <summary>Eine Kopie der aktuellen Einstellungen. Änderungen daran haben keine Wirkung; dafür <see cref="Update"/> nutzen.</summary>
    AppSettings Current { get; }

    /// <summary>Wird nach jeder Änderung ausgelöst.</summary>
    event EventHandler<AppSettings>? SettingsChanged;

    /// <summary>Lädt die Einstellungen von der Festplatte (oder Standardwerte, falls keine Datei existiert).</summary>
    void Load();

    /// <summary>Ändert Einstellungen, speichert sie sofort und benachrichtigt alle Abonnenten.</summary>
    void Update(Action<AppSettings> change);

    /// <summary>Setzt die Einstellungen auf die Standardwerte zurück (die Sprache bleibt erhalten).</summary>
    void ResetToDefaults();
}
