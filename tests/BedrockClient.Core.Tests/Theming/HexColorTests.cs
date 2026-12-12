using BedrockClient.Core.Theming;

namespace BedrockClient.Core.Tests.Theming;

public class HexColorTests
{
    [Theory]
    [InlineData("#3ddc84", "#3DDC84")]
    [InlineData("3DDC84", "#3DDC84")]
    [InlineData("  #abc ", "#AABBCC")]
    [InlineData("#000000", "#000000")]
    public void TryNormalize_AcceptsValidColors(string input, string expected)
    {
        Assert.True(HexColor.TryNormalize(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("#1234567")]
    [InlineData("rot")]
    public void TryNormalize_RejectsInvalidColors(string? input)
    {
        Assert.False(HexColor.TryNormalize(input, out _));
    }

    [Fact]
    public void ToRgb_ReturnsComponents()
    {
        Assert.Equal(((byte)0x3D, (byte)0xDC, (byte)0x84), HexColor.ToRgb("#3DDC84"));
    }

    [Fact]
    public void ToRgb_ThrowsForInvalidInput()
    {
        Assert.Throws<FormatException>(() => HexColor.ToRgb("kaputt"));
    }
}
