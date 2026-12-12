namespace BedrockClient.Core.Game;

/// <summary>Ein laufender Minecraft-Prozess.</summary>
/// <param name="ProcessId">Windows-Prozessnummer.</param>
/// <param name="Name">Name der Programmdatei, z. B. "Minecraft.Windows".</param>
public sealed record GameProcess(int ProcessId, string Name);

/// <summary>
/// Alles, was der Launcher über den Minecraft-Prozess wissen und tun muss.
/// </summary>
/// <remarks>
/// Die echte Umsetzung (Windows) steckt im Launcher-Modul. Hier nur die Schnittstelle,
/// damit sich der Startablauf in <see cref="GameLauncher"/> ohne Windows testen lässt.
/// </remarks>
public interface IGameProcessHost
{
    /// <summary>Sucht ein bereits laufendes Minecraft. <c>null</c>, wenn keins läuft.</summary>
    GameProcess? FindRunning();

    /// <summary>Startet Minecraft (wie ein Klick im Startmenü). Wartet nicht.</summary>
    /// <exception cref="GameStartException">Minecraft ist nicht installiert oder ließ sich nicht starten.</exception>
    void StartGame();

    /// <summary>Hat der Prozess schon sein Hauptfenster? Erst dann ist das Spiel bereit für Mods.</summary>
    bool HasMainWindow(int processId);

    /// <summary>Läuft der Prozess noch?</summary>
    bool IsRunning(int processId);
}

/// <summary>Minecraft konnte nicht gestartet werden.</summary>
public sealed class GameStartException(string message, Exception? inner = null) : Exception(message, inner);
