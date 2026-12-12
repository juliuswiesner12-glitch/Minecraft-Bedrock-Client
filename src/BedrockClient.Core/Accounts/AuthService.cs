using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BedrockClient.Core.Accounts;

/// <summary>Standard-Implementierung von <see cref="IAuthService"/>.</summary>
/// <remarks>
/// <para>Aufgaben:</para>
/// <list type="bullet">
///   <item>Eingaben prüfen und an den Server (<see cref="IAuthBackend"/>) weitergeben.</item>
///   <item>Die Tokens im Arbeitsspeicher halten. Nur das Refresh-Token landet – verschlüsselt – auf der Platte,
///         und auch nur, wenn "Angemeldet bleiben" gewählt wurde.</item>
///   <item>Abgelaufene Access-Tokens automatisch erneuern.</item>
/// </list>
/// <para>
/// Hinweis: Hier wird bewusst <b>kein</b> <c>ConfigureAwait(false)</c> verwendet. So laufen die Fortsetzungen
/// nach einem <c>await</c> wieder im UI-Thread, und <see cref="SessionChanged"/> kann die Oberfläche
/// direkt aktualisieren.
/// </para>
/// </remarks>
public sealed class AuthService : IAuthService
{
    /// <summary>So lange vor Ablauf wird das Access-Token schon erneuert.</summary>
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(1);

    private readonly IAuthBackend _backend;
    private readonly ITokenStore _tokenStore;
    private readonly TimeProvider _time;
    private readonly ILogger<AuthService> _logger;

    // Verhindert, dass zwei Erneuerungen gleichzeitig laufen. Wegen der Token-Rotation würde
    // die zweite sonst ein bereits verbrauchtes Refresh-Token verwenden.
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private AuthTokens? _tokens;
    private bool _rememberMe;

    public AuthService(IAuthBackend backend, ITokenStore tokenStore, TimeProvider? time = null, ILogger<AuthService>? logger = null)
    {
        _backend = backend;
        _tokenStore = tokenStore;
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<AuthService>.Instance;
    }

    public AccountSession? CurrentSession { get; private set; }

    public bool IsSignedIn => CurrentSession is not null;

    public event EventHandler? SessionChanged;

    public async Task<AuthResult<AccountSession>> RegisterAsync(RegisterRequest request, bool rememberMe, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var normalized = request with { Username = request.Username.Trim(), Email = request.Email.Trim() };
        if (AccountValidation.Validate(normalized) is { } error)
        {
            return AuthResult<AccountSession>.Failure(AuthErrorCode.InvalidInput, error);
        }

        var result = await CallBackendAsync(() => _backend.RegisterAsync(normalized, cancellationToken));
        return Apply(result, rememberMe);
    }

    public async Task<AuthResult<AccountSession>> SignInAsync(string login, string password, bool rememberMe, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrEmpty(password))
        {
            return AuthResult<AccountSession>.Failure(AuthErrorCode.InvalidInput, "Bitte gib E-Mail bzw. Benutzernamen und Passwort ein.");
        }

        var result = await CallBackendAsync(() => _backend.SignInAsync(login.Trim(), password, cancellationToken));
        return Apply(result, rememberMe);
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        var refreshToken = _tokens?.RefreshToken;
        ClearSession();

        if (refreshToken is null)
        {
            return;
        }

        try
        {
            // Auf dem Server ungültig machen. Klappt das nicht (offline), ist der Benutzer lokal trotzdem abgemeldet.
            await _backend.SignOutAsync(refreshToken, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Abmelden auf dem Server fehlgeschlagen.");
        }
    }

    public async Task<bool> TryRestoreSessionAsync(CancellationToken cancellationToken = default)
    {
        var refreshToken = _tokenStore.LoadRefreshToken();
        if (refreshToken is null)
        {
            return false;
        }

        var result = await CallBackendAsync(() => _backend.RefreshAsync(refreshToken, cancellationToken));
        if (!result.Succeeded && result.Error == AuthErrorCode.NetworkError)
        {
            // Offline: Token behalten, damit es beim nächsten Start erneut versucht wird.
            _logger.LogInformation("Server nicht erreichbar, Anmeldung wird beim nächsten Start erneut versucht.");
            return false;
        }

        return Apply(result, rememberMe: true).Succeeded;
    }

    public async Task<AuthResult<AccountSession>> RefreshSessionAsync(CancellationToken cancellationToken = default)
    {
        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            return await RefreshCoreAsync(cancellationToken);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_tokens is null)
        {
            return null;
        }

        if (!NeedsRefresh(_tokens))
        {
            return _tokens.AccessToken;
        }

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            // Erneut prüfen: Vielleicht hat ein anderer Aufruf in der Zwischenzeit schon erneuert.
            if (_tokens is not null && NeedsRefresh(_tokens))
            {
                await RefreshCoreAsync(cancellationToken);
            }

            return _tokens?.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private bool NeedsRefresh(AuthTokens tokens) => tokens.AccessTokenExpiresAt - RefreshMargin <= _time.GetUtcNow();

    private async Task<AuthResult<AccountSession>> RefreshCoreAsync(CancellationToken cancellationToken)
    {
        var refreshToken = _tokens?.RefreshToken;
        if (refreshToken is null)
        {
            return AuthResult<AccountSession>.Failure(AuthErrorCode.SessionExpired, "Du bist nicht angemeldet.");
        }

        var result = await CallBackendAsync(() => _backend.RefreshAsync(refreshToken, cancellationToken));
        if (!result.Succeeded && result.Error == AuthErrorCode.NetworkError)
        {
            // Kurzer Verbindungsabbruch soll niemanden abmelden.
            return AuthResult<AccountSession>.Failure(result.Error, result.Message ?? "Server nicht erreichbar.");
        }

        return Apply(result, _rememberMe);
    }

    /// <summary>Übernimmt eine Server-Antwort als neue Sitzung – oder beendet die Sitzung bei abgelaufener Anmeldung.</summary>
    private AuthResult<AccountSession> Apply(AuthResult<AuthResponse> result, bool rememberMe)
    {
        if (!result.Succeeded)
        {
            if (result.Error == AuthErrorCode.SessionExpired)
            {
                ClearSession();
            }

            return AuthResult<AccountSession>.Failure(result.Error, result.Message ?? "Unbekannter Fehler.");
        }

        var response = result.Value!;
        _tokens = response.Tokens;
        _rememberMe = rememberMe;

        if (rememberMe)
        {
            _tokenStore.SaveRefreshToken(response.Tokens.RefreshToken);
        }
        else
        {
            _tokenStore.Clear();
        }

        CurrentSession = new AccountSession(response.Account, response.Entitlements);
        SessionChanged?.Invoke(this, EventArgs.Empty);
        return AuthResult<AccountSession>.Success(CurrentSession);
    }

    private void ClearSession()
    {
        var wasSignedIn = CurrentSession is not null;
        _tokens = null;
        _rememberMe = false;
        CurrentSession = null;
        _tokenStore.Clear();

        if (wasSignedIn)
        {
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Fängt unerwartete Fehler des Servers ab, damit die Oberfläche immer ein Ergebnis bekommt.</summary>
    private async Task<AuthResult<AuthResponse>> CallBackendAsync(Func<Task<AuthResult<AuthResponse>>> call)
    {
        try
        {
            return await call();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Server nicht erreichbar.");
            return AuthResult<AuthResponse>.Failure(AuthErrorCode.NetworkError, "Der Server ist gerade nicht erreichbar. Bitte versuche es später erneut.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Unerwarteter Fehler bei einer Konto-Aktion.");
            return AuthResult<AuthResponse>.Failure(AuthErrorCode.Unknown, "Etwas ist schiefgelaufen. Bitte versuche es erneut.");
        }
    }
}
