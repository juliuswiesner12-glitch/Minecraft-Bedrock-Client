using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using BedrockClient.Replay;
using BedrockClient.Replay.Capture;
using BedrockClient.Replay.Playback;

namespace BedrockClient.ReplayHost;

/// <summary>
/// Startpunkt von <c>KairoReplayHost.exe</c>.
/// </summary>
/// <remarks>
/// <para>Aufruf (durch die Mod im Spiel):
/// <c>KairoReplayHost.exe --capture &lt;Datei&gt; --pipe &lt;Name&gt; [--parent-pid &lt;PID&gt;] [--no-open]</c></para>
/// <para>
/// Ablauf: Pipe öffnen → Aufnahme laden → Server und Brücke starten → Minecraft per minecraft://connect-Link
/// verbinden → Befehle der Mod beantworten. Das Programm beendet sich, wenn die Mod die Pipe schließt, der Befehl
/// <c>leave</c> kam, oder Minecraft (<c>--parent-pid</c>) beendet ist. So bleibt nie ein Prozess übrig.
/// </para>
/// </remarks>
internal static class Program
{
    /// <summary>So lange wartet das Programm höchstens darauf, dass sich die Mod mit der Pipe verbindet.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    private static readonly object LogLock = new();
    private static StreamWriter? _logFile;
    private static readonly Stopwatch SinceStart = Stopwatch.StartNew();

    public static int Main(string[] args)
    {
        var options = HostOptions.Parse(args);
        if (options is null)
        {
            Console.Error.WriteLine("Aufruf: KairoReplayHost --capture <Datei> --pipe <Name> [--parent-pid <PID>] [--no-open]");
            return 2;
        }
        OpenLog(options.LogPath);
        Log($"KairoReplayHost {typeof(Program).Assembly.GetName().Version}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Log($"Aufnahme: {Path.GetFileName(options.CapturePath)}");
        try
        {
            return new Host(options).Run();
        }
        catch (Exception ex)
        {
            Log($"Unerwarteter Fehler: {ex}");
            return 1;
        }
        finally
        {
            Log("Beendet.");
            lock (LogLock)
            {
                _logFile?.Dispose();
            }
        }
    }

    private static void OpenLog(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _logFile = new StreamWriter(path, append: false, Encoding.UTF8) { AutoFlush = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ohne Protokoll geht es auch.
        }
    }

    internal static void Log(string message)
    {
        var line = $"[{SinceStart.Elapsed.TotalSeconds,7:0.00}] {message}";
        lock (LogLock)
        {
            try
            {
                _logFile?.WriteLine(line);
            }
            catch (IOException)
            {
            }
        }
        Console.WriteLine(line);
    }

    /// <summary>Ein Replay von Anfang bis Ende.</summary>
    private sealed class Host(HostOptions options)
    {
        private volatile ReplayServer? _server;
        private volatile string _state = "loading";
        private volatile string _message = string.Empty;
        private NetherNetBridge? _bridge;

        public int Run()
        {
            using var pipe = new NamedPipeServerStream(options.PipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            using var stop = new CancellationTokenSource();
            WatchParent(stop);

            // Laden läuft parallel, damit die Mod schon "loading" abfragen kann.
            var loading = Task.Run(StartReplay);

            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(ConnectTimeout);
                pipe.WaitForConnectionAsync(timeout.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                Log("Die Mod hat sich nicht gemeldet. Ende.");
                Shutdown(loading);
                return 3;
            }
            Log("Mod verbunden.");

            using (var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, leaveOpen: true))
            using (var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true, NewLine = "\n" })
            {
                while (!stop.IsCancellationRequested)
                {
                    string? line;
                    try
                    {
                        line = reader.ReadLineAsync(stop.Token).AsTask().GetAwaiter().GetResult();
                    }
                    catch (Exception ex) when (ex is OperationCanceledException or IOException)
                    {
                        Log($"Verbindung zur Mod beendet ({ex.GetType().Name}).");
                        break;
                    }
                    if (line is null)
                    {
                        Log("Die Mod hat die Verbindung geschlossen.");
                        break;
                    }
                    var answer = Answer(line);
                    try
                    {
                        writer.WriteLine(answer);
                    }
                    catch (IOException)
                    {
                        break;
                    }
                    if (line.Trim().Equals("leave", StringComparison.OrdinalIgnoreCase))
                    {
                        Log("Die Mod beendet das Replay.");
                        Thread.Sleep(500); // Disconnect-Paket rausgehen lassen
                        break;
                    }
                }
            }
            Shutdown(loading);
            return 0;
        }

        private void StartReplay()
        {
            try
            {
                var capture = RawCapture.Load(options.CapturePath);
                var script = ReplayScript.FromCapture(capture);
                Log($"{script.Entries.Count:N0} Pakete, {script.Duration.TotalSeconds:0} s" +
                    (capture.ProtocolVersion is { } protocol ? $", Protokoll {protocol}" : string.Empty));

                var server = new ReplayServer(script);
                server.Log += Log;
                server.Start();
                _server = server;
                StartBridge(server.Port);
                _state = "ready";
                if (!options.NoOpen)
                {
                    OpenInMinecraft();
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException
                                           or System.Net.Sockets.SocketException or System.ComponentModel.Win32Exception)
            {
                _message = ex is FileNotFoundException ? "Aufnahme nicht gefunden." : ex.Message;
                _state = "error";
                Log($"Fehler: {_message}");
            }
        }

        /// <summary>
        /// Öffnet den minecraft://connect-Link.
        /// </summary>
        /// <remarks>
        /// Über explorer.exe statt direkt: Dieses Programm wurde aus Minecraft heraus gestartet und hängt in dessen
        /// Job-Objekt. Direkt geöffnet, würde auch der Link-Empfänger von Minecraft darin landen, und der kommt
        /// dann nicht beim laufenden Spiel an (bei Frank getestet: nichts passiert). explorer.exe reicht den Link an
        /// die laufende Windows-Oberfläche weiter, die ihn außerhalb des Jobs öffnet, wie ein Klick im Browser.
        /// </remarks>
        private void OpenInMinecraft()
        {
            if (_server is not { } server)
            {
                return;
            }
            Log($"Verbinde Minecraft: {server.ConnectUri}");
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
                    {
                        UseShellExecute = false,
                    };
                    info.ArgumentList.Add(server.ConnectUri);
                    using var _ = Process.Start(info);
                }
                else
                {
                    using var _ = Process.Start(new ProcessStartInfo(server.ConnectUri) { UseShellExecute = true });
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log($"Link ließ sich nicht öffnen: {ex.Message}");
            }
        }

        /// <summary>Befehl der Mod beantworten. "connect" öffnet den Link erneut, alles andere: <see cref="ReplayControl"/>.</summary>
        private string Answer(string line)
        {
            if (line.Trim().Equals("connect", StringComparison.OrdinalIgnoreCase))
            {
                if (_server is null)
                {
                    return "error Replay ist noch nicht bereit";
                }
                OpenInMinecraft();
                return "ok";
            }
            return ReplayControl.Handle(_server, line, _state, _message);
        }

        private void StartBridge(int port)
        {
            if (NetherNetBridge.Find() is not { } executable)
            {
                Log($"WARNUNG: NetherNet-Brücke fehlt ({NetherNetBridge.ExpectedPath}).");
                return;
            }
            try
            {
                _bridge = NetherNetBridge.Start(executable, port, options.KeyPath, Log);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log($"NetherNet-Brücke ließ sich nicht starten: {ex.Message}");
            }
        }

        /// <summary>Beendet sich, sobald Minecraft weg ist.</summary>
        private void WatchParent(CancellationTokenSource stop)
        {
            if (options.ParentPid is not { } pid)
            {
                return;
            }
            try
            {
                var process = Process.GetProcessById(pid);
                process.EnableRaisingEvents = true;
                process.Exited += (_, _) =>
                {
                    Log("Minecraft wurde beendet.");
                    stop.Cancel();
                };
                if (process.HasExited)
                {
                    stop.Cancel();
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                           or System.ComponentModel.Win32Exception)
            {
                Log("Minecraft läuft nicht (mehr).");
                stop.Cancel();
            }
        }

        private void Shutdown(Task loading)
        {
            loading.Wait(TimeSpan.FromSeconds(10));
            _bridge?.Dispose();
            _server?.Stop();
        }
    }
}
