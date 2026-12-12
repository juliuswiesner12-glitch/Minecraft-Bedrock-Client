namespace BedrockClient.Core.Premium;

/// <summary>Ergebnis eines Kauf- bzw. Abo-Vorgangs.</summary>
/// <param name="Succeeded">Ob der Vorgang abgeschlossen wurde.</param>
/// <param name="Message">Hinweis für den Benutzer.</param>
public sealed record PurchaseResult(bool Succeeded, string Message);

/// <summary>
/// Startet Käufe und Abo-Änderungen.
/// </summary>
/// <remarks>
/// <para>
/// Die App wickelt Zahlungen <b>nie selbst</b> ab und sieht nie Kartendaten. Der spätere echte Ablauf:
/// </para>
/// <list type="number">
///   <item>Die App fragt den eigenen Server nach einem Bezahl-Link (Checkout) für das Paket.</item>
///   <item>Die App öffnet den Link im Browser. Der Zahlungsanbieter kümmert sich um die Zahlung.</item>
///   <item>Der Zahlungsanbieter meldet dem Server per Webhook "bezahlt". Der Server schaltet Premium frei.</item>
///   <item>Die App lädt danach die Sitzung neu und sieht die neuen Berechtigungen.</item>
/// </list>
/// <para>Bis dahin gibt es eine Entwicklungs-Version, die Premium sofort "schenkt".</para>
/// </remarks>
public interface IPurchaseService
{
    /// <summary>Ob echte Zahlungen stattfinden. <c>false</c> = Demo-Modus.</summary>
    bool IsDemo { get; }

    /// <summary>Wechselt das angemeldete Konto auf die gewünschte Abo-Stufe.</summary>
    Task<PurchaseResult> ChangePlanAsync(SubscriptionTier tier, CancellationToken cancellationToken = default);
}
