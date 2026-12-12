using System.Globalization;
using System.Text;

namespace BedrockClient.Replay;

/// <summary>
/// Textbefehle für einen laufenden <see cref="ReplayServer"/>, eine Zeile pro Befehl.
/// So steuert die Mod im Spiel (C++) das Replay über eine Named Pipe zum <c>KairoReplayHost</c>.
/// </summary>
/// <remarks>
/// <para>Befehle (Zahlen immer mit Punkt, Zeiten in Sekunden):</para>
/// <list type="bullet">
///   <item><c>status</c> – Antwort: eine Statuszeile, siehe <see cref="FormatStatus"/>.</item>
///   <item><c>pause</c>, <c>resume</c></item>
///   <item><c>speed 2</c> – Geschwindigkeit (0,1 bis 16)</item>
///   <item><c>seek 12.5</c> – zu dieser Stelle springen</item>
///   <item><c>seekby -10</c> – relativ springen</item>
///   <item><c>leave</c> – Replay beenden, Minecraft geht zurück ins Hauptmenü</item>
///   <item><c>connect</c> – Minecraft-Link erneut öffnen (beantwortet der KairoReplayHost selbst)</item>
///   <item><c>load &lt;Datei&gt;</c> – andere Aufnahme, Minecraft verbindet sich neu (beantwortet der KairoReplayHost selbst)</item>
/// </list>
/// <para>Jeder Befehl außer <c>status</c> wird mit <c>ok</c> oder <c>error &lt;Text&gt;</c> beantwortet.</para>
/// </remarks>
public static class ReplayControl
{
    /// <summary>Führt eine Befehlszeile aus und gibt die Antwortzeile zurück.</summary>
    /// <param name="server">Der Server, oder <c>null</c>, solange die Aufnahme noch lädt.</param>
    /// <param name="line">Die Befehlszeile.</param>
    /// <param name="state">"loading", "ready" oder "error" (für <c>status</c>).</param>
    /// <param name="message">Meldung für den Benutzer (z. B. Fehlertext), darf leer sein.</param>
    public static string Handle(ReplayServer? server, string line, string state = "ready", string message = "")
    {
        var parts = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return "error leerer Befehl";
        }
        var command = parts[0].ToLowerInvariant();
        if (command == "status")
        {
            return FormatStatus(server?.GetStatus(), server?.Port ?? 0, state, message);
        }
        if (server is null)
        {
            return "error Replay ist noch nicht bereit";
        }

        switch (command)
        {
            case "pause":
                server.SetPaused(true);
                return "ok";
            case "resume":
                server.SetPaused(false);
                return "ok";
            case "leave":
                server.Leave();
                return "ok";
            case "speed" or "seek" or "seekby":
                if (parts.Length < 2 || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    || !double.IsFinite(value))
                {
                    return $"error {command} braucht eine Zahl";
                }
                if (command == "speed")
                {
                    server.SetSpeed(value);
                }
                else if (command == "seek")
                {
                    server.Seek(TimeSpan.FromSeconds(Math.Max(0, value)));
                }
                else
                {
                    server.SeekBy(TimeSpan.FromSeconds(value));
                }
                return "ok";
            default:
                return $"error unbekannter Befehl: {command}";
        }
    }

    /// <summary>
    /// Statuszeile: <c>status</c>, dann Felder <c>name=wert</c> durch Tabulator getrennt.
    /// Felder: state, port, connected, phase (login/playing/finished/none), pos, dur, paused, speed,
    /// pending (Spul-Ziel oder -1), message (immer zuletzt, ohne Tabulator/Zeilenumbruch).
    /// </summary>
    public static string FormatStatus(ReplayServerStatus? status, int port, string state, string message)
    {
        var builder = new StringBuilder("status");
        void Field(string name, string value) => builder.Append('\t').Append(name).Append('=').Append(value);
        static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        Field("state", state);
        Field("port", port.ToString(CultureInfo.InvariantCulture));
        Field("connected", status is { ClientConnected: true } ? "1" : "0");
        Field("phase", status?.Phase switch
        {
            Playback.ReplayPhase.LoggingIn => "login",
            Playback.ReplayPhase.Playing => "playing",
            Playback.ReplayPhase.Finished => "finished",
            _ => "none",
        });
        Field("pos", Number(status?.Position.TotalSeconds ?? 0));
        Field("dur", Number(status?.Duration.TotalSeconds ?? 0));
        Field("paused", status is { Paused: true } ? "1" : "0");
        Field("speed", Number(status?.Speed ?? 1));
        Field("pending", Number(status?.PendingSeek?.TotalSeconds ?? -1));
        Field("message", message.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '));
        return builder.ToString();
    }
}
