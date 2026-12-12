namespace BedrockClient.Replay.Protocol.RakNet;

/// <summary>
/// ACK ("angekommen") und NACK ("fehlt") für Datagramm-Nummern.
/// </summary>
/// <remarks>
/// Aufbau nach dem Kopf-Byte (0xC0 bzw. 0xA0):
/// <code>
/// u16 Anzahl Einträge (Big Endian)
/// je Eintrag: u8 1 = einzelne Nummer (u24), 0 = Bereich (u24 von, u24 bis)
/// </code>
/// </remarks>
internal static class Acknowledgement
{
    /// <summary>Schutz gegen kaputte Pakete: so viele Nummern lesen wir höchstens aus einem ACK.</summary>
    private const int MaxNumbers = 8192;

    /// <summary>
    /// Schreibt ACK/NACK-Pakete für die Nummern. Bei sehr vielen Lücken entstehen mehrere Pakete,
    /// damit keines größer als <paramref name="maxSize"/> wird.
    /// </summary>
    public static List<byte[]> Encode(byte header, IEnumerable<uint> numbers, int maxSize)
    {
        var sorted = numbers.Distinct().Order().ToList();
        var packets = new List<byte[]>();
        var index = 0;
        while (index < sorted.Count)
        {
            var writer = new ByteWriter(64);
            writer.U8(header);
            writer.U16BE(0); // Platzhalter für die Anzahl
            ushort records = 0;
            while (index < sorted.Count && writer.Length + 7 <= maxSize)
            {
                var first = sorted[index];
                var last = first;
                while (index + 1 < sorted.Count && sorted[index + 1] == last + 1)
                {
                    index++;
                    last = sorted[index];
                }
                index++;
                if (first == last)
                {
                    writer.U8(1);
                    writer.U24LE(first);
                }
                else
                {
                    writer.U8(0);
                    writer.U24LE(first);
                    writer.U24LE(last);
                }
                records++;
            }
            var bytes = writer.ToArray();
            bytes[1] = (byte)(records >> 8);
            bytes[2] = (byte)records;
            packets.Add(bytes);
        }
        return packets;
    }

    /// <summary>Liest die Nummern aus einem ACK/NACK (ohne das Kopf-Byte).</summary>
    public static List<uint> Decode(ByteReader reader)
    {
        var count = reader.U16BE();
        var numbers = new List<uint>();
        for (var i = 0; i < count; i++)
        {
            var single = reader.Bool();
            var first = reader.U24LE();
            var last = single ? first : reader.U24LE();
            if (last < first || numbers.Count + (last - first) >= MaxNumbers)
            {
                throw new ProtocolException("Ungültiger Bereich in ACK/NACK.");
            }
            for (var n = first; n <= last; n++)
            {
                numbers.Add(n);
            }
        }
        return numbers;
    }
}
