using BedrockClient.Core.Localization;

namespace BedrockClient.Core.Premium;

/// <summary>Beschreibung eines Abo-Pakets für die Anzeige in der App.</summary>
/// <param name="Tier">Die Abo-Stufe.</param>
/// <param name="DisplayName">Name des Pakets.</param>
/// <param name="PriceText">Preis als Text. Echte Preise kommen später vom Zahlungsanbieter.</param>
/// <param name="Highlights">Kurze Liste der Vorteile.</param>
/// <param name="Features">Freigeschaltete Funktionen (siehe <see cref="FeatureKeys"/>).</param>
public sealed record PlanInfo(
    SubscriptionTier Tier,
    string DisplayName,
    string PriceText,
    IReadOnlyList<string> Highlights,
    IReadOnlySet<string> Features);

/// <summary>
/// Welche Pakete es gibt und was sie enthalten.
/// </summary>
/// <remarks>
/// Solange es keinen echten Server gibt, steht die Zuordnung "Stufe → Funktionen" hier.
/// Der Entwicklungs-Server nutzt sie, um <see cref="Entitlements"/> auszustellen.
/// Später liefert der echte Server diese Liste, und diese Klasse dient nur noch als Anzeige-Vorlage.
/// Die Texte werden bei jedem Zugriff in der aktuellen Sprache erzeugt (siehe <see cref="Loc"/>).
/// </remarks>
public static class PlanCatalog
{
    private static readonly IReadOnlySet<string> FreeFeatures = new HashSet<string>();

    private static readonly IReadOnlySet<string> PremiumFeatures =
        new HashSet<string> { FeatureKeys.AdvancedStatistics, FeatureKeys.CustomThemes };

    public static PlanInfo Free => new(
        SubscriptionTier.Free,
        "Free",
        Loc.Get("Plan.Free.Price"),
        [Loc.Get("Plan.Free.Highlight1"), Loc.Get("Plan.Free.Highlight2"), Loc.Get("Plan.Free.Highlight3")],
        FreeFeatures);

    public static PlanInfo Premium => new(
        SubscriptionTier.Premium,
        "Premium",
        Loc.Get("Plan.Premium.Price"),
        [
            Loc.Get("Plan.Premium.Highlight1"),
            Loc.Get("Plan.Premium.Highlight2"),
            Loc.Get("Plan.Premium.Highlight3"),
            Loc.Get("Plan.Premium.Highlight4"),
        ],
        PremiumFeatures);

    public static IReadOnlyList<PlanInfo> All => [Free, Premium];


    public static PlanInfo Get(SubscriptionTier tier) => All.First(p => p.Tier == tier);
}
