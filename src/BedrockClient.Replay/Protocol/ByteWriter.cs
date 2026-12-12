using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace BedrockClient.Replay.Protocol;

/// <summary>
/// Schreibt Bytes in einen wachsenden Puffer. Bündelt die Zahlenformate, die RakNet und Minecraft benutzen.
/// </summary>
/// <remarks>
/// RakNet schreibt die meisten Zahlen "Big Endian" (höchstes Byte zuerst), die Paketnummern
/// in Datagrammen aber als 3-Byte-Zahl "Little Endian". Minecraft selbst nutzt meist VarInts.
/// Jede Methode sagt deshalb im Namen, welches Format sie schreibt.
/// </remarks>
internal sealed class ByteWriter
{
    private byte[] _buffer;

    public ByteWriter(int capacity = 256) => _buffer = new byte[Math.Max(16, capacity)];

    /// <summary>Anzahl der bisher geschriebenen Bytes.</summary>
    public int Length { get; private set; }

    /// <summary>Die geschriebenen Bytes (ohne Kopie, nur bis <see cref="Length"/> gültig).</summary>
    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, Length);

    /// <summary>Kopie der geschriebenen Bytes.</summary>
    public byte[] ToArray() => WrittenSpan.ToArray();

    /// <summary>Leert den Puffer, ohne Speicher freizugeben.</summary>
    public void Clear() => Length = 0;

    public void U8(byte value) => Reserve(1)[0] = value;

    public void Bool(bool value) => U8(value ? (byte)1 : (byte)0);

    public void U16BE(ushort value) => BinaryPrimitives.WriteUInt16BigEndian(Reserve(2), value);

    public void U16LE(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Reserve(2), value);

    /// <summary>3-Byte-Zahl, Little Endian (RakNet: Datagramm-, Nachrichten- und Reihenfolgenummern).</summary>
    public void U24LE(uint value)
    {
        var span = Reserve(3);
        span[0] = (byte)value;
        span[1] = (byte)(value >> 8);
        span[2] = (byte)(value >> 16);
    }

    public void U32BE(uint value) => BinaryPrimitives.WriteUInt32BigEndian(Reserve(4), value);

    public void I32BE(int value) => BinaryPrimitives.WriteInt32BigEndian(Reserve(4), value);

    public void I64BE(long value) => BinaryPrimitives.WriteInt64BigEndian(Reserve(8), value);

    /// <summary>Vorzeichenlose VarInt (7 Bit pro Byte, oberstes Bit = "es folgt noch ein Byte").</summary>
    public void VarUInt32(uint value)
    {
        while (value >= 0x80)
        {
            U8((byte)(value | 0x80));
            value >>= 7;
        }
        U8((byte)value);
    }

    public void U32LE(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Reserve(4), value);

    public void I32LE(int value) => BinaryPrimitives.WriteInt32LittleEndian(Reserve(4), value);

    public void I64LE(long value) => BinaryPrimitives.WriteInt64LittleEndian(Reserve(8), value);

    public void F32LE(float value) => BinaryPrimitives.WriteSingleLittleEndian(Reserve(4), value);

    /// <summary>Vorzeichenlose 64-Bit-VarInt.</summary>
    public void VarUInt64(ulong value)
    {
        while (value >= 0x80)
        {
            U8((byte)(value | 0x80));
            value >>= 7;
        }
        U8((byte)value);
    }

    /// <summary>VarInt mit Vorzeichen (ZigZag), siehe <see cref="ByteReader.VarInt32"/>.</summary>
    public void VarInt32(int value) => VarUInt32((uint)((value << 1) ^ (value >> 31)));

    /// <summary>64-Bit-VarInt mit Vorzeichen (ZigZag).</summary>
    public void VarInt64(long value) => VarUInt64((ulong)((value << 1) ^ (value >> 63)));

    /// <summary>Minecraft-Zeichenkette: Länge als VarInt, dann UTF-8.</summary>
    public void String(string value)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(value);
        VarUInt32((uint)bytes.Length);
        Bytes(bytes);
    }

    public void Bytes(ReadOnlySpan<byte> data) => data.CopyTo(Reserve(data.Length));

    /// <summary>RakNet-Zeichenkette: Länge als 2 Bytes (Big Endian), dann UTF-8.</summary>
    public void RakString(string value)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(value);
        U16BE((ushort)bytes.Length);
        Bytes(bytes);
    }

    /// <summary>
    /// RakNet-Adresse. IPv4: Typ 4, die vier Bytes bitweise umgedreht, Port (Big Endian).
    /// IPv6: Typ 6, Adressfamilie (Little Endian, 23 = AF_INET6 unter Windows), Port, Flow-Info, Adresse, Scope-ID.
    /// </summary>
    public void Address(IPEndPoint endPoint)
    {
        var address = endPoint.Address.IsIPv4MappedToIPv6 ? endPoint.Address.MapToIPv4() : endPoint.Address;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            U8(4);
            foreach (var b in address.GetAddressBytes())
            {
                U8((byte)~b);
            }
            U16BE((ushort)endPoint.Port);
        }
        else
        {
            U8(6);
            U16LE(23);
            U16BE((ushort)endPoint.Port);
            U32BE(0);
            Bytes(address.GetAddressBytes());
            U32BE((uint)address.ScopeId);
        }
    }

    /// <summary>Platzhalter-Adresse 0.0.0.0:0 (so schreiben sie auch andere Server, z. B. go-raknet).</summary>
    public void EmptyAddress()
    {
        U8(4);
        U8(0xFF);
        U8(0xFF);
        U8(0xFF);
        U8(0xFF);
        U16BE(0);
    }

    private Span<byte> Reserve(int count)
    {
        if (Length + count > _buffer.Length)
        {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, Length + count));
        }
        var span = _buffer.AsSpan(Length, count);
        Length += count;
        return span;
    }
}
