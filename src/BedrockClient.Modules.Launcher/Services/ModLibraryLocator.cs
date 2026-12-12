using System.IO;
using BedrockClient.Core.Game;

namespace BedrockClient.Modules.Launcher.Services;

/// <summary>Die Mod-DLL liegt im Unterordner "mods" neben der App.</summary>
/// <remarks>Beim Bauen der App wird sie automatisch dorthin kopiert (siehe BedrockClient.App.csproj).</remarks>
public sealed class ModLibraryLocator : IModLibraryLocator
{
    public const string FileName = "BedrockClient.Mods.dll";

    public string ExpectedPath { get; } = Path.Combine(AppContext.BaseDirectory, "mods", FileName);

    public string? Find() => File.Exists(ExpectedPath) ? ExpectedPath : null;
}
