using BedrockClient.Core.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Core.Tests.Navigation;

public class ModuleRegistrationTests
{
    private sealed class SamplePage;

    private sealed class SampleView;

    private sealed class SampleModule : IModule
    {
        public string Id => "sample";

        public string DisplayName => "Beispiel";

        public string IconGlyph => "?";

        public int Order => 0;

        public NavigationPlacement Placement => NavigationPlacement.Top;

        public Type PageViewModelType => typeof(SamplePage);

        public void RegisterServices(IServiceCollection services) => services.AddPage<SamplePage, SampleView>();
    }

    [Fact]
    public void AddModule_RegistersModuleAndItsPages()
    {
        var services = new ServiceCollection();

        services.AddModule<SampleModule>();
        using var provider = services.BuildServiceProvider();

        var module = Assert.Single(provider.GetServices<IModule>());
        Assert.Equal("sample", module.Id);

        var page = Assert.Single(provider.GetServices<PageRegistration>());
        Assert.Equal(typeof(SamplePage), page.ViewModelType);
        Assert.Equal(typeof(SampleView), page.ViewType);

        Assert.NotNull(provider.GetService<SamplePage>());
    }
}
