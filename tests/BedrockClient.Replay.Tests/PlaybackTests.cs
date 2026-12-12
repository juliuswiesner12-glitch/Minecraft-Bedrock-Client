using BedrockClient.Replay.Capture;
using BedrockClient.Replay.Playback;
using BedrockClient.Replay.Protocol.Bedrock;
using BedrockClient.Replay.Tests.Support;
using static BedrockClient.Replay.Tests.Support.CaptureBuilder;

namespace BedrockClient.Replay.Tests;

/// <summary>Roh-Aufnahme lesen, Drehbuch bauen und zeitgesteuert abspielen (ohne Netzwerk).</summary>
public class PlaybackTests
{
    // ------------------------------------------------------------------ RawCapture

    [Fact]
    public void Capture_is_parsed_and_client_receiver_detected()
    {
        var capture = RawCapture.Parse(TypicalSession(smallPackets: 3).ToArray());

        Assert.Equal(Client, capture.ClientReceiver);
        Assert.Equal(2259, capture.ProtocolVersion);
        Assert.False(capture.WasTruncated);
        Assert.Equal(15, capture.Packets.Count);
        Assert.Equal(new[] { 193, 143, 1 }, capture.Packets.Take(3).Select(p => p.Id));
        Assert.Equal(5000, capture.Packets.First(p => p.Id == 11).Body.Length);
    }

    [Fact]
    public void Capture_with_cut_off_last_packet_keeps_the_complete_ones()
    {
        var bytes = TypicalSession(smallPackets: 3).ToArray();

        var capture = RawCapture.Parse(bytes.AsMemory(0, bytes.Length - 5));

        Assert.True(capture.WasTruncated);
        Assert.Equal(14, capture.Packets.Count);
    }

    [Fact]
    public void Wrong_file_is_rejected_with_a_clear_message()
    {
        var ex = Assert.Throws<InvalidDataException>(() => RawCapture.Parse("hello world!"u8.ToArray()));
        Assert.Contains("KRPT", ex.Message);
    }

    [Fact]
    public void Server_only_capture_uses_its_single_receiver_as_client()
    {
        // Wie auf einem Server (The Hive): nur ein Empfänger, keine Pakete des Spiels.
        var capture = RawCapture.Parse(new CaptureBuilder()
            .Add(0, 3, 58, Body(1, 10))
            .Add(5, 3, 111, Body(2, 10))
            .ToArray());

        Assert.Equal((byte)3, capture.ClientReceiver);
        Assert.Null(capture.ProtocolVersion);
    }

    // ------------------------------------------------------------------ ReplayScript

    [Fact]
    public void Script_contains_only_packets_for_the_game_with_their_waiting_conditions()
    {
        var script = ReplayScript.FromCapture(RawCapture.Parse(TypicalSession(smallPackets: 1).ToArray()), spectator: false);

        Assert.Equal(new[] { 143, 2, 6, 7, 11, 52, 70, 111 }, script.Entries.Select(e => e.Packet.Id));
        // Reihenfolge der Bedingungen: RequestNetworkSettings, Login, ResourcePackClientResponse, RequestChunkRadius
        Assert.Equal(new[] { 1, 0, 0, 0 }, Gates(script, 143));
        Assert.Equal(new[] { 1, 1, 0, 0 }, Gates(script, 2));
        Assert.Equal(new[] { 1, 1, 1, 0 }, Gates(script, 7));
        Assert.Equal(new[] { 1, 1, 2, 0 }, Gates(script, 11));
        // RequestChunkRadius gilt nur für die Antwort darauf:
        Assert.Equal(new[] { 1, 1, 2, 0 }, Gates(script, 52));
        Assert.Equal(new[] { 1, 1, 2, 1 }, Gates(script, 70));
        Assert.Equal(new[] { 1, 1, 2, 0 }, Gates(script, 111));
        Assert.Equal(2259, script.ProtocolVersion);
    }

    [Fact]
    public void Script_drops_packets_that_would_break_playback()
    {
        var bytes = TypicalSession(smallPackets: 0)
            .Add(200, Client, 3, Body(3, 50))   // ServerToClientHandshake
            .Add(201, Client, 85, Body(85, 20)) // Transfer
            .Add(202, Client, 5, Body(5, 20))   // Disconnect
            .ToArray();

        var script = ReplayScript.FromCapture(RawCapture.Parse(bytes), spectator: false);

        Assert.Equal(3, script.SkippedPackets);
        Assert.DoesNotContain(script.Entries, e => e.Packet.Id is 3 or 5 or 85);
    }

    [Fact]
    public void Script_requires_a_capture_that_starts_before_joining()
    {
        var bytes = new CaptureBuilder().Add(0, Client, 58, Body(1, 10)).Add(1, Client, 111, Body(2, 10)).ToArray();

        var ex = Assert.Throws<InvalidDataException>(() => ReplayScript.FromCapture(RawCapture.Parse(bytes)));
        Assert.Contains("StartGame", ex.Message);
    }

    [Fact]
    public void Snappy_in_network_settings_is_switched_to_flate()
    {
        var bytes = new CaptureBuilder()
            .Add(0, Server, 193, ProtocolBody(2259))
            .Add(1, Client, 143, NetworkSettings(algorithm: 1))
            .Add(2, Client, 11, Body(11, 10))
            .ToArray();

        var script = ReplayScript.FromCapture(RawCapture.Parse(bytes), spectator: false);

        var settings = script.Entries[0].Packet.Body.Span;
        Assert.Equal(0, settings[2]);
        Assert.Equal(0, settings[3]);
    }

    // ------------------------------------------------------------------ ReplaySession

    [Fact]
    public void Session_waits_for_each_login_step_of_the_game()
    {
        var sent = new List<byte[]>();
        var session = NewSession(TypicalSession(smallPackets: 2), sent);
        var client = new FakeGame();

        session.Tick(0);
        Assert.Empty(sent); // nichts, bevor das Spiel fragt

        session.OnGameMessage(client.Packet(193, ProtocolBody(2259)));
        session.Tick(10);
        Assert.Equal(new[] { 143 }, client.Read(sent));
        Assert.Equal(ReplayPhase.LoggingIn, session.Phase);

        session.OnGameMessage(client.Packet(1, ProtocolBody(2259)));
        session.Tick(20);
        Assert.Equal(new[] { 2, 6 }, client.Read(sent));

        session.OnGameMessage(client.Packet(8, [2]));
        session.Tick(30);
        Assert.Equal(new[] { 7 }, client.Read(sent));

        session.OnGameMessage(client.Packet(8, [3]));
        session.Tick(40);
        Assert.Equal(new[] { 11 }, client.Read(sent)); // StartGame sofort, der Rest nach Aufnahme-Zeit
        Assert.Equal(ReplayPhase.Playing, session.Phase);
    }

    [Fact]
    public void Session_keeps_the_recorded_timing()
    {
        var sent = new List<byte[]>();
        var session = NewSession(TypicalSession(smallPackets: 2), sent);
        var client = new FakeGame();
        client.LogIn(session, sent, now: 1000);       // StartGame (Aufnahme 80 ms) geht bei 1000 raus
        client.Read(sent);

        session.Tick(1014);
        Assert.Empty(client.Read(sent));                 // 52 liegt in der Aufnahme 15 ms später
        session.Tick(1015);
        Assert.Equal(new[] { 52 }, client.Read(sent));

        session.Tick(1100);
        Assert.Empty(client.Read(sent));                 // 70 wartet auf RequestChunkRadius
        session.OnGameMessage(client.Packet(69, [0x3C]));
        session.Tick(1101);
        Assert.Equal(new[] { 70 }, client.Read(sent));
        session.Tick(1110);
        Assert.Empty(client.Read(sent));                 // 111 lag 10 ms nach 70 → bei 1111
        session.Tick(1111);
        Assert.Equal(new[] { 111 }, client.Read(sent));
        session.Tick(1112);
        Assert.Equal(new[] { 111 }, client.Read(sent));
        Assert.Equal(ReplayPhase.Finished, session.Phase);
    }

    [Fact]
    public void Session_continues_after_timeout_if_the_game_never_asks()
    {
        var sent = new List<byte[]>();
        var session = NewSession(TypicalSession(smallPackets: 1), sent);
        var client = new FakeGame();
        client.LogIn(session, sent, now: 0);
        session.Tick(100);
        client.Read(sent);

        session.Tick(ReplaySession.GateTimeoutMs - 1);
        Assert.Empty(client.Read(sent));
        session.Tick(100 + ReplaySession.GateTimeoutMs);
        Assert.Equal(new[] { 70 }, client.Read(sent));
    }

    // ------------------------------------------------------------------ Bedienung: Pause, Tempo, Spulen

    /// <summary>Anmeldung wie üblich, dann in der Welt alle 1000 ms ein Paket 111 (Aufnahme-Zeit 1080, 2080, …).</summary>
    private static CaptureBuilder TimedWorld(int packets = 10)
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
            .Add(80, Client, 11, Body(11, 100));
        for (var i = 1; i <= packets; i++)
        {
            b.Add((uint)(80 + i * 1000), Client, 111, Body(i, 10));
        }
        return b;
    }

    [Fact]
    public void Pause_stops_the_world_and_resume_keeps_the_remaining_gap()
    {
        var sent = new List<byte[]>();
        var session = NewSession(TimedWorld(), sent);
        var client = new FakeGame();
        client.LogIn(session, sent, now: 0); // StartGame bei 0, erstes 111 fällig bei 1000
        client.Read(sent);

        session.Tick(400);
        session.Paused = true;
        session.Tick(5000);
        Assert.Empty(client.Read(sent));

        session.Paused = false;
        session.Tick(5599);
        Assert.Empty(client.Read(sent));                 // noch 600 ms übrig gewesen
        session.Tick(5600);
        Assert.Equal(new[] { 111 }, client.Read(sent));
    }

    [Fact]
    public void Speed_two_halves_the_gaps()
    {
        var sent = new List<byte[]>();
        var session = NewSession(TimedWorld(), sent);
        var client = new FakeGame();
        client.LogIn(session, sent, now: 0);
        client.Read(sent);

        session.Speed = 2;
        session.Tick(499);
        Assert.Empty(client.Read(sent));
        session.Tick(500);
        Assert.Equal(new[] { 111 }, client.Read(sent));
        session.Tick(1000);
        Assert.Equal(new[] { 111 }, client.Read(sent));
        Assert.Equal(ReplaySession.MaxSpeed, new ReplaySession(TimedScript(), _ => { }, _ => { }) { Speed = 99 }.Speed);
    }

    private static ReplayScript TimedScript() =>
        ReplayScript.FromCapture(RawCapture.Parse(TimedWorld().ToArray()), spectator: false);

    [Fact]
    public void Seek_forward_sends_everything_up_to_the_target_at_once_then_plays_normally()
    {
        var sent = new List<byte[]>();
        var session = NewSession(TimedWorld(), sent);
        var client = new FakeGame();
        client.LogIn(session, sent, now: 0);
        client.Read(sent);

        // Ziel: 5,5 s ab Beginn (Beginn = erstes Paket bei 1 ms) → Pakete 1080 … 5080 sofort.
        Assert.True(session.SeekForward(TimeSpan.FromMilliseconds(5500)));
        session.Tick(0);
        Assert.Equal(5, client.Read(sent).Count);
        Assert.Equal(TimeSpan.FromMilliseconds(5500), session.Position);

        // Danach läuft die Uhr ab 5501 normal weiter: 6080 ist 579 ms später fällig.
        session.Tick(578);
        Assert.Empty(client.Read(sent));
        session.Tick(579);
        Assert.Equal(new[] { 111 }, client.Read(sent));
    }

    [Fact]
    public void Seek_backwards_is_refused_so_the_server_can_reconnect()
    {
        var sent = new List<byte[]>();
        var session = NewSession(TimedWorld(), sent);
        var client = new FakeGame();
        client.LogIn(session, sent, now: 0);
        session.Tick(3000);

        Assert.False(session.SeekForward(TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public void Seek_while_paused_jumps_and_stays_paused()
    {
        var sent = new List<byte[]>();
        var session = NewSession(TimedWorld(), sent);
        var client = new FakeGame();
        client.LogIn(session, sent, now: 0);
        client.Read(sent);
        session.Paused = true;

        Assert.True(session.SeekForward(TimeSpan.FromMilliseconds(3500)));
        session.Tick(10);
        Assert.Equal(3, client.Read(sent).Count);
        session.Tick(60_000);
        Assert.Empty(client.Read(sent));
    }

    [Fact]
    public void Login_ignores_pause_and_a_seek_given_beforehand_applies_in_the_world()
    {
        // So startet die neue Verbindung nach dem Zurückspulen: Pause und Ziel stehen schon vor der Anmeldung fest.
        var sent = new List<byte[]>();
        var session = NewSession(TimedWorld(), sent);
        session.Paused = true;
        Assert.True(session.SeekForward(TimeSpan.FromMilliseconds(2500)));
        var client = new FakeGame();

        client.LogIn(session, sent, now: 0);
        var ids = client.Read(sent);
        Assert.Contains(11, ids);                        // Anmeldung trotz Pause bis StartGame
        Assert.Equal(2, ids.Count(id => id == 111));     // und bis 2,5 s vorgespult
        session.Tick(60_000);
        Assert.Empty(client.Read(sent));                 // dann pausiert
    }

    [Fact]
    public void Transfer_points_the_game_back_to_the_local_replay_server()
    {
        var packet = ReplaySession.TransferPacket(19140);

        Assert.Equal(85, packet.Id);
        var reader = new BedrockClient.Replay.Protocol.ByteReader(packet.Body);
        Assert.Equal("127.0.0.1", reader.String());
        Assert.Equal(19140, reader.U16LE());
        Assert.Equal(new byte[] { 0, 0, 0 }, reader.Slice(3).ToArray());
        Assert.Equal(0, reader.Remaining);
    }

    private static int[] Gates(ReplayScript script, int id) => script.Entries.First(e => e.Packet.Id == id).RequiredGates;

    private static ReplaySession NewSession(CaptureBuilder capture, List<byte[]> sent) =>
        new(ReplayScript.FromCapture(RawCapture.Parse(capture.ToArray()), spectator: false), sent.Add, _ => { });

    /// <summary>Spielt das Spiel nach: baut dessen Batches und liest die Antworten des Servers.</summary>
    private sealed class FakeGame
    {
        private bool _compression;
        private int _read;

        public byte[] Packet(int id, byte[] body) =>
            GameBatch.Encode([new GamePacket(id, body)], _compression, threshold: 1);

        /// <summary>Paketnummern aller neuen Batches seit dem letzten Aufruf.</summary>
        public List<int> Read(List<byte[]> sent)
        {
            var ids = new List<int>();
            for (; _read < sent.Count; _read++)
            {
                foreach (var packet in GameBatch.Decode(sent[_read], _compression))
                {
                    ids.Add(packet.Id);
                    if (packet.Id == PacketIds.NetworkSettings)
                    {
                        _compression = true;
                    }
                }
            }
            return ids;
        }

        public void LogIn(ReplaySession session, List<byte[]> sent, long now)
        {
            session.OnGameMessage(Packet(193, ProtocolBody(2259)));
            session.Tick(now);
            Read(sent);
            foreach (var (id, body) in new[] { (1, ProtocolBody(2259)), (8, new byte[] { 2 }), (8, new byte[] { 3 }) })
            {
                session.OnGameMessage(Packet(id, body));
                session.Tick(now);
            }
        }
    }
}
