using BedrockClient.Core.Localization;
using BedrockClient.Core.Modules;
using BedrockClient.Core.Navigation;
using BedrockClient.Modules.Account.ViewModels;
using BedrockClient.Modules.Account.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Modules.Account;

/// <summary>
/// Konto-Seite: Anmelden, Registrieren, Profil und Premium-Pakete.
/// Stellt außerdem die Hinweisseite für gesperrte Premium-Module bereit.
/// </summary>
/// <remarks>
/// Das Modul enthält nur Oberfläche. Die eigentliche Logik (Server, Tokens, Berechtigungen)
/// steckt im Core (<c>IAuthService</c>, <c>IFeatureAccess</c>, <c>IPurchaseService</c>).
/// </remarks>
public sealed class AccountModule : IModule
{
    public const string ModuleId = "account";

    public string Id => ModuleId;

    public string DisplayName => Loc.Get("Nav.Account");

    public string IconGlyph => ""; // Contact

    public int Order => 50; // vor den Einstellungen (100)

    public NavigationPlacement Placement => NavigationPlacement.Bottom;

    public Type PageViewModelType => typeof(AccountViewModel);

    public void RegisterServices(IServiceCollection services)
    {
        services.AddPage<AccountViewModel, AccountView>();

        // Hinweisseite für gesperrte Module. Die Navigation fragt nach ILockedFeaturePage.
        services.AddPage<LockedFeatureViewModel, LockedFeatureView>();
        services.AddTransient<ILockedFeaturePage>(sp => sp.GetRequiredService<LockedFeatureViewModel>());
    }
}
