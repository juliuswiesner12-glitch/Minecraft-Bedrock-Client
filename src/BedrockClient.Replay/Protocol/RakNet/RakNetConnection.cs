using System.Net;

namespace BedrockClient.Replay.Protocol.RakNet;

/// <summary>
/// Eine RakNet-Verbindung zu genau einem Spiel (Server-Seite).
/// </summary>
/// <remarks>
/// <para>
/// Aufgaben: Datagramme lesen, bestätigen (ACK), fehlende erneut senden, große Nachrichten in Stücke teilen
/// und empfangene Stücke wieder zusammensetzen, die Reihenfolge einhalten und den Verbindungsaufbau
/// (ConnectionRequest → Accepted → NewIncomingConnection) beantworten.
/// </para>
/// <para>
/// Die Klasse ist NICHT threadsicher. Der <see cref="ReplayServer"/> ruft alles aus einem einzigen Thread auf.
/// Zeit kommt immer von außen (<c>now</c> in Millisekunden), damit Tests sie steuern können.
/// </para>
/// <para>
/// Senderate: ein einfaches "Fenster" begrenzt, wie viele Datagramme gleichzeitig unbestätigt unterwegs sind.
/// Es wächst mit jeder Bestätigung und halbiert sich bei Verlust (wie bei TCP). So überfluten wir das Spiel
/// nicht, wenn zu Beginn viele Megabyte an Chunks auf einmal fällig sind.
/// </para>
/// </remarks>
internal sealed class RakNetConnection
{
    private const int MinWindow = 16;
    private const int MaxWindow = 2048;
    private const int StartWindow = 64;
    private const long PingIntervalMs = 2000;
    private const long TimeoutMs = 15000;
    private const int MaxSplitCount = 8192;
    private const int MaxConcurrentSplits = 64;
    private const int OrderChannels = 32;

    private readonly Action<byte[]> _sendRaw;
    private readonly int _maxDatagramSize;

    // ---- Senden ----
    private readonly LinkedList<Frame> _sendQueue = new();
    private readonly Dictionary<uint, SentDatagram> _inFlight = new();
    private readonly uint[] _orderIndexOut = new uint[OrderChannels];
    private uint _nextDatagramSeq;
    private uint _nextMessageIndex;
    private ushort _nextSplitId;
    private double _window = StartWindow;
    private double _smoothedRttMs = 50;
    private long _lastPingSentMs;

    // ---- Empfangen ----
    private readonly List<uint> _pendingAcks = new();
    private readonly HashSet<uint> _receivedMessageIndices = new();
    private uint _lowestUnreceivedMessageIndex;
    private readonly Dictionary<ushort, SplitAssembly> _splits = new();
    private readonly uint[] _orderIndexIn = new uint[OrderChannels];
    private readonly Dictionary<uint, ReadOnlyMemory<byte>>[] _orderQueues =
        Enumerable.Range(0, OrderChannels).Select(_ => new Dictionary<uint, ReadOnlyMemory<byte>>()).ToArray();
    private long _lastReceiveMs;

    public RakNetConnection(IPEndPoint remote, int mtu, Action<byte[]> sendRaw, long now)
    {
        Remote = remote;
        Mtu = Math.Clamp(mtu, RakNetIds.MinMtu, RakNetIds.MaxMtu);
        _sendRaw = sendRaw;
        _maxDatagramSize = Mtu - RakNetIds.UdpIpHeaderSize;
        _lastReceiveMs = now;
        _lastPingSentMs = now;
    }

    /// <summary>Adresse des Spiels.</summary>
    public IPEndPoint Remote { get; }

    /// <summary>Ausgehandelte Paketgröße (inklusive IP- und UDP-Kopf).</summary>
    public int Mtu { get; }

    /// <summary>true nach "NewIncomingConnection": Ab jetzt schickt das Spiel Minecraft-Daten.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>Verbindung beendet (Spiel hat sich abgemeldet oder antwortet nicht mehr).</summary>
    public bool IsClosed { get; private set; }

    /// <summary>Warum die Verbindung endete (für die Anzeige).</summary>
    public string? CloseReason { get; private set; }

    /// <summary>Nachrichten, die noch auf ihren Versand warten (für Gegendruck beim Abspielen).</summary>
    public int QueuedFrames => _sendQueue.Count;

    /// <summary>Datagramme, die gesendet, aber noch nicht bestätigt sind.</summary>
    public int InFlight => _inFlight.Count;

    /// <summary>Statistik: wie oft wir ein Datagramm erneut senden mussten.</summary>
    public long Resends { get; private set; }

    /// <summary>Statistik: gesendete Bytes (alle Datagramme).</summary>
    public long BytesSent { get; private set; }

    /// <summary>Wird für jede vollständige Minecraft-Nachricht (erstes Byte 0xFE) aufgerufen.</summary>
    public event Action<ReadOnlyMemory<byte>>? GameMessage;

    /// <summary>Wird einmal aufgerufen, sobald die Verbindung steht.</summary>
    public event Action? Connected;

    /// <summary>Verarbeitet ein empfangenes Datagramm (erstes Byte hat Bit 0x80 gesetzt).</summary>
    public void HandleDatagram(ReadOnlyMemory<byte> data, long now)
    {
        if (IsClosed || data.Length == 0)
        {
            return;
        }
        _lastReceiveMs = now;
        var reader = new ByteReader(data);
        var header = reader.U8();
        if ((header & RakNetIds.FlagAck) != 0)
        {
            HandleAck(Acknowledgement.Decode(reader), now);
            return;
        }
        if ((header & RakNetIds.FlagNack) != 0)
        {
            HandleNack(Acknowledgement.Decode(reader), now);
            return;
        }

        var seq = reader.U24LE();
        _pendingAcks.Add(seq);
        while (reader.Remaining > 0)
        {
            HandleFrame(Frame.Read(reader), now);
            if (IsClosed)
            {
                return;
            }
        }
    }

    /// <summary>Stellt eine Nachricht zum Senden ein. Große Nachrichten werden automatisch geteilt.</summary>
    public void Send(ReadOnlyMemory<byte> message, Reliability reliability = Reliability.ReliableOrdered)
    {
        if (IsClosed)
        {
            return;
        }
        var ordered = reliability is Reliability.ReliableOrdered or Reliability.ReliableOrderedWithAckReceipt;
        var orderIndex = ordered ? _orderIndexOut[0]++ & 0xFFFFFF : 0;

        var maxBody = _maxDatagramSize - 4 - Frame.HeaderSize(reliability, split: false);
        if (message.Length <= maxBody)
        {
            _sendQueue.AddLast(new Frame
            {
                Reliability = reliability,
                MessageIndex = Frame.IsReliableType(reliability) ? NextMessageIndex() : 0,
                OrderIndex = orderIndex,
                Body = message,
            });
            return;
        }

        if (!Frame.IsReliableType(reliability))
        {
            // Unzuverlässige Nachrichten dürfen nicht geteilt werden; so große schicken wir nie.
            throw new InvalidOperationException("Unzuverlässige Nachricht ist zu groß für ein Datagramm.");
        }
        var pieceSize = _maxDatagramSize - 4 - Frame.MaxHeaderSize;
        var count = (message.Length + pieceSize - 1) / pieceSize;
        var splitId = _nextSplitId++;
        for (var i = 0; i < count; i++)
        {
            var start = i * pieceSize;
            _sendQueue.AddLast(new Frame
            {
                Reliability = reliability,
                MessageIndex = NextMessageIndex(),
                OrderIndex = orderIndex,
                IsSplit = true,
                SplitCount = (uint)count,
                SplitId = splitId,
                SplitIndex = (uint)i,
                Body = message.Slice(start, Math.Min(pieceSize, message.Length - start)),
            });
        }
    }

    /// <summary>Regelmäßig aufrufen (etwa alle 5–10 ms): bestätigt, sendet nach, sendet Wartendes.</summary>
    public void Tick(long now)
    {
        if (IsClosed)
        {
            return;
        }
        if (now - _lastReceiveMs > TimeoutMs)
        {
            Close("Das Spiel antwortet nicht mehr (Zeitüberschreitung).");
            return;
        }

        FlushAcks();
        ResendExpired(now);

        if (IsConnected && now - _lastPingSentMs >= PingIntervalMs)
        {
            // Lebenszeichen, damit das Spiel die Verbindung nicht für tot hält, falls gerade nichts gesendet wird.
            _lastPingSentMs = now;
            var ping = new ByteWriter(9);
            ping.U8(RakNetIds.ConnectedPing);
            ping.I64BE(now);
            Send(ping.ToArray(), Reliability.Unreliable);
        }

        SendQueued(now);
    }

    /// <summary>Meldet die Verbindung höflich ab (das Spiel zeigt dann "Verbindung getrennt").</summary>
    public void Disconnect(long now)
    {
        if (IsClosed)
        {
            return;
        }
        Send(new[] { RakNetIds.DisconnectNotification }, Reliability.Reliable);
        SendQueued(now);
        Close("Vom Kairo Client beendet.");
    }

    private uint NextMessageIndex() => _nextMessageIndex++ & 0xFFFFFF;

    private void Close(string reason)
    {
        if (IsClosed)
        {
            return;
        }
        IsClosed = true;
        CloseReason = reason;
        _sendQueue.Clear();
        _inFlight.Clear();
    }

    // ------------------------------------------------------------------ Empfangen

    private void HandleFrame(Frame frame, long now)
    {
        if (frame.IsReliable && !MarkReceived(frame.MessageIndex))
        {
            return; // doppelt (das Spiel hat nachgesendet, wir hatten es schon)
        }

        ReadOnlyMemory<byte> body;
        if (frame.IsSplit)
        {
            var complete = AddSplit(frame);
            if (complete is null)
            {
                return;
            }
            body = complete.Value;
        }
        else
        {
            body = frame.Body;
        }

        if (frame.IsOrdered)
        {
            DeliverOrdered(frame.OrderChannel, frame.OrderIndex, body, now);
        }
        else
        {
            HandleMessage(body, now);
        }
    }

    /// <summary>Merkt sich eine Nachrichtennummer. false, wenn sie schon einmal ankam.</summary>
    private bool MarkReceived(uint index)
    {
        if (index < _lowestUnreceivedMessageIndex || !_receivedMessageIndices.Add(index))
        {
            return false;
        }
        while (_receivedMessageIndices.Remove(_lowestUnreceivedMessageIndex))
        {
            _lowestUnreceivedMessageIndex++;
        }
        return true;
    }

    private ReadOnlyMemory<byte>? AddSplit(Frame frame)
    {
        if (frame.SplitCount == 0 || frame.SplitCount > MaxSplitCount || frame.SplitIndex >= frame.SplitCount)
        {
            throw new ProtocolException($"Ungültige geteilte Nachricht ({frame.SplitIndex}/{frame.SplitCount}).");
        }
        if (!_splits.TryGetValue(frame.SplitId, out var assembly))
        {
            if (_splits.Count >= MaxConcurrentSplits)
            {
                throw new ProtocolException("Zu viele unvollständige geteilte Nachrichten.");
            }
            assembly = new SplitAssembly((int)frame.SplitCount);
            _splits[frame.SplitId] = assembly;
        }
        if (assembly.Parts.Length != frame.SplitCount)
        {
            throw new ProtocolException("Geteilte Nachricht: Stückzahl passt nicht.");
        }
        if (assembly.Parts[frame.SplitIndex] is null)
        {
            assembly.Parts[frame.SplitIndex] = frame.Body.ToArray();
            assembly.Received++;
        }
        if (assembly.Received < assembly.Parts.Length)
        {
            return null;
        }
        _splits.Remove(frame.SplitId);
        var total = new byte[assembly.Parts.Sum(p => p!.Length)];
        var offset = 0;
        foreach (var part in assembly.Parts)
        {
            part!.CopyTo(total, offset);
            offset += part!.Length;
        }
        return total;
    }

    private void DeliverOrdered(byte channel, uint index, ReadOnlyMemory<byte> body, long now)
    {
        if (channel >= OrderChannels)
        {
            throw new ProtocolException($"Ungültiger Reihenfolge-Kanal {channel}.");
        }
        var expected = _orderIndexIn[channel];
        if (index < expected)
        {
            return; // alt
        }
        if (index > expected)
        {
            _orderQueues[channel][index] = body; // zu früh: warten, bis die Lücke gefüllt ist
            return;
        }
        HandleMessage(body, now);
        _orderIndexIn[channel] = ++expected;
        while (!IsClosed && _orderQueues[channel].Remove(expected, out var next))
        {
            HandleMessage(next, now);
            _orderIndexIn[channel] = ++expected;
        }
    }

    private void HandleMessage(ReadOnlyMemory<byte> body, long now)
    {
        if (body.Length == 0)
        {
            return;
        }
        var reader = new ByteReader(body);
        switch (reader.U8())
        {
            case RakNetIds.ConnectionRequest:
                {
                    reader.I64BE(); // GUID des Spiels
                    var requestTime = reader.I64BE();
                    var reply = new ByteWriter(200);
                    reply.U8(RakNetIds.ConnectionRequestAccepted);
                    reply.Address(Remote);
                    reply.U16BE(0); // System-Index
                    for (var i = 0; i < 20; i++)
                    {
                        reply.EmptyAddress(); // Bedrock erwartet 20 "interne Adressen"
                    }
                    reply.I64BE(requestTime);
                    reply.I64BE(now);
                    Send(reply.ToArray(), Reliability.ReliableOrdered);
                    break;
                }
            case RakNetIds.NewIncomingConnection:
                if (!IsConnected)
                {
                    IsConnected = true;
                    Connected?.Invoke();
                }
                break;
            case RakNetIds.ConnectedPing:
                {
                    var pingTime = reader.I64BE();
                    var pong = new ByteWriter(17);
                    pong.U8(RakNetIds.ConnectedPong);
                    pong.I64BE(pingTime);
                    pong.I64BE(now);
                    Send(pong.ToArray(), Reliability.Unreliable);
                    break;
                }
            case RakNetIds.ConnectedPong:
                break;
            case RakNetIds.DetectLostConnections:
                {
                    var ping = new ByteWriter(9);
                    ping.U8(RakNetIds.ConnectedPing);
                    ping.I64BE(now);
                    Send(ping.ToArray(), Reliability.Unreliable);
                    break;
                }
            case RakNetIds.DisconnectNotification:
                Close("Das Spiel hat die Verbindung beendet.");
                break;
            case RakNetIds.GamePacket:
                if (IsConnected)
                {
                    GameMessage?.Invoke(body);
                }
                break;
            default:
                break; // unbekannt: ignorieren (wie andere Server auch)
        }
    }

    // ------------------------------------------------------------------ Senden

    private void FlushAcks()
    {
        if (_pendingAcks.Count == 0)
        {
            return;
        }
        foreach (var packet in Acknowledgement.Encode(
                     RakNetIds.FlagDatagram | RakNetIds.FlagAck, _pendingAcks, _maxDatagramSize))
        {
            Transmit(packet);
        }
        _pendingAcks.Clear();
    }

    private void HandleAck(List<uint> numbers, long now)
    {
        foreach (var seq in numbers)
        {
            if (_inFlight.Remove(seq, out var sent))
            {
                if (!sent.WasResent)
                {
                    var rtt = now - sent.SentAtMs;
                    _smoothedRttMs = (_smoothedRttMs * 7 + rtt) / 8;
                }
                // Fenster wächst: bis MaxWindow, langsamer je größer es ist.
                _window = Math.Min(MaxWindow, _window + Math.Max(1.0, 64.0 / _window));
            }
        }
    }

    private void HandleNack(List<uint> numbers, long now)
    {
        var lost = false;
        foreach (var seq in numbers)
        {
            if (_inFlight.Remove(seq, out var sent))
            {
                Retransmit(sent, now);
                lost = true;
            }
        }
        if (lost)
        {
            _window = Math.Max(MinWindow, _window / 2);
        }
    }

    private void ResendExpired(long now)
    {
        if (_inFlight.Count == 0)
        {
            return;
        }
        var timeout = (long)Math.Clamp(_smoothedRttMs * 2 + 50, 150, 1000);
        List<uint>? expired = null;
        foreach (var (seq, sent) in _inFlight)
        {
            if (now - sent.SentAtMs > timeout)
            {
                (expired ??= new()).Add(seq);
            }
        }
        if (expired is null)
        {
            return;
        }
        foreach (var seq in expired)
        {
            if (_inFlight.Remove(seq, out var sent))
            {
                Retransmit(sent, now);
            }
        }
        _window = Math.Max(MinWindow, _window / 2);
    }

    /// <summary>
    /// Sendet die Frames eines verlorenen Datagramms erneut, mit NEUER Datagramm-Nummer
    /// (Nachrichtennummern bleiben gleich, daran erkennt das Spiel Doppelte).
    /// </summary>
    private void Retransmit(SentDatagram sent, long now)
    {
        var reliable = sent.Frames.Where(f => f.IsReliable).ToList();
        if (reliable.Count == 0)
        {
            return;
        }
        Resends++;
        SendDatagram(reliable, now, resent: true);
    }

    private void SendQueued(long now)
    {
        while (_sendQueue.Count > 0 && _inFlight.Count < (int)_window)
        {
            var frames = new List<Frame>();
            var size = 4;
            while (_sendQueue.First is { } node && (frames.Count == 0 || size + node.Value.EncodedSize <= _maxDatagramSize))
            {
                frames.Add(node.Value);
                size += node.Value.EncodedSize;
                _sendQueue.RemoveFirst();
            }
            SendDatagram(frames, now, resent: false);
        }
    }

    private void SendDatagram(List<Frame> frames, long now, bool resent)
    {
        var seq = _nextDatagramSeq++ & 0xFFFFFF;
        var writer = new ByteWriter(_maxDatagramSize);
        writer.U8(RakNetIds.FlagDatagram | RakNetIds.FlagNeedsBAndAS);
        writer.U24LE(seq);
        foreach (var frame in frames)
        {
            frame.Write(writer);
        }
        Transmit(writer.ToArray());

        // Nur Datagramme mit zuverlässigem Inhalt brauchen eine Bestätigung.
        if (frames.Any(f => f.IsReliable))
        {
            _inFlight[seq] = new SentDatagram(frames, now, resent);
        }
    }

    private void Transmit(byte[] datagram)
    {
        BytesSent += datagram.Length;
        _sendRaw(datagram);
    }

    private sealed record SentDatagram(List<Frame> Frames, long SentAtMs, bool WasResent);

    private sealed class SplitAssembly(int count)
    {
        public byte[]?[] Parts { get; } = new byte[]?[count];

        public int Received { get; set; }
    }
}
