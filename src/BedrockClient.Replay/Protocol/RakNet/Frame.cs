namespace BedrockClient.Replay.Protocol.RakNet;

/// <summary>Wie zuverlässig RakNet eine Nachricht zustellt.</summary>
internal enum Reliability : byte
{
    /// <summary>Kann verloren gehen, Reihenfolge egal (z. B. Ping-Antworten).</summary>
    Unreliable = 0,
    UnreliableSequenced = 1,
    /// <summary>Kommt sicher an, Reihenfolge egal.</summary>
    Reliable = 2,
    /// <summary>Kommt sicher und in der richtigen Reihenfolge an. Minecraft nutzt das für alle Spieldaten.</summary>
    ReliableOrdered = 3,
    ReliableSequenced = 4,
    UnreliableWithAckReceipt = 5,
    ReliableWithAckReceipt = 6,
    ReliableOrderedWithAckReceipt = 7,
}

/// <summary>
/// Ein "Frame": eine Nachricht (oder ein Stück davon) innerhalb eines Datagramms.
/// </summary>
/// <remarks>
/// Aufbau:
/// <code>
/// u8   Kopf: Zuverlässigkeit (Bits 5–7) | 0x10 wenn Stück einer geteilten Nachricht
/// u16  Länge des Inhalts in BITS (Big Endian)
/// u24  Nachrichtennummer       (nur zuverlässig)
/// u24  Sequenznummer           (nur "sequenced")
/// u24  Reihenfolgenummer + u8 Kanal (nur "ordered" oder "sequenced")
/// u32  Anzahl Stücke, u16 Stück-Gruppe, u32 Stücknummer (nur geteilt)
/// ...  Inhalt
/// </code>
/// </remarks>
internal sealed class Frame
{
    /// <summary>Größter möglicher Frame-Kopf (zuverlässig + geordnet + geteilt).</summary>
    public const int MaxHeaderSize = 1 + 2 + 3 + 3 + 4 + 10;

    public Reliability Reliability { get; init; }

    public uint MessageIndex { get; init; }

    public uint SequenceIndex { get; init; }

    public uint OrderIndex { get; init; }

    public byte OrderChannel { get; init; }

    public bool IsSplit { get; init; }

    public uint SplitCount { get; init; }

    public ushort SplitId { get; init; }

    public uint SplitIndex { get; init; }

    public ReadOnlyMemory<byte> Body { get; init; }

    public bool IsReliable => IsReliableType(Reliability);

    public bool IsSequenced => Reliability is Reliability.UnreliableSequenced or Reliability.ReliableSequenced;

    public bool IsOrdered => Reliability is Reliability.ReliableOrdered or Reliability.ReliableOrderedWithAckReceipt;

    public int EncodedSize => HeaderSize(Reliability, IsSplit) + Body.Length;

    public static bool IsReliableType(Reliability r) =>
        r is Reliability.Reliable or Reliability.ReliableOrdered or Reliability.ReliableSequenced
          or Reliability.ReliableWithAckReceipt or Reliability.ReliableOrderedWithAckReceipt;

    public static int HeaderSize(Reliability reliability, bool split)
    {
        var size = 3;
        if (IsReliableType(reliability))
        {
            size += 3;
        }
        if (reliability is Reliability.UnreliableSequenced or Reliability.ReliableSequenced)
        {
            size += 3;
        }
        if (reliability is Reliability.UnreliableSequenced or Reliability.ReliableSequenced
            or Reliability.ReliableOrdered or Reliability.ReliableOrderedWithAckReceipt)
        {
            size += 4;
        }
        if (split)
        {
            size += 10;
        }
        return size;
    }

    public void Write(ByteWriter writer)
    {
        var header = (byte)((byte)Reliability << 5);
        if (IsSplit)
        {
            header |= 0x10;
        }
        writer.U8(header);
        writer.U16BE(checked((ushort)(Body.Length * 8)));
        if (IsReliable)
        {
            writer.U24LE(MessageIndex);
        }
        if (IsSequenced)
        {
            writer.U24LE(SequenceIndex);
        }
        if (IsSequenced || IsOrdered)
        {
            writer.U24LE(OrderIndex);
            writer.U8(OrderChannel);
        }
        if (IsSplit)
        {
            writer.U32BE(SplitCount);
            writer.U16BE(SplitId);
            writer.U32BE(SplitIndex);
        }
        writer.Bytes(Body.Span);
    }

    public static Frame Read(ByteReader reader)
    {
        var header = reader.U8();
        var reliability = (Reliability)(header >> 5);
        var split = (header & 0x10) != 0;
        var bits = reader.U16BE();
        var length = (bits + 7) / 8;
        if (length == 0)
        {
            throw new ProtocolException("Frame ohne Inhalt.");
        }

        uint messageIndex = 0, sequenceIndex = 0, orderIndex = 0, splitCount = 0, splitIndex = 0;
        byte channel = 0;
        ushort splitId = 0;
        if (IsReliableType(reliability))
        {
            messageIndex = reader.U24LE();
        }
        var sequenced = reliability is Reliability.UnreliableSequenced or Reliability.ReliableSequenced;
        if (sequenced)
        {
            sequenceIndex = reader.U24LE();
        }
        if (sequenced || reliability is Reliability.ReliableOrdered or Reliability.ReliableOrderedWithAckReceipt)
        {
            orderIndex = reader.U24LE();
            channel = reader.U8();
        }
        if (split)
        {
            splitCount = reader.U32BE();
            splitId = reader.U16BE();
            splitIndex = reader.U32BE();
        }

        return new Frame
        {
            Reliability = reliability,
            MessageIndex = messageIndex,
            SequenceIndex = sequenceIndex,
            OrderIndex = orderIndex,
            OrderChannel = channel,
            IsSplit = split,
            SplitCount = splitCount,
            SplitId = splitId,
            SplitIndex = splitIndex,
            Body = reader.Slice(length),
        };
    }
}
