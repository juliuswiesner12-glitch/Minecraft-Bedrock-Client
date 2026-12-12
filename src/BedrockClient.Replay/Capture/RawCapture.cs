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
/// Abgespielt werden nur die Pakete, die das Spiel empfangen hat; die anderen (vom Spiel gesendet)
/// zeigen uns, wann das Spiel worauf gewartet hat.
/// </remarks>
public sealed class RawCapture
{
    public const uint SupportedVersion = 1;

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
                if (packet.Receiver != ClientReceiver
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
            packets.Add(new CapturedPacket(time, receiver, id, data.Slice(offset, (int)length)));
            offset += (int)length;
        }

        return new RawCapture(packets, FindClientReceiver(packets), truncated);
    }

    /// <summary>Der Empfänger mit den meisten Paketen, die nur ein Server an das Spiel schickt.</summary>
    private static byte? FindClientReceiver(List<CapturedPacket> packets)
    {
        var scores = new Dictionary<byte, int>();
        foreach (var packet in packets)
        {
            if (PacketIds.ClientboundOnly.Contains(packet.Id))
            {
                scores[packet.Receiver] = scores.GetValueOrDefault(packet.Receiver) + 1;
            }
        }
        return scores.Count == 0 ? null : scores.MaxBy(pair => pair.Value).Key;
    }
}
