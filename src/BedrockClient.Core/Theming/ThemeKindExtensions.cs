namespace BedrockClient.Core.Theming;

/// <summary>Deutsche Anzeigenamen und Beschreibungen für <see cref="ThemeKind"/>.</summary>
public static class ThemeKindExtensions
{
    public static string GetDisplayName(this ThemeKind theme) => theme switch
    {
        ThemeKind.Dark => "Dunkel",
        ThemeKind.Midnight => "Mitternacht",
        ThemeKind.Emerald => "Smaragd",
        _ => theme.ToString(),
    };

    public static string GetDescription(this ThemeKind theme) => theme switch
    {
        ThemeKind.Dark => "Ausgewogenes Dunkelgrau",
        ThemeKind.Midnight => "Fast schwarz, ideal für OLED",
        ThemeKind.Emerald => "Dunkles Moosgrün",
        _ => string.Empty,
    };
}
