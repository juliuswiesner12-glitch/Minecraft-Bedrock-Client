using BedrockClient.Core.Localization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BedrockClient.Core.Hosting;
using BedrockClient.Core.Theming;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BedrockClient.Core.Settings;

/// <summary>Speichert die Einstellungen als lesbare JSON-Datei.</summary>
public sealed class JsonSettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAppPaths _paths;
    private readonly ILogger<JsonSettingsService> _logger;
    private readonly Lock _sync = new();
    private AppSettings _settings = new();

    public JsonSettingsService(IAppPaths paths, ILogger<JsonSettingsService>? logger = null)
    {
        _paths = paths;
        _logger = logger ?? NullLogger<JsonSettingsService>.Instance;
    }

    public AppSettings Current
    {
        get
        {
            lock (_sync)
            {
                return _settings.Clone();
            }
        }
    }

    public event EventHandler<AppSettings>? SettingsChanged;

    public void Load()
    {
        var loaded = ReadFromDisk() ?? new AppSettings();
        Normalize(loaded);

        lock (_sync)
        {
            _settings = loaded;
        }
    }

    public void Update(Action<AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        AppSettings snapshot;
        lock (_sync)
        {
            var copy = _settings.Clone();
            change(copy);
            Normalize(copy);
            _settings = copy;
            snapshot = copy.Clone();
            WriteToDisk(copy);
        }

        SettingsChanged?.Invoke(this, snapshot);
    }

    // Bewusst NICHT zurückgesetzt: die Sprache (wer Deutsch gewählt hat, will nicht plötzlich Englisch sehen)
    // und "Mod-Menü laden" (gehört zur Seite "Spielen").
    public void ResetToDefaults() => Update(s =>
    {

        var defaults = new AppSettings();
        s.Theme = defaults.Theme;
        s.AccentColor = defaults.AccentColor;
        s.CompactSidebar = defaults.CompactSidebar;
        s.StartMinimized = defaults.StartMinimized;
        s.StartModuleId = defaults.StartModuleId;
    });

    /// <summary>Korrigiert ungültige Werte, damit die App nie mit kaputten Einstellungen startet.</summary>
    private static void Normalize(AppSettings settings)
    {
        settings.AccentColor = HexColor.TryNormalize(settings.AccentColor, out var accent)
            ? accent
            : AppSettings.DefaultAccentColor;

        if (!Enum.IsDefined(settings.Language))
        {
            settings.Language = AppLanguage.English;
        }

        if (!Enum.IsDefined(settings.Theme))

        {
            settings.Theme = ThemeKind.Dark;
        }

        if (string.IsNullOrWhiteSpace(settings.StartModuleId))
        {
            settings.StartModuleId = new AppSettings().StartModuleId;
        }
    }

    private AppSettings? ReadFromDisk()
    {
        var file = _paths.SettingsFile;
        if (!File.Exists(file))
        {
            _logger.LogInformation("Keine Einstellungsdatei gefunden, verwende Standardwerte.");
            return null;
        }

        try
        {
            var json = File.ReadAllText(file);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Beschädigte Datei sichern statt sie stillschweigend zu überschreiben.
            _logger.LogWarning(ex, "Einstellungsdatei konnte nicht gelesen werden, verwende Standardwerte.");
            TryBackupBrokenFile(file);
            return null;
        }
    }

    private void WriteToDisk(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(_paths.DataDirectory);

            // Erst in eine temporäre Datei schreiben und dann ersetzen.
            // So bleibt bei einem Absturz mitten im Schreiben die alte Datei intakt.
            var tempFile = _paths.SettingsFile + ".tmp";
            File.WriteAllText(tempFile, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tempFile, _paths.SettingsFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Die App soll weiterlaufen, auch wenn das Speichern fehlschlägt.
            _logger.LogError(ex, "Einstellungen konnten nicht gespeichert werden.");
        }
    }

    private void TryBackupBrokenFile(string file)
    {
        try
        {
            File.Copy(file, file + ".broken", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Sicherung der beschädigten Einstellungsdatei fehlgeschlagen.");
        }
    }
}
