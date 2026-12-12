using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BedrockClient.Replay;

/// <summary>
/// Startet und beendet die NetherNet-Brücke (<c>tools/kairo-nethernet-bridge.exe</c>, Quelltext in
/// <c>tools/nethernet-bridge</c>, geschrieben in Go).
/// </summary>
/// <remarks>
/// <para>
/// Warum: Seit Minecraft 1.26.60 verbindet sich das Spiel für Windows mit Servern über "NetherNet"
/// (HTTP-Anmeldung + WebRTC) statt über RakNet. Die Brücke nimmt NetherNet-Verbindungen auf demselben
/// Port (TCP) an und reicht sie an den <see cref="ReplayServer"/> (RakNet, UDP) weiter.
/// </para>
/// <para>
/// Die Brücke nutzt die quelloffene Bibliothek go-nethernet, die auch andere Projekte mit dem echten
/// Minecraft verwenden. Eine eigene WebRTC-Umsetzung in C# wäre deutlich mehr Code, der bei jeder
/// Änderung durch Mojang nachgezogen werden müsste.
/// </para>
/// <para>
/// Lebensdauer: Die Brücke beendet sich selbst, wenn ihre Eingabe geschlossen wird. Stürzt der Kairo Client
/// ab, schließt Windows die Eingabe automatisch, und es bleibt kein Prozess hängen.
/// </para>
/// </remarks>
public sealed partial class NetherNetBridge : IDisposable
{
    /// <summary>Dateiname der Brücke im Unterordner <c>tools</c> neben der App.</summary>
    public const string ExecutableName = "kairo-nethernet-bridge.exe";

    private readonly Process _process;

    private NetherNetBridge(Process process)
    {
        _process = process;
    }

    /// <summary>Wo die Brücke neben der App liegen sollte.</summary>
    public static string ExpectedPath => Path.Combine(AppContext.BaseDirectory, "tools", ExecutableName);

    /// <summary>Pfad der Brücke, oder <c>null</c>, wenn sie fehlt.</summary>
    public static string? Find() => File.Exists(ExpectedPath) ? ExpectedPath : null;

    /// <summary>
    /// Startet die Brücke.
    /// </summary>
    /// <param name="executable">Pfad zur Brücke.</param>
    /// <param name="port">Port des Replay-Servers. Die Brücke lauscht auf demselben Port per TCP.</param>
    /// <param name="keyFile">Datei für den dauerhaften Schlüssel der Server-Identität.</param>
    /// <param name="log">Bekommt jede Zeile der Brücke (aus einem Hintergrund-Thread).</param>
    /// <exception cref="System.ComponentModel.Win32Exception">Ließ sich nicht starten.</exception>
    public static NetherNetBridge Start(string executable, int port, string keyFile, Action<string> log)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add("-http");
        info.ArgumentList.Add($"127.0.0.1:{port}");
        info.ArgumentList.Add("-upstream");
        info.ArgumentList.Add($"127.0.0.1:{port}");
        info.ArgumentList.Add("-key");
        info.ArgumentList.Add(keyFile);

        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => Forward(e.Data, log);
        process.ErrorDataReceived += (_, e) => Forward(e.Data, log);
        process.Exited += (_, _) => log($"[NetherNet] Brücke beendet (Code {SafeExitCode(process)}).");
        if (!process.Start())
        {
            throw new InvalidOperationException("Die NetherNet-Brücke ließ sich nicht starten.");
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new NetherNetBridge(process);
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.Close(); // höfliches Ende
                if (!_process.WaitForExit(1000))
                {
                    _process.Kill();
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            // Prozess ist schon weg.
        }
        _process.Dispose();
    }

    /// <summary>
    /// Kürzt eine Protokollzeile der Brücke (Format "time=… level=INFO msg=… schlüssel=wert") auf das Wesentliche.
    /// </summary>
    internal static string Tidy(string line)
    {
        var match = SlogLine().Match(line);
        if (!match.Success)
        {
            return line;
        }
        var level = match.Groups["level"].Value;
        var prefix = level == "INFO" ? string.Empty : level + ": ";
        return prefix + match.Groups["rest"].Value.Replace("msg=", string.Empty, StringComparison.Ordinal);
    }

    private static void Forward(string? line, Action<string> log)
    {
        if (!string.IsNullOrWhiteSpace(line))
        {
            log("[NetherNet] " + Tidy(line));
        }
    }

    private static string SafeExitCode(Process process)
    {
        try
        {
            return process.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (InvalidOperationException)
        {
            return "?";
        }
    }

    [GeneratedRegex(@"^time=\S+ level=(?<level>\w+) (?<rest>.*)$")]
    private static partial Regex SlogLine();
}
