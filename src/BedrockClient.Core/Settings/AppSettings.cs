using BedrockClient.Core.Localization;
using BedrockClient.Core.Theming;

namespace BedrockClient.Core.Settings;

/// <summary>
/// Alle Einstellungen der App. Wird als JSON gespeichert.
/// </summary>
/// <remarks>
/// Neue Einstellungen einfach als Eigenschaft mit sinnvollem Standardwert ergänzen.
/// Ältere settings.json-Dateien ohne das neue Feld bekommen dann automatisch den Standardwert.
/// </remarks>
public sealed class AppSettings
{
    /// <summary>Standard-Akzentfarbe: ein kräftiges Grün.</summary>
    public const string DefaultAccentColor = "#3DDC84";

    /// <summary>Version des Dateiformats, für spätere Migrationen.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>
    /// Sprache der App und des Mod-Menüs. Standard: Englisch (international verständlich).
    /// Ältere settings.json-Dateien ohne diesen Eintrag starten deshalb auf Englisch.
    /// </summary>
    public AppLanguage Language { get; set; } = AppLanguage.English;

    public ThemeKind Theme { get; set; } = ThemeKind.Dark;


    public string AccentColor { get; set; } = DefaultAccentColor;

    /// <summary>Sidebar nur mit Icons anzeigen.</summary>
    public bool CompactSidebar { get; set; }

    /// <summary>Fenster beim Start minimiert öffnen.</summary>
    public bool StartMinimized { get; set; }

    /// <summary>Modul, das beim Start geöffnet wird.</summary>
    public string StartModuleId { get; set; } = "dashboard";

    /// <summary>Beim Start von Minecraft das Mod-Menü (Overlay mit Taste K) mitladen.</summary>
    public bool LoadModMenu { get; set; } = true;

    /// <summary>Erstellt eine unabhängige Kopie, damit niemand den gespeicherten Zustand versehentlich verändert.</summary>
    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
