using BedrockClient.Core.Game;
using BedrockClient.Core.Localization;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BedrockClient.Modules.Launcher.ViewModels;

/// <summary>ViewModel der Seite "Spielen".</summary>
public sealed partial class LauncherViewModel : ObservableObject, INavigationAware
{
    private readonly IGameLauncher _launcher;
    private readonly IModLibraryLocator _locator;
    private readonly ISettingsService _settings;
    private CancellationTokenSource? _cancellation;

    public LauncherViewModel(IGameLauncher launcher, IModLibraryLocator locator, ISettingsService settings)
    {
        _launcher = launcher;
        _locator = locator;
        _settings = settings;

        LoadModMenu = settings.Current.LoadModMenu;
        RefreshModLibraryStatus();
    }

    /// <summary>Mod-Menü beim Start mitladen. Wird sofort in den Einstellungen gespeichert.</summary>
    [ObservableProperty]
    public partial bool LoadModMenu { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Aktueller Schritt oder Ergebnis, z. B. "Warte auf das Spielfenster …".</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = Loc.Get("Launcher.Ready");


    /// <summary>true = letzter Versuch fehlgeschlagen (Status wird rot angezeigt).</summary>
    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial bool ModLibraryFound { get; set; }

    public string ModLibraryPath => _locator.ExpectedPath;

    public void OnNavigatedTo()
    {
        LoadModMenu = _settings.Current.LoadModMenu; // falls in den Einstellungen zurückgesetzt
        RefreshModLibraryStatus();
    }

    public void OnNavigatedFrom()
    {
        // Ein laufender Start geht im Hintergrund weiter; nichts zu tun.
    }

    partial void OnLoadModMenuChanged(bool value) => _settings.Update(s => s.LoadModMenu = value);

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private async Task PlayAsync()
    {
        IsBusy = true;
        HasError = false;
        _cancellation = new CancellationTokenSource();

        try
        {
            // Progress<T> meldet Zwischenstände automatisch im UI-Thread.
            var progress = new Progress<string>(message => StatusText = message);
            var result = await _launcher.LaunchAsync(LoadModMenu, progress, _cancellation.Token);

            StatusText = result.Message;
            HasError = !result.IsSuccess;
        }
        finally
        {
            _cancellation.Dispose();
            _cancellation = null;
            IsBusy = false;
            RefreshModLibraryStatus();
        }
    }

    private bool CanPlay() => !IsBusy;

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel() => _cancellation?.Cancel();

    private void RefreshModLibraryStatus() => ModLibraryFound = _locator.Find() is not null;
}
