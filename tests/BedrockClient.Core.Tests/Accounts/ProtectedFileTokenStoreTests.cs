using System.Text;
using BedrockClient.Core.Accounts;
using BedrockClient.Core.Hosting;
using BedrockClient.Core.Tests.TestDoubles;

namespace BedrockClient.Core.Tests.Accounts;

public sealed class ProtectedFileTokenStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly ProtectedFileTokenStore _store;

    public ProtectedFileTokenStoreTests()
    {
        _paths = new AppPaths(_temp.Path);
        _store = new ProtectedFileTokenStore(_paths, new FakeSecretProtector());
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Load_WithoutFile_ReturnsNull() => Assert.Null(_store.LoadRefreshToken());

    [Fact]
    public void SaveAndLoad_RoundTrips_AndFileIsNotPlainText()
    {
        _store.SaveRefreshToken("mein-geheimes-token");

        Assert.Equal("mein-geheimes-token", _store.LoadRefreshToken());
        var raw = Encoding.UTF8.GetString(File.ReadAllBytes(_paths.SessionFile));
        Assert.DoesNotContain("mein-geheimes-token", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_WithUnreadableFile_ReturnsNullAndDeletesIt()
    {
        File.WriteAllBytes(_paths.SessionFile, [0xFF, 0x00, 0x13]);

        Assert.Null(_store.LoadRefreshToken());
        Assert.False(File.Exists(_paths.SessionFile));
    }

    [Fact]
    public void Clear_RemovesFile()
    {
        _store.SaveRefreshToken("token");

        _store.Clear();

        Assert.False(File.Exists(_paths.SessionFile));
    }
}
