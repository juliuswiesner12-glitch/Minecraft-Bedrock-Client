namespace BedrockClient.Replay.Tests;

/// <summary>Aufbereitung der Protokollzeilen der NetherNet-Brücke (Go, Format von log/slog).</summary>
public class NetherNetBridgeTests
{
    [Fact]
    public void Info_line_is_shortened_to_message_and_fields()
    {
        var line = "time=2026-12-12T15:26:38.710Z level=INFO msg=\"HTTP-Anfrage von Minecraft\" method=GET path=/v1/join";

        Assert.Equal("\"HTTP-Anfrage von Minecraft\" method=GET path=/v1/join", NetherNetBridge.Tidy(line));
    }

    [Fact]
    public void Warnings_keep_their_level()
    {
        var line = "time=2026-12-12T15:27:51.726Z level=WARN msg=\"Replay-Server antwortet nicht auf Ping\" err=timeout";

        Assert.StartsWith("WARN: ", NetherNetBridge.Tidy(line));
    }

    [Fact]
    public void Other_lines_stay_unchanged()
    {
        Assert.Equal("ice ERROR: something", NetherNetBridge.Tidy("ice ERROR: something"));
    }
}
