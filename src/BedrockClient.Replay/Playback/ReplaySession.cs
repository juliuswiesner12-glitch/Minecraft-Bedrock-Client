using System.Buffers.Binary;
using System.Text;
using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.Bedrock;

namespace BedrockClient.Replay.Playback;

/// <summary>In welcher Phase eine Wiedergabe ist.</summary>
public enum ReplayPhase
{
    /// <summary>Spiel ist verbunden, Anmeldung läuft (bis "StartGame").</summary>
    LoggingIn,
    /// <summary>Die Welt wird abgespielt.</summary>
    Playing,
    /// <summary>Alle Pakete sind gesendet. Das Spiel bleibt in der Welt, bis man sie verlässt.</summary>
    Finished,
}

/// <summary>
/// Spielt ein <see cref="ReplayScript"/> an EIN verbundenes Spiel ab.
/// </summary>
/// <remarks>
/// <para>
/// Zeitsteuerung: Jedes Paket geht zu seinem Zeitpunkt aus der Aufnahme raus, gemessen ab dem ersten Paket.
/// Muss auf das Spiel gewartet werden (siehe <see cref="ScriptEntry.RequiredGates"/>), verschiebt sich der Rest
/// entsprechend nach hinten. So bleiben die Abstände zwischen den Ereignissen wie in der Aufnahme.
/// </para>
/// <para>
/// Nicht threadsicher; wird vom Thread des <see cref="ReplayServer"/> bedient. Zeit in Millisekunden von außen.
/// </para>
/// </remarks>
internal sealed class ReplaySession
{
    /// <summary>So lange warten wir höchstens auf eine Nachricht des Spiels, dann geht es trotzdem weiter.</summary>
    public const long GateTimeoutMs = 10_000;

    /// <summary>Größe, ab der ein Batch abgeschlossen wird (unkomprimiert). Kleine Batches = kleine Teilstücke in RakNet.</summary>
    private const int MaxBatchBytes = 256 * 1024;

    private readonly ReplayScript _script;
    private readonly Action<byte[]> _send;
    private readonly Action<string> _log;
    private readonly int[] _gateCounts = new int[ReplayScript.GateIds.Count];
    private readonly Dictionary<int, int> _receivedCounts = new();

    private int _next;
    private long? _clockMs;      // aktuelle Stelle in der Aufnahme (Zeitachse von ScriptEntry.TimeMs)
    private long? _lastTickMs;   // "now" beim letzten Tick
    private long? _waitingSinceMs;
    private long _fastForwardUntilMs = long.MinValue; // bis hierher ohne Wartezeit senden (Spulen)
    private readonly SubChunkCache _subChunks = new();
    private bool _seeked; // wurde in dieser Verbindung gespult? Dann beantworten wir Teil-Chunk-Anfragen selbst.
    private bool _compression;
    private int _compressionThreshold = 1;

    public ReplaySession(ReplayScript script, Action<byte[]> send, Action<string> log)
    {
        _script = script;
        _send = send;
        _log = log;
    }

    public ReplayPhase Phase { get; private set; } = ReplayPhase.LoggingIn;

    /// <summary>Wie viele Pakete schon gesendet sind.</summary>
    public int SentPackets => _next;

    /// <summary>Aktuelle Stelle der Wiedergabe (Zeit des zuletzt gesendeten Pakets ab Beginn).</summary>
    /// <remarks>In der Welt zählt die Uhr der Wiedergabe mit, damit die Anzeige auch in ruhigen Stellen weiterläuft.</remarks>
    public TimeSpan Position
    {
        get
        {
            if (_next == 0)
            {
                return TimeSpan.Zero;
            }
            var ms = LastSentTimeMs;
            if (Phase != ReplayPhase.LoggingIn && _clockMs is { } clock)
            {
                ms = Math.Clamp(clock, ms, _script.Entries[^1].TimeMs);
            }
            return TimeSpan.FromMilliseconds(ms - _script.Entries[0].TimeMs);
        }
    }

    /// <summary>
    /// Pausiert? Gilt erst, wenn die Welt läuft (die Anmeldung läuft immer durch, sonst bräche das Spiel ab).
    /// </summary>
    public bool Paused { get; set; }

    /// <summary>Abspielgeschwindigkeit (1 = wie aufgenommen). Gilt wie <see cref="Paused"/> erst in der Welt.</summary>
    public double Speed
    {
        get => _speed;
        set => _speed = Math.Clamp(value, MinSpeed, MaxSpeed);
    }

    public const double MinSpeed = 0.1;
    public const double MaxSpeed = 16;
    private double _speed = 1;

    /// <summary>
    /// Springt vorwärts zu einer Stelle (Zeit ab Beginn der Aufnahme): Alles bis dahin geht sofort raus.
    /// Rückwärts geht das nicht (Gesendetes lässt sich nicht zurücknehmen); dann <c>false</c>, und der
    /// <see cref="ReplayServer"/> lässt das Spiel neu verbinden (<see cref="TransferPacket"/>).
    /// </summary>
    public bool SeekForward(TimeSpan target)
    {
        if (_script.Entries.Count == 0)
        {
            return true;
        }
        var targetMs = _script.Entries[0].TimeMs + (long)target.TotalMilliseconds;
        if (targetMs < LastSentTimeMs)
        {
            return false;
        }
        _fastForwardUntilMs = Math.Max(_fastForwardUntilMs, targetMs);
        _seeked = true;
        if (_clockMs is not null && Phase != ReplayPhase.LoggingIn)
        {
            // Auch ein kleiner Sprung zurück innerhalb einer ruhigen Stelle (noch nichts Neues gesendet) geht so.
            _clockMs = targetMs;
        }
        return true;
    }

    /// <summary>Zeit (Achse von <see cref="ScriptEntry.TimeMs"/>) des zuletzt gesendeten Pakets.</summary>
    private long LastSentTimeMs => _next == 0 ? long.MinValue : _script.Entries[_next - 1].TimeMs;

    /// <summary>"Transfer": schickt das Spiel zu einem Server, hier zu uns selbst (neu verbinden).</summary>
    public static GamePacket TransferPacket(int port)
    {
        var writer = new ByteWriter(32);
        writer.String("127.0.0.1");
        writer.U16LE((ushort)port);
        writer.Bool(false); // "ReloadWorld" aus: ganz normaler Serverwechsel
        writer.Bool(false); // keine "Gathering"-Angaben
        writer.Bool(false); // keine Anzeige-Optionen
        return new GamePacket(85, writer.ToArray());
    }

    /// <summary>"Disconnect" ohne Fehlerbildschirm: Das Spiel geht direkt zurück ins Hauptmenü.</summary>
    public static GamePacket DisconnectPacket()
    {
        var writer = new ByteWriter(4);
        writer.VarUInt32(0); // Grund: "unbekannt" (ZigZag von 0)
        writer.VarUInt32(1); // 1 = Fehlerbildschirm ausblenden, dann folgt keine Nachricht
        return new GamePacket(PacketIds.Disconnect, writer.ToArray());
    }

    /// <summary>Sendet ein einzelnes Paket sofort (z. B. Transfer).</summary>
    public void SendNow(GamePacket packet) => _send(GameBatch.Encode([packet], _compression, _compressionThreshold));

    /// <summary>Welche Pakete das Spiel bisher geschickt hat (Nummer → Anzahl), für das Protokoll.</summary>
    public IReadOnlyDictionary<int, int> ReceivedCounts => _receivedCounts;

    /// <summary>Verarbeitet einen Minecraft-Batch vom Spiel.</summary>
    public void OnGameMessage(ReadOnlyMemory<byte> message)
    {
        foreach (var packet in GameBatch.Decode(message, _compression))
        {
            var seen = _receivedCounts[packet.Id] = _receivedCounts.GetValueOrDefault(packet.Id) + 1;
            var gate = ReplayScript.IndexOfGate(packet.Id);
            if (gate >= 0)
            {
                _gateCounts[gate]++;
                _log($"Spiel → {Describe(packet)}");
            }
            else if (packet.Id == PacketViolationWarningId)
            {
                _log($"WARNUNG vom Spiel: {DescribeViolation(packet.Body)}");
            }
            else if (packet.Id == SubChunkRequestId)
            {
                // Nach dem Spulen kamen die aufgenommenen Blöcke vor der Anfrage an und wurden verworfen
                // (siehe SubChunkCache). Ohne Spulen passen die Zeitpunkte, dann bleibt alles wie aufgenommen.
                if (_seeked && _subChunks.Answer(packet.Body) is { } answer)
                {
                    SendNow(answer);
                    _answeredSubChunkRequests++;
                }
                if (seen == 1)
                {
                    _log("Spiel → SubChunkRequest (erstes Mal)");
                }
            }
            else if (packet.Id == PacketIds.Disconnect)
            {
                _log($"Spiel meldet Trennung: {ExtractText(packet.Body)}");
            }
            else if (seen == 1)
            {
                _log($"Spiel → Paket {packet.Id} (erstes Mal)");
            }
        }
    }

    /// <summary>Sendet alle Pakete, die jetzt fällig sind.</summary>
    public void Tick(long now)
    {
        var batch = new List<GamePacket>();
        var batchBytes = 0;

        // Uhr der Aufnahme weiterdrehen. In der Welt mit Pause und Geschwindigkeit, bei der Anmeldung immer 1:1.
        // Während auf das Spiel gewartet wird, steht sie (die Wartezeit steckt schon in der Aufnahme).
        if (_clockMs is not null && _lastTickMs is not null && _waitingSinceMs is null)
        {
            var controlled = Phase != ReplayPhase.LoggingIn;
            if (!(controlled && Paused))
            {
                _clockMs += (long)Math.Round((now - _lastTickMs.Value) * (controlled ? _speed : 1));
            }
        }
        _lastTickMs = now;

        while (_next < _script.Entries.Count)
        {
            var entry = _script.Entries[_next];
            if (!GatesSatisfied(entry))
            {
                _waitingSinceMs ??= now;
                if (now - _waitingSinceMs < GateTimeoutMs)
                {
                    break;
                }
                _log($"Spiel hat nach {GateTimeoutMs / 1000} s nicht wie erwartet geantwortet (Paket {entry.Packet.Id} wartet). Es geht trotzdem weiter.");
                Array.Copy(entry.RequiredGates, _gateCounts, _gateCounts.Length);
            }

            if (_waitingSinceMs is not null || _clockMs is null)
            {
                // Nach einer Wartepause (oder ganz am Anfang) die Uhr neu ausrichten: Dieses Paket ist JETZT fällig.
                // Die Zeit, die das Spiel damals zum Antworten brauchte, steckt in der Aufnahme und wurde gerade
                // "live" abgewartet; sie wird also nicht noch einmal draufgerechnet.
                _clockMs = entry.TimeMs;
                _waitingSinceMs = null;
            }
            if (entry.TimeMs > _clockMs && entry.TimeMs > _fastForwardUntilMs)
            {
                break;
            }
            if (Phase != ReplayPhase.LoggingIn && Paused && entry.TimeMs > _fastForwardUntilMs)
            {
                break;
            }

            if (entry.Packet.Id == PacketIds.NetworkSettings)
            {
                // Die Antwort auf RequestNetworkSettings geht als einzige UNKOMPRIMIERT und allein raus.
                // Danach komprimieren beide Seiten (Schwelle steht in den ersten 2 Bytes, Little Endian).
                Flush(batch, ref batchBytes);
                _send(GameBatch.Encode([entry.Packet], compressionEnabled: false, threshold: 0));
                _compressionThreshold = Math.Max(1, (int)BinaryPrimitives.ReadUInt16LittleEndian(entry.Packet.Body.Span));
                _compression = true;
                _log($"Server → NetworkSettings (Kompression ab {_compressionThreshold} Bytes)");
            }
            else
            {
                if (entry.Packet.Id == PacketIds.SubChunk)
                {
                    _subChunks.Remember(entry.Packet.Body);
                }
                batch.Add(entry.Packet);
                batchBytes += entry.Packet.Body.Length + 8;
                if (entry.Packet.Id == PacketIds.StartGame)
                {
                    Phase = ReplayPhase.Playing;
                    _log("Server → StartGame (die Welt wird geladen)");
                }
                else if (Phase == ReplayPhase.LoggingIn)
                {
                    _log($"Server → Paket {entry.Packet.Id}");
                }
                if (batchBytes >= MaxBatchBytes)
                {
                    Flush(batch, ref batchBytes);
                }
            }
            _next++;
        }

        Flush(batch, ref batchBytes);

        if (_fastForwardUntilMs != long.MinValue && _clockMs < _fastForwardUntilMs
            && (_next == _script.Entries.Count || _script.Entries[_next].TimeMs > _fastForwardUntilMs))
        {
            // Spulen fertig: Ab dieser Stelle läuft die Uhr normal weiter.
            _clockMs = _fastForwardUntilMs;
        }

        if (_next == _script.Entries.Count && Phase != ReplayPhase.Finished)
        {
            Phase = ReplayPhase.Finished;
            _log($"Wiedergabe fertig: {_next} Pakete gesendet.");
        }
    }

    private void Flush(List<GamePacket> batch, ref int batchBytes)
    {
        if (batch.Count == 0)
        {
            return;
        }
        _send(GameBatch.Encode(batch, _compression, _compressionThreshold));
        batch.Clear();
        batchBytes = 0;
    }

    private bool GatesSatisfied(ScriptEntry entry)
    {
        for (var i = 0; i < _gateCounts.Length; i++)
        {
            if (_gateCounts[i] < entry.RequiredGates[i])
            {
                return false;
            }
        }
        return true;
    }

    // ------------------------------------------------------------------ Protokoll-Hilfen

    /// <summary>"SubChunkRequest": Das Spiel fragt Blöcke an (eigene Welten).</summary>
    private const int SubChunkRequestId = 175;

    private int _answeredSubChunkRequests;

    /// <summary>Wie viele Blöcke-Anfragen nach dem Spulen aus dem Speicher beantwortet wurden (für das Protokoll).</summary>
    public int AnsweredSubChunkRequests => _answeredSubChunkRequests;

    /// <summary>"PacketViolationWarning": Das Spiel meldet, dass es ein Paket nicht lesen konnte.</summary>
    private const int PacketViolationWarningId = 156;

    private static string Describe(GamePacket packet) => packet.Id switch
    {
        PacketIds.RequestNetworkSettings when packet.Body.Length >= 4 =>
            $"RequestNetworkSettings (Protokoll {BinaryPrimitives.ReadInt32BigEndian(packet.Body.Span)})",
        PacketIds.Login => "Login",
        PacketIds.ResourcePackClientResponse when packet.Body.Length >= 1 =>
            $"ResourcePackClientResponse ({ResourcePackResponse(packet.Body)})",
        PacketIds.RequestChunkRadius => "RequestChunkRadius",
        _ => $"Paket {packet.Id}",
    };

    private static string ResourcePackResponse(ReadOnlyMemory<byte> body)
    {
        try
        {
            var reader = new ByteReader(body);
            return reader.VarUInt32() switch
            {
                0 => "abgelehnt",
                1 => "möchte Pakete herunterladen",
                2 => "alle Pakete vorhanden",
                3 => "fertig",
                var other => $"Antwort {other}",
            };
        }
        catch (ProtocolException)
        {
            return "unlesbar";
        }
    }

    private static string DescribeViolation(ReadOnlyMemory<byte> body)
    {
        try
        {
            var reader = new ByteReader(body);
            var type = ZigZag(reader.VarUInt32());
            var severity = ZigZag(reader.VarUInt32());
            var packetId = ZigZag(reader.VarUInt32());
            var length = (int)reader.VarUInt32();
            var context = Encoding.UTF8.GetString(reader.Slice(Math.Min(length, reader.Remaining)).Span);
            return $"Paket {packetId} nicht lesbar (Art {type}, Schwere {severity}): {context}";
        }
        catch (ProtocolException)
        {
            return Convert.ToHexString(body.Span[..Math.Min(64, body.Length)]);
        }
    }

    /// <summary>Lesbarer Text aus einem Paket (alle druckbaren Zeichen), für Meldungen des Spiels.</summary>
    private static string ExtractText(ReadOnlyMemory<byte> body)
    {
        var text = new string(Encoding.UTF8.GetString(body.Span).Where(c => !char.IsControl(c)).ToArray());
        return text.Length == 0 ? "(ohne Text)" : text;
    }

    private static int ZigZag(uint value) => (int)(value >> 1) ^ -(int)(value & 1);
}
