using BedrockClient.Core.Localization;
using BedrockClient.Core.Modules;
using BedrockClient.Modules.Replay.Services;
using BedrockClient.Modules.Replay.ViewModels;
using BedrockClient.Modules.Replay.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Modules.Replay;

/// <summary>Seite "Replays": Aufnahmen abspielen (im Aufbau, siehe README → "Replay Mod").</summary>
public sealed class ReplayModule : IModule
{
    public const string ModuleId = "replays";

    public string Id => ModuleId;

    public string DisplayName => Loc.Get("Nav.Replays");

    public string IconGlyph => ""; // Video

    public int Order => 2; // unter "Spielen"

    public NavigationPlacement Placement => NavigationPlacement.Top;

    public Type PageViewModelType => typeof(ReplaysViewModel);

    public void RegisterServices(IServiceCollection services)
    {
        // Singleton: Der Server läuft weiter, auch wenn man die Seite verlässt.
        services.AddSingleton<ReplayTestService>();
        services.AddPage<ReplaysViewModel, ReplaysView>();
    }
}
