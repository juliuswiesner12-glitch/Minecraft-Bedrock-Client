using BedrockClient.Replay.Capture;
using BedrockClient.Replay.Protocol.Bedrock;

namespace BedrockClient.Replay.Playback;

/// <summary>Ein Paket, das der Replay-Server an das Spiel schicken wird.</summary>
/// <param name="TimeMs">Zeitpunkt in der Aufnahme.</param>
/// <param name="Packet">Das Paket.</param>
/// <param name="RequiredGates">
/// Wie oft das Spiel jede "Warte-Nachricht" (siehe <see cref="ReplayScript.GateIds"/>) schon geschickt haben muss,
/// bevor dieses Paket raus darf. Gleiche Reihenfolge wie <see cref="ReplayScript.GateIds"/>.
/// </param>
public sealed record ScriptEntry(uint TimeMs, GamePacket Packet, int[] RequiredGates);

/// <summary>
/// Das "Drehbuch" fürs Abspielen: welche Pakete in welcher Reihenfolge, wann und worauf sie warten müssen.
/// </summary>
/// <remarks>
/// <para>
/// Idee: In der Aufnahme steht nicht nur, was das Spiel empfangen hat, sondern auch, was es gesendet hat.
/// Daraus lesen wir ab, worauf der Server damals gewartet hat. Beispiel: "NetworkSettings" kam erst, nachdem das
/// Spiel "RequestNetworkSettings" geschickt hatte. Beim Abspielen halten wir dieselbe Reihenfolge ein: Ein Paket
/// geht erst raus, wenn das Spiel die gleichen Warte-Nachrichten geschickt hat wie damals.
/// </para>
/// <para>
/// Warte-Nachrichten sind nur die Schritte der Anmeldung, die ein Server zwingend abwarten muss:
/// RequestNetworkSettings, Login, ResourcePackClientResponse und RequestChunkRadius.
/// </para>
/// </remarks>
public sealed class ReplayScript
{
    /// <summary>Nachrichten des Spiels, auf die der Server wartet (Reihenfolge = Index in <see cref="ScriptEntry.RequiredGates"/>).</summary>
    public static readonly IReadOnlyList<int> GateIds =
    [
        PacketIds.RequestNetworkSettings,
        PacketIds.Login,
        PacketIds.ResourcePackClientResponse,
        PacketIds.RequestChunkRadius,
    ];

    /// <summary>
    /// Pakete aus der Aufnahme, die wir NICHT abspielen, weil sie die Wiedergabe kaputt machen würden:
    /// 3 = ServerToClientHandshake (würde Verschlüsselung mit dem echten Server verlangen),
    /// 5 = Disconnect (würde das Spiel rauswerfen), 85 = Transfer (würde auf einen anderen Server wechseln).
    /// </summary>
    public static readonly IReadOnlySet<int> SkippedIds = new HashSet<int> { 3, PacketIds.Disconnect, 85 };

    /// <summary>Index von RequestChunkRadius in <see cref="GateIds"/>.</summary>
    private const int ChunkRadiusGate = 3;

    private ReplayScript(IReadOnlyList<ScriptEntry> entries, int? protocolVersion, int skipped, string? spectatorSummary)
    {
        Entries = entries;
        ProtocolVersion = protocolVersion;
        SkippedPackets = skipped;
        SpectatorSummary = spectatorSummary;
    }

    /// <summary>Was der Zuschauer-Modus umgebaut hat (siehe <see cref="SpectatorConversion"/>), fürs Protokoll.</summary>
    public string? SpectatorSummary { get; }

    public IReadOnlyList<ScriptEntry> Entries { get; }

    /// <summary>Protokollnummer des aufgenommenen Spiels (für die Serverliste). <c>null</c>, wenn unbekannt.</summary>
    public int? ProtocolVersion { get; }

    /// <summary>Wie viele Pakete wegen <see cref="SkippedIds"/> ausgelassen wurden.</summary>
    public int SkippedPackets { get; }

    /// <summary>Länge der Wiedergabe (vom ersten bis zum letzten Paket ans Spiel).</summary>
    public TimeSpan Duration => Entries.Count == 0
        ? TimeSpan.Zero
        : TimeSpan.FromMilliseconds(Entries[^1].TimeMs - Entries[0].TimeMs);

    /// <summary>Baut das Drehbuch aus einer Roh-Aufnahme.</summary>
    /// <exception cref="InvalidDataException">Die Aufnahme lässt sich so nicht abspielen (mit verständlicher Begründung).</exception>
    /// <param name="capture">Die Aufnahme.</param>
    /// <param name="spectator">
    /// Zuschauer-Modus (Standard): Man schaut zu, der aufgenommene Spieler ist eine eigene Figur.
    /// <c>false</c> = Pakete genau so abspielen, wie sie damals ankamen (für Tests und Fehlersuche).
    /// </param>
    public static ReplayScript FromCapture(RawCapture capture, bool spectator = true)
    {
        if (capture.ClientReceiver is not { } client)
        {
            throw new InvalidDataException("In der Aufnahme sind keine Pakete, die das Spiel empfangen hat.");
        }

        var gateCounts = new int[GateIds.Count];
        var entries = new List<ScriptEntry>();
        var skipped = 0;
        var first = LastSessionStart(capture, client);
        var packets = capture.Packets.Skip(first).ToList();
        var sentGates = packets.Any(p => capture.IsSentByGame(p) && IndexOfGate(p.Id) >= 0);
        foreach (var packet in packets)
        {
            if (packet.Receiver != client)
            {
                var gate = IndexOfGate(packet.Id);
                if (gate >= 0)
                {
                    gateCounts[gate]++;
                }
                continue;
            }
            if (SkippedIds.Contains(packet.Id)
                || (packet.Id == PacketIds.NetworkSettings && entries.Exists(e => e.Packet.Id == PacketIds.NetworkSettings)))
            {
                // Ein zweites NetworkSettings käme unkomprimiert an, obwohl schon komprimiert wird: Das Spiel bräche ab.
                skipped++;
                continue;
            }
            var required = (int[])gateCounts.Clone();
            if (packet.Id != PacketIds.ChunkRadiusUpdated)
            {
                // RequestChunkRadius ist eine Frage, auf die nur ChunkRadiusUpdated antwortet. Alles andere
                // darf vorher raus (manche Spiele fragen erst, nachdem sie weitere Pakete bekommen haben).
                required[ChunkRadiusGate] = 0;
            }
            entries.Add(new ScriptEntry(packet.TimeMs, new GamePacket(packet.Id, packet.Body), required));
        }
        if (!sentGates)
        {
            InferGates(entries);
        }

        var networkSettings = entries.FindIndex(e => e.Packet.Id == PacketIds.NetworkSettings);
        var startGame = entries.FindIndex(e => e.Packet.Id == PacketIds.StartGame);
        if (startGame < 0)
        {
            throw new InvalidDataException(
                "Die Aufnahme enthält kein \"StartGame\". Sie muss VOR dem Betreten der Welt bzw. des Servers gestartet werden.");
        }
        if (networkSettings < 0 || networkSettings > startGame || entries[networkSettings].Packet.Body.Length < 4)
        {
            throw new InvalidDataException(
                "Die Aufnahme beginnt nicht bei der Anmeldung (\"NetworkSettings\" fehlt). Bitte vor dem Betreten der Welt starten.");
        }

        // Unser Server komprimiert nur mit "Flate". Falls damals Snappy ausgehandelt wurde, stellen wir um.
        var settings = entries[networkSettings];
        var body = settings.Packet.Body.ToArray();
        if (body[2] != 0 || body[3] != 0)
        {
            body[2] = 0;
            body[3] = 0;
            entries[networkSettings] = settings with { Packet = settings.Packet with { Body = body } };
        }

        string? summary = null;
        if (spectator)
        {
            var converted = SpectatorConversion.Apply(entries, capture);
            entries = converted.Entries;
            summary = converted.Summary;
        }

        return new ReplayScript(entries, capture.ProtocolVersion, skipped, summary);
    }

    /// <summary>
    /// Warte-Bedingungen ohne gesendete Pakete: Auf fremden Servern nimmt die Mod die Anmeldung des Spiels nicht auf
    /// (Login enthält Zugangsdaten). Die Reihenfolge ist aber bei jedem Server dieselbe:
    /// RequestNetworkSettings → NetworkSettings, Login → alles Weitere,
    /// ResourcePackClientResponse "alle vorhanden" → ResourcePackStack, "fertig" → StartGame und der Rest,
    /// RequestChunkRadius → ChunkRadiusUpdated.
    /// </summary>
    private static void InferGates(List<ScriptEntry> entries)
    {
        int networkSettings = 0, packs = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var id = entries[i].Packet.Id;
            var required = new int[GateIds.Count];
            if (id == PacketIds.NetworkSettings)
            {
                networkSettings = 1;
                required[0] = 1;
            }
            else
            {
                required[0] = networkSettings;
                required[1] = networkSettings; // nach NetworkSettings schickt das Spiel Login
                if (id == PacketIds.ResourcePackStack)
                {
                    packs = Math.Max(packs, 1);
                    required[2] = 1;
                }
                else
                {
                    required[2] = packs == 0 ? 0 : 2;
                }
                if (id == PacketIds.ChunkRadiusUpdated)
                {
                    required[ChunkRadiusGate] = 1;
                }
            }
            entries[i] = entries[i] with { RequiredGates = required };
        }
    }

    /// <summary>
    /// Wo die letzte Verbindung in der Aufnahme beginnt. Manche Server leiten einen nach dem Betreten weiter
    /// (z. B. von der Lobby auf einen Spielserver): Das Spiel meldet sich dann neu an, mit eigenem NetworkSettings
    /// und StartGame. Die Aufnahme läuft dabei weiter. Abspielen kann man aber nur EINE Anmeldung, also nehmen
    /// wir die letzte, nach der noch ein StartGame kam (dort hat man gespielt).
    /// </summary>
    /// <returns>Index in <see cref="RawCapture.Packets"/>: direkt nach dem letzten empfangenen Paket davor.</returns>
    internal static int LastSessionStart(RawCapture capture, byte client)
    {
        var packets = capture.Packets;
        var sawStartGame = false;
        for (var i = packets.Count - 1; i >= 0; i--)
        {
            if (packets[i].Receiver != client)
            {
                continue;
            }
            if (packets[i].Id == PacketIds.StartGame)
            {
                sawStartGame = true;
            }
            else if (packets[i].Id == PacketIds.NetworkSettings && sawStartGame)
            {
                // Auch die gesendeten Pakete direkt davor gehören dazu (RequestNetworkSettings im Einzelspieler).
                var start = i;
                while (start > 0 && packets[start - 1].Receiver != client)
                {
                    start--;
                }
                return start;
            }
        }
        return 0;
    }

    internal static int IndexOfGate(int packetId)
    {
        for (var i = 0; i < GateIds.Count; i++)
        {
            if (GateIds[i] == packetId)
            {
                return i;
            }
        }
        return -1;
    }
}
