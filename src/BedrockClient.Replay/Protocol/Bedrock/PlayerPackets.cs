using System.Numerics;

namespace BedrockClient.Replay.Protocol.Bedrock;

/// <summary>Anfang von "StartGame": wer der Spieler ist, wo er steht und in welchem Spielmodus.</summary>
/// <param name="UniqueId">Eindeutige Nummer der eigenen Spielfigur (bleibt gleich, solange die Welt läuft).</param>
/// <param name="RuntimeId">Laufzeit-Nummer der eigenen Figur. Damit sprechen Pakete wie MovePlayer sie an.</param>
/// <param name="GameMode">Spielmodus des Spielers (0 Überleben, 1 Kreativ, 2 Abenteuer, 5 = wie die Welt, 6 Zuschauer).</param>
/// <param name="Position">Augenhöhe der Figur.</param>
/// <param name="RestOffset">Ab hier folgen die übrigen Felder unverändert (nach dem Spielmodus).</param>
internal readonly record struct StartGameHeader(
    long UniqueId, ulong RuntimeId, int GameMode, Vector3 Position, float Pitch, float Yaw, int RestOffset);

/// <summary>Ein Eintrag der Spielerliste (Tab-Liste). Bei "Entfernen" ist nur die UUID gesetzt.</summary>
/// <param name="UuidOffset">Stelle der 16 UUID-Bytes im Paket, damit man sie austauschen kann.</param>
internal readonly record struct PlayerListEntry(bool IsAdd, int UuidOffset, Guid Uuid, long UniqueId, string Username);

/// <summary>Anfang von "PlayerAuthInput": So hat sich der Spieler bewegt und umgesehen.</summary>
/// <param name="Position">Augenhöhe der Figur.</param>
internal readonly record struct PlayerInput(float Pitch, float Yaw, Vector3 Position, float HeadYaw);

/// <summary>
/// Lesen und Schreiben der Spieler-Pakete, die der Zuschauer-Modus braucht (Minecraft 1.26.70, Protokoll 2259).
/// </summary>
/// <remarks>
/// Aufbau jeweils nachgeprüft am quelloffenen gophertunnel (Version 1.64.0, Protokoll 2259) und an echten
/// Aufnahmen aus Replay-Test 1. Zahlen sind Little Endian, außer es steht etwas anderes dabei.
/// </remarks>
internal static class PlayerPackets
{
    /// <summary>Spielmodus "Zuschauer".</summary>
    public const int SpectatorGameMode = 6;

    // ------------------------------------------------------------------ StartGame

    public static StartGameHeader ReadStartGame(ReadOnlyMemory<byte> body)
    {
        var reader = new ByteReader(body);
        var uniqueId = reader.VarInt64();
        var runtimeId = reader.VarUInt64();
        var gameMode = reader.VarInt32();
        var rest = reader.Position;
        var position = ReadVector3(reader);
        var pitch = reader.F32LE();
        var yaw = reader.F32LE();
        return new StartGameHeader(uniqueId, runtimeId, gameMode, position, pitch, yaw, rest);
    }

    /// <summary>StartGame mit anderen Nummern und anderem Spielmodus für den Spieler; alles andere bleibt gleich.</summary>
    public static byte[] RewriteStartGame(ReadOnlyMemory<byte> body, long uniqueId, ulong runtimeId, int gameMode)
    {
        var header = ReadStartGame(body);
        var writer = new ByteWriter(body.Length + 16);
        writer.VarInt64(uniqueId);
        writer.VarUInt64(runtimeId);
        writer.VarInt32(gameMode);
        writer.Bytes(body.Span[header.RestOffset..]);
        return writer.ToArray();
    }

    // ------------------------------------------------------------------ PlayerList

    /// <summary>Liest alle Einträge einer Spielerliste. Die Skins werden dabei übersprungen.</summary>
    public static List<PlayerListEntry> ReadPlayerList(ReadOnlyMemory<byte> body)
    {
        var reader = new ByteReader(body);
        var count = reader.VarUInt32();
        var entries = new List<PlayerListEntry>();
        for (var i = 0; i < count; i++)
        {
            var isAdd = reader.VarUInt32() == 1; // 1 = hinzufügen, 0 = entfernen
            reader.U8();                          // dieselbe Angabe noch einmal im alten Format (1 Byte)
            var uuidOffset = reader.Position;
            var uuid = new Guid(reader.Slice(16).Span);
            if (!isAdd)
            {
                entries.Add(new PlayerListEntry(false, uuidOffset, uuid, 0, ""));
                continue;
            }
            var uniqueId = reader.VarInt64();
            var username = reader.String();
            reader.LengthPrefixed(); // XUID
            reader.LengthPrefixed(); // PlayFab-ID
            reader.LengthPrefixed(); // Plattform-Chat-ID
            reader.U32LE();          // Plattform (Windows, Xbox, ...)
            SkipSkin(reader);
            reader.Skip(3);          // Lehrer, Gastgeber, Unter-Client (je 1 Byte)
            reader.Skip(4);          // Farbe des Spielers (ARGB)
            entries.Add(new PlayerListEntry(true, uuidOffset, uuid, uniqueId, username));
        }
        return entries;
    }

    /// <summary>Tauscht in einer Spielerliste eine UUID aus (UUIDs haben feste Länge: der Rest bleibt, wie er ist).</summary>
    public static byte[] ReplaceUuid(ReadOnlyMemory<byte> body, Guid from, Guid to)
    {
        var copy = body.ToArray();
        foreach (var entry in ReadPlayerList(body))
        {
            if (entry.Uuid == from)
            {
                to.TryWriteBytes(copy.AsSpan(entry.UuidOffset, 16));
            }
        }
        return copy;
    }

    /// <summary>Skin überspringen. Reihenfolge der Felder wie in gophertunnel <c>Skin.Marshal</c>.</summary>
    private static void SkipSkin(ByteReader reader)
    {
        reader.LengthPrefixed(); // Skin-ID
        reader.LengthPrefixed(); // Resource-Patch (JSON)
        reader.U32LE();          // Bildbreite
        reader.U32LE();          // Bildhöhe
        reader.LengthPrefixed(); // Bilddaten
        var animations = reader.VarUInt32();
        for (var i = 0; i < animations; i++)
        {
            reader.U32LE();
            reader.U32LE();
            reader.LengthPrefixed();
            reader.VarUInt32();
            reader.F32LE();
            reader.VarUInt32();
        }
        reader.U32LE();          // Umhang: Breite
        reader.U32LE();          // Umhang: Höhe
        reader.LengthPrefixed(); // Umhang: Bilddaten
        reader.LengthPrefixed(); // Geometrie
        reader.LengthPrefixed(); // Geometrie-Version
        reader.LengthPrefixed(); // Animationsdaten
        reader.LengthPrefixed(); // Umhang-ID
        reader.LengthPrefixed(); // volle Skin-ID
        reader.U8();             // Armbreite
        reader.Skip(4);          // Hautfarbe
        var pieces = reader.VarUInt32();
        for (var i = 0; i < pieces; i++)
        {
            reader.LengthPrefixed();
            reader.U32LE();
            reader.Skip(16);
            reader.U8();
            reader.LengthPrefixed();
        }
        var tints = reader.VarUInt32();
        for (var i = 0; i < tints; i++)
        {
            reader.LengthPrefixed();
            reader.Skip(16); // vier Farben
        }
        reader.Skip(5);          // Premium, Persona, Persona-Umhang, Haupt-Nutzer, Aussehen überschreiben
        reader.LengthPrefixed(); // "vertrauenswürdig"
        reader.LengthPrefixed(); // Profil-Hash
    }

    // ------------------------------------------------------------------ Vom Spiel gesendet

    public static PlayerInput ReadPlayerAuthInput(ReadOnlyMemory<byte> body)
    {
        var reader = new ByteReader(body);
        var pitch = reader.F32LE();
        var yaw = reader.F32LE();
        var position = ReadVector3(reader);
        reader.F32LE(); // Bewegungsrichtung X
        reader.F32LE(); // Bewegungsrichtung Z
        var headYaw = reader.F32LE();
        return new PlayerInput(pitch, yaw, position, headYaw);
    }

    /// <summary>Laufzeit-Nummer am Anfang eines Pakets (bei Animate erst nach dem Aktions-Byte).</summary>
    public static ulong ReadLeadingRuntimeId(int packetId, ReadOnlyMemory<byte> body)
    {
        var reader = new ByteReader(body);
        if (packetId == PacketIds.Animate)
        {
            reader.U8();
        }
        return reader.VarUInt64();
    }

    // ------------------------------------------------------------------ Selbst gebaute Pakete

    /// <summary>"MovePlayer": eine Spielerfigur an eine Stelle setzen (normale Bewegung, das Spiel glättet sie).</summary>
    public static byte[] MovePlayer(ulong runtimeId, PlayerInput input)
    {
        var writer = new ByteWriter(48);
        writer.VarUInt64(runtimeId);
        WriteVector3(writer, input.Position);
        writer.F32LE(input.Pitch);
        writer.F32LE(input.Yaw);
        writer.F32LE(input.HeadYaw);
        writer.U8(0);           // Modus: normal
        writer.Bool(true);      // steht auf dem Boden
        writer.VarUInt64(0);    // reitet auf nichts
        writer.Bool(false);     // keine Teleport-Angaben
        writer.VarUInt64(0);    // Server-Tick
        return writer.ToArray();
    }

    /// <summary>"AddPlayer": eine Spielerfigur erscheinen lassen. Der Skin kommt aus der Spielerliste (gleiche UUID).</summary>
    public static byte[] AddPlayer(Guid uuid, string username, long uniqueId, ulong runtimeId, PlayerInput at, int gameMode)
    {
        var writer = new ByteWriter(128);
        Span<byte> uuidBytes = stackalloc byte[16];
        uuid.TryWriteBytes(uuidBytes);
        writer.Bytes(uuidBytes);
        writer.String(username);
        writer.VarUInt64(runtimeId);
        writer.String("");          // Plattform-Chat-ID
        WriteVector3(writer, at.Position);
        WriteVector3(writer, Vector3.Zero); // Geschwindigkeit
        writer.F32LE(at.Pitch);
        writer.F32LE(at.Yaw);
        writer.F32LE(at.HeadYaw);
        WriteEmptyItemInstance(writer); // Gegenstand in der Hand (kommt danach per MobEquipment)
        writer.VarInt32(gameMode);
        writer.VarUInt32(0);        // Figur-Daten (kommen danach per SetActorData)
        writer.VarUInt32(0);        // Eigenschaften: ganze Zahlen
        writer.VarUInt32(0);        // Eigenschaften: Kommazahlen
        // Fähigkeiten: eindeutige Nummer (8 Bytes), Rechte, Befehlsrechte, keine Ebenen.
        writer.I64LE(uniqueId);
        writer.U8(1);               // Rechte: Mitglied
        writer.U8(0);               // Befehlsrechte: keine
        writer.VarUInt32(0);
        writer.VarUInt32(0);        // Verbindungen zu anderen Figuren
        writer.Bool(false);         // sitzt auf keinem Block
        writer.String("");          // Geräte-ID
        writer.I32LE(-1);           // Plattform unbekannt
        return writer.ToArray();
    }

    /// <summary>
    /// "UpdateAbilities" für den Zuschauer: fliegen, durch Blöcke fliegen, unverwundbar; nichts abbauen oder bauen.
    /// </summary>
    public static byte[] SpectatorAbilities(long uniqueId)
    {
        const uint invulnerable = 1 << 8, flying = 1 << 9, mayFly = 1 << 10, noClip = 1 << 17;
        var writer = new ByteWriter(48);
        writer.I64LE(uniqueId);
        writer.U8(1);               // Rechte: Mitglied
        writer.U8(0);               // Befehlsrechte: keine
        writer.VarUInt32(1);        // eine Ebene
        writer.U16LE(1);            // Ebene "Basis"
        writer.U32LE(0x000F_FFFF);  // alle 20 Fähigkeiten sind auf dieser Ebene festgelegt ...
        writer.U32LE(invulnerable | flying | mayFly | noClip); // ... und nur diese sind an
        writer.F32LE(0.05f);        // Fluggeschwindigkeit (Standard)
        writer.F32LE(1.0f);         // senkrechte Fluggeschwindigkeit (Standard)
        writer.F32LE(0.1f);         // Laufgeschwindigkeit (Standard)
        return writer.ToArray();
    }

    // ------------------------------------------------------------------ Hilfen

    private static void WriteEmptyItemInstance(ByteWriter writer)
    {
        writer.U16LE(0);    // Gegenstands-Nummer 0 = nichts
        writer.U16LE(0);    // Anzahl
        writer.VarUInt32(0); // Zusatzwert
        writer.Bool(false); // keine Stapel-Nummer
        writer.VarUInt32(0); // Block
        writer.VarUInt32(0); // keine Zusatzdaten
    }

    private static Vector3 ReadVector3(ByteReader reader) => new(reader.F32LE(), reader.F32LE(), reader.F32LE());

    private static void WriteVector3(ByteWriter writer, Vector3 value)
    {
        writer.F32LE(value.X);
        writer.F32LE(value.Y);
        writer.F32LE(value.Z);
    }
}
