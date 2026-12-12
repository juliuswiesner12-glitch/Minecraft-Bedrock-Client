using BedrockClient.Core.Localization;
using BedrockClient.Core.Game;
using BedrockClient.Core.Modules;
using BedrockClient.Modules.Launcher.Services;
using BedrockClient.Modules.Launcher.ViewModels;
using BedrockClient.Modules.Launcher.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Modules.Launcher;

/// <summary>Seite "Spielen": Minecraft starten, optional mit Mod-Menü.</summary>
public sealed class LauncherModule : IModule
{
    public const string ModuleId = "launcher";

    public string Id => ModuleId;

    public string DisplayName => Loc.Get("Nav.Launcher");

    public string IconGlyph => ""; // Game

    public int Order => 1; // direkt unter dem Dashboard

    public NavigationPlacement Placement => NavigationPlacement.Top;

    public Type PageViewModelType => typeof(LauncherViewModel);

    public void RegisterServices(IServiceCollection services)
    {
        // Windows-Umsetzungen der Schnittstellen aus Core.Game
        services.AddSingleton<IGameProcessHost, WindowsGameProcessHost>();
        services.AddSingleton<IModInjector, WindowsModInjector>();
        services.AddSingleton<IModLibraryLocator, ModLibraryLocator>();
        services.AddSingleton<IGameLauncher, GameLauncher>();

        services.AddPage<LauncherViewModel, LauncherView>();
    }
}
