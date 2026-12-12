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
