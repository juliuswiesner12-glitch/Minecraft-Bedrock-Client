using System.Net;
using System.Net.Sockets;
using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.Bedrock;
using BedrockClient.Replay.Protocol.RakNet;

namespace BedrockClient.Replay.Tests.Support;

/// <summary>
/// Ein minimaler RakNet-CLIENT für Tests: verhält sich wie Minecraft beim Verbinden mit einem Server.
/// </summary>
/// <remarks>
/// Kann absichtlich empfangene Datagramme "verlieren" (<see cref="DropDatagram"/>): Sie werden weder
/// verarbeitet noch bestätigt. So prüfen wir, dass der Server verlorene Daten erneut sendet.
/// </remarks>
internal sealed class TestRakNetClient : IDisposable
{
    private const int Mtu = 1492;

    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly IPEndPoint _server;
    private readonly long _guid = -Random.Shared.NextInt64(1, long.MaxValue);
    private readonly Queue<byte[]> _messages = new();
    private readonly HashSet<uint> _seenMessageIndices = new();
    private readonly Dictionary<ushort, byte[]?[]> _splits = new();
    private readonly Dictionary<uint, byte[]> _orderQueue = new();
    private uint _expectedOrderIndex;
    private uint _seq;
    private uint _messageIndex;
    private uint _orderIndex;
    private int _received;

    public TestRakNetClient(int port)
    {
        _server = new IPEndPoint(IPAddress.Loopback, port);
    }

    /// <summary>Gibt für die n-te empfangene Datagramm-Nummer an, ob es "verloren geht".</summary>
    public Func<int, bool> DropDatagram { get; set; } = _ => false;

    /// <summary>Kompression aktiv (nach NetworkSettings)?</summary>
    public bool Compression { get; set; }

    public int DroppedDatagrams { get; private set; }

    public byte[] SendOffline(byte[] packet, byte expectedReply)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            _udp.Send(packet, _server);
            var deadline = DateTime.UtcNow.AddSeconds(1);
            while (DateTime.UtcNow < deadline)
            {
                var reply = ReceiveRaw(deadline);
                if (reply is not null && reply[0] == expectedReply)
                {
                    return reply;
                }
            }
        }
        throw new TimeoutException($"Keine Antwort 0x{expectedReply:X2}.");
    }

    /// <summary>Kompletter RakNet-Verbindungsaufbau wie bei Minecraft.</summary>
    public void Connect()
    {
        var ocr1 = new byte[Mtu - 28];
        ocr1[0] = RakNetIds.OpenConnectionRequest1;
        RakNetIds.Magic.CopyTo(ocr1.AsSpan(1));
        ocr1[17] = RakNetIds.ProtocolVersion;
        var reply1 = new ByteReader(SendOffline(ocr1, RakNetIds.OpenConnectionReply1));
        reply1.Skip(1 + 16 + 8);
        Assert.False(reply1.Bool()); // keine Security
        Assert.Equal(Mtu, reply1.U16BE());

        var ocr2 = new ByteWriter();
        ocr2.U8(RakNetIds.OpenConnectionRequest2);
        ocr2.Bytes(RakNetIds.Magic);
        ocr2.Address(_server);
        ocr2.U16BE(Mtu);
        ocr2.I64BE(_guid);
        SendOffline(ocr2.ToArray(), RakNetIds.OpenConnectionReply2);

        var request = new ByteWriter();
        request.U8(RakNetIds.ConnectionRequest);
        request.I64BE(_guid);
        request.I64BE(1234);
        request.Bool(false);
        SendMessage(request.ToArray());

        var accepted = WaitForMessage(m => m[0] == RakNetIds.ConnectionRequestAccepted, TimeSpan.FromSeconds(5));
        var reader = new ByteReader(accepted);
        reader.U8();
        Assert.Equal(((IPEndPoint)_udp.Client.LocalEndPoint!).Port, reader.Address().Port);
        reader.U16BE();
        for (var i = 0; i < 20; i++)
        {
            reader.Address();
        }
        Assert.Equal(1234, reader.I64BE()); // unsere Anfragezeit kommt zurück
        reader.I64BE();
        Assert.Equal(0, reader.Remaining);

        var incoming = new ByteWriter();
        incoming.U8(RakNetIds.NewIncomingConnection);
        incoming.Address(_server);
        SendMessage(incoming.ToArray());
    }

    /// <summary>Schickt ein Minecraft-Paket (als eigenen Batch).</summary>
    public void SendGamePacket(int id, byte[] body) =>
        SendMessage(GameBatch.Encode([new GamePacket(id, body)], Compression, threshold: 1));

    /// <summary>Wartet auf Minecraft-Pakete, bis <paramref name="count"/> beisammen sind.</summary>
    public List<GamePacket> ReceiveGamePackets(int count, TimeSpan timeout)
    {
        var packets = new List<GamePacket>();
        var deadline = DateTime.UtcNow + timeout;
        while (packets.Count < count)
        {
            var message = WaitForMessage(m => m[0] == RakNetIds.GamePacket, deadline - DateTime.UtcNow);
            var compressedBefore = Compression;
            foreach (var packet in GameBatch.Decode(message, compressedBefore))
            {
                packets.Add(packet);
                if (packet.Id == PacketIds.NetworkSettings)
                {
                    Compression = true; // ab jetzt komprimiert (wie im Spiel)
                }
            }
        }
        return packets;
    }

    public void SendMessage(byte[] message)
    {
        var frame = new Frame
        {
            Reliability = Reliability.ReliableOrdered,
            MessageIndex = _messageIndex++,
            OrderIndex = _orderIndex++,
            Body = message,
        };
        // Für Tests reicht: Nachrichten passen immer in ein Datagramm (sonst teilen wie der Server).
        var maxBody = Mtu - 28 - 4 - Frame.MaxHeaderSize;
        if (message.Length > maxBody)
        {
            var count = (message.Length + maxBody - 1) / maxBody;
            var order = frame.OrderIndex;
            _messageIndex--;
            for (var i = 0; i < count; i++)
            {
                var start = i * maxBody;
                SendFrame(new Frame
                {
                    Reliability = Reliability.ReliableOrdered,
                    MessageIndex = _messageIndex++,
                    OrderIndex = order,
                    IsSplit = true,
                    SplitCount = (uint)count,
                    SplitId = 7,
                    SplitIndex = (uint)i,
                    Body = message.AsMemory(start, Math.Min(maxBody, message.Length - start)),
                });
            }
            return;
        }
        SendFrame(frame);
    }

    private void SendFrame(Frame frame)
    {
        var writer = new ByteWriter();
        writer.U8(RakNetIds.FlagDatagram);
        writer.U24LE(_seq++);
        frame.Write(writer);
        _udp.Send(writer.ToArray(), _server);
    }

    private byte[] WaitForMessage(Func<byte[], bool> match, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            while (_messages.Count > 0)
            {
                var message = _messages.Dequeue();
                if (match(message))
                {
                    return message;
                }
            }
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Erwartete Nachricht kam nicht.");
            }
            var datagram = ReceiveRaw(deadline);
            if (datagram is not null && (datagram[0] & RakNetIds.FlagDatagram) != 0)
            {
                HandleDatagram(datagram);
            }
        }
    }

    private void HandleDatagram(byte[] data)
    {
        if ((data[0] & (RakNetIds.FlagAck | RakNetIds.FlagNack)) != 0)
        {
            return; // Wir senden nur wenig; Bestätigungen vom Server brauchen wir im Test nicht.
        }
        if (DropDatagram(_received++))
        {
            DroppedDatagrams++;
            return;
        }
        var reader = new ByteReader(data);
        reader.U8();
        var seq = reader.U24LE();
        foreach (var ack in Acknowledgement.Encode(RakNetIds.FlagDatagram | RakNetIds.FlagAck, [seq], Mtu))
        {
            _udp.Send(ack, _server);
        }
        while (reader.Remaining > 0)
        {
            var frame = Frame.Read(reader);
            if (frame.IsReliable && !_seenMessageIndices.Add(frame.MessageIndex))
            {
                continue;
            }
            var body = frame.Body.ToArray();
            if (frame.IsSplit)
            {
                if (!_splits.TryGetValue(frame.SplitId, out var parts))
                {
                    parts = new byte[]?[frame.SplitCount];
                    _splits[frame.SplitId] = parts;
                }
                parts[frame.SplitIndex] = body;
                if (parts.Any(p => p is null))
                {
                    continue;
                }
                _splits.Remove(frame.SplitId);
                body = parts.SelectMany(p => p!).ToArray();
            }
            if (!frame.IsOrdered)
            {
                _messages.Enqueue(body);
                continue;
            }
            _orderQueue[frame.OrderIndex] = body;
            while (_orderQueue.Remove(_expectedOrderIndex, out var next))
            {
                _messages.Enqueue(next);
                _expectedOrderIndex++;
            }
        }
    }

    private byte[]? ReceiveRaw(DateTime deadline)
    {
        var remaining = deadline - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            return null;
        }
        _udp.Client.ReceiveTimeout = Math.Max(1, (int)remaining.TotalMilliseconds);
        try
        {
            IPEndPoint? from = null;
            return _udp.Receive(ref from);
        }
        catch (SocketException)
        {
            return null;
        }
    }

    public void Dispose() => _udp.Dispose();
}
