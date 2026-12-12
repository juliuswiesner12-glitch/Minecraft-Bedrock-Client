namespace BedrockClient.Core.Hosting;

/// <summary>Zentrale Stelle für alle Pfade, in die die App schreiben darf.</summary>
/// <remarks>
/// Die App schreibt ausschließlich in ihr eigenes Datenverzeichnis.
/// Minecraft-Dateien werden nicht angefasst.
/// </remarks>
public interface IAppPaths
{
    /// <summary>Datenverzeichnis der App, z. B. <c>%AppData%\BedrockClient</c>.</summary>
    string DataDirectory { get; }

    /// <summary>Pfad der Einstellungsdatei.</summary>
    string SettingsFile { get; }

    /// <summary>
    /// Verschlüsselte Datei mit dem Anmelde-Token ("Angemeldet bleiben").
    /// Enthält niemals ein Passwort.
    /// </summary>
    string SessionFile { get; }

    /// <summary>
    /// Datenbank des lokalen Entwicklungs-Servers (<c>DevAuthBackend</c>).
    /// Simuliert den späteren echten Server und wird mit diesem überflüssig.
    /// </summary>
    string DevServerFile { get; }
}
