using System.Net;
using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.Bedrock;
using BedrockClient.Replay.Protocol.RakNet;

namespace BedrockClient.Replay.Tests;

/// <summary>Bausteine des Netzwerkprotokolls: Zahlenformate, Frames, Bestätigungen, Batches.</summary>
public class ProtocolTests
{
    [Theory]
    [InlineData(0u, new byte[] { 0x00 })]
    [InlineData(127u, new byte[] { 0x7F })]
    [InlineData(128u, new byte[] { 0x80, 0x01 })]
    [InlineData(300u, new byte[] { 0xAC, 0x02 })]
    [InlineData(uint.MaxValue, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x0F })]
    public void VarUInt32_matches_known_encoding_and_round_trips(uint value, byte[] expected)
    {
        var writer = new ByteWriter();
        writer.VarUInt32(value);

        Assert.Equal(expected, writer.ToArray());
        Assert.Equal(value, new ByteReader(expected).VarUInt32());
    }

    [Fact]
    public void Reader_throws_instead_of_reading_past_the_end()
    {
        Assert.Throws<ProtocolException>(() => new ByteReader(new byte[] { 1, 2 }).U24LE());
        Assert.Throws<ProtocolException>(() => new ByteReader(new byte[] { 0x80, 0x80 }).VarUInt32());
    }

    [Fact]
    public void U24_is_little_endian()
    {
        var writer = new ByteWriter();
        writer.U24LE(0x123456);

        Assert.Equal(new byte[] { 0x56, 0x34, 0x12 }, writer.ToArray());
        Assert.Equal(0x123456u, new ByteReader(writer.ToArray()).U24LE());
    }

    [Fact]
    public void Ipv4_address_is_written_with_inverted_bytes()
    {
        var writer = new ByteWriter();
        writer.Address(new IPEndPoint(IPAddress.Loopback, 19132));

        // 127.0.0.1 → ~127, ~0, ~0, ~1; Port 19132 = 0x4ABC (Big Endian)
        Assert.Equal(new byte[] { 4, 0x80, 0xFF, 0xFF, 0xFE, 0x4A, 0xBC }, writer.ToArray());
        Assert.Equal(new IPEndPoint(IPAddress.Loopback, 19132), new ByteReader(writer.ToArray()).Address());
    }

    [Fact]
    public void Ipv6_address_round_trips()
    {
        var endPoint = new IPEndPoint(IPAddress.IPv6Loopback, 19133);
        var writer = new ByteWriter();
        writer.Address(endPoint);

        Assert.Equal(29, writer.Length);
        Assert.Equal(endPoint, new ByteReader(writer.ToArray()).Address());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void Frame_round_trips(byte reliabilityValue, bool split)
    {
        var reliability = (Reliability)reliabilityValue;
        var frame = new Frame
        {
            Reliability = reliability,
            MessageIndex = Frame.IsReliableType(reliability) ? 0xABCDEFu : 0,
            SequenceIndex = reliability == Reliability.ReliableSequenced ? 77u : 0,
            OrderIndex = 0x010203,
            OrderChannel = 0,
            IsSplit = split,
            SplitCount = split ? 3u : 0,
            SplitId = split ? (ushort)9 : (ushort)0,
            SplitIndex = split ? 2u : 0,
            Body = new byte[] { 1, 2, 3, 4, 5 },
        };
        var writer = new ByteWriter();
        frame.Write(writer);

        Assert.Equal(frame.EncodedSize, writer.Length);
        var read = Frame.Read(new ByteReader(writer.ToArray()));
        Assert.Equal(frame.Reliability, read.Reliability);
        Assert.Equal(frame.MessageIndex, read.MessageIndex);
        Assert.Equal(frame.SequenceIndex, read.SequenceIndex);
        Assert.Equal(frame.IsSplit, read.IsSplit);
        Assert.Equal(frame.SplitCount, read.SplitCount);
        Assert.Equal(frame.SplitId, read.SplitId);
        Assert.Equal(frame.SplitIndex, read.SplitIndex);
        Assert.Equal(frame.Body.ToArray(), read.Body.ToArray());
        if (reliability is Reliability.ReliableOrdered or Reliability.ReliableSequenced)
        {
            Assert.Equal(frame.OrderIndex, read.OrderIndex);
        }
    }

    [Fact]
    public void Frame_header_matches_raknet_layout()
    {
        var frame = new Frame { Reliability = Reliability.ReliableOrdered, MessageIndex = 1, OrderIndex = 2, Body = new byte[] { 0xFE } };
        var writer = new ByteWriter();
        frame.Write(writer);

        // 0x60 = ReliableOrdered << 5; Länge 8 Bit; Nachricht 1; Reihenfolge 2, Kanal 0; Inhalt
        Assert.Equal(new byte[] { 0x60, 0x00, 0x08, 1, 0, 0, 2, 0, 0, 0, 0xFE }, writer.ToArray());
    }

    [Fact]
    public void Acknowledgement_groups_consecutive_numbers_into_ranges()
    {
        var packets = Acknowledgement.Encode(0xC0, new uint[] { 5, 1, 2, 3, 9, 10, 2 }, 1464);

        var packet = Assert.Single(packets);
        Assert.Equal(new byte[]
        {
            0xC0, 0x00, 0x03,
            0x00, 1, 0, 0, 3, 0, 0,  // Bereich 1–3
            0x01, 5, 0, 0,           // einzeln 5
            0x00, 9, 0, 0, 10, 0, 0, // Bereich 9–10
        }, packet);

        var reader = new ByteReader(packet);
        reader.U8();
        Assert.Equal(new uint[] { 1, 2, 3, 5, 9, 10 }, Acknowledgement.Decode(reader));
    }

    [Fact]
    public void Acknowledgement_splits_into_several_packets_when_too_large()
    {
        var numbers = Enumerable.Range(0, 1000).Select(i => (uint)(i * 2)).ToList(); // keine Bereiche möglich
        var packets = Acknowledgement.Encode(0xC0, numbers, 100);

        Assert.True(packets.Count > 1);
        Assert.All(packets, p => Assert.True(p.Length <= 100));
        var decoded = packets.SelectMany(p =>
        {
            var reader = new ByteReader(p);
            reader.U8();
            return Acknowledgement.Decode(reader);
        });
        Assert.Equal(numbers, decoded);
    }

    [Fact]
    public void Batch_without_compression_has_no_algorithm_byte()
    {
        var batch = GameBatch.Encode([new GamePacket(193, new byte[] { 0, 0, 8, 0xD3 })], compressionEnabled: false, threshold: 0);

        // 0xFE, Länge 6, Kopf 193 als VarInt (0xC1 0x01), Inhalt
        Assert.Equal(new byte[] { 0xFE, 6, 0xC1, 0x01, 0, 0, 8, 0xD3 }, batch);
        var packet = Assert.Single(GameBatch.Decode(batch, compressionEnabled: false));
        Assert.Equal(193, packet.Id);
    }

    [Fact]
    public void Small_batch_below_threshold_is_marked_uncompressed()
    {
        var batch = GameBatch.Encode([new GamePacket(2, new byte[4])], compressionEnabled: true, threshold: 256);

        Assert.Equal(0xFE, batch[0]);
        Assert.Equal(0xFF, batch[1]);
        Assert.Equal(2, Assert.Single(GameBatch.Decode(batch, compressionEnabled: true)).Id);
    }

    [Fact]
    public void Compressed_batch_round_trips_several_packets()
    {
        var packets = Enumerable.Range(0, 50)
            .Select(i => new GamePacket(i * 7 % 400, Enumerable.Repeat((byte)i, 100 + i * 37).ToArray()))
            .ToList();

        var batch = GameBatch.Encode(packets, compressionEnabled: true, threshold: 1);

        Assert.Equal(0x00, batch[1]); // Flate
        Assert.True(batch.Length < packets.Sum(p => p.Body.Length));
        var decoded = GameBatch.Decode(batch, compressionEnabled: true);
        Assert.Equal(packets.Select(p => p.Id), decoded.Select(p => p.Id));
        Assert.Equal(packets.Select(p => p.Body.ToArray()), decoded.Select(p => p.Body.ToArray()));
    }

    [Fact]
    public void Unsupported_compression_is_rejected()
    {
        Assert.Throws<ProtocolException>(() => GameBatch.Decode(new byte[] { 0xFE, 0x01, 0x00 }, compressionEnabled: true));
    }
}
