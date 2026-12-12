using System.Security.Cryptography;
using BedrockClient.Core.Accounts;
using BedrockClient.Core.Premium;

namespace BedrockClient.Core.Tests.TestDoubles;

/// <summary>Einfache, NICHT sichere Ersatz-"Verschlüsselung" für Tests (DPAPI gibt es nur unter Windows).</summary>
internal sealed class FakeSecretProtector : ISecretProtector
{
    private const byte Key = 0x5A;

    public byte[] Protect(byte[] plain) => [0x01, .. plain.Select(b => (byte)(b ^ Key))];

    public byte[] Unprotect(byte[] protectedData)
    {
        if (protectedData.Length == 0 || protectedData[0] != 0x01)
        {
            throw new CryptographicException("Ungültige Daten.");
        }

        return protectedData.Skip(1).Select(b => (byte)(b ^ Key)).ToArray();
    }
}

/// <summary>Token-Speicher im Arbeitsspeicher.</summary>
internal sealed class InMemoryTokenStore : ITokenStore
{
    public string? Token { get; set; }

    public string? LoadRefreshToken() => Token;

    public void SaveRefreshToken(string refreshToken) => Token = refreshToken;

    public void Clear() => Token = null;
}

/// <summary>Uhr, die man im Test von Hand vorstellen kann.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>Freischaltungen, die der Test direkt setzt.</summary>
internal sealed class FakeFeatureAccess : IFeatureAccess
{
    private readonly HashSet<string> _features = [];

    public SubscriptionTier Tier => _features.Count > 0 ? SubscriptionTier.Premium : SubscriptionTier.Free;

    public event EventHandler? Changed;

    public bool HasFeature(string featureKey) => _features.Contains(featureKey);

    public void Grant(string featureKey)
    {
        _features.Add(featureKey);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Revoke(string featureKey)
    {
        _features.Remove(featureKey);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
