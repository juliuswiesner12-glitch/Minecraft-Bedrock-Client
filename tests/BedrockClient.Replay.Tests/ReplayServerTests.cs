using BedrockClient.Replay.Capture;
using BedrockClient.Replay.Playback;
using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.Bedrock;
using BedrockClient.Replay.Protocol.RakNet;
using BedrockClient.Replay.Tests.Support;
using static BedrockClient.Replay.Tests.Support.CaptureBuilder;

namespace BedrockClient.Replay.Tests;

/// <summary>
/// Ende-zu-Ende über echtes UDP auf 127.0.0.1: ein Test-Client verbindet sich wie Minecraft,
/// meldet sich an und muss jedes aufgenommene Paket unverändert und in der richtigen Reihenfolge bekommen.
/// </summary>
public class ReplayServerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public void Server_answers_the_server_list_ping()
    {
        using var server = StartServer(TypicalSession(smallPackets: 1));
        using var client = new TestRakNetClient(server.Port);

        var ping = new ByteWriter();
        ping.U8(RakNetIds.UnconnectedPing);
        ping.I64BE(42);
        ping.Bytes(RakNetIds.Magic);
        ping.I64BE(-5);
        var pong = new ByteReader(client.SendOffline(ping.ToArray(), RakNetIds.UnconnectedPong));

        pong.U8();
        Assert.Equal(42, pong.I64BE());
        pong.I64BE();
        Assert.True(pong.Slice(16).Span.SequenceEqual(RakNetIds.Magic));
        var length = pong.U16BE();
        var motd = System.Text.Encoding.UTF8.GetString(pong.Slice(length).Span);
        Assert.StartsWith("MCPE;Kairo Replay;2259;", motd);
    }

    [Fact]
    public void Whole_recording_arrives_unchanged_and_in_order()
    {
        var capture = TypicalSession(smallPackets: 300);
        using var server = StartServer(capture);
        using var client = new TestRakNetClient(server.Port);

        var received = Play(client);

        AssertMatchesRecording(capture, received);
        Assert.Equal(ReplayPhase.Finished, WaitForFinish(server).Phase);
    }

    [Fact]
    public void Lost_datagrams_are_sent_again()
    {
        var capture = TypicalSession(smallPackets: 300);
        using var server = StartServer(capture);
        using var client = new TestRakNetClient(server.Port)
        {
            // Jedes 5. Datagramm "geht verloren" (nicht verarbeitet, nicht bestätigt).
            DropDatagram = n => n % 5 == 3,
        };

        var received = Play(client);

        AssertMatchesRecording(capture, received);
        Assert.True(client.DroppedDatagrams > 0);
        Assert.True(WaitForFinish(server).Resends > 0);
    }

    /// <summary>Anmeldung wie Minecraft, dann alles empfangen.</summary>
    private static List<GamePacket> Play(TestRakNetClient client)
    {
        client.Connect();
        var received = new List<GamePacket>();

        client.SendGamePacket(193, ProtocolBody(2259));
        received.AddRange(client.ReceiveGamePackets(1, Timeout)); // NetworkSettings
        Assert.True(client.Compression);

        client.SendGamePacket(1, ProtocolBody(2259));
        received.AddRange(client.ReceiveGamePackets(2, Timeout)); // PlayStatus, ResourcePacksInfo
        client.SendGamePacket(8, [2]);
        received.AddRange(client.ReceiveGamePackets(1, Timeout)); // ResourcePackStack
        client.SendGamePacket(8, [3]);
        received.AddRange(client.ReceiveGamePackets(2, Timeout)); // StartGame, großes Paket
        client.SendGamePacket(69, [0x3C]);
        received.AddRange(client.ReceiveGamePackets(301, Timeout)); // ChunkRadiusUpdated + 300 kleine
        return received;
    }

    private static void AssertMatchesRecording(CaptureBuilder capture, List<GamePacket> received)
    {
        var expected = RawCapture.Parse(capture.ToArray()).Packets.Where(p => p.Receiver == Client).ToList();
        Assert.Equal(expected.Count, received.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Id, received[i].Id);
            Assert.True(expected[i].Body.Span.SequenceEqual(received[i].Body.Span), $"Inhalt von Paket #{i} ({expected[i].Id}) weicht ab.");
        }
    }

    private static ReplayServer StartServer(CaptureBuilder capture)
    {
        var script = ReplayScript.FromCapture(RawCapture.Parse(capture.ToArray()), spectator: false);
        var server = new ReplayServer(script, new ReplayServerOptions { Port = 0 });
        server.Start();
        return server;
    }

    private static ReplayServerStatus WaitForFinish(ReplayServer server)
    {
        var deadline = DateTime.UtcNow + Timeout;
        var status = server.GetStatus();
        while (status.Phase != ReplayPhase.Finished && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(10);
            status = server.GetStatus();
        }
        return status;
    }
}
