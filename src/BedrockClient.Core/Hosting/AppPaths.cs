namespace BedrockClient.Core.Hosting;

/// <summary>Standardpfade unter <c>%AppData%\BedrockClient</c>.</summary>
public sealed class AppPaths : IAppPaths
{
    public AppPaths()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BedrockClient"))
    {
    }

    /// <summary>Erlaubt ein anderes Basisverzeichnis, z. B. in Tests.</summary>
    public AppPaths(string dataDirectory)
    {
        DataDirectory = dataDirectory;
    }

    public string DataDirectory { get; }

    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public string SessionFile => Path.Combine(DataDirectory, "session.dat");

    public string DevServerFile => Path.Combine(DataDirectory, "dev-server", "accounts.json");
}
