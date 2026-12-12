namespace BedrockClient.Core.Theming;

/// <summary>
/// Wendet Farbpalette und Akzentfarbe auf die Oberfläche an.
/// </summary>
/// <remarks>
/// Die Schnittstelle liegt in Core, die WPF-Implementierung in BedrockClient.UI.
/// So können ViewModels das Theme ändern, ohne WPF zu kennen.
/// </remarks>
public interface IThemeService
{
    ThemeKind CurrentTheme { get; }

    string CurrentAccentColor { get; }

    /// <summary>Tauscht die Farbpalette sofort aus.</summary>
    void ApplyTheme(ThemeKind theme);

    /// <summary>Setzt die Akzentfarbe (Format <c>#RRGGBB</c>).</summary>
    void ApplyAccentColor(string hexColor);
}
