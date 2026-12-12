using System.Buffers.Binary;

namespace BedrockClient.Replay.Protocol.Bedrock;

/// <summary>
/// Merkt sich alle gesendeten Teil-Chunks ("SubChunk", Nummer 174) und beantwortet damit neue Anfragen des Spiels
/// ("SubChunkRequest", Nummer 175).
/// </summary>
/// <remarks>
/// <para>
/// Warum: In eigenen Welten schickt Minecraft die Blöcke nicht von selbst, sondern das Spiel fragt sie
/// Stück für Stück an, und der Server antwortet. Nach dem Zurückspulen geht die Aufnahme bis zur Zielstelle in einem
/// Rutsch raus, also kommen die aufgenommenen Antworten an, BEVOR das neue Spiel gefragt hat. Minecraft verwirft
/// unangeforderte Antworten, und man stand ohne Blöcke da (Franks Test). Mit diesem Speicher bekommt das Spiel auf
/// jede Anfrage sofort die passenden Blöcke aus der Aufnahme.
/// </para>
/// <para>
/// Gespeichert wird je Teil-Chunk (Dimension + absolute Position), weil das Spiel seine Anfragen um die eigene
/// Position herum stellt: Die Zuschauer-Kamera fragt also andere Ausschnitte an als damals der Spieler.
/// </para>
/// <para>Aufbau (wie gophertunnel, Protokoll 1.26.70):</para>
/// <code>
/// SubChunk:        bool Cache, varint Dimension, int32 X/Y/Z (Mitte), varuint Anzahl, Einträge
/// Eintrag:         int8 dX/dY/dZ, u8 Ergebnis, optional Bytes, u8 Höhenkarten-Art, optional Höhenkarte,
///                  u8 Render-Höhenkarten-Art, optional Höhenkarte, optional u64 Blob-Hash
/// Höhenkarte:      16 × (varuint 16, 16 Bytes)
/// SubChunkRequest: varint Dimension, varuint Anzahl, Anzahl × int8 dX/dY/dZ, int32 X/Y/Z (Mitte)
/// </code>
/// </remarks>
internal sealed class SubChunkCache
{
    private readonly Dictionary<(uint Dimension, int X, int Y, int Z), ReadOnlyMemory<byte>> _entries = new();

    /// <summary>Wie viele Teil-Chunks bekannt sind.</summary>
    public int Count => _entries.Count;

    /// <summary>Liest eine gesendete Antwort und merkt sich ihre Teil-Chunks (neuere ersetzen ältere).</summary>
    /// <returns><c>false</c>, wenn das Paket nicht lesbar war (dann bleibt alles, wie es war).</returns>
    public bool Remember(ReadOnlyMemory<byte> body)
    {
        try
        {
            var reader = new ByteReader(body);
            reader.Bool(); // Cache
            var dimension = reader.VarUInt32(); // ZigZag-kodiert, wird unverändert weitergegeben
            var (x, y, z) = Position(reader);
            var count = reader.VarUInt32();
            var found = new List<((uint, int, int, int) Key, ReadOnlyMemory<byte> Data)>((int)Math.Min(count, 1024));
            for (var i = 0u; i < count; i++)
            {
                var dx = (sbyte)reader.U8();
                var dy = (sbyte)reader.U8();
                var dz = (sbyte)reader.U8();
                var start = body.Length - reader.Remaining;
                SkipEntryRest(reader);
                var end = body.Length - reader.Remaining;
                found.Add(((dimension, x + dx, y + dy, z + dz), body[start..end]));
            }
            if (reader.Remaining != 0)
            {
                return false;
            }
            foreach (var (key, data) in found)
            {
                _entries[key] = data;
            }
            return true;
        }
        catch (ProtocolException)
        {
            return false;
        }
    }

    /// <summary>
    /// Baut die Antwort auf eine Anfrage des Spiels aus den gemerkten Teil-Chunks.
    /// <c>null</c>, wenn keiner der angefragten Teil-Chunks bekannt ist (dann kommt er später mit der Aufnahme).
    /// </summary>
    public GamePacket? Answer(ReadOnlyMemory<byte> request)
    {
        try
        {
            var reader = new ByteReader(request);
            var dimension = reader.VarUInt32();
            var count = reader.VarUInt32();
            var offsets = new (sbyte X, sbyte Y, sbyte Z)[Math.Min(count, 4096)];
            for (var i = 0; i < offsets.Length; i++)
            {
                offsets[i] = ((sbyte)reader.U8(), (sbyte)reader.U8(), (sbyte)reader.U8());
            }
            var (x, y, z) = Position(reader);

            var known = new List<((sbyte X, sbyte Y, sbyte Z) Offset, ReadOnlyMemory<byte> Data)>();
            foreach (var offset in offsets)
            {
                if (_entries.TryGetValue((dimension, x + offset.X, y + offset.Y, z + offset.Z), out var rest))
                {
                    known.Add((offset, rest));
                }
            }
            if (known.Count == 0)
            {
                return null;
            }

            var writer = new ByteWriter(64 + known.Sum(k => k.Data.Length + 3));
            writer.Bool(false);
            writer.VarUInt32(dimension);
            writer.I32LE(x);
            writer.I32LE(y);
            writer.I32LE(z);
            writer.VarUInt32((uint)known.Count);
            foreach (var (offset, rest) in known)
            {
                writer.U8((byte)offset.X);
                writer.U8((byte)offset.Y);
                writer.U8((byte)offset.Z);
                writer.Bytes(rest.Span);
            }
            return new GamePacket(PacketIds.SubChunk, writer.ToArray());
        }
        catch (ProtocolException)
        {
            return null;
        }
    }

    private static (int X, int Y, int Z) Position(ByteReader reader)
    {
        var x = BinaryPrimitives.ReadInt32LittleEndian(reader.Slice(4).Span);
        var y = BinaryPrimitives.ReadInt32LittleEndian(reader.Slice(4).Span);
        var z = BinaryPrimitives.ReadInt32LittleEndian(reader.Slice(4).Span);
        return (x, y, z);
    }

    /// <summary>Überspringt einen Eintrag ab dem Ergebnis-Byte (Versatz schon gelesen).</summary>
    private static void SkipEntryRest(ByteReader reader)
    {
        reader.U8(); // Ergebnis
        if (reader.Bool())
        {
            reader.LengthPrefixed(); // Blockdaten
        }
        reader.U8(); // Höhenkarten-Art
        if (reader.Bool())
        {
            SkipHeightMap(reader);
        }
        reader.U8(); // Render-Höhenkarten-Art
        if (reader.Bool())
        {
            SkipHeightMap(reader);
        }
        if (reader.Bool())
        {
            reader.Skip(8); // Blob-Hash
        }
    }

    private static void SkipHeightMap(ByteReader reader)
    {
        for (var row = 0; row < 16; row++)
        {
            if (reader.VarUInt32() != 16)
            {
                throw new ProtocolException("Höhenkarte: Zeile ohne 16 Werte.");
            }
            reader.Skip(16);
        }
    }
}
