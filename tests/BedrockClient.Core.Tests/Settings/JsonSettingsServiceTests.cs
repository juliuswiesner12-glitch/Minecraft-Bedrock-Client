using BedrockClient.Core.Hosting;
using BedrockClient.Core.Localization;
using BedrockClient.Core.Settings;
using BedrockClient.Core.Tests.TestDoubles;
using BedrockClient.Core.Theming;

namespace BedrockClient.Core.Tests.Settings;

public sealed class JsonSettingsServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;

    public JsonSettingsServiceTests()
    {
        _paths = new AppPaths(Path.Combine(_temp.Path, "BedrockClient"));
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Load_WithoutFile_UsesDefaults()
    {
        var service = new JsonSettingsService(_paths);

        service.Load();

        var settings = service.Current;
        Assert.Equal(ThemeKind.Dark, settings.Theme);
        Assert.Equal(AppSettings.DefaultAccentColor, settings.AccentColor);
        Assert.False(settings.CompactSidebar);
        Assert.False(settings.StartMinimized);
        Assert.Equal("dashboard", settings.StartModuleId);
    }

    [Fact]
    public void Update_PersistsAndCanBeReloaded()
    {
        var service = new JsonSettingsService(_paths);
        service.Load();

        service.Update(s =>
        {
            s.Theme = ThemeKind.Midnight;
            s.AccentColor = "#4f8cff";
            s.CompactSidebar = true;
            s.StartMinimized = true;
        });

        Assert.True(File.Exists(_paths.SettingsFile));

        var reloaded = new JsonSettingsService(_paths);
        reloaded.Load();
        var settings = reloaded.Current;

        Assert.Equal(ThemeKind.Midnight, settings.Theme);
        Assert.Equal("#4F8CFF", settings.AccentColor); // normalisiert
        Assert.True(settings.CompactSidebar);
        Assert.True(settings.StartMinimized);
    }

    [Fact]
    public void Update_RaisesSettingsChangedWithNewValues()
    {
        var service = new JsonSettingsService(_paths);
        service.Load();
        AppSettings? received = null;
        service.SettingsChanged += (_, s) => received = s;

        service.Update(s => s.Theme = ThemeKind.Emerald);

        Assert.NotNull(received);
        Assert.Equal(ThemeKind.Emerald, received.Theme);
    }

    [Fact]
    public void Current_ReturnsCopy_SoExternalChangesHaveNoEffect()
    {
        var service = new JsonSettingsService(_paths);
        service.Load();

        service.Current.Theme = ThemeKind.Midnight;

        Assert.Equal(ThemeKind.Dark, service.Current.Theme);
    }

    [Fact]
    public void Update_WithInvalidAccent_FallsBackToDefault()
    {
        var service = new JsonSettingsService(_paths);
        service.Load();

        service.Update(s => s.AccentColor = "keine farbe");

        Assert.Equal(AppSettings.DefaultAccentColor, service.Current.AccentColor);
    }

    [Fact]
    public void Load_WithCorruptedFile_UsesDefaultsAndKeepsBackup()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        File.WriteAllText(_paths.SettingsFile, "{ das ist kein json");
        var service = new JsonSettingsService(_paths);

        service.Load();

        Assert.Equal(ThemeKind.Dark, service.Current.Theme);
        Assert.True(File.Exists(_paths.SettingsFile + ".broken"));
    }

    [Fact]
    public void Load_WithMissingProperties_UsesDefaultsForThem()
    {
        // Simuliert eine ältere Einstellungsdatei, in der neuere Felder noch fehlen.
        Directory.CreateDirectory(_paths.DataDirectory);
        File.WriteAllText(_paths.SettingsFile, """{ "theme": "Emerald" }""");
        var service = new JsonSettingsService(_paths);

        service.Load();

        Assert.Equal(ThemeKind.Emerald, service.Current.Theme);
        Assert.Equal(AppSettings.DefaultAccentColor, service.Current.AccentColor);
        Assert.Equal("dashboard", service.Current.StartModuleId);
        Assert.Equal(AppLanguage.English, service.Current.Language); // ältere Dateien: Englisch
    }

    [Fact]
    public void Language_IsSavedAndKeptOnReset()
    {
        var service = new JsonSettingsService(_paths);
        service.Load();
        service.Update(s => s.Language = AppLanguage.German);

        var reloaded = new JsonSettingsService(_paths);
        reloaded.Load();
        Assert.Equal(AppLanguage.German, reloaded.Current.Language);

        // Zurücksetzen betrifft Darstellung und Start, die Sprache bleibt.
        reloaded.ResetToDefaults();
        Assert.Equal(AppLanguage.German, reloaded.Current.Language);
    }

    [Fact]
    public void Load_WithUnknownLanguage_FallsBackToEnglish()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        File.WriteAllText(_paths.SettingsFile, """{ "language": 42 }""");
        var service = new JsonSettingsService(_paths);

        service.Load();

        Assert.Equal(AppLanguage.English, service.Current.Language);
    }


    [Fact]
    public void ResetToDefaults_RestoresDefaultValues()
    {
        var service = new JsonSettingsService(_paths);
        service.Load();
        service.Update(s =>
        {
            s.Theme = ThemeKind.Midnight;
            s.CompactSidebar = true;
        });

        service.ResetToDefaults();

        Assert.Equal(ThemeKind.Dark, service.Current.Theme);
        Assert.False(service.Current.CompactSidebar);
    }
}
