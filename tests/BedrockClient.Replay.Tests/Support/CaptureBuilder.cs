using System.Buffers.Binary;

namespace BedrockClient.Replay.Tests.Support;

/// <summary>Baut Roh-Aufnahmen (Format "KRPT" Version 1) für Tests, ohne echtes Spiel.</summary>
internal sealed class CaptureBuilder
{
    /// <summary>Empfänger-Nummer des Spiels (wie im Einzelspieler-Test: 1).</summary>
    public const byte Client = 1;

    /// <summary>Empfänger-Nummer des eingebauten Servers (bekommt, was das Spiel sendet).</summary>
    public const byte Server = 0;

    private readonly MemoryStream _stream = new();

    public CaptureBuilder()
    {
        _stream.Write("KRPT"u8);
        Span<byte> version = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(version, 1);
        _stream.Write(version);
    }

    public CaptureBuilder Add(uint timeMs, byte receiver, int id, byte[] body)
    {
        Span<byte> header = stackalloc byte[11];
        BinaryPrimitives.WriteUInt32LittleEndian(header, timeMs);
        header[4] = receiver;
        BinaryPrimitives.WriteUInt16LittleEndian(header[5..], (ushort)id);
        BinaryPrimitives.WriteUInt32LittleEndian(header[7..], (uint)body.Length);
        _stream.Write(header);
        _stream.Write(body);
        return this;
    }

    public byte[] ToArray() => _stream.ToArray();

    /// <summary>Inhalt von RequestNetworkSettings / Login-Anfang: Protokollnummer, Big Endian.</summary>
    public static byte[] ProtocolBody(int version)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, version);
        return bytes;
    }

    /// <summary>NetworkSettings wie in Minecraft 1.26.70: Schwelle 1, Flate, 11 Bytes.</summary>
    public static byte[] NetworkSettings(ushort algorithm = 0) =>
        [1, 0, (byte)algorithm, (byte)(algorithm >> 8), 0, 0, 0, 0, 0, 0, 0];

    /// <summary>Gut erkennbarer Inhalt: Länge und ein Muster aus der Nummer.</summary>
    public static byte[] Body(int seed, int length)
    {
        var body = new byte[length];
        for (var i = 0; i < length; i++)
        {
            body[i] = (byte)(seed * 31 + i * 7 + (i >> 8));
        }
        return body;
    }

    /// <summary>
    /// Eine Aufnahme mit typischem Ablauf wie im Einzelspieler-Test (Test 1): Anmeldung, StartGame,
    /// ein großes Paket (muss in RakNet geteilt werden) und viele kleine danach.
    /// </summary>
    public static CaptureBuilder TypicalSession(int smallPackets = 200, int bigPacketSize = 300_000)
    {
        var b = new CaptureBuilder()
            .Add(0, Server, 193, ProtocolBody(2259))
            .Add(1, Client, 143, NetworkSettings())
            .Add(40, Server, 1, ProtocolBody(2259))
            .Add(50, Client, 2, [0, 0, 0, 0])
            .Add(50, Client, 6, Body(6, 27))
            .Add(60, Server, 8, [2, 0x13])
            .Add(61, Client, 7, Body(7, 10))
            .Add(70, Server, 8, [3, 0x19])
            .Add(80, Client, 11, Body(11, 5000))
            .Add(90, Server, 69, [0x3C])
            .Add(95, Client, 52, Body(52, bigPacketSize))
            .Add(100, Client, 70, [0x3C]);
        for (var i = 0; i < smallPackets; i++)
        {
            b.Add((uint)(110 + i), Client, 111, Body(1000 + i, 20 + i % 50));
        }
        return b;
    }
}
