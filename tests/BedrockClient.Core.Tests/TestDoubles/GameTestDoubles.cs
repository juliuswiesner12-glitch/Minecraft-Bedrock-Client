using BedrockClient.Core.Game;

namespace BedrockClient.Core.Tests.TestDoubles;

/// <summary>Simuliertes Minecraft: startet nach einer einstellbaren Anzahl von Nachfragen.</summary>
internal sealed class FakeGameProcessHost : IGameProcessHost
{
    private int _findCalls;
    private int _windowCalls;

    public bool Running { get; set; }

    public bool Installed { get; set; } = true;

    /// <summary>Nach wie vielen FindRunning-Aufrufen der Prozess nach dem Start auftaucht.</summary>
    public int ProcessAppearsAfter { get; set; } = 1;

    /// <summary>Nach wie vielen Nachfragen das Fenster da ist. -1 = nie.</summary>
    public int WindowAppearsAfter { get; set; } = 1;

    public int StartCalls { get; private set; }

    public GameProcess? FindRunning()
    {
        if (!Running && StartCalls > 0 && ++_findCalls >= ProcessAppearsAfter)
            Running = true;
        return Running ? new GameProcess(42, "Minecraft.Windows") : null;
    }

    public void StartGame()
    {
        if (!Installed)
            throw new GameStartException("Minecraft ist nicht installiert.");
        StartCalls++;
    }

    public bool HasMainWindow(int processId) => WindowAppearsAfter >= 0 && ++_windowCalls >= WindowAppearsAfter;

    public bool IsRunning(int processId) => Running;
}

internal sealed class FakeModInjector : IModInjector
{
    public bool AlreadyLoaded { get; set; }

    public string? FailWith { get; set; }

    public List<(int Pid, string Path)> Injected { get; } = [];

    public bool IsLoaded(int processId, string dllPath) => AlreadyLoaded;

    public void Inject(int processId, string dllPath)
    {
        if (FailWith is not null)
            throw new ModInjectionException(FailWith);
        Injected.Add((processId, dllPath));
    }
}

internal sealed class FakeModLibraryLocator(string? path) : IModLibraryLocator
{
    public string ExpectedPath => @"C:\App\mods\BedrockClient.Mods.dll";

    public string? Find() => path;
}
