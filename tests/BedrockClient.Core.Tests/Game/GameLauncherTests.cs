using BedrockClient.Core.Game;
using BedrockClient.Core.Tests.TestDoubles;

namespace BedrockClient.Core.Tests.Game;

public class GameLauncherTests
{
    private const string DllPath = @"C:\App\mods\BedrockClient.Mods.dll";

    // Sehr kurze Zeiten, damit die Tests schnell laufen.
    private static readonly GameLaunchTimings FastTimings = new()
    {
        ProcessTimeout = TimeSpan.FromMilliseconds(200),
        WindowTimeout = TimeSpan.FromMilliseconds(200),
        SettleDelay = TimeSpan.Zero,
        PollInterval = TimeSpan.FromMilliseconds(5),
    };

    private static GameLauncher CreateLauncher(FakeGameProcessHost host, FakeModInjector injector, string? dll = DllPath) =>
        new(host, injector, new FakeModLibraryLocator(dll), FastTimings);

    [Fact]
    public async Task Launch_WithMods_StartsGameAndInjects()
    {
        var host = new FakeGameProcessHost { ProcessAppearsAfter = 3, WindowAppearsAfter = 2 };
        var injector = new FakeModInjector();

        var result = await CreateLauncher(host, injector).LaunchAsync(withMods: true);

        Assert.Equal(LaunchOutcome.StartedWithMods, result.Outcome);
        Assert.True(result.IsSuccess);
        Assert.Equal(1, host.StartCalls);
        Assert.Equal([(42, DllPath)], injector.Injected);
    }

    [Fact]
    public async Task Launch_WithoutMods_DoesNotInject()
    {
        var host = new FakeGameProcessHost();
        var injector = new FakeModInjector();

        var result = await CreateLauncher(host, injector).LaunchAsync(withMods: false);

        Assert.Equal(LaunchOutcome.Started, result.Outcome);
        Assert.Empty(injector.Injected);
    }

    [Fact]
    public async Task Launch_GameAlreadyRunning_DoesNotStartAgain()
    {
        var host = new FakeGameProcessHost { Running = true };
        var injector = new FakeModInjector();

        var result = await CreateLauncher(host, injector).LaunchAsync(withMods: true);

        Assert.Equal(LaunchOutcome.StartedWithMods, result.Outcome);
        Assert.Equal(0, host.StartCalls);
        Assert.Single(injector.Injected);
    }

    [Fact]
    public async Task Launch_ModsAlreadyLoaded_DoesNotInjectTwice()
    {
        var host = new FakeGameProcessHost { Running = true };
        var injector = new FakeModInjector { AlreadyLoaded = true };

        var result = await CreateLauncher(host, injector).LaunchAsync(withMods: true);

        Assert.Equal(LaunchOutcome.AlreadyLoaded, result.Outcome);
        Assert.Empty(injector.Injected);
    }

    [Fact]
    public async Task Launch_DllMissing_FailsBeforeStartingGame()
    {
        var host = new FakeGameProcessHost();

        var result = await CreateLauncher(host, new FakeModInjector(), dll: null).LaunchAsync(withMods: true);

        Assert.Equal(LaunchOutcome.ModLibraryMissing, result.Outcome);
        Assert.Equal(0, host.StartCalls);
    }

    [Fact]
    public async Task Launch_GameNotInstalled_ReportsError()
    {
        var host = new FakeGameProcessHost { Installed = false };

        var result = await CreateLauncher(host, new FakeModInjector()).LaunchAsync(withMods: true);

        Assert.Equal(LaunchOutcome.GameNotStarted, result.Outcome);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Launch_ProcessNeverAppears_TimesOut()
    {
        var host = new FakeGameProcessHost { ProcessAppearsAfter = int.MaxValue };

        var result = await CreateLauncher(host, new FakeModInjector()).LaunchAsync(withMods: true);

        Assert.Equal(LaunchOutcome.GameNotStarted, result.Outcome);
    }

    [Fact]
    public async Task Launch_WindowNeverAppears_ModsFail()
    {
        var host = new FakeGameProcessHost { Running = true, WindowAppearsAfter = -1 };
        var injector = new FakeModInjector();

        var result = await CreateLauncher(host, injector).LaunchAsync(withMods: true);

        Assert.Equal(LaunchOutcome.ModsFailed, result.Outcome);
        Assert.Empty(injector.Injected);
    }

    [Fact]
    public async Task Launch_InjectionFails_ReportsReason()
    {
        var host = new FakeGameProcessHost { Running = true };
        var injector = new FakeModInjector { FailWith = "Zugriff verweigert" };

        var result = await CreateLauncher(host, injector).LaunchAsync(withMods: true);

        Assert.Equal(LaunchOutcome.ModsFailed, result.Outcome);
        Assert.Contains("Zugriff verweigert", result.Message);
    }

    [Fact]
    public async Task Launch_Cancelled_ReturnsCancelled()
    {
        var host = new FakeGameProcessHost { ProcessAppearsAfter = int.MaxValue };
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(20));

        var launcher = new GameLauncher(host, new FakeModInjector(), new FakeModLibraryLocator(DllPath),
            FastTimings with { ProcessTimeout = TimeSpan.FromSeconds(10) });
        var result = await launcher.LaunchAsync(withMods: true, cancellationToken: cts.Token);

        Assert.Equal(LaunchOutcome.Cancelled, result.Outcome);
    }
}
