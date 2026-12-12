using BedrockClient.Core.Accounts;
using BedrockClient.Core.Accounts.Development;
using BedrockClient.Core.Hosting;
using BedrockClient.Core.Premium;
using BedrockClient.Core.Tests.TestDoubles;

namespace BedrockClient.Core.Tests.Accounts;

public sealed class AuthServiceTests : IDisposable
{
    private const string Password = "creeper42";

    private readonly TempDirectory _temp = new();
    private readonly ManualTimeProvider _time = new();
    private readonly InMemoryTokenStore _tokens = new();
    private readonly DevAuthBackend _backend;

    public AuthServiceTests()
    {
        _backend = new DevAuthBackend(new AppPaths(_temp.Path), _time, TimeSpan.Zero);
    }

    public void Dispose() => _temp.Dispose();

    private AuthService CreateService() => new(_backend, _tokens, _time);

    private static RegisterRequest Steve => new("Steve", "steve@example.com", Password);

    [Fact]
    public async Task Register_SignsInAsFreeUser()
    {
        var auth = CreateService();
        var changed = 0;
        auth.SessionChanged += (_, _) => changed++;

        var result = await auth.RegisterAsync(Steve, rememberMe: false);

        Assert.True(result.Succeeded);
        Assert.True(auth.IsSignedIn);
        Assert.Equal("Steve", auth.CurrentSession!.Account.Username);
        Assert.Equal(SubscriptionTier.Free, auth.CurrentSession.Entitlements.Tier);
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task Register_WithInvalidInput_DoesNotCallServer()
    {
        var auth = CreateService();

        var result = await auth.RegisterAsync(new RegisterRequest("x", "kaputt", "123"), rememberMe: false);

        Assert.Equal(AuthErrorCode.InvalidInput, result.Error);
        Assert.False(auth.IsSignedIn);
        Assert.False(File.Exists(new AppPaths(_temp.Path).DevServerFile));
    }

    [Fact]
    public async Task Register_Twice_ReportsExistingAccount()
    {
        await CreateService().RegisterAsync(Steve, rememberMe: false);

        var result = await CreateService().RegisterAsync(Steve with { Username = "Alex" }, rememberMe: false);

        Assert.Equal(AuthErrorCode.AccountExists, result.Error);
    }

    [Theory]
    [InlineData("steve@example.com")]
    [InlineData("STEVE")]
    public async Task SignIn_WorksWithEmailOrUsername(string login)
    {
        await CreateService().RegisterAsync(Steve, rememberMe: false);
        var auth = CreateService();

        var result = await auth.SignInAsync(login, Password, rememberMe: false);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task SignIn_WithWrongPassword_Fails()
    {
        await CreateService().RegisterAsync(Steve, rememberMe: false);
        var auth = CreateService();

        var result = await auth.SignInAsync("Steve", "wrongpass1", rememberMe: false);

        Assert.Equal(AuthErrorCode.InvalidCredentials, result.Error);
        Assert.False(auth.IsSignedIn);
    }

    [Fact]
    public async Task RememberMe_StoresOnlyRefreshToken_AndRestoresSessionOnNextStart()
    {
        await CreateService().RegisterAsync(Steve, rememberMe: true);
        Assert.NotNull(_tokens.Token);
        Assert.DoesNotContain(Password, _tokens.Token, StringComparison.Ordinal);

        var afterRestart = CreateService();
        var restored = await afterRestart.TryRestoreSessionAsync();

        Assert.True(restored);
        Assert.Equal("Steve", afterRestart.CurrentSession!.Account.Username);
    }

    [Fact]
    public async Task WithoutRememberMe_NothingIsStored()
    {
        await CreateService().RegisterAsync(Steve, rememberMe: false);

        Assert.Null(_tokens.Token);
        Assert.False(await CreateService().TryRestoreSessionAsync());
    }

    [Fact]
    public async Task RefreshToken_IsRotated_OldTokenStopsWorking()
    {
        await CreateService().RegisterAsync(Steve, rememberMe: true);
        var oldToken = _tokens.Token!;

        Assert.True(await CreateService().TryRestoreSessionAsync());
        Assert.NotEqual(oldToken, _tokens.Token);

        _tokens.Token = oldToken;
        var withOldToken = CreateService();
        Assert.False(await withOldToken.TryRestoreSessionAsync());
        Assert.Null(_tokens.Token); // ungültiges Token wird verworfen
    }

    [Fact]
    public async Task ExpiredRefreshToken_RequiresNewSignIn()
    {
        await CreateService().RegisterAsync(Steve, rememberMe: true);

        _time.Advance(TimeSpan.FromDays(31));

        Assert.False(await CreateService().TryRestoreSessionAsync());
    }

    [Fact]
    public async Task SignOut_ClearsSessionAndInvalidatesToken()
    {
        var auth = CreateService();
        await auth.RegisterAsync(Steve, rememberMe: true);
        var token = _tokens.Token!;

        await auth.SignOutAsync();

        Assert.False(auth.IsSignedIn);
        Assert.Null(_tokens.Token);
        var reuse = await _backend.RefreshAsync(token);
        Assert.Equal(AuthErrorCode.SessionExpired, reuse.Error);
    }

    [Fact]
    public async Task GetAccessToken_RefreshesWhenExpired()
    {
        var auth = CreateService();
        await auth.RegisterAsync(Steve, rememberMe: false);
        var first = await auth.GetAccessTokenAsync();

        Assert.Equal(first, await auth.GetAccessTokenAsync()); // noch gültig

        _time.Advance(TimeSpan.FromMinutes(20));
        var second = await auth.GetAccessTokenAsync();

        Assert.NotNull(second);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task GetAccessToken_WhenSignedOut_ReturnsNull()
    {
        Assert.Null(await CreateService().GetAccessTokenAsync());
    }

    [Fact]
    public async Task ServerDatabase_NeverContainsPlainPassword()
    {
        await CreateService().RegisterAsync(Steve, rememberMe: true);

        var db = await File.ReadAllTextAsync(new AppPaths(_temp.Path).DevServerFile);

        Assert.DoesNotContain(Password, db, StringComparison.Ordinal);
        Assert.DoesNotContain(_tokens.Token!, db, StringComparison.Ordinal); // auch Tokens nur als Hash
    }

    [Fact]
    public async Task DemoPurchase_UnlocksPremiumFeatures()
    {
        var auth = CreateService();
        var features = new SessionFeatureAccess(auth);
        var purchases = new DevPurchaseService(auth, _backend);
        await auth.RegisterAsync(Steve, rememberMe: false);
        var changed = 0;
        features.Changed += (_, _) => changed++;

        Assert.False(features.HasFeature(FeatureKeys.AdvancedStatistics));

        var result = await purchases.ChangePlanAsync(SubscriptionTier.Premium);

        Assert.True(result.Succeeded);
        Assert.Equal(SubscriptionTier.Premium, features.Tier);
        Assert.True(features.HasFeature(FeatureKeys.AdvancedStatistics));
        Assert.True(changed > 0);

        await auth.SignOutAsync();
        Assert.False(features.HasFeature(FeatureKeys.AdvancedStatistics));
    }

    [Fact]
    public async Task DemoPurchase_WhenSignedOut_Fails()
    {
        var auth = CreateService();

        var result = await new DevPurchaseService(auth, _backend).ChangePlanAsync(SubscriptionTier.Premium);

        Assert.False(result.Succeeded);
    }
}
