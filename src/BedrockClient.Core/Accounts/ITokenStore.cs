namespace BedrockClient.Core.Accounts;

/// <summary>Merkt sich das Refresh-Token für "Angemeldet bleiben".</summary>
public interface ITokenStore
{
    /// <summary>Liest das gespeicherte Token, oder <c>null</c>, wenn keins da (oder es unlesbar) ist.</summary>
    string? LoadRefreshToken();

    void SaveRefreshToken(string refreshToken);

    void Clear();
}

/// <summary>
/// Ver- und Entschlüsselt kleine Geheimnisse (z. B. Tokens) für den aktuellen Windows-Benutzer.
/// </summary>
/// <remarks>
/// Die Windows-Umsetzung nutzt DPAPI: Windows verschlüsselt mit einem Schlüssel, der an das
/// Benutzerkonto gebunden ist. Kopiert jemand die Datei auf einen anderen PC oder liest sie unter
/// einem anderen Benutzer, kann er sie nicht entschlüsseln. Die Schnittstelle steht hier im Core,
/// damit Tests eine einfache Ersatz-Umsetzung verwenden können.
/// </remarks>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);

    /// <exception cref="System.Security.Cryptography.CryptographicException">Wenn die Daten nicht entschlüsselt werden können.</exception>
    byte[] Unprotect(byte[] protectedData);
}
