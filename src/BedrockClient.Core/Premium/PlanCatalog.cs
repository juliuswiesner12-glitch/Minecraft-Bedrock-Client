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
/// </remarks>
public static class PlanCatalog
{
    public static PlanInfo Free { get; } = new(
        SubscriptionTier.Free,
        "Free",
        "Kostenlos",
        ["Dashboard und Einstellungen", "Alle Themes und Akzentfarben", "Spätere Grundfunktionen"],
        new HashSet<string>());

    public static PlanInfo Premium { get; } = new(
        SubscriptionTier.Premium,
        "Premium",
        "Preis folgt",
        ["Alles aus Free", "Erweiterte Statistiken", "Eigene Themes (geplant)", "Unterstützt die Entwicklung"],
        new HashSet<string> { FeatureKeys.AdvancedStatistics, FeatureKeys.CustomThemes });

    public static IReadOnlyList<PlanInfo> All { get; } = [Free, Premium];

    public static PlanInfo Get(SubscriptionTier tier) => All.First(p => p.Tier == tier);
}
