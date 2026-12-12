using BedrockClient.Core.Localization;
using BedrockClient.Core.Theming;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BedrockClient.Modules.Settings.ViewModels;

/// <summary>Eine auswählbare Farbpalette inklusive Vorschaufarben.</summary>
public sealed record ThemeOption(ThemeKind Kind, string DisplayName, string Description, string PreviewBackground, string PreviewSurface);

/// <summary>Ein Modul, das als Startseite gewählt werden kann.</summary>
public sealed record StartPageOption(string ModuleId, string DisplayName, string IconGlyph);

/// <summary>Eine auswählbare Sprache.</summary>
/// <remarks>
/// <see cref="NativeName"/> steht immer in der Sprache selbst ("Deutsch"), damit man seine Sprache auch findet,
/// wenn man die aktuelle nicht versteht. <see cref="LocalizedName"/> ist der Name in der aktuellen Sprache
/// und wird nach einem Wechsel über <see cref="RefreshText"/> erneuert.
/// </remarks>
public sealed partial class LanguageOption : ObservableObject
{
    public LanguageOption(AppLanguage language)
    {
        Language = language;
        Code = language.Code().ToUpperInvariant();
        NativeName = language.NativeName();
        LocalizedName = Loc.Get($"Language.{language}");
    }

    public AppLanguage Language { get; }

    public string Code { get; }

    public string NativeName { get; }

    [ObservableProperty]
    public partial string LocalizedName { get; private set; }

    public void RefreshText() => LocalizedName = Loc.Get($"Language.{Language}");
}
