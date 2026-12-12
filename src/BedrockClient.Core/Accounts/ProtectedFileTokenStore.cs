using System.Security.Cryptography;
using System.Text;
using BedrockClient.Core.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BedrockClient.Core.Accounts;

/// <summary>
/// Speichert das Refresh-Token verschlüsselt in <see cref="IAppPaths.SessionFile"/>.
/// </summary>
/// <remarks>
/// Gespeichert wird nur das Refresh-Token – kein Passwort, kein Access-Token. Ist die Datei
/// beschädigt oder nicht entschlüsselbar, wird sie gelöscht und der Benutzer meldet sich einfach neu an.
/// </remarks>
public sealed class ProtectedFileTokenStore : ITokenStore
{
    private readonly IAppPaths _paths;
    private readonly ISecretProtector _protector;
    private readonly ILogger<ProtectedFileTokenStore> _logger;

    public ProtectedFileTokenStore(IAppPaths paths, ISecretProtector protector, ILogger<ProtectedFileTokenStore>? logger = null)
    {
        _paths = paths;
        _protector = protector;
        _logger = logger ?? NullLogger<ProtectedFileTokenStore>.Instance;
    }

    public string? LoadRefreshToken()
    {
        var file = _paths.SessionFile;
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            var plain = _protector.Unprotect(File.ReadAllBytes(file));
            var token = Encoding.UTF8.GetString(plain);
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Gespeicherte Anmeldung ist nicht lesbar und wird verworfen.");
            Clear();
            return null;
        }
    }

    public void SaveRefreshToken(string refreshToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_paths.SessionFile)!);
            var tempFile = _paths.SessionFile + ".tmp";
            File.WriteAllBytes(tempFile, _protector.Protect(Encoding.UTF8.GetBytes(refreshToken)));
            File.Move(tempFile, _paths.SessionFile, overwrite: true);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            // Nicht schlimm: Der Benutzer muss sich beim nächsten Start dann nur neu anmelden.
            _logger.LogError(ex, "Anmeldung konnte nicht gespeichert werden.");
        }
    }

    public void Clear()
    {
        try
        {
            File.Delete(_paths.SessionFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Gespeicherte Anmeldung konnte nicht gelöscht werden.");
        }
    }
}
