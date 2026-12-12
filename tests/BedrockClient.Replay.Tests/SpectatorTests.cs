using System.Buffers.Binary;
using System.Numerics;
using BedrockClient.Replay.Capture;
using BedrockClient.Replay.Playback;
using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.Bedrock;
using BedrockClient.Replay.Tests.Support;
using static BedrockClient.Replay.Tests.Support.CaptureBuilder;

namespace BedrockClient.Replay.Tests;

/// <summary>Zuschauer-Modus: Man schaut zu, der aufgenommene Spieler läuft als eigene Figur.</summary>
public class SpectatorTests
{
    private const long SelfUniqueId = -4294967295; // wie in der echten Einzelspieler-Aufnahme
    private const ulong SelfRuntimeId = 1;
    private static readonly Guid SelfUuid = Guid.Parse("d613de9d-b73d-da00-d22e-3aca72d86f1f");
    private static readonly Guid OtherUuid = Guid.Parse("11111111-2222-3333-4444-555555555555");

    // ------------------------------------------------------------------ Pakete einzeln

    [Fact]
    public void StartGame_gets_viewer_ids_and_spectator_mode_and_keeps_the_rest()
    {
        var original = StartGame();

        var rewritten = PlayerPackets.RewriteStartGame(original, 77, 88, PlayerPackets.SpectatorGameMode);

        var before = PlayerPackets.ReadStartGame(original);
        var after = PlayerPackets.ReadStartGame(rewritten);
        Assert.Equal((77L, 88UL, 6), (after.UniqueId, after.RuntimeId, after.GameMode));
        Assert.Equal(before.Position, after.Position);
        Assert.Equal(original.AsSpan(before.RestOffset).ToArray(), rewritten.AsSpan(after.RestOffset).ToArray());
    }

    [Fact]
    public void PlayerList_with_full_skins_is_read_and_uuid_replaced_in_place()
    {
        var body = PlayerList((SelfUuid, SelfUniqueId, "Julius SIG"), (OtherUuid, 42, "Anderer"));
        var replacement = Guid.NewGuid();

        var entries = PlayerPackets.ReadPlayerList(body);
        var replaced = PlayerPackets.ReadPlayerList(PlayerPackets.ReplaceUuid(body, SelfUuid, replacement));

        Assert.Equal(new[] { "Julius SIG", "Anderer" }, entries.Select(e => e.Username));
        Assert.Equal(new[] { SelfUniqueId, 42L }, entries.Select(e => e.UniqueId));
        Assert.Equal(new[] { replacement, OtherUuid }, replaced.Select(e => e.Uuid));
    }

    // ------------------------------------------------------------------ Umbau des Drehbuchs

    [Fact]
    public void Viewer_spectates_and_recorded_player_becomes_a_figure()
    {
        var script = ReplayScript.FromCapture(RawCapture.Parse(SinglePlayerSession().ToArray()));
        var ids = script.Entries.Select(e => e.Packet.Id).ToList();

        var start = PlayerPackets.ReadStartGame(Single(script, PacketIds.StartGame));
        Assert.Equal(SpectatorConversion.ViewerRuntimeId, start.RuntimeId);
        Assert.Equal(SpectatorConversion.ViewerUniqueId, start.UniqueId);
        Assert.Equal(PlayerPackets.SpectatorGameMode, start.GameMode);

        // Figur: neue UUID (auch in der Spielerliste), alter Name, alte Laufzeit-Nummer.
        var puppetUuid = SpectatorConversion.DerivedUuid(SelfUuid);
        Assert.Equal(puppetUuid, PlayerPackets.ReadPlayerList(Single(script, PacketIds.PlayerList))[0].Uuid);
        var addPlayer = new ByteReader(Single(script, PacketIds.AddPlayer));
        Assert.Equal(puppetUuid, new Guid(addPlayer.Slice(16).Span));
        Assert.Equal("Julius SIG", addPlayer.String());
        Assert.Equal(SelfRuntimeId, addPlayer.VarUInt64());

        // Reihenfolge: PlayStatus "Spawn" → AddPlayer → zuletzt gesehene Figur-Daten → Bewegungen.
        var spawn = ids.IndexOf(PacketIds.PlayStatus, ids.IndexOf(PacketIds.StartGame));
        Assert.Equal(PacketIds.AddPlayer, ids[spawn + 1]);
        Assert.Equal(PacketIds.SetActorData, ids[spawn + 2]);
        Assert.Equal(spawn + 2, ids.LastIndexOf(PacketIds.SetActorData)); // die alte Kopie vor dem Spawn wurde nicht doppelt gesendet
        Assert.True(ids.IndexOf(PacketIds.MovePlayer) > spawn + 1);
        Assert.Contains("Julius SIG", script.SpectatorSummary);
    }

    [Fact]
    public void Movements_follow_the_recorded_inputs_in_time_and_skip_repeats()
    {
        var script = ReplayScript.FromCapture(RawCapture.Parse(SinglePlayerSession().ToArray()));

        var moves = script.Entries.Where(e => e.Packet.Id == PacketIds.MovePlayer).ToList();
        // Eingaben bei 300 (vor dem Erscheinen: nur Startpunkt), 400, 450 (gleich wie 400), 500.
        Assert.Equal(new uint[] { 400, 500 }, moves.Select(m => m.TimeMs));
        var last = new ByteReader(moves[^1].Packet.Body);
        Assert.Equal(SelfRuntimeId, last.VarUInt64());
        Assert.Equal(new Vector3(12, 70, 5), new Vector3(last.F32LE(), last.F32LE(), last.F32LE()));

        // Startpunkt der Figur = letzte Eingabe vor dem Erscheinen.
        var add = new ByteReader(Single(script, PacketIds.AddPlayer));
        add.Skip(16);
        add.String();
        add.VarUInt64();
        add.String();
        Assert.Equal(new Vector3(10, 70, 5), new Vector3(add.F32LE(), add.F32LE(), add.F32LE()));

        // Arm schwingen wird unverändert weitergegeben.
        Assert.Equal(AnimateBody(), Single(script, PacketIds.Animate));
    }

    [Fact]
    public void Packets_only_for_the_own_player_are_dropped_and_viewer_can_fly()
    {
        var script = ReplayScript.FromCapture(RawCapture.Parse(SinglePlayerSession().ToArray()));
        var ids = script.Entries.Select(e => e.Packet.Id).ToList();

        Assert.DoesNotContain(PacketIds.SetHealth, ids);
        var abilities = new ByteReader(Single(script, PacketIds.UpdateAbilities)); // die des Spielers ist weg
        Assert.Equal(SpectatorConversion.ViewerUniqueId, abilities.I64LE());
        abilities.Skip(2);
        Assert.Equal(1u, abilities.VarUInt32());
        abilities.U16LE();
        abilities.U32LE();
        var values = abilities.U32LE();
        Assert.True((values & (1 << 10)) != 0, "darf fliegen");
        Assert.True((values & 1) == 0, "darf nicht bauen");
    }

    [Fact]
    public void Raw_mode_plays_everything_unchanged()
    {
        var capture = RawCapture.Parse(SinglePlayerSession().ToArray());

        var script = ReplayScript.FromCapture(capture, spectator: false);

        Assert.Null(script.SpectatorSummary);
        Assert.DoesNotContain(script.Entries, e => e.Packet.Id is PacketIds.AddPlayer or PacketIds.MovePlayer);
        Assert.Equal(StartGame(), Single(script, PacketIds.StartGame));
    }

    // ------------------------------------------------------------------ Server-Aufnahmen

    [Fact]
    public void Server_recording_uses_sent_packets_and_infers_login_order()
    {
        // Auf einem Server: ein Empfänger (0) für alles Empfangene, Gesendetes unter 0x80, keine Anmeldung.
        const byte game = 0;
        var bytes = new CaptureBuilder()
            .Add(1, game, PacketIds.NetworkSettings, NetworkSettings())
            .Add(2, game, PacketIds.PlayStatus, [0, 0, 0, 0])
            .Add(3, game, PacketIds.ResourcePacksInfo, Body(6, 10))
            .Add(4, game, PacketIds.ResourcePackStack, Body(7, 10))
            .Add(5, game, PacketIds.PlayerList, PlayerList((SelfUuid, SelfUniqueId, "Julius SIG")))
            .Add(6, game, PacketIds.StartGame, StartGame())
            .Add(7, game, PacketIds.ChunkRadiusUpdated, [0x10])
            .Add(8, game, PacketIds.PlayStatus, [0, 0, 0, 3])
            .Add(9, RawCapture.SentByGameReceiver, PacketIds.PlayerAuthInput, InputBody(new Vector3(1, 2, 3)))
            .Add(10, game, 111, Body(1, 5))
            .ToArray();

        var capture = RawCapture.Parse(bytes);
        var script = ReplayScript.FromCapture(capture);

        Assert.Equal(game, capture.ClientReceiver);
        Assert.True(capture.HasServerSentPackets);
        int[] Gates(int id) => script.Entries.First(e => e.Packet.Id == id).RequiredGates;
        Assert.Equal(new[] { 1, 0, 0, 0 }, Gates(PacketIds.NetworkSettings));
        Assert.Equal(new[] { 1, 1, 0, 0 }, Gates(PacketIds.ResourcePacksInfo));
        Assert.Equal(new[] { 1, 1, 1, 0 }, Gates(PacketIds.ResourcePackStack));
        Assert.Equal(new[] { 1, 1, 2, 0 }, Gates(PacketIds.StartGame));
        Assert.Equal(new[] { 1, 1, 2, 1 }, Gates(PacketIds.ChunkRadiusUpdated));
        Assert.Single(script.Entries, e => e.Packet.Id == PacketIds.MovePlayer);
    }

    [Fact]
    public void After_a_server_transfer_only_the_last_login_is_played()
    {
        // Lobby → Weiterleitung (Transfer) → neue Anmeldung beim Spielserver, alles in einer Aufnahme.
        const byte game = 0;
        var lobbyStart = Body(11, 50);
        var bytes = new CaptureBuilder()
            .Add(1, game, PacketIds.NetworkSettings, NetworkSettings())
            .Add(2, game, PacketIds.StartGame, lobbyStart)
            .Add(3, game, 85, Body(85, 10)) // Transfer
            .Add(10, game, PacketIds.NetworkSettings, NetworkSettings())
            .Add(11, game, PacketIds.PlayStatus, [0, 0, 0, 0])
            .Add(12, game, PacketIds.StartGame, StartGame())
            .Add(13, game, PacketIds.PlayStatus, [0, 0, 0, 3])
            .Add(14, game, PacketIds.NetworkSettings, NetworkSettings()) // verirrtes drittes: fällt weg
            .ToArray();

        var script = ReplayScript.FromCapture(RawCapture.Parse(bytes));

        Assert.Equal(10u, script.Entries[0].TimeMs);
        Assert.Single(script.Entries, e => e.Packet.Id == PacketIds.NetworkSettings);
        Assert.Single(script.Entries, e => e.Packet.Id == PacketIds.StartGame);
        Assert.Single(script.Entries, e => e.Packet.Id == PacketIds.AddPlayer);
    }

    [Fact]
    public void Sent_packet_read_with_header_loses_the_header()
    {
        var input = InputBody(new Vector3(1, 2, 3));
        var withHeader = new byte[] { 0x90, 0x01 }.Concat(input).ToArray(); // 144 als VarInt

        var capture = RawCapture.Parse(new CaptureBuilder()
            .Add(1, 0, PacketIds.StartGame, StartGame())
            .Add(2, RawCapture.SentByGameMaybeHeaderReceiver, PacketIds.PlayerAuthInput, withHeader)
            .Add(3, RawCapture.SentByGameMaybeHeaderReceiver, PacketIds.PlayerAuthInput, input)
            .ToArray());

        var sent = capture.Packets.Where(capture.IsSentByGame).ToList();
        Assert.All(sent, p => Assert.Equal(RawCapture.SentByGameReceiver, p.Receiver));
        Assert.All(sent, p => Assert.Equal(input, p.Body.ToArray()));
    }

    // ------------------------------------------------------------------ Testdaten

    private static ReadOnlyMemory<byte> Single(ReplayScript script, int id) =>
        script.Entries.Single(e => e.Packet.Id == id).Packet.Body;

    /// <summary>Einzelspieler-Aufnahme mit Anmeldung, Spielerliste, Spawn und ein paar Bewegungen.</summary>
    private static CaptureBuilder SinglePlayerSession() => new CaptureBuilder()
        .Add(0, Server, PacketIds.RequestNetworkSettings, ProtocolBody(2259))
        .Add(1, Client, PacketIds.NetworkSettings, NetworkSettings())
        .Add(10, Server, PacketIds.Login, ProtocolBody(2259))
        .Add(11, Client, PacketIds.PlayStatus, [0, 0, 0, 0])
        .Add(20, Server, PacketIds.ResourcePackClientResponse, [2, 0])
        .Add(21, Client, PacketIds.ResourcePackStack, Body(7, 10))
        .Add(30, Server, PacketIds.ResourcePackClientResponse, [3, 0])
        .Add(40, Client, PacketIds.PlayerList, PlayerList((SelfUuid, SelfUniqueId, "Julius SIG")))
        .Add(50, Client, PacketIds.StartGame, StartGame())
        .Add(60, Client, PacketIds.UpdateAbilities, AbilitiesBody(SelfUniqueId))
        .Add(70, Client, PacketIds.SetActorData, [(byte)SelfRuntimeId, 0, 0, 0, 0])
        .Add(80, Server, PacketIds.RequestChunkRadius, [0x10])
        .Add(90, Client, PacketIds.ChunkRadiusUpdated, [0x10])
        .Add(300, Server, PacketIds.PlayerAuthInput, InputBody(new Vector3(10, 70, 5)))
        .Add(350, Client, PacketIds.PlayStatus, [0, 0, 0, 3])
        .Add(400, Server, PacketIds.PlayerAuthInput, InputBody(new Vector3(11, 70, 5)))
        .Add(420, Server, PacketIds.Animate, AnimateBody())
        .Add(430, Client, PacketIds.SetHealth, [0])
        .Add(450, Server, PacketIds.PlayerAuthInput, InputBody(new Vector3(11, 70, 5)))
        .Add(500, Server, PacketIds.PlayerAuthInput, InputBody(new Vector3(12, 70, 5)))
        .Add(600, Client, 111, Body(1, 10));

    private static byte[] StartGame()
    {
        var w = new ByteWriter();
        w.VarInt64(SelfUniqueId);
        w.VarUInt64(SelfRuntimeId);
        w.VarInt32(5);
        w.F32LE(10);
        w.F32LE(70);
        w.F32LE(5);
        w.F32LE(0);
        w.F32LE(90);
        w.Bytes(Body(11, 300)); // Rest von StartGame (Welt-Einstellungen ...)
        return w.ToArray();
    }

    private static byte[] InputBody(Vector3 position)
    {
        var w = new ByteWriter();
        w.F32LE(15);  // Blick nach unten/oben
        w.F32LE(90);  // Blickrichtung
        w.F32LE(position.X);
        w.F32LE(position.Y);
        w.F32LE(position.Z);
        w.F32LE(0);
        w.F32LE(0);
        w.F32LE(90);  // Kopfdrehung
        w.Bytes(Body(144, 40)); // Rest (Tasten, Tick, ...)
        return w.ToArray();
    }

    private static byte[] AnimateBody() => [1, (byte)SelfRuntimeId, 0, 0, 0, 0, 1, 4, (byte)'m', (byte)'i', (byte)'n', (byte)'e', 0];

    private static byte[] AbilitiesBody(long uniqueId)
    {
        var bytes = new byte[10];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, uniqueId);
        return bytes;
    }

    /// <summary>Spielerliste mit vollständigen Skins (inklusive Animation, Persona-Teil und Farbton).</summary>
    private static byte[] PlayerList(params (Guid Uuid, long UniqueId, string Name)[] players)
    {
        var w = new ByteWriter();
        w.VarUInt32((uint)players.Length);
        foreach (var (uuid, uniqueId, name) in players)
        {
            w.VarUInt32(1);
            w.U8(0);
            w.Bytes(uuid.ToByteArray());
            w.VarInt64(uniqueId);
            w.String(name);
            w.String("2535400000000000");
            w.String("");
            w.String("");
            w.I32LE(7);
            // Skin
            w.String("skin-id");
            w.String("{}");
            w.U32LE(64);
            w.U32LE(64);
            w.String(new string('x', 100));
            w.VarUInt32(1);
            w.U32LE(32); w.U32LE(32); w.String("anim"); w.VarUInt32(1); w.F32LE(2); w.VarUInt32(0);
            w.U32LE(0); w.U32LE(0); w.String("");
            w.String("geometry"); w.String("1.0"); w.String("");
            w.String("cape"); w.String("full-id");
            w.U8(1);
            w.U32LE(0);
            w.VarUInt32(1);
            w.String("piece"); w.U32LE(2); w.Bytes(new byte[16]); w.Bool(true); w.String("product");
            w.VarUInt32(1);
            w.String("hair"); w.Bytes(new byte[16]);
            w.Bytes(new byte[5]);
            w.String("Unset");
            w.String("hash");
            // Lehrer, Gastgeber, Unter-Client, Farbe
            w.Bytes(new byte[3]);
            w.U32LE(0xFFFFFFFF);
        }
        return w.ToArray();
    }
}
