using BedrockClient.Core.Localization;
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace BedrockClient.Core.Accounts;

/// <summary>
/// Prüft Eingaben, bevor sie zum Server gehen.
/// </summary>
/// <remarks>
/// Das ist nur für schnelle Rückmeldung in der Oberfläche. Der Server muss dieselben Regeln
/// trotzdem selbst prüfen, denn einer App kann man nie blind vertrauen.
/// </remarks>
public static partial class AccountValidation
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;
    public const int MinUsernameLength = 3;
    public const int MaxUsernameLength = 16;

    /// <summary>Gibt eine Fehlermeldung zurück, oder <c>null</c>, wenn alles passt.</summary>
    public static string? ValidateUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return Loc.Get("Validation.Username.Required");
        }

        if (username.Length is < MinUsernameLength or > MaxUsernameLength)
        {
            return Loc.Format("Validation.Username.Length", MinUsernameLength, MaxUsernameLength);
        }

        return UsernamePattern().IsMatch(username)
            ? null
            : Loc.Get("Validation.Username.Chars");
    }

    public static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Loc.Get("Validation.Email.Required");
        }

        var trimmed = email.Trim();
        return MailAddress.TryCreate(trimmed, out var parsed)
               && string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase)
               && parsed.Host.Contains('.', StringComparison.Ordinal)
            ? null
            : Loc.Get("Validation.Email.Invalid");
    }

    public static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
        {
            return Loc.Format("Validation.Password.TooShort", MinPasswordLength);
        }

        if (password.Length > MaxPasswordLength)
        {
            return Loc.Format("Validation.Password.TooLong", MaxPasswordLength);
        }

        var hasLetter = password.Any(char.IsLetter);
        var hasDigit = password.Any(char.IsDigit);
        return hasLetter && hasDigit
            ? null
            : Loc.Get("Validation.Password.LetterAndDigit")
;
    }

    /// <summary>Prüft alle Felder einer Registrierung und liefert die erste Fehlermeldung.</summary>
    public static string? Validate(RegisterRequest request) =>
        ValidateUsername(request.Username)
        ?? ValidateEmail(request.Email)
        ?? ValidatePassword(request.Password);

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex UsernamePattern();
}
