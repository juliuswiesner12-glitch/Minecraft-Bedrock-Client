namespace BedrockClient.Core.Tests.TestDoubles;

/// <summary>Legt ein temporäres Verzeichnis an und löscht es nach dem Test wieder.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BedrockClientTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Aufräumen ist "best effort".
        }
    }
}
