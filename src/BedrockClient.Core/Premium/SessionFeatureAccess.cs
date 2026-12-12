using BedrockClient.Core.Accounts;

namespace BedrockClient.Core.Premium;

/// <summary>
/// Leitet die freigeschalteten Funktionen aus der aktuellen Konto-Sitzung ab.
/// </summary>
public sealed class SessionFeatureAccess : IFeatureAccess
{
    private readonly IAuthService _auth;

    public SessionFeatureAccess(IAuthService auth)
    {
        _auth = auth;
        _auth.SessionChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    public SubscriptionTier Tier => Current.Tier;

    private Entitlements Current => _auth.CurrentSession?.Entitlements ?? Entitlements.None;

    public bool HasFeature(string featureKey) => Current.Has(featureKey);
}
