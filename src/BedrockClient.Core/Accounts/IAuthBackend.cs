namespace BedrockClient.Core.Accounts;

/// <summary>
/// Verbindung zum Konto-Server: Registrieren, Anmelden, Token erneuern, Abmelden.
/// </summary>
/// <remarks>
/// <para>
/// Das ist die einzige Stelle, die später "ins Internet" spricht. Heute gibt es dafür den
/// <see cref="Development.DevAuthBackend"/>, der einen Server lokal simuliert. Sobald es einen echten
/// Server gibt, kommt eine neue Klasse (z. B. <c>HttpAuthBackend</c>) dazu, und in <c>AppHost</c>
/// wird eine einzige Zeile getauscht. Der Rest der App merkt davon nichts.
/// </para>
/// <para>Das Passwort wird nur hier durchgereicht und vom Server geprüft. Die App speichert es nie.</para>
/// </remarks>
public interface IAuthBackend
{
    Task<AuthResult<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);

    /// <param name="login">E-Mail-Adresse oder Benutzername.</param>
    /// <param name="password">Passwort im Klartext; wird nur zum Server übertragen (später über HTTPS).</param>
    /// <param name="cancellationToken">Abbruch.</param>
    Task<AuthResult<AuthResponse>> SignInAsync(string login, string password, CancellationToken cancellationToken = default);

    /// <summary>Tauscht ein Refresh-Token gegen neue Tokens und aktuelle Berechtigungen.</summary>
    /// <remarks>Das alte Refresh-Token wird dabei ungültig ("Token-Rotation").</remarks>
    Task<AuthResult<AuthResponse>> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default);

    /// <summary>Macht das Refresh-Token auf dem Server ungültig.</summary>
    Task SignOutAsync(string refreshToken, CancellationToken cancellationToken = default);
}
