using System.Security.Cryptography;
using System.Text;
using BedrockClient.Core.Accounts;

namespace BedrockClient.App.Security;

/// <summary>
/// Verschlüsselt Geheimnisse mit der Windows Data Protection API (DPAPI).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="DataProtectionScope.CurrentUser"/>: Nur der aktuell angemeldete Windows-Benutzer auf diesem
/// PC kann die Daten wieder entschlüsseln. Den Schlüssel verwaltet Windows selbst – die App muss
/// keinen eigenen Schlüssel irgendwo ablegen.
/// </para>
/// <para>
/// Die zusätzliche "Entropy" sorgt dafür, dass andere Programme desselben Benutzers die Datei nicht
/// einfach mit einem Standardaufruf entschlüsseln können.
/// </para>
/// </remarks>
internal sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BedrockClient.Session.v1");

    public byte[] Protect(byte[] plain) =>
        ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] protectedData) =>
        ProtectedData.Unprotect(protectedData, Entropy, DataProtectionScope.CurrentUser);
}
