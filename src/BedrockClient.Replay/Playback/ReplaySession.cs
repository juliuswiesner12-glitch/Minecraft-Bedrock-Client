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
    private long? _offsetMs;
    private long? _waitingSinceMs;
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
    public TimeSpan Position => _next == 0
        ? TimeSpan.Zero
        : TimeSpan.FromMilliseconds(_script.Entries[_next - 1].TimeMs - _script.Entries[0].TimeMs);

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

            if (_waitingSinceMs is not null || _offsetMs is null)
            {
                // Nach einer Wartepause (oder ganz am Anfang) die Uhr neu ausrichten: Dieses Paket ist JETZT fällig.
                // Die Zeit, die das Spiel damals zum Antworten brauchte, steckt in der Aufnahme und wurde gerade
                // "live" abgewartet; sie wird also nicht noch einmal draufgerechnet.
                _offsetMs = now - entry.TimeMs;
                _waitingSinceMs = null;
            }
            if (entry.TimeMs + _offsetMs > now)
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
