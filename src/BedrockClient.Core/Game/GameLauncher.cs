using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BedrockClient.Core.Game;

/// <summary>Zeitvorgaben für den Start. In Tests werden sie verkürzt.</summary>
public sealed record GameLaunchTimings
{
    /// <summary>Wie lange wir höchstens warten, bis der Minecraft-Prozess auftaucht.</summary>
    public TimeSpan ProcessTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Wie lange wir höchstens auf das Spielfenster warten.</summary>
    public TimeSpan WindowTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>Kurze Pause nach dem Erscheinen des Fensters, damit das Spiel fertig hochfährt.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Wie oft wir nachsehen.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);
}

/// <summary>Startet Minecraft und lädt auf Wunsch das Mod-Menü.</summary>
public interface IGameLauncher
{
    /// <summary>Startet Minecraft (oder nimmt ein laufendes) und lädt bei <paramref name="withMods"/> die Mod-DLL.</summary>
    /// <param name="withMods">Mod-Menü mitladen?</param>
    /// <param name="progress">Bekommt kurze Statusmeldungen für die Oberfläche.</param>
    /// <param name="cancellationToken">Bricht das Warten ab.</param>
    Task<LaunchResult> LaunchAsync(bool withMods, IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Der Startablauf, unabhängig von Windows-Details.
/// </summary>
/// <remarks>
/// Ablauf:
/// <list type="number">
///   <item>Mod-DLL vorhanden? (nur mit Mods)</item>
///   <item>Läuft Minecraft schon? Sonst starten und warten, bis der Prozess da ist.</item>
///   <item>Warten, bis das Spielfenster erscheint.</item>
///   <item>DLL laden – außer sie ist schon geladen.</item>
/// </list>
/// </remarks>
public sealed class GameLauncher : IGameLauncher
{
    private readonly IGameProcessHost _host;
    private readonly IModInjector _injector;
    private readonly IModLibraryLocator _locator;
    private readonly GameLaunchTimings _timings;
    private readonly ILogger<GameLauncher> _logger;

    public GameLauncher(
        IGameProcessHost host,
        IModInjector injector,
        IModLibraryLocator locator,
        GameLaunchTimings? timings = null,
        ILogger<GameLauncher>? logger = null)
    {
        _host = host;
        _injector = injector;
        _locator = locator;
        _timings = timings ?? new GameLaunchTimings();
        _logger = logger ?? NullLogger<GameLauncher>.Instance;
    }

    public async Task<LaunchResult> LaunchAsync(bool withMods, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await LaunchCoreAsync(withMods, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new LaunchResult(LaunchOutcome.Cancelled, "Start abgebrochen.");
        }
    }

    private async Task<LaunchResult> LaunchCoreAsync(bool withMods, IProgress<string>? progress, CancellationToken ct)
    {
        // 1) Ohne DLL brauchen wir gar nicht erst anzufangen.
        string? dllPath = null;
        if (withMods)
        {
            dllPath = _locator.Find();
            if (dllPath is null)
            {
                return new LaunchResult(
                    LaunchOutcome.ModLibraryMissing,
                    $"Die Mod-Datei fehlt. Erwartet unter: {_locator.ExpectedPath}. Bitte zuerst die DLL bauen (siehe README).");
            }
        }

        // 2) Minecraft finden oder starten.
        var game = _host.FindRunning();
        if (game is null)
        {
            progress?.Report("Minecraft wird gestartet …");
            try
            {
                _host.StartGame();
            }
            catch (GameStartException ex)
            {
                _logger.LogWarning(ex, "Minecraft-Start fehlgeschlagen");
                return new LaunchResult(LaunchOutcome.GameNotStarted, ex.Message);
            }

            game = await WaitForProcessAsync(ct).ConfigureAwait(false);
            if (game is null)
            {
                return new LaunchResult(
                    LaunchOutcome.GameNotStarted,
                    "Minecraft ist nicht rechtzeitig gestartet. Ist die Bedrock Edition installiert?");
            }
        }
        else
        {
            progress?.Report("Minecraft läuft bereits.");
        }

        _logger.LogInformation("Minecraft gefunden: {Name} (PID {Pid})", game.Name, game.ProcessId);

        if (!withMods)
            return new LaunchResult(LaunchOutcome.Started, "Minecraft läuft.");

        // 3) Auf das Fenster warten.
        progress?.Report("Warte auf das Spielfenster …");
        var pid = game.ProcessId;
        if (!await PollUntilAsync(() => _host.HasMainWindow(pid), _timings.WindowTimeout, ct).ConfigureAwait(false))
        {
            return _host.IsRunning(pid)
                ? new LaunchResult(LaunchOutcome.ModsFailed, "Das Spielfenster ist nicht erschienen. Mods wurden nicht geladen.")
                : new LaunchResult(LaunchOutcome.GameNotStarted, "Minecraft wurde beendet, bevor die Mods geladen werden konnten.");
        }

        // 4) DLL laden.
        if (_injector.IsLoaded(pid, dllPath!))
            return new LaunchResult(LaunchOutcome.AlreadyLoaded, "Das Mod-Menü ist bereits geladen. Im Spiel mit K öffnen.");

        await Task.Delay(_timings.SettleDelay, ct).ConfigureAwait(false);
        progress?.Report("Mod-Menü wird geladen …");

        try
        {
            _injector.Inject(pid, dllPath!);
        }
        catch (ModInjectionException ex)
        {
            _logger.LogWarning(ex, "Mod-DLL konnte nicht geladen werden");
            return new LaunchResult(LaunchOutcome.ModsFailed, $"Minecraft läuft, aber das Mod-Menü konnte nicht geladen werden: {ex.Message}");
        }

        return new LaunchResult(LaunchOutcome.StartedWithMods, "Minecraft läuft mit Mod-Menü. Im Spiel mit K öffnen.");
    }

    private async Task<GameProcess?> WaitForProcessAsync(CancellationToken ct)
    {
        GameProcess? found = null;
        await PollUntilAsync(() => (found = _host.FindRunning()) is not null, _timings.ProcessTimeout, ct).ConfigureAwait(false);
        return found;
    }

    /// <summary>Fragt regelmäßig nach, bis die Bedingung erfüllt ist (true) oder die Zeit abläuft (false).</summary>
    private async Task<bool> PollUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(_timings.PollInterval, ct).ConfigureAwait(false);
        }

        return true;
    }
}
