using System.Globalization;
using System.Reflection;
using BedrockClient.Core.Modules;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Settings;
using BedrockClient.Core.Theming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BedrockClient.Modules.Dashboard.ViewModels;

/// <summary>ViewModel der Startseite.</summary>
public sealed partial class DashboardViewModel : ObservableObject, INavigationAware
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly INavigationService _navigation;
    private readonly ISettingsService _settings;

    public DashboardViewModel(INavigationService navigation, ISettingsService settings)
    {
        _navigation = navigation;
        _settings = settings;

        AppVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.1.0";
        Modules = navigation.Modules
            .Select(m => new ModuleInfo(m.DisplayName, m.IconGlyph))
            .ToList();

        Refresh();
    }

    [ObservableProperty]
    public partial string Greeting { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TodayText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ThemeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AccentColor { get; set; } = string.Empty;

    public string AppVersion { get; }

    public IReadOnlyList<ModuleInfo> Modules { get; }

    /// <summary>Platzhalter für geplante Funktionen. Sie zeigen, wie neue Module später ins Dashboard passen.</summary>
    public IReadOnlyList<RoadmapItem> Roadmap { get; } =
    [
        new("", "Server-Favoriten", "Lieblingsserver speichern und Status auf einen Blick sehen."),
        new("", "Statistiken", "Eigene Sessions und Fortschritte festhalten."),
        new("", "Community-News", "Neuigkeiten und Events aus der Bedrock-PvP-Szene."),
    ];

    public void OnNavigatedTo() => Refresh();

    public void OnNavigatedFrom()
    {
    }

    [RelayCommand]
    private void OpenSettings() => _navigation.NavigateTo("settings"); // Id des Einstellungsmoduls

    private void Refresh()
    {
        var now = DateTime.Now;
        Greeting = now.Hour switch
        {
            < 5 => "Gute Nacht",
            < 11 => "Guten Morgen",
            < 18 => "Guten Tag",
            _ => "Guten Abend",
        };
        TodayText = now.ToString("dddd, d. MMMM yyyy", German);

        var current = _settings.Current;
        ThemeName = current.Theme.GetDisplayName();
        AccentColor = current.AccentColor;
    }
}

/// <summary>Kurzinfo zu einem geladenen Modul.</summary>
public sealed record ModuleInfo(string DisplayName, string IconGlyph);

/// <summary>Eintrag im Ausblick „Demnächst“.</summary>
public sealed record RoadmapItem(string IconGlyph, string Title, string Description);
