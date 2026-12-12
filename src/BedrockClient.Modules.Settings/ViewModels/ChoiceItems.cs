using BedrockClient.Core.Theming;

namespace BedrockClient.Modules.Settings.ViewModels;

/// <summary>Eine auswählbare Farbpalette inklusive Vorschaufarben.</summary>
public sealed record ThemeOption(ThemeKind Kind, string DisplayName, string Description, string PreviewBackground, string PreviewSurface);

/// <summary>Ein Modul, das als Startseite gewählt werden kann.</summary>
public sealed record StartPageOption(string ModuleId, string DisplayName, string IconGlyph);
