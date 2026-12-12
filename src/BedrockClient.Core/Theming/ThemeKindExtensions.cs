using BedrockClient.Core.Localization;

namespace BedrockClient.Core.Theming;

/// <summary>Übersetzte Anzeigenamen und Beschreibungen für <see cref="ThemeKind"/>.</summary>
/// <remarks>Die Texte stehen in den Sprachdateien unter "Theme.&lt;Name&gt;.Name" bzw. ".Description".</remarks>
public static class ThemeKindExtensions
{
    public static string GetDisplayName(this ThemeKind theme) =>
        Enum.IsDefined(theme) ? Loc.Get($"Theme.{theme}.Name") : theme.ToString();

    public static string GetDescription(this ThemeKind theme) =>
        Enum.IsDefined(theme) ? Loc.Get($"Theme.{theme}.Description") : string.Empty;
}
