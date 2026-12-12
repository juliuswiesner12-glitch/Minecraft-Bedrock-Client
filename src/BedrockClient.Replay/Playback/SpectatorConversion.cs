using BedrockClient.Replay.Capture;
using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.Bedrock;

namespace BedrockClient.Replay.Playback;

/// <summary>
/// Zuschauer-Modus: Wer ein Replay ansieht, ist nicht mehr der Spieler aus der Aufnahme, sondern ein
/// unsichtbarer Zuschauer. Der aufgenommene Spieler läuft als eigene Figur durch die Welt.
/// </summary>
/// <remarks>
/// <para>
/// Warum das nötig ist: Die Aufnahme enthält, was das Spiel EMPFANGEN hat. Die eigene Bewegung schickt ein
/// Server aber nicht zurück; die hat das Spiel selbst berechnet und GESENDET. Spielt man nur das Empfangene ab,
/// steht man in der Welt, sieht sich aber selbst nicht, und steuert die eigene Figur auch noch selbst.
/// </para>
/// <para>So wird das Drehbuch umgebaut (alles vorab, die Wiedergabe selbst bleibt unverändert):</para>
/// <list type="number">
/// <item>StartGame: Der Zuschauer bekommt neue Nummern und den Spielmodus "Zuschauer". Die alten Nummern
/// gehören ab jetzt der Figur des aufgenommenen Spielers. Pakete, die an diese Nummern gehen (Rüstung,
/// Gegenstand in der Hand, Schleichen ...), betreffen damit automatisch die Figur.</item>
/// <item>Spielerliste: Der Eintrag des aufgenommenen Spielers bekommt eine neue UUID. Sonst hätte die Figur
/// dieselbe UUID wie der Zuschauer (ist ja dasselbe Konto). Über die UUID findet das Spiel den Skin.</item>
/// <item>Sobald die Welt geladen ist (PlayStatus "PlayerSpawn"): AddPlayer lässt die Figur erscheinen.</item>
/// <item>Aus den gesendeten Paketen werden Pakete an das Spiel: PlayerAuthInput → MovePlayer (Bewegung),
/// Animate (Arm schwingen) und MobEquipment (Gegenstand in der Hand) unverändert.</item>
/// <item>Pakete, die nur für den eigenen Spieler gedacht sind (Lebenspunkte, Spielmodus, Fähigkeiten,
/// Bewegungskorrekturen), fallen weg. Sonst würde z. B. der Zuschauer sterben.</item>
/// </list>
/// </remarks>
internal static class SpectatorConversion
{
    /// <summary>Nummern des Zuschauers. Groß und ungewöhnlich, damit sie keine Figur aus der Aufnahme trifft.</summary>
    public const long ViewerUniqueId = 0x4B_4149_524F;
    public const ulong ViewerRuntimeId = 0x4B_4149_524F;

    /// <summary>PlayStatus "PlayerSpawn": Das Spiel zeigt jetzt die Welt.</summary>
    private const int PlayerSpawnStatus = 3;

    /// <summary>Pakete an die eigene Figur, deren letzter Stand beim Erscheinen der Figur noch einmal gesendet wird.</summary>
    private static readonly int[] ReplayedOnSpawn =
    [
        PacketIds.SetActorData, PacketIds.UpdateAttributes, PacketIds.MobEquipment, PacketIds.MobArmourEquipment,
    ];

    /// <summary>Pakete, die immer den eigenen Spieler betreffen und beim Zuschauen wegfallen.</summary>
    private static readonly HashSet<int> LocalPlayerOnly =
    [
        PacketIds.SetHealth, PacketIds.SetPlayerGameType, PacketIds.CorrectPlayerMovePrediction,
        PacketIds.ServerPlayerPostMovePosition,
    ];

    /// <summary>Ergebnis des Umbaus.</summary>
    /// <param name="Entries">Das neue Drehbuch.</param>
    /// <param name="Summary">Ein Satz fürs Protokoll: was umgebaut wurde.</param>
    /// <param name="PlayerName">Name der Figur, <c>null</c>, wenn kein Umbau möglich war.</param>
    /// <param name="Moves">Wie viele Bewegungen die Figur bekommt.</param>
    public sealed record Result(List<ScriptEntry> Entries, string Summary, string? PlayerName, int Moves);

    public static Result Apply(List<ScriptEntry> entries, RawCapture capture)
    {
        var startIndex = entries.FindIndex(e => e.Packet.Id == PacketIds.StartGame);
        StartGameHeader start;
        try
        {
            start = PlayerPackets.ReadStartGame(entries[startIndex].Packet.Body);
        }
        catch (ProtocolException)
        {
            return new Result(entries, "Zuschauer-Modus aus: StartGame ist unlesbar.", null, 0);
        }

        var self = FindSelf(entries, start);
        var puppetUuid = self is { } found ? DerivedUuid(found.Uuid) : Guid.NewGuid();
        var name = self?.Username ?? "Spieler";

        // Was das Spiel gesendet hat, als Pakete an das Spiel (mit Zeitpunkt).
        var derived = new List<(uint TimeMs, GamePacket Packet)>();
        var moves = 0;
        var swings = 0;
        PlayerInput? lastInput = null;
        foreach (var packet in capture.Packets)
        {
            if (!capture.IsSentByGame(packet))
            {
                continue;
            }
            try
            {
                switch (packet.Id)
                {
                    case PacketIds.PlayerAuthInput:
                        var input = PlayerPackets.ReadPlayerAuthInput(packet.Body);
                        if (lastInput != input)
                        {
                            derived.Add((packet.TimeMs, new GamePacket(PacketIds.MovePlayer, PlayerPackets.MovePlayer(start.RuntimeId, input))));
                            lastInput = input;
                            moves++;
                        }
                        break;
                    case PacketIds.Animate or PacketIds.MobEquipment
                        when PlayerPackets.ReadLeadingRuntimeId(packet.Id, packet.Body) == start.RuntimeId:
                        derived.Add((packet.TimeMs, new GamePacket(packet.Id, packet.Body)));
                        if (packet.Id == PacketIds.Animate)
                        {
                            swings++;
                        }
                        break;
                }
            }
            catch (ProtocolException)
            {
                // Ein einzelnes unlesbares Paket überspringen wir; die Figur macht dann einen Schritt weniger.
            }
        }

        var output = new List<ScriptEntry>(entries.Count + derived.Count + 8);
        var lastForPuppet = new Dictionary<int, GamePacket>();
        var spawnTime = (uint?)null;
        var next = 0; // nächstes Paket aus "derived"

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var packet = entry.Packet;

            if (spawnTime is not null)
            {
                // Gesendetes, das zeitlich vor dieses Paket gehört.
                while (next < derived.Count && derived[next].TimeMs <= entry.TimeMs)
                {
                    output.Add(entry with { TimeMs = Math.Max(derived[next].TimeMs, spawnTime.Value), Packet = derived[next].Packet });
                    next++;
                }
            }

            if (i == startIndex)
            {
                var body = PlayerPackets.RewriteStartGame(packet.Body, ViewerUniqueId, ViewerRuntimeId, PlayerPackets.SpectatorGameMode);
                output.Add(entry with { Packet = packet with { Body = body } });
                output.Add(entry with { Packet = new GamePacket(PacketIds.UpdateAbilities, PlayerPackets.SpectatorAbilities(ViewerUniqueId)) });
                continue;
            }

            switch (Classify(packet, start, spawnTime is not null))
            {
                case Handling.Drop:
                    continue;
                case Handling.RewritePlayerList when self is { } s:
                    output.Add(entry with { Packet = packet with { Body = PlayerPackets.ReplaceUuid(packet.Body, s.Uuid, puppetUuid) } });
                    continue;
                case Handling.RememberForPuppet when spawnTime is null:
                    lastForPuppet[packet.Id] = packet;
                    break;
            }
            output.Add(entry);

            if (spawnTime is null && IsPlayerSpawn(packet))
            {
                spawnTime = entry.TimeMs;
                // Startpunkt der Figur: letzte Bewegung vor dem Erscheinen, sonst der Startpunkt aus StartGame.
                var at = LastInputBefore(capture, entry.TimeMs) ?? new PlayerInput(start.Pitch, start.Yaw, start.Position, start.Yaw);
                var gameMode = start.GameMode == 5 ? 0 : start.GameMode; // 5 = "wie die Welt"; für die Figur egal
                output.Add(entry with
                {
                    Packet = new GamePacket(PacketIds.AddPlayer,
                        PlayerPackets.AddPlayer(puppetUuid, name, start.UniqueId, start.RuntimeId, at, gameMode)),
                });
                foreach (var id in ReplayedOnSpawn)
                {
                    if (lastForPuppet.TryGetValue(id, out var remembered))
                    {
                        output.Add(entry with { Packet = remembered });
                    }
                }
                // Alles, was das Spiel bis hierher gesendet hat, ist vorbei: nicht nachholen.
                while (next < derived.Count && derived[next].TimeMs <= entry.TimeMs)
                {
                    next++;
                }
            }
        }

        if (spawnTime is not null && entries.Count > 0)
        {
            var last = entries[^1];
            for (; next < derived.Count; next++)
            {
                output.Add(last with { TimeMs = derived[next].TimeMs, Packet = derived[next].Packet });
            }
        }

        var summary = spawnTime is null
            ? "Zuschauer-Modus: Die Welt wurde in der Aufnahme nie angezeigt (kein PlayerSpawn), deshalb keine Spielerfigur."
            : $"Zuschauer-Modus: Du schaust zu. Deine Figur \"{name}\" läuft wie in der Aufnahme ({moves} Bewegungen, {swings}× Arm geschwungen)."
              + (self is null ? " Hinweis: Eintrag in der Spielerliste nicht gefunden, die Figur hat deshalb keinen Skin." : "")
              + (moves == 0 ? " Hinweis: In der Aufnahme fehlt, was dein Spiel gesendet hat; die Figur steht deshalb still." : "");
        return new Result(output, summary, spawnTime is null ? null : name, moves);
    }

    private enum Handling { Keep, Drop, RewritePlayerList, RememberForPuppet }

    private static Handling Classify(GamePacket packet, StartGameHeader start, bool spawned)
    {
        if (LocalPlayerOnly.Contains(packet.Id))
        {
            return Handling.Drop;
        }
        try
        {
            switch (packet.Id)
            {
                case PacketIds.PlayerList:
                    return Handling.RewritePlayerList;
                case PacketIds.UpdateAbilities:
                    // Fähigkeiten des aufgenommenen Spielers würden die des Zuschauers ersetzen (z. B. Fliegen aus).
                    return new ByteReader(packet.Body).I64LE() == start.UniqueId ? Handling.Drop : Handling.Keep;
                case PacketIds.UpdatePlayerGameType:
                {
                    var reader = new ByteReader(packet.Body);
                    reader.VarInt32(); // Spielmodus
                    return reader.VarInt64() == start.UniqueId ? Handling.Drop : Handling.Keep;
                }
                case PacketIds.Respawn:
                    // Beim Laden der Welt gehört Respawn zum Ablauf. Später würde es den Zuschauer versetzen.
                    return spawned ? Handling.Drop : Handling.Keep;
                case var id when ReplayedOnSpawn.Contains(id):
                    return PlayerPackets.ReadLeadingRuntimeId(id, packet.Body) == start.RuntimeId
                        ? Handling.RememberForPuppet
                        : Handling.Keep;
            }
        }
        catch (ProtocolException)
        {
            // Unlesbar: unverändert weitergeben, wie bisher.
        }
        return Handling.Keep;
    }

    private static bool IsPlayerSpawn(GamePacket packet) =>
        packet.Id == PacketIds.PlayStatus
        && packet.Body.Length >= 4
        && System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(packet.Body.Span) == PlayerSpawnStatus;

    /// <summary>
    /// Den aufgenommenen Spieler in der Spielerliste finden. Erst über die eindeutige Nummer aus StartGame.
    /// Passt keine (im Einzelspieler weicht sie ab), dann der Eintrag, für den nie ein AddPlayer kam: Alle anderen
    /// Spieler erscheinen per AddPlayer, nur man selbst nicht. Sonst der erste Eintrag der ersten Liste.
    /// </summary>
    internal static PlayerListEntry? FindSelf(List<ScriptEntry> entries, StartGameHeader start)
    {
        var added = new List<PlayerListEntry>();
        var shownAsOthers = new HashSet<Guid>();
        foreach (var entry in entries)
        {
            try
            {
                if (entry.Packet.Id == PacketIds.PlayerList)
                {
                    added.AddRange(PlayerPackets.ReadPlayerList(entry.Packet.Body).Where(e => e.IsAdd));
                }
                else if (entry.Packet.Id == PacketIds.AddPlayer && entry.Packet.Body.Length >= 16)
                {
                    shownAsOthers.Add(new Guid(entry.Packet.Body.Span[..16]));
                }
            }
            catch (ProtocolException)
            {
                // Eine unlesbare Liste hilft nicht weiter; die anderen reichen.
            }
        }
        if (added.Count == 0)
        {
            return null;
        }
        foreach (var candidate in added)
        {
            if (candidate.UniqueId == start.UniqueId)
            {
                return candidate;
            }
        }
        // Server führen in der Liste oft auch Figuren ohne Namen (NPCs, Anzeigetafeln): die zählen nicht.
        var named = added.Where(e => e.Username.Length > 0).ToList();
        var neverShown = named.Where(e => !shownAsOthers.Contains(e.Uuid)).DistinctBy(e => e.Uuid).ToList();
        return neverShown.Count == 1 ? neverShown[0] : named.Count > 0 ? named[0] : added[0];
    }

    /// <summary>Neue UUID für die Figur, fest aus der alten abgeleitet (gleiche Aufnahme → gleiche UUID).</summary>
    internal static Guid DerivedUuid(Guid original)
    {
        Span<byte> bytes = stackalloc byte[16];
        original.TryWriteBytes(bytes);
        bytes[0] ^= 0x4B;
        bytes[15] ^= 0x52;
        return new Guid(bytes);
    }

    private static PlayerInput? LastInputBefore(RawCapture capture, uint timeMs)
    {
        PlayerInput? last = null;
        foreach (var packet in capture.Packets)
        {
            if (packet.TimeMs > timeMs)
            {
                break;
            }
            if (packet.Id == PacketIds.PlayerAuthInput && capture.IsSentByGame(packet))
            {
                try
                {
                    last = PlayerPackets.ReadPlayerAuthInput(packet.Body);
                }
                catch (ProtocolException)
                {
                }
            }
        }
        return last;
    }
}
