using BedrockClient.Core.Localization;
using BedrockClient.Core.Premium;

namespace BedrockClient.Core.Accounts.Development;

/// <summary>
/// Demo-"Kauf" für die Entwicklung: schaltet die gewünschte Abo-Stufe sofort und kostenlos frei.
/// </summary>
/// <remarks>
/// Damit lässt sich testen, wie die App auf Premium reagiert (gesperrte Module werden frei usw.).
/// Später ersetzt eine Umsetzung mit echtem Zahlungsanbieter diese Klasse (siehe <see cref="IPurchaseService"/>).
/// </remarks>
public sealed class DevPurchaseService : IPurchaseService
{
    private readonly IAuthService _auth;
    private readonly DevAuthBackend _backend;

    public DevPurchaseService(IAuthService auth, DevAuthBackend backend)
    {
        _auth = auth;
        _backend = backend;
    }

    public bool IsDemo => true;

    public async Task<PurchaseResult> ChangePlanAsync(SubscriptionTier tier, CancellationToken cancellationToken = default)
    {
        var session = _auth.CurrentSession;
        if (session is null)
        {
            return new PurchaseResult(false, Loc.Get("Purchase.SignInFirst"));
        }

        if (session.Entitlements.Tier == tier)
        {
            return new PurchaseResult(true, Loc.Get("Purchase.AlreadyActive"));
        }

        if (!await _backend.SetTierAsync(session.Account.Id, tier, cancellationToken))
        {
            return new PurchaseResult(false, Loc.Get("Purchase.AccountNotFound"));
        }

        // Wie später nach einem echten Kauf: Sitzung neu laden, um die neuen Berechtigungen zu bekommen.
        var refreshed = await _auth.RefreshSessionAsync(cancellationToken);
        return refreshed.Succeeded
            ? new PurchaseResult(true, Loc.Format("Purchase.Activated", PlanCatalog.Get(tier).DisplayName))
            : new PurchaseResult(false, refreshed.Message ?? Loc.Get("Purchase.EntitlementsFailed")
);
    }
}
