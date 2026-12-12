using BedrockClient.Replay.Capture;
using BedrockClient.Replay.Playback;
using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.Bedrock;
using static BedrockClient.Replay.Tests.Support.CaptureBuilder;

namespace BedrockClient.Replay.Tests;

/// <summary>Textbefehle der Mod an den KairoReplayHost (siehe ReplayControl) und das Verlassen-Paket.</summary>
public class ReplayControlTests
{
    [Fact]
    public void Status_while_loading_has_all_fields_and_message_last()
    {
        var line = ReplayControl.Handle(null, "status", "loading", "Lädt\tnoch");

        Assert.Equal("status\tstate=loading\tport=0\tconnected=0\tphase=none\tpos=0\tdur=0\tpaused=0\tspeed=1\tpending=-1\tmessage=Lädt noch", line);
    }

    [Fact]
    public void Commands_are_refused_until_the_replay_is_ready()
    {
        Assert.StartsWith("error", ReplayControl.Handle(null, "pause"));
    }

    [Fact]
    public void Commands_change_the_running_server()
    {
        using var server = StartServer();

        Assert.Equal("ok", ReplayControl.Handle(server, "pause"));
        Assert.Equal("ok", ReplayControl.Handle(server, "speed 2.5"));
        Assert.Equal("ok", ReplayControl.Handle(server, "seek 0.05")); // ohne Verbindung: wird gemerkt (Aufnahme ist nur 0,11 s lang)

        var status = WaitFor(server, s => s.Paused && s.Speed == 2.5 && s.PendingSeek is not null);
        Assert.Equal(TimeSpan.FromSeconds(0.05), status.PendingSeek);
        var line = ReplayControl.Handle(server, "status");
        Assert.Contains("\tpaused=1\t", line);
        Assert.Contains("\tspeed=2.5\t", line);
        Assert.Contains("\tpending=0.05\t", line);
        Assert.Contains($"\tport={server.Port}\t", line);

        Assert.Equal("ok", ReplayControl.Handle(server, "resume"));
        Assert.False(WaitFor(server, s => !s.Paused).Paused);
    }

    [Theory]
    [InlineData("")]
    [InlineData("jump 3")]
    [InlineData("speed")]
    [InlineData("seek abc")]
    [InlineData("seekby NaN")]
    public void Bad_commands_get_an_error(string line)
    {
        using var server = StartServer();
        Assert.StartsWith("error", ReplayControl.Handle(server, line));
    }

    [Fact]
    public void Switching_recordings_replaces_the_script_and_clears_pause()
    {
        using var server = StartServer();
        server.SetPaused(true);
        var longer = ReplayScript.FromCapture(RawCapture.Parse(TypicalSession(smallPackets: 50).ToArray()), spectator: false);

        server.SwitchTo(longer);

        var status = WaitFor(server, s => s.TotalPackets == longer.Entries.Count);
        Assert.Equal(longer.Duration, status.Duration);
        Assert.False(status.Paused);
    }

    [Fact]
    public void Disconnect_hides_the_error_screen()
    {
        var packet = ReplaySession.DisconnectPacket();

        Assert.Equal(PacketIds.Disconnect, packet.Id);
        var reader = new ByteReader(packet.Body);
        Assert.Equal(0u, reader.VarUInt32()); // Grund
        Assert.Equal(1u, reader.VarUInt32()); // Fehlerbildschirm ausblenden
        Assert.Equal(0, reader.Remaining);    // keine Nachricht
    }

    private static ReplayServer StartServer()
    {
        var script = ReplayScript.FromCapture(RawCapture.Parse(TypicalSession(smallPackets: 1).ToArray()), spectator: false);
        var server = new ReplayServer(script, new ReplayServerOptions { Port = 0 });
        server.Start();
        return server;
    }

    private static ReplayServerStatus WaitFor(ReplayServer server, Func<ReplayServerStatus, bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        var status = server.GetStatus();
        while (!condition(status) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(10);
            status = server.GetStatus();
        }
        return status;
    }
}
