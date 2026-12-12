namespace BedrockClient.Core.Accounts;

/// <summary>
/// Konto-Verwaltung für die gesamte App: Wer ist angemeldet? Anmelden, Registrieren, Abmelden.
/// </summary>
/// <remarks>
/// Module verwenden nur diese Schnittstelle. Ob dahinter ein echter Server oder der
/// Entwicklungs-Server steckt, ist ihnen egal.
/// </remarks>
public interface IAuthService
{
    /// <summary>Die aktuelle Sitzung, oder <c>null</c>, wenn niemand angemeldet ist.</summary>
    AccountSession? CurrentSession { get; }

    bool IsSignedIn { get; }

    /// <summary>Wird bei jeder Änderung der Sitzung ausgelöst (Anmelden, Abmelden, neue Berechtigungen).</summary>
    event EventHandler? SessionChanged;

    /// <param name="request">Eingaben des Benutzers.</param>
    /// <param name="rememberMe">Ob die Anmeldung über einen Neustart hinweg gespeichert werden soll.</param>
    /// <param name="cancellationToken">Abbruch.</param>
    Task<AuthResult<AccountSession>> RegisterAsync(RegisterRequest request, bool rememberMe, CancellationToken cancellationToken = default);

    Task<AuthResult<AccountSession>> SignInAsync(string login, string password, bool rememberMe, CancellationToken cancellationToken = default);

    Task SignOutAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stellt beim App-Start eine gespeicherte Anmeldung wieder her. Wirft nie eine Exception.
    /// </summary>
    /// <returns><c>true</c>, wenn danach jemand angemeldet ist.</returns>
    Task<bool> TryRestoreSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>Holt aktuelle Berechtigungen vom Server, z. B. nach einem Kauf.</summary>
    Task<AuthResult<AccountSession>> RefreshSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Liefert ein gültiges Access-Token für Anfragen an den eigenen Server, erneuert es bei Bedarf.
    /// </summary>
    /// <returns>Das Token, oder <c>null</c>, wenn niemand angemeldet ist.</returns>
    Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default);
}
