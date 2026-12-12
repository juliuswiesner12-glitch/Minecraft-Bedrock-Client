using BedrockClient.Core.Settings;
using BedrockClient.Core.Theming;

namespace BedrockClient.App.Hosting;

/// <summary>
/// Überträgt Darstellungs-Einstellungen (Theme, Akzentfarbe) auf die Oberfläche.
/// </summary>
/// <remarks>
/// Einzige Stelle, die Einstellungen und Theme verbindet. Die Einstellungsseite ändert nur
/// die Einstellungen; dieser Service sorgt dafür, dass die Änderung sichtbar wird –
/// egal, von wo sie kommt (Einstellungsseite, Zurücksetzen, später z. B. Import).
/// </remarks>
internal sealed class AppearanceSync
{
    private readonly ISettingsService _settings;
    private readonly IThemeService _theme;

    public AppearanceSync(ISettingsService settings, IThemeService theme)
    {
        _settings = settings;
        _theme = theme;
    }

    public void Start()
    {
        Apply(_settings.Current);
        _settings.SettingsChanged += (_, settings) => Apply(settings);
    }

    private void Apply(AppSettings settings)
    {
        if (_theme.CurrentTheme != settings.Theme)
        {
            _theme.ApplyTheme(settings.Theme);
        }

        if (!string.Equals(_theme.CurrentAccentColor, settings.AccentColor, StringComparison.OrdinalIgnoreCase))
        {
            _theme.ApplyAccentColor(settings.AccentColor);
        }
    }
}
