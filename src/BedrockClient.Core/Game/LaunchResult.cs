namespace BedrockClient.Core.Game;

/// <summary>Wie ein Startversuch ausgegangen ist.</summary>
public enum LaunchOutcome
{
    /// <summary>Minecraft läuft, ohne Mods (so gewünscht).</summary>
    Started,

    /// <summary>Minecraft läuft und das Mod-Menü ist geladen.</summary>
    StartedWithMods,

    /// <summary>Minecraft lief schon mit Mods. Nichts zu tun.</summary>
    AlreadyLoaded,

    /// <summary>Die Mod-DLL fehlt.</summary>
    ModLibraryMissing,

    /// <summary>Minecraft ist nicht installiert oder startete nicht rechtzeitig.</summary>
    GameNotStarted,

    /// <summary>Minecraft läuft, aber die Mods konnten nicht geladen werden.</summary>
    ModsFailed,

    /// <summary>Vom Benutzer abgebrochen.</summary>
    Cancelled,
}

/// <summary>Ergebnis eines Startversuchs mit einer verständlichen Meldung für die Oberfläche.</summary>
public sealed record LaunchResult(LaunchOutcome Outcome, string Message)
{
    /// <summary>true, wenn am Ende alles so läuft wie gewünscht.</summary>
    public bool IsSuccess => Outcome is LaunchOutcome.Started or LaunchOutcome.StartedWithMods or LaunchOutcome.AlreadyLoaded;
}
