using System.IO.Compression;

namespace BedrockClient.Replay.Protocol.Bedrock;

/// <summary>Ein Minecraft-Paket: Nummer (z. B. 11 = StartGame) und Inhalt ohne Kopf.</summary>
/// <param name="Id">Paketnummer (0–1023).</param>
/// <param name="Body">Inhalt, genau so wie ihn <c>Packet::write</c> im Spiel schreibt.</param>
public readonly record struct GamePacket(int Id, ReadOnlyMemory<byte> Body);

/// <summary>Wie ein Batch komprimiert wird (Byte direkt nach 0xFE, seit Minecraft 1.20.60).</summary>
internal enum CompressionAlgorithm : byte
{
    /// <summary>"Flate" = rohes Deflate ohne zlib-Kopf.</summary>
    Flate = 0x00,
    Snappy = 0x01,
    None = 0xFF,
}

/// <summary>
/// Liest und schreibt Minecraft-"Batches": die Nachrichten mit erstem Byte 0xFE in RakNet.
/// </summary>
/// <remarks>
/// <code>
/// 0xFE
/// [u8 Kompression]        – erst nachdem der Server "NetworkSettings" geschickt hat
/// Daten (ggf. komprimiert): beliebig viele Einträge
///     VarUInt Länge, dann: VarUInt Kopf (Paketnummer | Absender &lt;&lt; 10 | Ziel &lt;&lt; 12), Inhalt
/// </code>
/// Verschlüsselung nutzen wir nicht: Der Replay-Server schickt nie "ServerToClientHandshake",
/// also bleibt die Verbindung unverschlüsselt (das unterstützen auch andere Server wie gophertunnel).
/// </remarks>
internal static class GameBatch
{
    /// <summary>Schutz gegen kaputte Daten: so groß darf ein entpackter Batch höchstens werden.</summary>
    public const int MaxDecompressedSize = 64 * 1024 * 1024;

    /// <summary>Paketnummer steckt in den unteren 10 Bit des Kopfs.</summary>
    public const int PacketIdMask = 0x3FF;

    /// <summary>
    /// Baut einen Batch.
    /// </summary>
    /// <param name="packets">Die Pakete, in dieser Reihenfolge.</param>
    /// <param name="compressionEnabled">false nur für die allererste Antwort (NetworkSettings).</param>
    /// <param name="threshold">Ab dieser Größe (Bytes, unkomprimiert) wird komprimiert. Kleinere bekommen 0xFF.</param>
    public static byte[] Encode(IEnumerable<GamePacket> packets, bool compressionEnabled, int threshold)
    {
        var payload = new ByteWriter(1024);
        var header = new ByteWriter(5);
        foreach (var packet in packets)
        {
            header.Clear();
            header.VarUInt32((uint)(packet.Id & PacketIdMask));
            payload.VarUInt32((uint)(header.Length + packet.Body.Length));
            payload.Bytes(header.WrittenSpan);
            payload.Bytes(packet.Body.Span);
        }

        var output = new ByteWriter(payload.Length + 16);
        output.U8(RakNet.RakNetIds.GamePacket);
        if (!compressionEnabled)
        {
            output.Bytes(payload.WrittenSpan);
        }
        else if (payload.Length < threshold)
        {
            output.U8((byte)CompressionAlgorithm.None);
            output.Bytes(payload.WrittenSpan);
        }
        else
        {
            output.U8((byte)CompressionAlgorithm.Flate);
            output.Bytes(Deflate(payload.WrittenSpan));
        }
        return output.ToArray();
    }

    /// <summary>Liest alle Pakete aus einem Batch (inklusive des führenden 0xFE).</summary>
    public static List<GamePacket> Decode(ReadOnlyMemory<byte> message, bool compressionEnabled)
    {
        var reader = new ByteReader(message);
        if (reader.U8() != RakNet.RakNetIds.GamePacket)
        {
            throw new ProtocolException("Kein Minecraft-Batch (erstes Byte ist nicht 0xFE).");
        }

        ReadOnlyMemory<byte> payload;
        if (!compressionEnabled)
        {
            payload = reader.Rest();
        }
        else
        {
            var algorithm = (CompressionAlgorithm)reader.U8();
            payload = algorithm switch
            {
                CompressionAlgorithm.None => reader.Rest(),
                CompressionAlgorithm.Flate => Inflate(reader.Rest()),
                _ => throw new ProtocolException($"Kompression {(byte)algorithm} wird nicht unterstützt."),
            };
        }

        var packets = new List<GamePacket>();
        var entries = new ByteReader(payload);
        while (entries.Remaining > 0)
        {
            var length = (int)entries.VarUInt32();
            var entry = new ByteReader(entries.Slice(length));
            var header = entry.VarUInt32();
            packets.Add(new GamePacket((int)(header & PacketIdMask), entry.Rest()));
        }
        return packets;
    }

    private static byte[] Deflate(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream(data.Length / 4 + 64);
        using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflate.Write(data);
        }
        return output.ToArray();
    }

    private static byte[] Inflate(ReadOnlyMemory<byte> data)
    {
        using var input = new MemoryStream(data.ToArray());
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = inflate.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > MaxDecompressedSize)
            {
                throw new ProtocolException("Entpackter Batch ist zu groß.");
            }
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
}
