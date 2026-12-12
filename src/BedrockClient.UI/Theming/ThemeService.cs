using System.Windows;
using System.Windows.Media;
using BedrockClient.Core.Theming;

namespace BedrockClient.UI.Theming;

/// <summary>
/// WPF-Implementierung von <see cref="IThemeService"/>.
/// </summary>
/// <remarks>
/// Funktionsweise:
/// <list type="bullet">
///   <item>Palette: Die eingebundene Paletten-Datei in <c>Application.Resources</c> wird gegen eine andere ausgetauscht.</item>
///   <item>Akzent: Die Akzent-Schlüssel werden direkt in <c>Application.Resources</c> überschrieben.</item>
/// </list>
/// Weil alle Styles <c>DynamicResource</c> verwenden, aktualisiert sich die Oberfläche sofort.
/// </remarks>
public sealed class ThemeService : IThemeService
{
    private const string PaletteFolder = "/Themes/Palettes/";

    public ThemeKind CurrentTheme { get; private set; } = ThemeKind.Dark;

    public string CurrentAccentColor { get; private set; } = "#3DDC84";

    public static Uri GetPaletteUri(ThemeKind theme) =>
        new($"pack://application:,,,/BedrockClient.UI;component{PaletteFolder}{theme}.xaml", UriKind.Absolute);

    public void ApplyTheme(ThemeKind theme)
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var newPalette = new ResourceDictionary { Source = GetPaletteUri(theme) };

        var existing = dictionaries.FirstOrDefault(d =>
            d.Source?.OriginalString.Contains(PaletteFolder, StringComparison.OrdinalIgnoreCase) == true);

        if (existing is null)
        {
            dictionaries.Insert(0, newPalette);
        }
        else
        {
            dictionaries[dictionaries.IndexOf(existing)] = newPalette;
        }

        CurrentTheme = theme;
    }

    public void ApplyAccentColor(string hexColor)
    {
        var (r, g, b) = HexColor.ToRgb(hexColor);
        var accent = Color.FromRgb(r, g, b);

        var resources = Application.Current.Resources;
        resources["AccentColor"] = accent;
        resources["AccentBrush"] = Freeze(new SolidColorBrush(accent));
        resources["AccentHoverBrush"] = Freeze(new SolidColorBrush(Lighten(accent, 0.15)));
        resources["AccentSubtleBrush"] = Freeze(new SolidColorBrush(Color.FromArgb(0x33, r, g, b)));
        resources["AccentForegroundBrush"] = Freeze(new SolidColorBrush(GetReadableForeground(accent)));

        HexColor.TryNormalize(hexColor, out var normalized);
        CurrentAccentColor = normalized;
    }

    /// <summary>Hellt eine Farbe um den angegebenen Anteil (0..1) Richtung Weiß auf.</summary>
    private static Color Lighten(Color color, double amount) => Color.FromRgb(
        (byte)(color.R + ((255 - color.R) * amount)),
        (byte)(color.G + ((255 - color.G) * amount)),
        (byte)(color.B + ((255 - color.B) * amount)));

    /// <summary>Wählt Schwarz oder Weiß als Textfarbe, je nachdem, was auf der Akzentfarbe besser lesbar ist.</summary>
    private static Color GetReadableForeground(Color background)
    {
        // Wahrgenommene Helligkeit nach ITU-R BT.601
        var luminance = ((0.299 * background.R) + (0.587 * background.G) + (0.114 * background.B)) / 255;
        return luminance > 0.6 ? Color.FromRgb(0x0B, 0x0D, 0x10) : Colors.White;
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze(); // Eingefrorene Brushes sind schneller und threadsicher.
        return brush;
    }
}
