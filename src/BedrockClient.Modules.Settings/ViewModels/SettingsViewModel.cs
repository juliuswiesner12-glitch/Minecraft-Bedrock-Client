using BedrockClient.Core.Hosting;
using BedrockClient.Core.Localization;
using BedrockClient.Core.Modules;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Settings;
using BedrockClient.Core.Theming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BedrockClient.Modules.Settings.ViewModels;

/// <summary>
/// ViewModel der Einstellungsseite.
/// </summary>
/// <remarks>
/// Jede Änderung wird sofort über <see cref="ISettingsService.Update"/> gespeichert.
/// Das ViewModel wendet das Theme NICHT selbst an: Die App hört auf
/// <see cref="ISettingsService.SettingsChanged"/> und aktualisiert die Oberfläche zentral.
/// So gibt es genau eine Stelle, die Einstellungen in sichtbare Effekte übersetzt.
/// </remarks>
public sealed partial class SettingsViewModel : ObservableObject, INavigationAware
{
    private readonly ISettingsService _settings;
    private readonly INavigationService _navigation;

    // Verhindert, dass das Befüllen der Felder aus den Einstellungen sofort wieder ein Speichern auslöst.
    private bool _isLoading;

    public SettingsViewModel(ISettingsService settings, INavigationService navigation, IAppPaths paths)
    {
        _settings = settings;
        _navigation = navigation;
        SettingsFilePath = paths.SettingsFile;

        LanguageOptions = Loc.AvailableLanguages.Select(l => new LanguageOption(l)).ToList();
        BuildTranslatedOptions();

        LoadFrom(_settings.Current);
    }

    /// <summary>Alle Sprachen, die die App kann.</summary>
    public IReadOnlyList<LanguageOption> LanguageOptions { get; }

    /// <summary>Vordefinierte Akzentfarben.</summary>
    public IReadOnlyList<string> AccentPresets { get; } =
    [
        "#3DDC84", // Grün
        "#4F8CFF", // Blau
        "#22D3EE", // Cyan
        "#A855F7", // Violett
        "#F43F5E", // Rot
        "#F59E0B", // Bernstein
        "#E5E7EB", // Hellgrau
    ];

    /// <summary>Farbschemata. Werden nach einem Sprachwechsel neu erzeugt (übersetzte Namen).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ThemeOption> ThemeOptions { get; private set; } = [];

    /// <summary>Mögliche Startseiten. Werden nach einem Sprachwechsel neu erzeugt (übersetzte Namen).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<StartPageOption> StartPageOptions { get; private set; } = [];

    public string SettingsFilePath { get; }

    [ObservableProperty]
    public partial LanguageOption? SelectedLanguage { get; set; }

    [ObservableProperty]
    public partial ThemeOption? SelectedTheme { get; set; }

    /// <summary>Gewählte Vorgabefarbe; <c>null</c>, wenn eine eigene Farbe aktiv ist.</summary>
    [ObservableProperty]
    public partial string? SelectedAccentPreset { get; set; }

    [ObservableProperty]
    public partial string CurrentAccentColor { get; set; } = AppSettings.DefaultAccentColor;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCustomAccentCommand))]
    public partial string CustomAccentInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? CustomAccentError { get; set; }

    [ObservableProperty]
    public partial bool CompactSidebar { get; set; }

    [ObservableProperty]
    public partial bool StartMinimized { get; set; }

    [ObservableProperty]
    public partial StartPageOption? SelectedStartPage { get; set; }

    public void OnNavigatedTo()
    {
        _settings.SettingsChanged += OnSettingsChanged;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    // Abmelden ist wichtig: Sonst hielte der Service das ViewModel nach dem Verlassen der Seite am Leben.
    public void OnNavigatedFrom()
    {
        _settings.SettingsChanged -= OnSettingsChanged;
        Loc.LanguageChanged -= OnLanguageChanged;
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        // Nur speichern. Die App (AppearanceSync) wendet die Sprache an, sobald die Einstellung geändert ist.
        if (!_isLoading && value is not null)
        {
            _settings.Update(s => s.Language = value.Language);
        }
    }

    partial void OnSelectedThemeChanged(ThemeOption? value)
    {
        if (!_isLoading && value is not null)
        {
            _settings.Update(s => s.Theme = value.Kind);
        }
    }

    partial void OnSelectedAccentPresetChanged(string? value)
    {
        if (!_isLoading && value is not null)
        {
            _settings.Update(s => s.AccentColor = value);
        }
    }

    partial void OnCompactSidebarChanged(bool value)
    {
        if (!_isLoading)
        {
            _settings.Update(s => s.CompactSidebar = value);
        }
    }

    partial void OnStartMinimizedChanged(bool value)
    {
        if (!_isLoading)
        {
            _settings.Update(s => s.StartMinimized = value);
        }
    }

    partial void OnSelectedStartPageChanged(StartPageOption? value)
    {
        if (!_isLoading && value is not null)
        {
            _settings.Update(s => s.StartModuleId = value.ModuleId);
        }
    }

    partial void OnCustomAccentInputChanged(string value) => CustomAccentError = null;

    private bool CanApplyCustomAccent() => !string.IsNullOrWhiteSpace(CustomAccentInput);

    [RelayCommand(CanExecute = nameof(CanApplyCustomAccent))]
    private void ApplyCustomAccent()
    {
        if (!HexColor.TryNormalize(CustomAccentInput, out var color))
        {
            CustomAccentError = Loc.Get("Settings.Accent.Invalid");
            return;
        }

        _settings.Update(s => s.AccentColor = color);
    }

    [RelayCommand]
    private void ResetToDefaults() => _settings.ResetToDefaults();

    private void OnSettingsChanged(object? sender, AppSettings settings) => LoadFrom(settings);

    /// <summary>Nach einem Sprachwechsel: übersetzte Namen in den Auswahllisten erneuern.</summary>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        _isLoading = true;
        try
        {
            foreach (var option in LanguageOptions)
            {
                option.RefreshText();
            }

            BuildTranslatedOptions();
            CustomAccentError = null;
        }
        finally
        {
            _isLoading = false;
        }

        LoadFrom(_settings.Current);
    }

    private void BuildTranslatedOptions()
    {
        ThemeOptions =
        [
            new(ThemeKind.Dark, ThemeKind.Dark.GetDisplayName(), ThemeKind.Dark.GetDescription(), "#121418", "#22262E"),
            new(ThemeKind.Midnight, ThemeKind.Midnight.GetDisplayName(), ThemeKind.Midnight.GetDescription(), "#07080A", "#16191D"),
            new(ThemeKind.Emerald, ThemeKind.Emerald.GetDisplayName(), ThemeKind.Emerald.GetDescription(), "#0F1A16", "#1C2E27"),
        ];

        StartPageOptions = _navigation.Modules
            .Where(m => m.Placement == NavigationPlacement.Top)
            .Select(m => new StartPageOption(m.Id, m.DisplayName, m.IconGlyph))
            .ToList();
    }

    private void LoadFrom(AppSettings settings)
    {
        _isLoading = true;
        try
        {
            SelectedLanguage = LanguageOptions.FirstOrDefault(l => l.Language == settings.Language);

            SelectedTheme = ThemeOptions.FirstOrDefault(t => t.Kind == settings.Theme);
            CurrentAccentColor = settings.AccentColor;
            SelectedAccentPreset = AccentPresets.FirstOrDefault(
                p => string.Equals(p, settings.AccentColor, StringComparison.OrdinalIgnoreCase));
            CustomAccentInput = settings.AccentColor;
            CompactSidebar = settings.CompactSidebar;
            StartMinimized = settings.StartMinimized;
            SelectedStartPage = StartPageOptions.FirstOrDefault(
                p => string.Equals(p.ModuleId, settings.StartModuleId, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _isLoading = false;
        }
    }
}
