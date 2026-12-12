using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BedrockClient.Core.Hosting;
using BedrockClient.Core.Premium;

namespace BedrockClient.Core.Accounts.Development;

/// <summary>
/// Ein <b>simulierter</b> Konto-Server, der lokal auf dem eigenen PC läuft. Nur für die Entwicklung.
/// </summary>
/// <remarks>
/// <para>
/// Damit lässt sich das ganze Konto-System (Registrieren, Anmelden, Premium) schon heute ausprobieren,
/// bevor es einen echten Server gibt. Die Klasse verhält sich bewusst wie ein richtiger Server:
/// </para>
/// <list type="bullet">
///   <item>Passwörter werden nur als PBKDF2-Hash mit zufälligem Salt gespeichert – nie im Klartext.</item>
///   <item>Refresh-Tokens werden nur als SHA-256-Hash gespeichert und bei jeder Erneuerung ausgetauscht.</item>
///   <item>Jede Antwort kommt mit einer kleinen Verzögerung, damit Ladeanzeigen in der Oberfläche sichtbar werden.</item>
///   <item>Die Arbeit läuft danach im Hintergrund (<c>ConfigureAwait(false)</c>), damit das Passwort-Hashing die
///         Oberfläche nicht kurz einfrieren lässt – so, als liefe es wirklich auf einem anderen Rechner.</item>
/// </list>
/// <para>
/// Die Datei <see cref="IAppPaths.DevServerFile"/> steht stellvertretend für die Datenbank des Servers.
/// Sobald der echte Server existiert, wird diese Klasse in <c>AppHost</c> durch ihn ersetzt.
/// </para>
/// </remarks>
public sealed class DevAuthBackend : IAuthBackend
{
    private const int Pbkdf2Iterations = 100_000;
    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAppPaths _paths;
    private readonly TimeProvider _time;
    private readonly TimeSpan _latency;
    private readonly Lock _sync = new();
    private DevDatabase? _database;

    public DevAuthBackend(IAppPaths paths)
        : this(paths, TimeProvider.System, TimeSpan.FromMilliseconds(400))
    {
    }

    /// <summary>Für Tests: eigene Uhr und keine künstliche Verzögerung.</summary>
    public DevAuthBackend(IAppPaths paths, TimeProvider time, TimeSpan latency)
    {
        _paths = paths;
        _time = time;
        _latency = latency;
    }

    public async Task<AuthResult<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        await SimulateNetworkAsync(cancellationToken).ConfigureAwait(false);

        // Ein echter Server prüft die Eingaben immer selbst noch einmal.
        if (AccountValidation.Validate(request) is { } error)
        {
            return AuthResult<AuthResponse>.Failure(AuthErrorCode.InvalidInput, error);
        }

        lock (_sync)
        {
            var db = Database;
            if (db.Users.Any(u => u.Email.Equals(request.Email, StringComparison.OrdinalIgnoreCase)))
            {
                return AuthResult<AuthResponse>.Failure(AuthErrorCode.AccountExists, "Mit dieser E-Mail-Adresse gibt es schon ein Konto.");
            }

            if (db.Users.Any(u => u.Username.Equals(request.Username, StringComparison.OrdinalIgnoreCase)))
            {
                return AuthResult<AuthResponse>.Failure(AuthErrorCode.AccountExists, "Dieser Benutzername ist schon vergeben.");
            }

            var salt = RandomNumberGenerator.GetBytes(16);
            var user = new DevUser
            {
                Id = Guid.NewGuid(),
                Username = request.Username,
                Email = request.Email,
                PasswordSalt = Convert.ToBase64String(salt),
                PasswordHash = Convert.ToBase64String(HashPassword(request.Password, salt)),
                Tier = SubscriptionTier.Free,
                CreatedAt = _time.GetUtcNow(),
            };
            db.Users.Add(user);

            return AuthResult<AuthResponse>.Success(IssueSession(db, user));
        }
    }

    public async Task<AuthResult<AuthResponse>> SignInAsync(string login, string password, CancellationToken cancellationToken = default)
    {
        await SimulateNetworkAsync(cancellationToken).ConfigureAwait(false);

        lock (_sync)
        {
            var db = Database;
            var user = db.Users.FirstOrDefault(u =>
                u.Email.Equals(login, StringComparison.OrdinalIgnoreCase)
                || u.Username.Equals(login, StringComparison.OrdinalIgnoreCase));

            // Gleiche Meldung für "Konto unbekannt" und "Passwort falsch": So verrät der Server nicht,
            // welche E-Mail-Adressen registriert sind.
            if (user is null || !VerifyPassword(user, password))
            {
                return AuthResult<AuthResponse>.Failure(AuthErrorCode.InvalidCredentials, "E-Mail/Benutzername oder Passwort ist falsch.");
            }

            return AuthResult<AuthResponse>.Success(IssueSession(db, user));
        }
    }

    public async Task<AuthResult<AuthResponse>> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        await SimulateNetworkAsync(cancellationToken).ConfigureAwait(false);

        lock (_sync)
        {
            var db = Database;
            var hash = HashToken(refreshToken);
            var stored = db.RefreshTokens.FirstOrDefault(t => t.TokenHash == hash);
            var user = stored is null ? null : db.Users.FirstOrDefault(u => u.Id == stored.UserId);

            if (stored is null || user is null || stored.ExpiresAt <= _time.GetUtcNow())
            {
                if (stored is not null)
                {
                    db.RefreshTokens.Remove(stored);
                    Save(db);
                }

                return AuthResult<AuthResponse>.Failure(AuthErrorCode.SessionExpired, "Deine Anmeldung ist abgelaufen. Bitte melde dich erneut an.");
            }

            // Token-Rotation: Das alte Refresh-Token ist ab jetzt verbraucht.
            db.RefreshTokens.Remove(stored);
            return AuthResult<AuthResponse>.Success(IssueSession(db, user));
        }
    }

    public async Task SignOutAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        await SimulateNetworkAsync(cancellationToken).ConfigureAwait(false);

        lock (_sync)
        {
            var db = Database;
            var hash = HashToken(refreshToken);
            if (db.RefreshTokens.RemoveAll(t => t.TokenHash == hash) > 0)
            {
                Save(db);
            }
        }
    }

    /// <summary>
    /// Ändert die Abo-Stufe eines Kontos. Simuliert, was später der Webhook des Zahlungsanbieters auf dem Server auslöst.
    /// </summary>
    public async Task<bool> SetTierAsync(Guid userId, SubscriptionTier tier, CancellationToken cancellationToken = default)
    {
        await SimulateNetworkAsync(cancellationToken).ConfigureAwait(false);

        lock (_sync)
        {
            var db = Database;
            var user = db.Users.FirstOrDefault(u => u.Id == userId);
            if (user is null)
            {
                return false;
            }

            user.Tier = tier;
            Save(db);
            return true;
        }
    }

    private Task SimulateNetworkAsync(CancellationToken cancellationToken) =>
        _latency > TimeSpan.Zero ? Task.Delay(_latency, cancellationToken) : Task.CompletedTask;

    private AuthResponse IssueSession(DevDatabase db, DevUser user)
    {
        var now = _time.GetUtcNow();
        var refreshToken = CreateRandomToken();

        db.RefreshTokens.RemoveAll(t => t.ExpiresAt <= now); // Aufräumen
        db.RefreshTokens.Add(new DevRefreshToken
        {
            TokenHash = HashToken(refreshToken),
            UserId = user.Id,
            ExpiresAt = now + RefreshTokenLifetime,
        });
        Save(db);

        var plan = PlanCatalog.Get(user.Tier);
        var entitlements = new Entitlements(user.Tier, plan.Features);
        var tokens = new AuthTokens(CreateRandomToken(), now + AccessTokenLifetime, refreshToken);
        var account = new UserAccount(user.Id, user.Username, user.Email, user.CreatedAt);

        return new AuthResponse(account, entitlements, tokens);
    }

    private static string CreateRandomToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static byte[] HashPassword(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);

    private static bool VerifyPassword(DevUser user, string password)
    {
        var expected = Convert.FromBase64String(user.PasswordHash);
        var actual = HashPassword(password, Convert.FromBase64String(user.PasswordSalt));

        // Vergleich in konstanter Zeit, damit man aus der Antwortzeit nichts ablesen kann.
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private DevDatabase Database => _database ??= Load();

    private DevDatabase Load()
    {
        try
        {
            if (File.Exists(_paths.DevServerFile))
            {
                return JsonSerializer.Deserialize<DevDatabase>(File.ReadAllText(_paths.DevServerFile), JsonOptions) ?? new DevDatabase();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // Entwicklungsdaten sind nicht wichtig: bei Fehlern einfach leer anfangen.
        }

        return new DevDatabase();
    }

    private void Save(DevDatabase db)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_paths.DevServerFile)!);
            File.WriteAllText(_paths.DevServerFile, JsonSerializer.Serialize(db, JsonOptions));
        }
        catch (IOException)
        {
            // Nur Entwicklungsdaten: Die Sitzung funktioniert trotzdem bis zum Neustart.
        }
    }

    private sealed class DevDatabase
    {
        public List<DevUser> Users { get; set; } = [];

        public List<DevRefreshToken> RefreshTokens { get; set; } = [];
    }

    private sealed class DevUser
    {
        public Guid Id { get; set; }

        public string Username { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public string PasswordHash { get; set; } = string.Empty;

        public string PasswordSalt { get; set; } = string.Empty;

        public SubscriptionTier Tier { get; set; }

        public DateTimeOffset CreatedAt { get; set; }
    }

    private sealed class DevRefreshToken
    {
        public string TokenHash { get; set; } = string.Empty;

        public Guid UserId { get; set; }

        public DateTimeOffset ExpiresAt { get; set; }
    }
}
