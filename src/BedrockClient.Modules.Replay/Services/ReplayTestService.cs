using System.Diagnostics;
using System.IO;
using System.Text;
using BedrockClient.Core.Hosting;
using BedrockClient.Replay;
using BedrockClient.Replay.Capture;
using BedrockClient.Replay.Playback;

namespace BedrockClient.Modules.Replay.Services;

/// <summary>Ergebnis beim Laden einer Aufnahme.</summary>
/// <param name="Script">Das Drehbuch zum Abspielen.</param>
/// <param name="Summary">Kurzbeschreibung für die Oberfläche.</param>
public sealed record LoadedCapture(ReplayScript Script, string Summary);

/// <summary>
/// Replay-Test 2: lädt eine Roh-Aufnahme, startet den <see cref="ReplayServer"/> und schreibt ein Protokoll.
/// </summary>
/// <remarks>
/// Lebt als Singleton, damit der Server weiterläuft, wenn man die Seite wechselt.
/// Das Protokoll landet zusätzlich in <c>%AppData%\BedrockClient\replay-test\replay-server.log</c>,
/// damit man es bei Problemen einfach weitergeben kann.
/// </remarks>
public sealed class ReplayTestService : IDisposable
{
    private const int MaxLogLines = 300;

    private readonly IAppPaths _paths;
    private readonly object _lock = new();
    private readonly LinkedList<string> _log = new();
    private readonly Stopwatch _sinceStart = new();
    private ReplayServer? _server;
    private NetherNetBridge? _bridge;
    private StreamWriter? _logFile;

    public ReplayTestService(IAppPaths paths)
    {
        _paths = paths;
    }

    /// <summary>Ordner der Test-Dateien (dieselben wie bei der Paket-Diagnose im Spiel).</summary>
    public string TestFolder => Path.Combine(_paths.DataDirectory, "replay-test");

    /// <summary>Standard-Aufnahme: die Roh-Datei der Paket-Diagnose (Replay-Test 1).</summary>
    public string DefaultCapturePath => Path.Combine(TestFolder, "packets-raw.bin");

    public string LogFilePath => Path.Combine(TestFolder, "replay-server.log");

    /// <summary>Läuft gerade ein Server?</summary>
    public bool IsRunning => _server is not null;

    /// <summary>Link zum Verbinden (nur gültig, solange der Server läuft).</summary>
    public string? ConnectUri => _server?.ConnectUri;

    public int? Port => _server?.Port;

    /// <summary>Neue Protokollzeile (aus beliebigem Thread!).</summary>
    public event Action? LogChanged;

    /// <summary>Liest und prüft eine Aufnahme. Startet noch nichts.</summary>
    /// <exception cref="InvalidDataException">Datei ungültig oder nicht abspielbar (Meldung ist für Benutzer gedacht).</exception>
    /// <exception cref="IOException">Datei nicht lesbar.</exception>
    public static LoadedCapture Load(string path)
    {
        var capture = RawCapture.Load(path);
        var script = ReplayScript.FromCapture(capture);
        var megabytes = new FileInfo(path).Length / (1024.0 * 1024.0);
        var summary = $"{script.Entries.Count:N0} Pakete, {script.Duration.TotalSeconds:0} s, {megabytes:0.0} MB" +
                      (capture.ProtocolVersion is { } protocol ? $", Protokoll {protocol}" : string.Empty) +
                      (capture.WasTruncated ? " (letztes Paket abgeschnitten)" : string.Empty);
        return new LoadedCapture(script, summary);
    }

    /// <summary>Startet den Server mit einer geladenen Aufnahme. Ein laufender Server wird vorher beendet.</summary>
    public void Start(LoadedCapture capture, string sourcePath)
    {
        Stop();
        lock (_lock)
        {
            _log.Clear();
        }
        Directory.CreateDirectory(TestFolder);
        lock (_lock)
        {
            _logFile = new StreamWriter(LogFilePath, append: false, Encoding.UTF8) { AutoFlush = true };
        }
        _sinceStart.Restart();
        AddLog($"Kairo Client {typeof(ReplayTestService).Assembly.GetName().Version} – Replay-Test 2, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        AddLog($"Aufnahme: {Path.GetFileName(sourcePath)} ({capture.Summary})");

        var server = new ReplayServer(capture.Script);
        server.Log += AddLog;
        server.Start();
        _server = server;
        StartBridge(server.Port);
        AddLog($"Verbinden mit: {server.ConnectUri}");
    }

    /// <summary>Öffnet den minecraft://connect-Link. Minecraft verbindet sich dann mit dem Replay-Server.</summary>
    public void OpenInMinecraft()
    {
        if (ConnectUri is not { } uri)
        {
            return;
        }
        AddLog("Öffne Minecraft mit dem Verbindungs-Link …");
        using var _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }

    public void Stop()
    {
        var server = _server;
        if (server is null)
        {
            return;
        }
        _server = null;
        _bridge?.Dispose();
        _bridge = null;
        server.Stop();
        server.Log -= AddLog;
        AddLog("Replay-Server beendet.");
        lock (_lock)
        {
            _logFile?.Dispose();
            _logFile = null;
        }
    }

    /// <summary>
    /// Startet die NetherNet-Brücke auf demselben Port (TCP). Ohne sie kann sich Minecraft ab 1.26.60
    /// nicht verbinden; ältere Versionen sprechen den Replay-Server direkt per RakNet an.
    /// </summary>
    private void StartBridge(int port)
    {
        if (NetherNetBridge.Find() is not { } executable)
        {
            AddLog($"WARNUNG: NetherNet-Brücke fehlt ({NetherNetBridge.ExpectedPath}). Minecraft ab 1.26.60 kann sich so nicht verbinden.");
            return;
        }
        try
        {
            _bridge = NetherNetBridge.Start(executable, port, Path.Combine(TestFolder, "nethernet-identity.pem"), AddLog);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AddLog($"NetherNet-Brücke ließ sich nicht starten: {ex.Message}");
        }
    }

    public ReplayServerStatus? GetStatus() => _server?.GetStatus();

    // ------------------------------------------------------------------ Bedienung (Schritt 4)

    /// <summary>Pausiert die Wiedergabe oder setzt sie fort.</summary>
    public void SetPaused(bool paused) => _server?.SetPaused(paused);

    /// <summary>Setzt die Geschwindigkeit (1 = normal).</summary>
    public void SetSpeed(double speed) => _server?.SetSpeed(speed);

    /// <summary>Springt um <paramref name="delta"/> vor oder zurück.</summary>
    public void SeekBy(TimeSpan delta) => _server?.SeekBy(delta);

    /// <summary>Springt zu einer Stelle (Zeit ab Beginn der Aufnahme).</summary>
    public void Seek(TimeSpan target) => _server?.Seek(target);

    /// <summary>Die letzten Protokollzeilen, älteste zuerst.</summary>
    public string GetLogText()
    {
        lock (_lock)
        {
            return string.Join(Environment.NewLine, _log);
        }
    }

    public void Dispose() => Stop();

    private void AddLog(string message)
    {
        var line = $"[{_sinceStart.Elapsed.TotalSeconds,7:0.00}] {message}";
        lock (_lock)
        {
            _log.AddLast(line);
            while (_log.Count > MaxLogLines)
            {
                _log.RemoveFirst();
            }
            try
            {
                _logFile?.WriteLine(line);
            }
            catch (IOException)
            {
                // Protokolldatei ist nur eine Hilfe; Fehler beim Schreiben ignorieren.
            }
        }
        LogChanged?.Invoke();
    }
}
