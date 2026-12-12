using System.Buffers.Binary;
using System.Net;

namespace BedrockClient.Replay.Protocol;

/// <summary>Ein empfangenes Paket war kaputt oder unvollständig.</summary>
public sealed class ProtocolException(string message) : Exception(message);

/// <summary>
/// Liest Bytes der Reihe nach. Gegenstück zu <see cref="ByteWriter"/>.
/// Liest nie über das Ende hinaus, sondern wirft dann <see cref="ProtocolException"/>.
/// </summary>
internal sealed class ByteReader(ReadOnlyMemory<byte> data)
{
    private readonly ReadOnlyMemory<byte> _data = data;

    /// <summary>Aktuelle Leseposition.</summary>
    public int Position { get; set; }

    /// <summary>Wie viele Bytes noch übrig sind.</summary>
    public int Remaining => _data.Length - Position;

    public byte U8() => Take(1)[0];

    public bool Bool() => U8() != 0;

    public ushort U16BE() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));

    public ushort U16LE() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public uint U24LE()
    {
        var span = Take(3);
        return (uint)(span[0] | (span[1] << 8) | (span[2] << 16));
    }

    public uint U32BE() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));

    public int I32BE() => BinaryPrimitives.ReadInt32BigEndian(Take(4));

    public uint U32LE() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public long I64BE() => BinaryPrimitives.ReadInt64BigEndian(Take(8));

    /// <summary>Vorzeichenlose VarInt mit höchstens 5 Bytes (32 Bit).</summary>
    public uint VarUInt32()
    {
        uint value = 0;
        for (var shift = 0; shift < 35; shift += 7)
        {
            var b = U8();
            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return value;
            }
        }
        throw new ProtocolException("VarInt ist länger als 5 Bytes.");
    }

    public long I64LE() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

    public float F32LE() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    /// <summary>Vorzeichenlose VarInt mit höchstens 10 Bytes (64 Bit), z. B. Laufzeit-Nummern von Figuren.</summary>
    public ulong VarUInt64()
    {
        ulong value = 0;
        for (var shift = 0; shift < 70; shift += 7)
        {
            var b = U8();
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return value;
            }
        }
        throw new ProtocolException("VarLong ist länger als 10 Bytes.");
    }

    /// <summary>VarInt mit Vorzeichen ("ZigZag": 0, -1, 1, -2, ... werden zu 0, 1, 2, 3, ...).</summary>
    public int VarInt32()
    {
        var raw = VarUInt32();
        return (int)(raw >> 1) ^ -(int)(raw & 1);
    }

    /// <summary>64-Bit-VarInt mit Vorzeichen (ZigZag), z. B. eindeutige Nummern von Figuren.</summary>
    public long VarInt64()
    {
        var raw = VarUInt64();
        return (long)(raw >> 1) ^ -(long)(raw & 1);
    }

    /// <summary>Minecraft-Zeichenkette bzw. Byte-Folge: Länge als VarInt, dann die Bytes.</summary>
    public ReadOnlyMemory<byte> LengthPrefixed() => Slice(checked((int)VarUInt32()));

    /// <summary>Minecraft-Zeichenkette als Text (UTF-8).</summary>
    public string String() => System.Text.Encoding.UTF8.GetString(LengthPrefixed().Span);

    /// <summary>Die nächsten <paramref name="count"/> Bytes als eigener Speicherbereich (ohne Kopie).</summary>
    public ReadOnlyMemory<byte> Slice(int count)
    {
        if (count < 0 || count > Remaining)
        {
            throw new ProtocolException($"Paket zu kurz: {count} Bytes erwartet, nur {Remaining} übrig.");
        }
        var slice = _data.Slice(Position, count);
        Position += count;
        return slice;
    }

    /// <summary>Alle restlichen Bytes.</summary>
    public ReadOnlyMemory<byte> Rest() => Slice(Remaining);

    public void Skip(int count) => Slice(count);

    /// <summary>RakNet-Adresse (siehe <see cref="ByteWriter.Address"/>).</summary>
    public IPEndPoint Address()
    {
        var type = U8();
        if (type == 4 || type == 0)
        {
            var span = Take(4);
            var bytes = new[] { (byte)~span[0], (byte)~span[1], (byte)~span[2], (byte)~span[3] };
            var port = U16BE();
            return new IPEndPoint(new IPAddress(bytes), port);
        }
        if (type == 6)
        {
            U16LE(); // Adressfamilie
            var port = U16BE();
            U32BE(); // Flow-Info
            var bytes = Take(16).ToArray();
            var scope = U32BE();
            return new IPEndPoint(new IPAddress(bytes, scope), port);
        }
        throw new ProtocolException($"Unbekannter Adresstyp {type}.");
    }

    private ReadOnlySpan<byte> Take(int count) => Slice(count).Span;
}
