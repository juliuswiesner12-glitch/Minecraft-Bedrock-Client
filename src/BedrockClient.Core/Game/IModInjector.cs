namespace BedrockClient.Core.Game;

/// <summary>Lädt die Mod-DLL in den Minecraft-Prozess.</summary>
public interface IModInjector
{
    /// <summary>Ist die DLL in diesem Prozess schon geladen?</summary>
    bool IsLoaded(int processId, string dllPath);

    /// <summary>Lädt die DLL in den Prozess.</summary>
    /// <exception cref="ModInjectionException">Das Laden ist fehlgeschlagen.</exception>
    void Inject(int processId, string dllPath);
}

/// <summary>Findet die Mod-DLL auf der Festplatte.</summary>
public interface IModLibraryLocator
{
    /// <summary>Vollständiger Pfad zur DLL oder <c>null</c>, wenn sie fehlt (z. B. noch nicht gebaut).</summary>
    string? Find();

    /// <summary>Wo die DLL erwartet wird. Für Hinweise in der Oberfläche.</summary>
    string ExpectedPath { get; }
}

/// <summary>Die Mod-DLL konnte nicht geladen werden.</summary>
public sealed class ModInjectionException(string message, Exception? inner = null) : Exception(message, inner);
