using System.Globalization;
using BedrockClient.Core.Accounts;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Premium;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BedrockClient.Modules.Account.ViewModels;

/// <summary>Welcher Teil der Konto-Seite sichtbar ist.</summary>
public enum AccountPageMode
{
    SignIn,
    Register,
    Profile,
}

/// <summary>
/// ViewModel der Konto-Seite.
/// </summary>
/// <remarks>
/// Passwörter: WPF erlaubt aus Sicherheitsgründen kein Binding an <c>PasswordBox.Password</c>.
/// Die View reicht das Passwort deshalb über <see cref="Password"/> / <see cref="PasswordRepeat"/> herein.
/// Nach jedem Versuch werden die Felder geleert (<see cref="PasswordsCleared"/>). Gespeichert wird das
/// Passwort nirgends.
/// </remarks>
public sealed partial class AccountViewModel : ObservableObject, INavigationAware
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly IAuthService _auth;
    private readonly IPurchaseService _purchases;

    public AccountViewModel(IAuthService auth, IPurchaseService purchases)
    {
        _auth = auth;
        _purchases = purchases;
        Refresh();
    }

    /// <summary>Fordert die View auf, die Passwortfelder zu leeren.</summary>
    public event EventHandler? PasswordsCleared;

    public bool IsDemoPurchase => _purchases.IsDemo;

    // ---------- Anzeige-Modus ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignInMode), nameof(IsRegisterMode), nameof(IsProfileMode))]
    public partial AccountPageMode Mode { get; set; }

    public bool IsSignInMode => Mode == AccountPageMode.SignIn;

    public bool IsRegisterMode => Mode == AccountPageMode.Register;

    public bool IsProfileMode => Mode == AccountPageMode.Profile;

    // ---------- Eingaben ----------

    /// <summary>E-Mail oder Benutzername beim Anmelden.</summary>
    [ObservableProperty]
    public partial string Login { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Username { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool RememberMe { get; set; } = true;

    public string Password { get; set; } = string.Empty;

    public string PasswordRepeat { get; set; } = string.Empty;

    // ---------- Status ----------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand), nameof(RegisterCommand), nameof(SignOutCommand), nameof(ChangePlanCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial string? InfoMessage { get; set; }

    // ---------- Profil ----------

    [ObservableProperty]
    public partial string ProfileName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProfileEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MemberSince { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TierName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPremium { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<PlanCardViewModel> Plans { get; set; } = [];

    public void OnNavigatedTo()
    {
        _auth.SessionChanged += OnSessionChanged;
        Refresh();
    }

    public void OnNavigatedFrom() => _auth.SessionChanged -= OnSessionChanged;

    [RelayCommand]
    private void ShowRegister() => SwitchMode(AccountPageMode.Register);

    [RelayCommand]
    private void ShowSignIn() => SwitchMode(AccountPageMode.SignIn);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SignInAsync()
    {
        await RunAsync(async () =>
        {
            var result = await _auth.SignInAsync(Login, Password, RememberMe);
            if (!result.Succeeded)
            {
                ErrorMessage = result.Message;
            }
        });
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task RegisterAsync()
    {
        if (!string.Equals(Password, PasswordRepeat, StringComparison.Ordinal))
        {
            ErrorMessage = "Die beiden Passwörter stimmen nicht überein.";
            return;
        }

        await RunAsync(async () =>
        {
            var result = await _auth.RegisterAsync(new RegisterRequest(Username, Email, Password), RememberMe);
            if (result.Succeeded)
            {
                InfoMessage = "Willkommen! Dein Konto wurde erstellt.";
            }
            else
            {
                ErrorMessage = result.Message;
            }
        });
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SignOutAsync()
    {
        await RunAsync(() => _auth.SignOutAsync());
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ChangePlanAsync(PlanCardViewModel? plan)
    {
        if (plan is null || plan.IsCurrent)
        {
            return;
        }

        await RunAsync(async () =>
        {
            var result = await _purchases.ChangePlanAsync(plan.Tier);
            if (result.Succeeded)
            {
                InfoMessage = result.Message;
            }
            else
            {
                ErrorMessage = result.Message;
            }
        });
    }

    private bool IsIdle() => !IsBusy;

    /// <summary>Gemeinsamer Ablauf für alle Aktionen: Meldungen zurücksetzen, Ladezustand, Passwörter leeren.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        ErrorMessage = null;
        InfoMessage = null;
        IsBusy = true;
        try
        {
            await action();
        }
        finally
        {
            ClearPasswords();
            IsBusy = false;
            Refresh();
        }
    }

    private void SwitchMode(AccountPageMode mode)
    {
        ErrorMessage = null;
        InfoMessage = null;
        ClearPasswords();
        Mode = mode;
    }

    private void ClearPasswords()
    {
        Password = string.Empty;
        PasswordRepeat = string.Empty;
        PasswordsCleared?.Invoke(this, EventArgs.Empty);
    }

    private void OnSessionChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        var session = _auth.CurrentSession;
        if (session is null)
        {
            if (Mode == AccountPageMode.Profile)
            {
                Mode = AccountPageMode.SignIn;
            }

            Plans = [];
            return;
        }

        Mode = AccountPageMode.Profile;
        ProfileName = session.Account.Username;
        ProfileEmail = session.Account.Email;
        MemberSince = session.Account.CreatedAt.ToLocalTime().ToString("d. MMMM yyyy", German);
        TierName = PlanCatalog.Get(session.Entitlements.Tier).DisplayName;
        IsPremium = session.Entitlements.Tier != SubscriptionTier.Free;
        Plans = PlanCatalog.All
            .Select(p => new PlanCardViewModel(p, p.Tier == session.Entitlements.Tier, _purchases.IsDemo))
            .ToList();
    }
}

/// <summary>Ein Paket in der Paket-Übersicht.</summary>
public sealed class PlanCardViewModel(PlanInfo plan, bool isCurrent, bool isDemo)
{
    public SubscriptionTier Tier => plan.Tier;

    public string DisplayName => plan.DisplayName;

    public string PriceText => plan.PriceText;

    public IReadOnlyList<string> Highlights => plan.Highlights;

    public bool IsCurrent { get; } = isCurrent;

    public string ActionText => IsCurrent
        ? "Aktuelles Paket"
        : plan.Tier == SubscriptionTier.Free
            ? "Zu Free wechseln" + (isDemo ? " (Demo)" : string.Empty)
            : $"{plan.DisplayName} holen" + (isDemo ? " (Demo)" : string.Empty);
}
