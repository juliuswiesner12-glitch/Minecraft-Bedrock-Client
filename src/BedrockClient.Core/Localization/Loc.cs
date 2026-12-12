using System.Collections.Frozen;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace BedrockClient.Core.Localization;

/// <summary>
/// Übersetzungen der App. Liefert zu einem Schlüssel (z. B. "Settings.Title") den Text in der aktuellen Sprache.
/// </summary>
/// <remarks>
/// <para>
/// Die Texte stehen in <c>Localization/Strings/en.json</c> und <c>de.json</c> (als Ressource in die DLL eingebettet).
/// Fehlt ein Text in der gewählten Sprache, wird der englische genommen, und fehlt auch der, der Schlüssel selbst.
/// So stürzt die App nie wegen eines vergessenen Textes ab, und man sieht sofort, was fehlt.
/// </para>
/// <para>
/// Warum statisch? Die aktuelle Sprache ist – wie <see cref="CultureInfo.CurrentUICulture"/> – ein Zustand der
/// ganzen App. Texte werden an vielen Stellen gebraucht, auch in statischen Klassen wie
/// <see cref="Accounts.AccountValidation"/>. Ein statischer Zugriff spart, überall einen Service durchzureichen.
/// </para>
/// <para>
/// Verwendung:
/// <list type="bullet">
///   <item>C#: <c>Loc.Get("Settings.Title")</c> oder <c>Loc.Format("Game.ModsFailed", fehler)</c>.</item>
///   <item>XAML: <c>Text="{loc:Tr Settings.Title}"</c> (siehe <c>BedrockClient.UI.Localization.TrExtension</c>).
///         Solche Texte wechseln die Sprache sofort, ohne Neustart.</item>
/// </list>
/// </para>
/// </remarks>
public static class Loc
{
    private static readonly FrozenDictionary<AppLanguage, FrozenDictionary<string, string>> Tables = LoadAllTables();

    /// <summary>Aktuelle Sprache. Standard ist Englisch.</summary>
    public static AppLanguage Language { get; private set; } = AppLanguage.English;

    /// <summary>Kultur der aktuellen Sprache, z. B. für Datumsangaben.</summary>
    public static CultureInfo Culture => Language.Culture();

    /// <summary>Quelle für XAML-Bindings. Meldet beim Sprachwechsel, dass sich alle Texte geändert haben.</summary>
    public static LocalizedStrings Strings { get; } = new();

    /// <summary>Wird nach jedem Sprachwechsel ausgelöst.</summary>
    public static event EventHandler? LanguageChanged;

    /// <summary>Alle Sprachen, für die es eine Sprachdatei gibt.</summary>
    public static IReadOnlyList<AppLanguage> AvailableLanguages { get; } = Enum.GetValues<AppLanguage>();

    /// <summary>Wechselt die Sprache. Alle mit <c>{loc:Tr …}</c> gebundenen Texte aktualisieren sich sofort.</summary>
    public static void SetLanguage(AppLanguage language)
    {
        if (!Enum.IsDefined(language))
        {
            language = AppLanguage.English;
        }

        if (language == Language)
        {
            return;
        }

        Language = language;
        Strings.NotifyLanguageChanged();
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Text zum Schlüssel in der aktuellen Sprache.</summary>
    public static string Get(string key) => Get(key, Language);

    /// <summary>Text zum Schlüssel in einer bestimmten Sprache (mit Rückfall auf Englisch).</summary>
    public static string Get(string key, AppLanguage language)
    {
        if (Tables.TryGetValue(language, out var table) && table.TryGetValue(key, out var text))
        {
            return text;
        }

        return Tables[AppLanguage.English].TryGetValue(key, out var english) ? english : key;
    }

    /// <summary>Text mit Platzhaltern, z. B. "{0} holen" → "Premium holen".</summary>
    public static string Format(string key, params object?[] args) =>
        string.Format(Culture, Get(key), args);

    /// <summary>Alle Schlüssel einer Sprache (für Tests).</summary>
    public static IReadOnlyCollection<string> KeysOf(AppLanguage language) =>
        Tables.TryGetValue(language, out var table) ? table.Keys : [];

    private static FrozenDictionary<AppLanguage, FrozenDictionary<string, string>> LoadAllTables()
    {
        var tables = new Dictionary<AppLanguage, FrozenDictionary<string, string>>();
        foreach (var language in Enum.GetValues<AppLanguage>())
        {
            tables[language] = LoadTable(language.Code());
        }

        return tables.ToFrozenDictionary();
    }

    private static FrozenDictionary<string, string> LoadTable(string code)
    {
        // Name der eingebetteten Ressource, siehe BedrockClient.Core.csproj ("LogicalName").
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Strings.{code}.json");
        if (stream is null)
        {
            return FrozenDictionary<string, string>.Empty;
        }

        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        return entries.ToFrozenDictionary(StringComparer.Ordinal);
    }
}

/// <summary>
/// Bindbare Sicht auf <see cref="Loc"/>: <c>Loc.Strings["Settings.Title"]</c>.
/// </summary>
/// <remarks>
/// WPF kann an Indexer binden (<c>Path=[Settings.Title]</c>). Beim Sprachwechsel melden wir
/// "Item[]" als geändert – dann holt WPF alle gebundenen Texte neu.
/// </remarks>
public sealed class LocalizedStrings : INotifyPropertyChanged
{
    internal LocalizedStrings()
    {
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key] => Loc.Get(key);

    internal void NotifyLanguageChanged() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
}
