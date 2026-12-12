using System.Globalization;

namespace BedrockClient.ReplayHost;

/// <summary>Befehlszeile von <c>KairoReplayHost.exe</c>.</summary>
internal sealed record HostOptions(string CapturePath, string PipeName, int? ParentPid, bool NoOpen)
{
    /// <summary>Ordner der Replay-Dateien (derselbe wie beim Kairo Client und der Mod).</summary>
    public static string DataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BedrockClient", "replay-test");

    /// <summary>Protokoll für Fehlersuche.</summary>
    public string LogPath => Path.Combine(DataFolder, "replay-host.log");

    /// <summary>
    /// Schlüssel der NetherNet-Brücke. Derselbe wie beim Kairo Client, damit Minecraft dem Replay-Server
    /// nur einmal vertrauen muss.
    /// </summary>
    public string KeyPath => Path.Combine(DataFolder, "nethernet-identity.pem");

    /// <summary>Liest die Befehlszeile; <c>null</c>, wenn etwas Pflichtiges fehlt.</summary>
    public static HostOptions? Parse(IReadOnlyList<string> args)
    {
        string? capture = null, pipe = null;
        int? parent = null;
        var noOpen = false;
        for (var i = 0; i < args.Count; i++)
        {
            string? Next() => i + 1 < args.Count ? args[++i] : null;
            switch (args[i])
            {
                case "--capture":
                    capture = Next();
                    break;
                case "--pipe":
                    pipe = Next();
                    break;
                case "--parent-pid":
                    if (int.TryParse(Next(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid))
                    {
                        parent = pid;
                    }
                    break;
                case "--no-open":
                    noOpen = true;
                    break;
                default:
                    return null;
            }
        }
        return string.IsNullOrWhiteSpace(capture) || string.IsNullOrWhiteSpace(pipe)
            ? null
            : new HostOptions(capture, pipe, parent, noOpen);
    }
}
