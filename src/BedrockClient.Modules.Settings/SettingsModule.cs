using BedrockClient.Core.Localization;
using BedrockClient.Core.Modules;
using BedrockClient.Modules.Settings.ViewModels;
using BedrockClient.Modules.Settings.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Modules.Settings;

/// <summary>Einstellungsseite: Theme, Akzentfarbe, Sidebar und Startverhalten.</summary>
public sealed class SettingsModule : IModule
{
    public const string ModuleId = "settings";

    public string Id => ModuleId;

    public string DisplayName => Loc.Get("Nav.Settings");

    public string IconGlyph => ""; // Zahnrad

    public int Order => 100;

    public NavigationPlacement Placement => NavigationPlacement.Bottom;

    public Type PageViewModelType => typeof(SettingsViewModel);

    public void RegisterServices(IServiceCollection services)
    {
        services.AddPage<SettingsViewModel, SettingsView>();
    }
}
