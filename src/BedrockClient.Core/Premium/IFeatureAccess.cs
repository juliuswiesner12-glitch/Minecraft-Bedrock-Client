namespace BedrockClient.Core.Premium;

/// <summary>
/// Beantwortet die Frage "Darf der aktuelle Benutzer Funktion X nutzen?".
/// </summary>
/// <remarks>
/// Module und Navigation hängen nur von dieser kleinen Schnittstelle ab, nicht vom ganzen Konto-System.
/// </remarks>
public interface IFeatureAccess
{
    /// <summary>Aktuelle Abo-Stufe (ohne Anmeldung: <see cref="SubscriptionTier.Free"/>).</summary>
    SubscriptionTier Tier { get; }

    /// <summary>Ob die Funktion freigeschaltet ist.</summary>
    bool HasFeature(string featureKey);

    /// <summary>Wird ausgelöst, wenn sich die Berechtigungen ändern (Anmelden, Abmelden, Kauf).</summary>
    event EventHandler? Changed;
}
