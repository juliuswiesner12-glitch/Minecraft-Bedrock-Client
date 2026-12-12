using System.Buffers.Binary;
using BedrockClient.Replay.Protocol.Bedrock;

namespace BedrockClient.Replay.Capture;

/// <summary>Ein mitgeschnittenes Paket aus der Roh-Aufnahme.</summary>
/// <param name="TimeMs">Millisekunden seit Beginn der Aufnahme.</param>
/// <param name="Receiver">Welcher Empfänger im Spiel es bekam (Nummer aus der Aufnahme).</param>
/// <param name="Id">Paketnummer.</param>
/// <param name="Body">Inhalt ohne Paketkopf.</param>
public sealed record CapturedPacket(uint TimeMs, byte Receiver, int Id, ReadOnlyMemory<byte> Body);

/// <summary>
/// Eine Roh-Aufnahme der Paket-Diagnose (Replay-Test 1), Datei <c>packets-raw.bin</c>.
/// </summary>
/// <remarks>
/// Dateiformat (alle Zahlen Little Endian), geschrieben von <c>native/src/replay/PacketDiagnostics.cpp</c>:
/// <code>
/// "KRPT"  u32 Version (1)
/// je Paket: u32 Millisekunden, u8 Empfänger, u16 Paketnummer, u32 Länge, Inhalt
/// </code>
/// Im Einzelspieler gibt es zwei Empfänger: das Spiel selbst ("Client") und den eingebauten Server.
/// Auf einem fremden Server gibt es nur das Spiel als Empfänger. Was das Spiel dort SENDET, steht mit der
/// Empfänger-Nummer <see cref="SentByGameReceiver"/> in der Datei (ab Replay-Schritt 3).
/// Abgespielt werden nur die Pakete, die das Spiel empfangen hat. Die gesendeten zeigen uns, wann das Spiel
/// worauf gewartet hat und wie sich der Spieler bewegt hat.
/// </remarks>
public sealed class RawCapture
{
    public const uint SupportedVersion = 1;

    /// <summary>Empfänger-Nummer für Pakete, die das Spiel an einen fremden Server gesendet hat.</summary>
    public const byte SentByGameReceiver = 0x80;

    /// <summary>
    /// Wie <see cref="SentByGameReceiver"/>, aber an anderer Stelle im Spiel gelesen: Vielleicht steht der Paket-Kopf
    /// (Paketnummer als VarInt) noch davor. Beim Laden wird er entfernt und das Paket zu <see cref="SentByGameReceiver"/>.
    /// </summary>
    public const byte SentByGameMaybeHeaderReceiver = 0x81;

    private RawCapture(IReadOnlyList<CapturedPacket> packets, byte? clientReceiver, bool truncated)
    {
        Packets = packets;
        ClientReceiver = clientReceiver;
        WasTruncated = truncated;
    }

    /// <summary>Alle Pakete in Aufnahme-Reihenfolge.</summary>
    public IReadOnlyList<CapturedPacket> Packets { get; }

    /// <summary>Nummer des Empfängers, der das Spiel selbst ist. <c>null</c>, wenn keiner erkennbar ist.</summary>
    public byte? ClientReceiver { get; }

    /// <summary>
    /// Hat das Spiel dieses Paket gesendet? Auf Servern stehen solche Pakete unter <see cref="SentByGameReceiver"/>,
    /// im Einzelspieler beim eingebauten Server (jeder Empfänger außer dem Spiel).
    /// </summary>
    public bool IsSentByGame(CapturedPacket packet) => HasServerSentPackets
        ? packet.Receiver == SentByGameReceiver
        : packet.Receiver != ClientReceiver;

    /// <summary>Enthält die Aufnahme gesendete Pakete von einer Server-Verbindung (<see cref="SentByGameReceiver"/>)?</summary>
    public bool HasServerSentPackets => _hasServerSent ??= Packets.Any(p => p.Receiver == SentByGameReceiver);

    private bool? _hasServerSent;

    /// <summary>Das letzte Paket war abgeschnitten (z. B. Minecraft während der Aufnahme beendet). Es fehlt.</summary>
    public bool WasTruncated { get; }

    /// <summary>
    /// Netzwerk-Protokollnummer des Spiels, aus dem aufgenommenen "RequestNetworkSettings" oder "Login"
    /// (beide beginnen mit der Nummer als 4-Byte-Zahl, Big Endian). <c>null</c>, wenn keines in der Aufnahme ist.
    /// </summary>
    public int? ProtocolVersion
    {
        get
        {
            foreach (var packet in Packets)
            {
                if (IsSentByGame(packet)
                    && packet.Id is PacketIds.RequestNetworkSettings or PacketIds.Login
                    && packet.Body.Length >= 4)
                {
                    return BinaryPrimitives.ReadInt32BigEndian(packet.Body.Span);
                }
            }
            return null;
        }
    }

    /// <summary>Dauer der Aufnahme.</summary>
    public TimeSpan Duration => Packets.Count == 0
        ? TimeSpan.Zero
        : TimeSpan.FromMilliseconds(Packets[^1].TimeMs - Packets[0].TimeMs);

    /// <summary>Liest eine Datei.</summary>
    /// <exception cref="InvalidDataException">Keine gültige Roh-Aufnahme.</exception>
    public static RawCapture Load(string path) => Parse(File.ReadAllBytes(path));

    /// <summary>Liest eine Aufnahme aus dem Speicher.</summary>
    /// <exception cref="InvalidDataException">Keine gültige Roh-Aufnahme.</exception>
    public static RawCapture Parse(ReadOnlyMemory<byte> data)
    {
        var span = data.Span;
        if (span.Length < 8 || !span[..4].SequenceEqual("KRPT"u8))
        {
            throw new InvalidDataException("Das ist keine Roh-Aufnahme der Paket-Diagnose (Kennung \"KRPT\" fehlt).");
        }
        var version = BinaryPrimitives.ReadUInt32LittleEndian(span[4..]);
        if (version != SupportedVersion)
        {
            throw new InvalidDataException($"Unbekannte Version {version} der Roh-Aufnahme.");
        }

        var packets = new List<CapturedPacket>();
        var offset = 8;
        var truncated = false;
        while (offset < span.Length)
        {
            if (span.Length - offset < 11)
            {
                truncated = true;
                break;
            }
            var time = BinaryPrimitives.ReadUInt32LittleEndian(span[offset..]);
            var receiver = span[offset + 4];
            var id = BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 5)..]);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(span[(offset + 7)..]);
            offset += 11;
            if (length > span.Length - offset)
            {
                truncated = true;
                break;
            }
            var body = data.Slice(offset, (int)length);
            if (receiver == SentByGameMaybeHeaderReceiver)
            {
                body = WithoutHeader(id, body);
                receiver = SentByGameReceiver;
            }
            packets.Add(new CapturedPacket(time, receiver, id, body));
            offset += (int)length;
        }

        return new RawCapture(packets, FindClientReceiver(packets), truncated);
    }

    /// <summary>Entfernt den Paket-Kopf (VarInt, untere 10 Bit = Paketnummer), falls er vorne steht.</summary>
    internal static ReadOnlyMemory<byte> WithoutHeader(int id, ReadOnlyMemory<byte> body)
    {
        var span = body.Span;
        uint value = 0;
        for (var i = 0; i < Math.Min(5, span.Length); i++)
        {
            value |= (uint)(span[i] & 0x7F) << (7 * i);
            if ((span[i] & 0x80) == 0)
            {
                return (value & 0x3FF) == id ? body[(i + 1)..] : body;
            }
        }
        return body;
    }

    /// <summary>Der Empfänger mit den meisten Paketen, die nur ein Server an das Spiel schickt.</summary>
    private static byte? FindClientReceiver(List<CapturedPacket> packets)
    {
        var scores = new Dictionary<byte, int>();
        foreach (var packet in packets)
        {
            if (packet.Receiver != SentByGameReceiver && PacketIds.ClientboundOnly.Contains(packet.Id))
            {
                scores[packet.Receiver] = scores.GetValueOrDefault(packet.Receiver) + 1;
            }
        }
        return scores.Count == 0 ? null : scores.MaxBy(pair => pair.Value).Key;
    }
}
