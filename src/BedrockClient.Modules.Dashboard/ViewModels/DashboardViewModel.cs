using System.Reflection;
using BedrockClient.Core.Localization;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Settings;
using BedrockClient.Core.Theming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BedrockClient.Modules.Dashboard.ViewModels;

/// <summary>ViewModel der Startseite.</summary>
/// <remarks>
/// Feste Texte stehen direkt in der View (<c>{loc:Tr …}</c>). Hier entstehen nur Texte, die berechnet werden
/// (Begrüßung, Datum, Theme-Name). Seiten-ViewModels werden bei jeder Navigation neu erzeugt,
/// daher reicht es, sie beim Öffnen der Seite in der aktuellen Sprache zu bauen.
/// </remarks>
public sealed partial class DashboardViewModel : ObservableObject, INavigationAware
{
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
        new("", Loc.Get("Dashboard.Roadmap.Servers.Title"), Loc.Get("Dashboard.Roadmap.Servers.Text")),
        new("", Loc.Get("Dashboard.Roadmap.Stats.Title"), Loc.Get("Dashboard.Roadmap.Stats.Text")),
        new("", Loc.Get("Dashboard.Roadmap.News.Title"), Loc.Get("Dashboard.Roadmap.News.Text")),
    ];

    public void OnNavigatedTo() => Refresh();

    public void OnNavigatedFrom()
    {
    }

    [RelayCommand]
    private void OpenSettings() => _navigation.NavigateTo("settings"); // Id des Einstellungsmoduls

    [RelayCommand]
    private void OpenLauncher() => _navigation.NavigateTo("launcher"); // Id der Seite "Spielen"

    private void Refresh()
    {
        var now = DateTime.Now;
        Greeting = Loc.Get(now.Hour switch
        {
            < 5 => "Dashboard.Greeting.Night",
            < 11 => "Dashboard.Greeting.Morning",
            < 18 => "Dashboard.Greeting.Day",
            _ => "Dashboard.Greeting.Evening",
        });
        TodayText = now.ToString(Loc.Get("Format.TodayDate"), Loc.Culture);

        var current = _settings.Current;
        ThemeName = current.Theme.GetDisplayName();
        AccentColor = current.AccentColor;
    }
}

/// <summary>Kurzinfo zu einem geladenen Modul.</summary>
public sealed record ModuleInfo(string DisplayName, string IconGlyph);

/// <summary>Eintrag im Ausblick „Demnächst“.</summary>
public sealed record RoadmapItem(string IconGlyph, string Title, string Description);
