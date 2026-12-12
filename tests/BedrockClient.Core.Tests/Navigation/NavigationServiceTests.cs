using BedrockClient.Core.Modules;
using BedrockClient.Core.Navigation;
using BedrockClient.Core.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Core.Tests.Navigation;

public class NavigationServiceTests
{
    private static NavigationService Create(params IModule[] modules)
    {
        var services = new ServiceCollection();
        foreach (var module in modules)
        {
            module.RegisterServices(services);
        }

        return new NavigationService(services.BuildServiceProvider(), modules);
    }

    [Fact]
    public void Modules_AreSortedByPlacementThenOrder()
    {
        var settings = new FakeModule("settings", typeof(PageB), order: 0, placement: NavigationPlacement.Bottom);
        var second = new FakeModule("second", typeof(PageB), order: 20);
        var first = new FakeModule("first", typeof(PageA), order: 10);

        var navigation = Create(settings, second, first);

        Assert.Equal(["first", "second", "settings"], navigation.Modules.Select(m => m.Id));
    }

    [Fact]
    public void NavigateTo_SetsCurrentPageAndRaisesEvent()
    {
        var navigation = Create(new FakeModule("a", typeof(PageA)));
        var raised = 0;
        navigation.Navigated += (_, _) => raised++;

        navigation.NavigateTo("a");

        Assert.IsType<PageA>(navigation.CurrentPage);
        Assert.Equal("a", navigation.CurrentModule?.Id);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void NavigateTo_IsCaseInsensitive()
    {
        var navigation = Create(new FakeModule("dashboard", typeof(PageA)));

        navigation.NavigateTo("Dashboard");

        Assert.Equal("dashboard", navigation.CurrentModule?.Id);
    }

    [Fact]
    public void NavigateTo_NotifiesOldAndNewPage()
    {
        var navigation = Create(new FakeModule("a", typeof(PageA)), new FakeModule("b", typeof(PageB)));

        navigation.NavigateTo("a");
        var pageA = Assert.IsType<PageA>(navigation.CurrentPage);
        navigation.NavigateTo("b");
        var pageB = Assert.IsType<PageB>(navigation.CurrentPage);

        Assert.Equal(1, pageA.NavigatedToCount);
        Assert.Equal(1, pageA.NavigatedFromCount);
        Assert.Equal(1, pageB.NavigatedToCount);
        Assert.Equal(0, pageB.NavigatedFromCount);
    }

    [Fact]
    public void NavigateTo_SameModuleTwice_DoesNothing()
    {
        var navigation = Create(new FakeModule("a", typeof(PageA)));
        var raised = 0;
        navigation.Navigated += (_, _) => raised++;

        navigation.NavigateTo("a");
        var page = navigation.CurrentPage;
        navigation.NavigateTo("a");

        Assert.Same(page, navigation.CurrentPage);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void NavigateTo_UnknownModule_Throws()
    {
        var navigation = Create(new FakeModule("a", typeof(PageA)));

        Assert.Throws<ArgumentException>(() => navigation.NavigateTo("gibt-es-nicht"));
    }

    [Fact]
    public void DuplicateModuleIds_AreRejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Create(new FakeModule("a", typeof(PageA)), new FakeModule("A", typeof(PageB))));
    }
}
