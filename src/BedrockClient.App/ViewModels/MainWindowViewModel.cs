using BedrockClient.Core.Localization;
using System.Reflection;
using BedrockClient.Core.Modules;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Premium;
using BedrockClient.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BedrockClient.App.ViewModels;

/// <summary>
/// ViewModel des Hauptfensters: Sidebar-Einträge und aktuell angezeigte Seite.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly ISettingsService _settings;

    public MainWindowViewModel(INavigationService navigation, ISettingsService settings, IFeatureAccess features)
    {
        _navigation = navigation;
        _settings = settings;

        // Die Sidebar entsteht aus den registrierten Modulen – nichts ist fest im XAML verdrahtet.
        TopItems = navigation.Modules
            .Where(m => m.Placement == NavigationPlacement.Top)
            .Select(m => new NavigationItemViewModel(m))
            .ToList();
        BottomItems = navigation.Modules
            .Where(m => m.Placement == NavigationPlacement.Bottom)
            .Select(m => new NavigationItemViewModel(m))
            .ToList();

        AppVersion = "v" + (Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.1.0");
        IsSidebarCompact = settings.Current.CompactSidebar;

        _navigation.Navigated += (_, _) => OnNavigated();
        _settings.SettingsChanged += (_, s) => IsSidebarCompact = s.CompactSidebar;

        // Schloss-Symbole in der Sidebar aktuell halten (Anmelden, Abmelden, Kauf).
        UpdateLocks();
        features.Changed += (_, _) => UpdateLocks();

        // Sidebar-Namen nach einem Sprachwechsel neu einlesen.
        Loc.LanguageChanged += (_, _) => RefreshTexts();
    }

    /// <summary>Fenstertitel (Taskleiste, Alt+Tab). Der Markenname wird nicht übersetzt.</summary>
    public string Title => Loc.Get("App.Name");

    public string AppVersion { get; }

    public IReadOnlyList<NavigationItemViewModel> TopItems { get; }

    public IReadOnlyList<NavigationItemViewModel> BottomItems { get; }

    [ObservableProperty]
    public partial object? CurrentPage { get; private set; }

    [ObservableProperty]
    public partial bool IsSidebarCompact { get; set; }

    /// <summary>Öffnet die in den Einstellungen gewählte Startseite (oder die erste verfügbare).</summary>
    public void NavigateToStartPage()
    {
        var startId = _settings.Current.StartModuleId;
        var target = _navigation.Modules.FirstOrDefault(m => string.Equals(m.Id, startId, StringComparison.OrdinalIgnoreCase))
                     ?? _navigation.Modules.FirstOrDefault();

        if (target is not null)
        {
            _navigation.NavigateTo(target.Id);
        }
    }

    [RelayCommand]
    private void Navigate(NavigationItemViewModel? item)
    {
        if (item is not null)
        {
            _navigation.NavigateTo(item.ModuleId);
        }
    }

    [RelayCommand]
    private void ToggleSidebar() => _settings.Update(s => s.CompactSidebar = !s.CompactSidebar);

    private void RefreshTexts()
    {
        foreach (var item in TopItems.Concat(BottomItems))
        {
            item.RefreshText();
        }
    }

    private void UpdateLocks()

    {
        foreach (var item in TopItems.Concat(BottomItems))
        {
            var module = _navigation.Modules.First(m => m.Id == item.ModuleId);
            item.IsLocked = _navigation.IsLocked(module);
        }
    }

    private void OnNavigated()
    {
        CurrentPage = _navigation.CurrentPage;

        var currentId = _navigation.CurrentModule?.Id;
        foreach (var item in TopItems.Concat(BottomItems))
        {
            item.IsSelected = string.Equals(item.ModuleId, currentId, StringComparison.OrdinalIgnoreCase);
        }
    }
}
