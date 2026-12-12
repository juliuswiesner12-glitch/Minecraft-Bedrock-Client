using BedrockClient.Core.Modules;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Core.Tests.Navigation;

public class FeatureLockTests
{
    private const string Feature = "test.premium";

    private static (NavigationService Navigation, FakeFeatureAccess Features) Create(params IModule[] modules)
    {
        var services = new ServiceCollection();
        foreach (var module in modules)
        {
            module.RegisterServices(services);
        }

        services.AddTransient<FakeLockedPage>();
        services.AddTransient<ILockedFeaturePage>(sp => sp.GetRequiredService<FakeLockedPage>());

        var features = new FakeFeatureAccess();
        return (new NavigationService(services.BuildServiceProvider(), modules, features), features);
    }

    [Fact]
    public void ModuleWithoutRequiredFeature_IsNeverLocked()
    {
        var free = new FakeModule("free", typeof(PageA));
        var (navigation, _) = Create(free);

        Assert.False(navigation.IsLocked(free));
    }

    [Fact]
    public void LockedModule_ShowsLockedPageInstead()
    {
        var premium = new FakeModule("premium", typeof(PageA), requiredFeature: Feature);
        var (navigation, _) = Create(premium);

        navigation.NavigateTo("premium");

        var page = Assert.IsType<FakeLockedPage>(navigation.CurrentPage);
        Assert.Same(premium, page.LockedModule);
        Assert.Same(premium, navigation.CurrentModule); // Sidebar markiert trotzdem das Modul
    }

    [Fact]
    public void UnlockingWhileOnPage_SwitchesToRealPage()
    {
        var premium = new FakeModule("premium", typeof(PageA), requiredFeature: Feature);
        var (navigation, features) = Create(premium);
        navigation.NavigateTo("premium");

        features.Grant(Feature);

        Assert.IsType<PageA>(navigation.CurrentPage);
    }

    [Fact]
    public void LockingWhileOnPage_SwitchesToLockedPage()
    {
        var premium = new FakeModule("premium", typeof(PageA), requiredFeature: Feature);
        var (navigation, features) = Create(premium);
        features.Grant(Feature);
        navigation.NavigateTo("premium");
        var page = Assert.IsType<PageA>(navigation.CurrentPage);

        features.Revoke(Feature);

        Assert.IsType<FakeLockedPage>(navigation.CurrentPage);
        Assert.Equal(1, page.NavigatedFromCount);
    }

    [Fact]
    public void FeatureChange_OnOtherPage_DoesNotNavigate()
    {
        var free = new FakeModule("free", typeof(PageA));
        var premium = new FakeModule("premium", typeof(PageB), requiredFeature: Feature);
        var (navigation, features) = Create(free, premium);
        navigation.NavigateTo("free");
        var raised = 0;
        navigation.Navigated += (_, _) => raised++;

        features.Grant(Feature);

        Assert.Equal(0, raised);
        Assert.IsType<PageA>(navigation.CurrentPage);
    }

    [Fact]
    public void WithoutFeatureAccess_EverythingIsOpen()
    {
        var premium = new FakeModule("premium", typeof(PageA), requiredFeature: Feature);
        var services = new ServiceCollection();
        premium.RegisterServices(services);
        var navigation = new NavigationService(services.BuildServiceProvider(), [premium]);

        navigation.NavigateTo("premium");

        Assert.IsType<PageA>(navigation.CurrentPage);
    }
}
