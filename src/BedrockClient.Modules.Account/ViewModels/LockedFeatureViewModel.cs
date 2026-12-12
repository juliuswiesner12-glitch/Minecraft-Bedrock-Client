using BedrockClient.Core.Accounts;
using BedrockClient.Core.Localization;
using BedrockClient.Core.Modules;
using BedrockClient.Core.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BedrockClient.Modules.Account.ViewModels;

/// <summary>Wird statt eines gesperrten Premium-Moduls angezeigt.</summary>
public sealed partial class LockedFeatureViewModel : ObservableObject, ILockedFeaturePage
{
    private readonly INavigationService _navigation;
    private readonly IAuthService _auth;

    public LockedFeatureViewModel(INavigationService navigation, IAuthService auth)
    {
        _navigation = navigation;
        _auth = auth;
    }

    [ObservableProperty]
    public partial string ModuleName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ModuleIcon { get; set; } = string.Empty;

    public string Hint => Loc.Get(_auth.IsSignedIn ? "Locked.HintSignedIn" : "Locked.HintSignedOut");

    public string ButtonText => Loc.Get(_auth.IsSignedIn ? "Locked.ViewPremium" : "Account.SignIn");


    public void Show(IModule lockedModule)
    {
        ModuleName = lockedModule.DisplayName;
        ModuleIcon = lockedModule.IconGlyph;
    }

    [RelayCommand]
    private void OpenAccount() => _navigation.NavigateTo(AccountModule.ModuleId);
}
