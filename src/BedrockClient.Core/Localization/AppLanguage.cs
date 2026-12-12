using System.Globalization;

namespace BedrockClient.Core.Localization;

/// <summary>Sprachen, in denen die App angezeigt werden kann.</summary>
/// <remarks>
/// Eine neue Sprache hinzufügen:
/// <list type="number">
///   <item>Hier einen Wert ergänzen (z. B. <c>French</c>) und in <see cref="AppLanguageExtensions"/> die Kultur eintragen.</item>
///   <item>Die Datei <c>Localization/Strings/en.json</c> kopieren (z. B. als <c>fr.json</c>) und übersetzen.</item>
///   <item>In <c>en.json</c> und allen anderen Dateien einen Eintrag <c>Language.French</c> ergänzen.</item>
/// </list>
/// Ein Test prüft, dass alle Sprachdateien dieselben Schlüssel haben.
/// </remarks>
public enum AppLanguage
{
    /// <summary>Englisch – Standard für alle, weil es international verstanden wird.</summary>
    English,

    /// <summary>Deutsch.</summary>
    German,
}

/// <summary>Hilfsmethoden für <see cref="AppLanguage"/>.</summary>
public static class AppLanguageExtensions
{
    /// <summary>Kurzcode der Sprachdatei, z. B. "en" für <c>Strings/en.json</c>.</summary>
    public static string Code(this AppLanguage language) => language switch
    {
        AppLanguage.German => "de",
        _ => "en",
    };

    /// <summary>Kultur für Datums- und Zahlenformate.</summary>
    public static CultureInfo Culture(this AppLanguage language) => language switch
    {
        AppLanguage.German => CultureInfo.GetCultureInfo("de-DE"),
        _ => CultureInfo.GetCultureInfo("en-US"),
    };

    /// <summary>Name der Sprache in der Sprache selbst ("English", "Deutsch") – so findet jeder seine Sprache.</summary>
    public static string NativeName(this AppLanguage language) => language switch
    {
        AppLanguage.German => "Deutsch",
        _ => "English",
    };
}
