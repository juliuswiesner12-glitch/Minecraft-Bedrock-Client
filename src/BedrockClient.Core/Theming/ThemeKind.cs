namespace BedrockClient.Core.Theming;

/// <summary>Verfügbare Farbpaletten. Jede entspricht einer Datei unter <c>BedrockClient.UI/Themes/Palettes</c>.</summary>
public enum ThemeKind
{
    /// <summary>Standard: dunkles Grau mit leichtem Blaustich.</summary>
    Dark,

    /// <summary>Noch dunkler, fast schwarz (gut für OLED-Bildschirme).</summary>
    Midnight,

    /// <summary>Dunkles Grün, angelehnt an Höhlen und Moos.</summary>
    Emerald,
}
