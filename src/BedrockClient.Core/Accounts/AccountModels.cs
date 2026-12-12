using BedrockClient.Core.Premium;

namespace BedrockClient.Core.Accounts;

/// <summary>Öffentliche Daten eines Benutzerkontos, so wie der Server sie liefert.</summary>
/// <remarks>Enthält bewusst kein Passwort und keinen Passwort-Hash: Die kennt nur der Server.</remarks>
public sealed record UserAccount(Guid Id, string Username, string Email, DateTimeOffset CreatedAt);

/// <summary>
/// Die Anmelde-Tokens, die der Server nach Login oder Registrierung ausstellt.
/// </summary>
/// <remarks>
/// <para><b>Access-Token:</b> kurzlebig (Minuten). Wird später bei jeder Anfrage an den Server mitgeschickt.</para>
/// <para><b>Refresh-Token:</b> langlebig (Wochen). Damit holt die App neue Access-Tokens, ohne dass der
/// Benutzer sein Passwort erneut eingeben muss. Nur dieses Token wird – verschlüsselt – gespeichert.</para>
/// </remarks>
public sealed record AuthTokens(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken);

/// <summary>Antwort des Servers auf Login, Registrierung oder Token-Erneuerung.</summary>
public sealed record AuthResponse(UserAccount Account, Entitlements Entitlements, AuthTokens Tokens);

/// <summary>
/// Die aktuelle Sitzung, so wie der Rest der App sie sieht: wer angemeldet ist und was er darf.
/// </summary>
/// <remarks>Die Tokens sind hier absichtlich nicht enthalten. Sie bleiben im <see cref="AuthService"/>.</remarks>
public sealed record AccountSession(UserAccount Account, Entitlements Entitlements);

/// <summary>Warum eine Konto-Aktion fehlgeschlagen ist.</summary>
public enum AuthErrorCode
{
    None,

    /// <summary>Eingaben ungültig (z. B. Passwort zu kurz).</summary>
    InvalidInput,

    /// <summary>E-Mail/Benutzername oder Passwort falsch.</summary>
    InvalidCredentials,

    /// <summary>E-Mail oder Benutzername ist schon vergeben.</summary>
    AccountExists,

    /// <summary>Die gespeicherte Anmeldung ist abgelaufen oder wurde widerrufen.</summary>
    SessionExpired,

    /// <summary>Server nicht erreichbar.</summary>
    NetworkError,

    /// <summary>Unerwarteter Fehler.</summary>
    Unknown,
}

/// <summary>Ergebnis einer Konto-Aktion: entweder Erfolg mit Daten oder ein Fehler mit verständlicher Meldung.</summary>
/// <remarks>
/// Statt Exceptions zu werfen, liefern Konto-Aktionen dieses Ergebnis zurück. Falsche Passwörter sind
/// kein "Ausnahmefall", sondern ganz normal – die Oberfläche soll sie einfach anzeigen können.
/// </remarks>
public sealed record AuthResult<T>(T? Value, AuthErrorCode Error, string? Message)
    where T : class
{
    public bool Succeeded => Error == AuthErrorCode.None && Value is not null;

    public static AuthResult<T> Success(T value) => new(value, AuthErrorCode.None, null);

    public static AuthResult<T> Failure(AuthErrorCode error, string message) => new(null, error, message);
}

/// <summary>Eingaben für eine Registrierung.</summary>
public sealed record RegisterRequest(string Username, string Email, string Password);
