namespace BedrockClient.Core.Premium;

/// <summary>Abo-Stufe eines Kontos.</summary>
public enum SubscriptionTier
{
    /// <summary>Kostenlos: alle Grundfunktionen.</summary>
    Free,

    /// <summary>Bezahlt: zusätzliche Funktionen.</summary>
    Premium,
}

/// <summary>
/// "Berechtigungen" eines Kontos: welche Abo-Stufe es hat und welche Funktionen damit freigeschaltet sind.
/// </summary>
/// <remarks>
/// <para>
/// Die App fragt immer nach einzelnen <b>Funktionen</b> (z. B. <see cref="FeatureKeys.AdvancedStatistics"/>),
/// nie direkt nach "ist Premium?". So kann man später Pakete umbauen (z. B. eine Funktion auch in Free
/// anbieten oder eine neue Stufe "Pro" einführen), ohne den Code der Module anzufassen.
/// </para>
/// <para>
/// Wichtig: Welche Funktionen ein Konto hat, entscheidet der <b>Server</b>. Die App zeigt das nur an.
/// Eine Sperre in der App ist Komfort, kein Schutz – echte Premium-Inhalte müssen später vom Server
/// nur an berechtigte Konten ausgeliefert werden.
/// </para>
/// </remarks>
public sealed record Entitlements(SubscriptionTier Tier, IReadOnlySet<string> Features, DateTimeOffset? PremiumUntil = null)
{
    /// <summary>Berechtigungen ohne Anmeldung bzw. für kostenlose Konten ohne Extras.</summary>
    public static Entitlements None { get; } = new(SubscriptionTier.Free, new HashSet<string>());

    public bool Has(string featureKey) => Features.Contains(featureKey);
}

/// <summary>
/// Namen aller Funktionen, die an eine Abo-Stufe gebunden sein können.
/// </summary>
/// <remarks>
/// Die Schlüssel sind Text, damit der Server sie einfach mitschicken kann.
/// Neue Premium-Funktion = hier eine Konstante ergänzen und im Modul als <c>RequiredFeature</c> angeben.
/// </remarks>
public static class FeatureKeys
{
    /// <summary>Erweiterte Statistiken (Beispiel-Modul "Statistiken").</summary>
    public const string AdvancedStatistics = "stats.advanced";

    /// <summary>Eigene Themes über die eingebauten hinaus (noch nicht umgesetzt, Platzhalter).</summary>
    public const string CustomThemes = "themes.custom";
}
