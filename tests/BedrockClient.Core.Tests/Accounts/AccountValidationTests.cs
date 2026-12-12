using BedrockClient.Core.Accounts;

namespace BedrockClient.Core.Tests.Accounts;

public class AccountValidationTests
{
    [Theory]
    [InlineData("Steve")]
    [InlineData("pvp_god_99")]
    [InlineData("abc")]
    public void ValidateUsername_AcceptsValidNames(string name) => Assert.Null(AccountValidation.ValidateUsername(name));

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("name with space")]
    [InlineData("ümlaut")]
    [InlineData("averyveryverylongname")]
    public void ValidateUsername_RejectsInvalidNames(string name) => Assert.NotNull(AccountValidation.ValidateUsername(name));

    [Theory]
    [InlineData("steve@example.com")]
    [InlineData("a.b+c@mail.example.de")]
    public void ValidateEmail_AcceptsValidAddresses(string email) => Assert.Null(AccountValidation.ValidateEmail(email));

    [Theory]
    [InlineData("")]
    [InlineData("steve")]
    [InlineData("steve@localhost")]
    [InlineData("Steve <steve@example.com>")]
    public void ValidateEmail_RejectsInvalidAddresses(string email) => Assert.NotNull(AccountValidation.ValidateEmail(email));

    [Theory]
    [InlineData("short1")]
    [InlineData("onlyletters")]
    [InlineData("12345678")]
    public void ValidatePassword_RejectsWeakPasswords(string password) => Assert.NotNull(AccountValidation.ValidatePassword(password));

    [Fact]
    public void ValidatePassword_AcceptsLetterAndDigit() => Assert.Null(AccountValidation.ValidatePassword("creeper42"));
}
