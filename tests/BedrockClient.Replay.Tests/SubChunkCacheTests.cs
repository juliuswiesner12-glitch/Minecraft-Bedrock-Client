using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.Bedrock;

namespace BedrockClient.Replay.Tests;

/// <summary>Blöcke nach dem Spulen: gemerkte Teil-Chunks beantworten neue Anfragen des Spiels.</summary>
public class SubChunkCacheTests
{
    [Fact]
    public void Request_around_another_center_gets_the_remembered_sub_chunks_with_new_offsets()
    {
        var cache = new SubChunkCache();
        // Damals: Mitte (3, 0, -20), Teil-Chunks bei (3, 0, -20) und (4, 1, -20).
        Assert.True(cache.Remember(Response(dimension: 0, (3, 0, -20), [((0, 0, 0), 0xAA), ((1, 1, 0), 0xBB)])));

        // Jetzt fragt das Spiel um (4, 0, -20) herum: (4, 1, -20) ist bekannt, (9, 9, 9) nicht.
        var answer = cache.Answer(Request(dimension: 0, (4, 0, -20), [(0, 1, 0), (5, 9, 29)]));

        Assert.NotNull(answer);
        Assert.Equal(PacketIds.SubChunk, answer.Value.Id);
        var expected = Response(dimension: 0, (4, 0, -20), [((0, 1, 0), 0xBB)]);
        Assert.Equal(expected, answer.Value.Body.ToArray());
    }

    [Fact]
    public void Unknown_sub_chunks_or_other_dimensions_get_no_answer()
    {
        var cache = new SubChunkCache();
        cache.Remember(Response(dimension: 0, (0, 0, 0), [((0, 0, 0), 1)]));

        Assert.Null(cache.Answer(Request(dimension: 0, (10, 0, 0), [(0, 0, 0)])));
        Assert.Null(cache.Answer(Request(dimension: 2, (0, 0, 0), [(0, 0, 0)]))); // Nether (ZigZag 1 → 2)
    }

    [Fact]
    public void Newer_data_replaces_older_and_broken_packets_change_nothing()
    {
        var cache = new SubChunkCache();
        cache.Remember(Response(0, (0, 0, 0), [((0, 0, 0), 1)]));
        cache.Remember(Response(0, (0, 0, 0), [((0, 0, 0), 2)]));
        Assert.False(cache.Remember(new byte[] { 0, 0, 1, 2 }));

        var answer = cache.Answer(Request(0, (0, 0, 0), [(0, 0, 0)]));
        Assert.Equal(Response(0, (0, 0, 0), [((0, 0, 0), 2)]), answer!.Value.Body.ToArray());
        Assert.Equal(1, cache.Count);
    }

    /// <summary>SubChunk mit Einträgen: Erfolg, Blockdaten = 3 Bytes (Wert), Höhenkarte vorhanden, sonst leer.</summary>
    private static byte[] Response(uint dimension, (int X, int Y, int Z) center, ((sbyte X, sbyte Y, sbyte Z) Offset, byte Value)[] entries)
    {
        var w = new ByteWriter();
        w.Bool(false);
        w.VarUInt32(dimension);
        w.I32LE(center.X);
        w.I32LE(center.Y);
        w.I32LE(center.Z);
        w.VarUInt32((uint)entries.Length);
        foreach (var (offset, value) in entries)
        {
            w.U8((byte)offset.X);
            w.U8((byte)offset.Y);
            w.U8((byte)offset.Z);
            w.U8(1);            // Erfolg
            w.Bool(true);       // Blockdaten vorhanden
            w.VarUInt32(3);
            w.Bytes([value, value, value]);
            w.U8(1);            // Höhenkarte: hat Daten
            w.Bool(true);
            for (var row = 0; row < 16; row++)
            {
                w.VarUInt32(16);
                w.Bytes(Enumerable.Repeat(value, 16).ToArray());
            }
            w.U8(0);            // Render-Höhenkarte: keine
            w.Bool(false);
            w.Bool(false);      // kein Blob-Hash
        }
        return w.ToArray();
    }

    private static byte[] Request(uint dimension, (int X, int Y, int Z) center, (sbyte X, sbyte Y, sbyte Z)[] offsets)
    {
        var w = new ByteWriter();
        w.VarUInt32(dimension);
        w.VarUInt32((uint)offsets.Length);
        foreach (var o in offsets)
        {
            w.U8((byte)o.X);
            w.U8((byte)o.Y);
            w.U8((byte)o.Z);
        }
        w.I32LE(center.X);
        w.I32LE(center.Y);
        w.I32LE(center.Z);
        return w.ToArray();
    }
}
